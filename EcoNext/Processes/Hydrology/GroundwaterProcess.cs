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
    private const float EvaporationInfiltrationFactor = 0.35f;
    private const float SecondsPerYear = 31557600f;
    private const float MinimumConductivity = 1e-8f;   // m/s（致密花岗岩量级）
    private const float MaximumConductivity = 1e-2f;   // m/s（砾石/强岩溶量级）
    private const float MinimumSaturatedThickness = 2f; // m

    /// <inheritdoc/>
    public string Id => "terrain.groundwater.recharge";
    /// <inheritdoc/>
    public int Version => 4;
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
        var seaLevel = (float)settings.SeaLevelMeters;
        var spacing = (float)context.World.Definition.SimulationVoxelSizeMeters;
        var cellArea = spacing * spacing;
        var iterations = GeologicalTime.Iterations(settings, 60, 200);

        var waterTable = new float[length];
        var next = new float[length];
        var infiltration = new float[length];
        var conductivity = new float[length];
        var transmissivity = new float[length];

        for (var i = 0; i < length; i++)
        {
            var elevation = grid.Elevation[i];
            var permeability = Math.Clamp(grid.Permeability[i], 0.01f, 1f);
            // 渗透性 0..1 对数映射到水力传导系数 1e-8..1e-2 m/s（覆盖致密岩到砾石/岩溶）。
            conductivity[i] = MinimumConductivity * (float)Math.Pow(MaximumConductivity / MinimumConductivity, permeability) * SecondsPerYear;
            if (elevation <= seaLevel)
            {
                waterTable[i] = seaLevel;
                transmissivity[i] = conductivity[i] * MinimumSaturatedThickness;
                continue;
            }

            var humidity = Math.Clamp(grid.Precipitation[i] / 1100f, 0f, 1f);
            // 初始水位埋深随干旱度增大、随渗透性减小；迭代求解后自然趋于达西平衡。
            var depthToWater = 4f + 160f * (float)Math.Pow(1 - humidity, 1.6) * (1 - 0.55f * permeability);
            waterTable[i] = Math.Max(seaLevel, elevation - depthToWater);
            transmissivity[i] = conductivity[i] * Math.Max(MinimumSaturatedThickness, elevation - waterTable[i]);

            var potential = Math.Max(0f, grid.Precipitation[i] - EvaporationInfiltrationFactor * grid.Evaporation[i]) * 0.001f;
            var thaw = 0.2f + 0.8f * (float)Noise.SmoothStep(-6, 4, grid.Temperature[i]);
            float recharge;
            if (settings.PhysicalHydrologyEnabled)
            {
                // Green-Ampt 入渗：饱和导水率由渗透性给出，吸力水头随细粒含量增大，亏缺取 0.25。
                var saturatedConductivity = conductivity[i] / SecondsPerYear;
                var grain = Math.Clamp(grid.SedimentGrainSize[i], 0.0002f, 0.02f);
                var clayFraction = Noise.Clamp01(1 - grain / 0.002f);
                var suctionHead = 0.05 + 0.25 * clayFraction;
                var capacity = HydrologyPhysics.GreenAmptCumulativeInfiltration(saturatedConductivity, suctionHead, 0.25,
                    SecondsPerYear);
                recharge = Math.Min(potential, (float)capacity) * thaw;
            }
            else
            {
                recharge = potential * (0.08f + 0.35f * permeability) * thaw;
            }

            if (grid.GlacierThickness[i] > 1f) recharge *= 0.15f;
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
                value = Math.Min(value, elevation - 0.5f);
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
            float steepest = 0;
            if (elevation > seaLevel)
            {
                for (var direction = 0; direction < 8; direction++)
                {
                    var nx = x + DirectionX[direction];
                    var ny = y + DirectionY[direction];
                    if ((uint)nx >= (uint)size || (uint)ny >= (uint)size) continue;
                    var neighbor = nx + ny * size;
                    var distance = (direction & 1) == 0 ? spacing : spacing * 1.41421356f;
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

    private static float HarmonicMean(float a, float b) => a <= 0 || b <= 0 ? 0 : 2 * a * b / (a + b);
}
