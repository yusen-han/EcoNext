namespace EcoNext.Processes;

/// <summary>
/// 物理化重力地貌：冻融/湿度相关的坡面蠕移扩散，加上由无限边坡安全系数（黏聚力、内摩擦角、孔隙水压力、坡度）
/// 触发的滑坡/泥石流——失稳体积沿最陡下降路径搬运，直到坡度不足以克服残余摩擦（tanφ 的 0.6 倍），
/// 沿程按能量衰减沉积为松散堆积物；按耦合轮次分摊迭代次数。
/// </summary>
internal static class PhysicalMassWasting
{
    private static readonly int[] DirectionX = [1, 1, 0, -1, -1, -1, 0, 1];
    private static readonly int[] DirectionY = [0, 1, 1, 1, 0, -1, -1, -1];

    public static void Execute(RegionScaleContext context, CancellationToken cancellationToken)
    {
        var grid = context.Grid;
        var settings = context.World.Definition.Settings;
        var spacing = context.World.Definition.SimulationVoxelSizeMeters;
        var size = grid.Size;
        var length = checked(size * size);
        var cellArea = spacing * spacing;
        var totalIterations = GeologicalTime.Iterations(settings, 40, 160);
        var rounds = Math.Max(1, context.CouplingRounds);
        var iterations = Math.Max(1, (int)Math.Round(totalIterations / (double)rounds));
        var stepYears = settings.GeologicalTimeYears / Math.Max(1, iterations * rounds);

        var delta = new float[length];
        var deposit = new float[length];
        double landslideEroded = 0, landslideDeposited = 0;

        for (var iteration = 0; iteration < iterations; iteration++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // 1) 坡面蠕移：显式扩散，Courant 限制 0.2。
            Array.Clear(delta);
            for (var y = 1; y < size - 1; y++)
            for (var x = 1; x < size - 1; x++)
            {
                var index = grid.Index(x, y);
                var diffusivity = SlopeStabilityPhysics.CreepDiffusivity(grid.Hardness[index], grid.Permeability[index],
                    grid.SoilMoisture[index], grid.Temperature[index]);
                var rate = (float)Math.Min(0.2, diffusivity * stepYears / (spacing * spacing));
                var laplacian = grid.Elevation[index - 1] + grid.Elevation[index + 1] +
                                grid.Elevation[index - size] + grid.Elevation[index + size] -
                                4 * grid.Elevation[index];
                delta[index] += laplacian * rate;
            }

            for (var i = 0; i < length; i++) grid.Elevation[i] += delta[i];

            // 2) 滑坡/泥石流：无限边坡安全系数判据与沿程搬运沉积。
            Array.Clear(delta);
            Array.Clear(deposit);
            for (var y = 1; y < size - 1; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                for (var x = 1; x < size - 1; x++)
                {
                    var index = x + y * size;
                    var elevation = grid.Elevation[index];
                    if (elevation <= (float)settings.SeaLevelMeters) continue;
                    var receiver = -1;
                    var steepest = 0f;
                    for (var direction = 0; direction < 8; direction++)
                    {
                        var nx = x + DirectionX[direction];
                        var ny = y + DirectionY[direction];
                        var next = nx + ny * size;
                        var distance = (float)(spacing * ((direction & 1) == 0 ? 1 : 1.41421356));
                        var slope = (elevation - grid.Elevation[next]) / distance;
                        if (slope > steepest)
                        {
                            steepest = slope;
                            receiver = next;
                        }
                    }

                    if (receiver < 0 || steepest <= 0.05f) continue;
                    var hardness = Math.Clamp(grid.Hardness[index], 0, 1);
                    var regolith = 3 + 12 * (1 - hardness);
                    var cohesion = 2000 + 15000 * hardness;
                    var friction = grid.TalusAngleDegrees[index] * Math.PI / 180;
                    var waterHead = grid.WaterTable[index] - (elevation - regolith);
                    var porePressure = SlopeStabilityPhysics.PorePressurePascals(waterHead);
                    var beta = Math.Atan(steepest);
                    var factor = SlopeStabilityPhysics.FactorOfSafety(beta, cohesion, friction, regolith,
                        SlopeStabilityPhysics.RegolithDensity, porePressure);
                    if (factor >= 1) continue;

                    // 失稳深度随安全系数不足程度连续增长，单步不超过风化层厚度。
                    var failureDepth = Math.Min(regolith, regolith * (1 - factor) * 0.5 + 0.2);
                    var volume = failureDepth * cellArea;
                    delta[index] -= (float)failureDepth;
                    landslideEroded += volume;

                    // 沿最陡下降路径搬运，直到坡度小于残余摩擦角。
                    var residualSlope = Math.Tan(friction * 0.6);
                    var current = index;
                    var weights = new List<(int Cell, double Weight)>();
                    var traveled = 0.0;
                    var pathLength = 12;
                    for (var step = 0; step < pathLength; step++)
                    {
                        var cx = current % size;
                        var cy = current / size;
                        var next = -1;
                        var bestSlope = 0f;
                        for (var direction = 0; direction < 8; direction++)
                        {
                            var nx = cx + DirectionX[direction];
                            var ny = cy + DirectionY[direction];
                            if ((uint)nx >= (uint)size || (uint)ny >= (uint)size) continue;
                            var candidate = nx + ny * size;
                            var distance = (float)(spacing * ((direction & 1) == 0 ? 1 : 1.41421356));
                            var slope = (grid.Elevation[current] - grid.Elevation[candidate]) / distance;
                            if (slope > bestSlope)
                            {
                                bestSlope = slope;
                                next = candidate;
                            }
                        }

                        if (next < 0 || bestSlope < residualSlope) break;
                        current = next;
                        traveled += spacing;
                        weights.Add((current, 1.0 / (1.0 + traveled / (spacing * 3))));
                    }

                    if (weights.Count == 0)
                    {
                        // 无下坡路径时原地堆积为松散体。
                        deposit[index] += (float)failureDepth;
                        landslideDeposited += volume;
                        continue;
                    }

                    var totalWeight = 0.0;
                    foreach (var item in weights) totalWeight += item.Weight;
                    foreach (var item in weights)
                    {
                        var thickness = volume * (item.Weight / totalWeight) / cellArea;
                        deposit[item.Cell] += (float)thickness;
                        landslideDeposited += thickness * cellArea;
                        grid.SedimentGrainSize[item.Cell] = Math.Max(grid.SedimentGrainSize[item.Cell], 0.02f);
                    }
                }
            }

            for (var i = 0; i < length; i++)
            {
                if (delta[i] == 0 && deposit[i] == 0) continue;
                grid.Elevation[i] += delta[i] + deposit[i];
            }
        }

        context.Grid.LandslideErodedCubicMeters += landslideEroded;
        context.Grid.LandslideDepositedCubicMeters += landslideDeposited;
        ApplyBoundaryBlend(context);
    }

    private static void ApplyBoundaryBlend(RegionScaleContext context)
    {
        var grid = context.Grid;
        var transition = Math.Max(2, Math.Min(grid.HaloSize / 2, grid.CoreSize / 8));
        double adjustment = 0;
        for (var y = 0; y < grid.CoreSize; y++)
        for (var x = 0; x < grid.CoreSize; x++)
        {
            var distance = Math.Min(Math.Min(x, y), Math.Min(grid.CoreSize - 1 - x, grid.CoreSize - 1 - y));
            var weight = Noise.SmoothStep(0, transition, distance);
            var index = grid.CoreIndex(x, y);
            var before = grid.Elevation[index];
            var after = (float)Noise.Lerp(grid.BaseElevation[index], before, weight);
            grid.Elevation[index] = after;
            adjustment += after - before;
        }

        var balance = context.MassBalance;
        context.MassBalance = balance with { BoundaryAdjustment = balance.BoundaryAdjustment + adjustment };
    }
}
