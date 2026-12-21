namespace EcoNext.Processes;

/// <summary>
/// 区域尺度地下水：按降水/蒸发、岩性渗透性与冻结条件计算入渗补给；以达西定律
/// ∇·(T∇h) + R = 0 的稳态有限差分方程（T = K·饱和厚度，K 由渗透性对数映射到 10^-8..10^-2 m/s）
/// 迭代求解地下水位面，并输出达西比流量 q = K|∇h| 与入渗补给量，供基流、岩溶与体素过程使用。
/// </summary>
public sealed class GroundwaterProcess : IRegionScaleProcess
{
    private static readonly int[] DirectionX = [1, 1, 0, -1, -1, -1, 0, 1];
    private static readonly int[] DirectionY = [0, 1, 1, 1, 0, -1, -1, -1];
    private const double EvaporationInfiltrationFactor = 0.35;
    private const double SecondsPerYear = 31557600.0;
    private const double MinimumConductivity = 1e-8;   // m/s（致密花岗岩量级）
    private const double MaximumConductivity = 1e-2;   // m/s（砾石/强岩溶量级）
    private const double MinimumSaturatedThickness = 2.0; // m

    /// <inheritdoc/>
    public string Id => "terrain.groundwater.recharge";
    /// <inheritdoc/>
    public int Version => 6;
    /// <inheritdoc/>
    public IReadOnlyList<string> Dependencies { get; } = ["terrain.glacial.ice"];
    /// <inheritdoc/>
    public IReadOnlyList<string> ProvidedFields { get; } = ["region.groundwater"];
    /// <inheritdoc/>
    public TerrainProcessCapabilities Capabilities { get; } = new() { ParticipatesInCoupling = true };

    /// <inheritdoc/>
    public void Execute(RegionScaleContext context, CancellationToken cancellationToken)
    {
        var grid = context.Grid;
        var settings = context.World.Definition.Settings;
        var size = grid.Size;
        var length = checked(size * size);
        var seaLevel = (double)settings.SeaLevelMeters;
        var spacing = (double)context.World.Definition.SimulationVoxelSizeMeters;
        var cellArea = spacing * spacing;
        var iterations = GeologicalTime.Iterations(settings, 60, 200);

        var waterTable = new double[length];
        var next = new double[length];
        var infiltration = new double[length];
        var conductivity = new double[length];
        var transmissivity = new double[length];

        for (var i = 0; i < length; i++)
        {
            var elevation = grid.Elevation[i];
            var permeability = Math.Clamp(grid.Permeability[i], 0.01, 1.0);
            // 渗透性 0..1 对数映射到水力传导系数 1e-8..1e-2 m/s（覆盖致密岩到砾石/岩溶）。
            conductivity[i] = MinimumConductivity * (double)Math.Pow(MaximumConductivity / MinimumConductivity, permeability) * SecondsPerYear;
            if (elevation <= seaLevel)
            {
                waterTable[i] = seaLevel;
                transmissivity[i] = conductivity[i] * MinimumSaturatedThickness;
                continue;
            }

            var humidity = Math.Clamp(grid.Precipitation[i] / 1100.0, 0.0, 1.0);
            // 初始水位埋深随干旱度增大、随渗透性减小；迭代求解后自然趋于达西平衡。
            var depthToWater = 4.0 + 160.0 * (double)Math.Pow(1 - humidity, 1.6) * (1 - 0.55 * permeability);
            waterTable[i] = Math.Max(seaLevel, elevation - depthToWater);
            transmissivity[i] = conductivity[i] * Math.Max(MinimumSaturatedThickness, elevation - waterTable[i]);

            var potential = Math.Max(0.0, grid.Precipitation[i] - EvaporationInfiltrationFactor * grid.Evaporation[i]) * 0.001;
            var thaw = 0.2 + 0.8 * (double)Noise.SmoothStep(-6, 4, grid.Temperature[i]);
            double recharge;
            if (settings.PhysicalHydrologyEnabled)
            {
                // Green-Ampt 入渗：饱和导水率由渗透性给出，吸力水头随细粒含量增大，亏缺取 0.25。
                var saturatedConductivity = conductivity[i] / SecondsPerYear;
                var grain = Math.Clamp(grid.SedimentGrainSize[i], 0.0002, 0.02);
                var clayFraction = Noise.Clamp01(1 - grain / 0.002);
                var suctionHead = 0.05 + 0.25 * clayFraction;
                var capacity = HydrologyPhysics.GreenAmptCumulativeInfiltration(saturatedConductivity, suctionHead, 0.25,
                    SecondsPerYear);
                recharge = Math.Min(potential, (double)capacity) * thaw;
            }
            else
            {
                recharge = potential * (0.08 + 0.35 * permeability) * thaw;
            }

            if (grid.GlacierThickness[i] > 1.0) recharge *= 0.15;
            infiltration[i] = recharge;
        }

        // 稳态 Darcy 方程 ∇·(T∇h) + R = 0 的迭代解：相邻单元传导率取调和平均。
        for (var iteration = 0; iteration < iterations; iteration++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Array.Copy(waterTable, next, length);
            for (var y = 1; y < size - 1; y++)
            for (var x = 1; x < size - 1; x++)
            {
                var index = x + y * size;
                var elevation = grid.Elevation[index];
                if (elevation <= seaLevel) continue;
                var tCenter = transmissivity[index];
                var tWest = HarmonicMean(tCenter, transmissivity[index - 1]);
                var tEast = HarmonicMean(tCenter, transmissivity[index + 1]);
                var tSouth = HarmonicMean(tCenter, transmissivity[index - size]);
                var tNorth = HarmonicMean(tCenter, transmissivity[index + size]);
                var denominator = tWest + tEast + tSouth + tNorth;
                if (denominator <= 0) continue;
                var value = (tWest * waterTable[index - 1] + tEast * waterTable[index + 1] +
                             tSouth * waterTable[index - size] + tNorth * waterTable[index + size] +
                             infiltration[index] * cellArea) / denominator;
                value = Math.Min(value, elevation - 0.5);
                value = Math.Max(value, seaLevel);
                next[index] = value;
            }

            (waterTable, next) = (next, waterTable);
        }

        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var index = x + y * size;
            var elevation = grid.Elevation[index];
            var water = waterTable[index];
            var saturatedThickness = Math.Max(MinimumSaturatedThickness, elevation - water);
            transmissivity[index] = conductivity[index] * saturatedThickness;
            double steepest = 0;
            if (elevation > seaLevel)
            {
                for (var direction = 0; direction < 8; direction++)
                {
                    var nx = x + DirectionX[direction];
                    var ny = y + DirectionY[direction];
                    if ((uint)nx >= (uint)size || (uint)ny >= (uint)size) continue;
                    var neighbor = nx + ny * size;
                    var distance = (direction & 1) == 0 ? spacing : spacing * 1.41421356;
                    var drop = water - waterTable[neighbor];
                    if (drop <= 0) continue;
                    steepest = Math.Max(steepest, drop / distance);
                }
            }

            grid.WaterTable[index] = water;
            grid.Infiltration[index] = infiltration[index];
            // 达西比流量 q = K·|∇h|（m/yr）。
            grid.GroundwaterFlow[index] = conductivity[index] * steepest;
        }
    }

    private static double HarmonicMean(double a, double b) => a <= 0 || b <= 0 ? 0 : 2 * a * b / (a + b);
}
