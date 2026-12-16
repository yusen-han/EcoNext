namespace EcoNext.Processes;

/// <summary>
/// 区域尺度地下水：按降水/蒸发、岩性渗透性与冻结条件计算入渗补给，迭代松弛求地下水位面（受地形与海平面约束），
/// 并按水位面最陡下降估计地下水比流量。结果写入 <see cref="RegionGrid.WaterTable"/>、Infiltration 与 GroundwaterFlow，
/// 供地表水文（基流）、岩溶与体素过程使用。
/// </summary>
public sealed class GroundwaterProcess : IRegionScaleProcess
{
    private static readonly int[] DirectionX = [1, 1, 0, -1, -1, -1, 0, 1];
    private static readonly int[] DirectionY = [0, 1, 1, 1, 0, -1, -1, -1];
    private const float EvaporationInfiltrationFactor = 0.35f;
    private const int RelaxationIterations = 32;

    public string Id => "terrain.groundwater.recharge";
    public int Version => 1;
    public IReadOnlyList<string> Dependencies { get; } = ["terrain.glacial.ice"];
    public IReadOnlyList<string> ProvidedFields { get; } = ["region.groundwater"];

    public void Execute(RegionScaleContext context, CancellationToken cancellationToken)
    {
        var grid = context.Grid;
        var settings = context.World.Definition.Settings;
        var size = grid.Size;
        var length = checked(size * size);
        var seaLevel = (float)settings.SeaLevelMeters;
        var spacing = (float)settings.HorizontalVoxelSizeMeters;

        var waterTable = new float[length];
        var next = new float[length];
        var infiltration = new float[length];
        var permeability = new float[length];
        for (var i = 0; i < length; i++)
        {
            var elevation = grid.Elevation[i];
            var permeabilityValue = Math.Clamp(grid.Permeability[i], 0.02f, 1f);
            permeability[i] = permeabilityValue;
            if (elevation <= seaLevel)
            {
                waterTable[i] = seaLevel;
                infiltration[i] = 0;
                continue;
            }

            var humidity = Math.Clamp(grid.Precipitation[i] / 1100f, 0f, 1f);
            // 埋深随干旱度增大、随渗透性减小；湿润透水区地下水位接近地表。
            var depthToWater = 4f + 160f * (float)Math.Pow(1 - humidity, 1.6) * (1 - 0.55f * permeabilityValue);
            waterTable[i] = Math.Max(seaLevel, elevation - depthToWater);

            var potential = Math.Max(0f, grid.Precipitation[i] - EvaporationInfiltrationFactor * grid.Evaporation[i]) * 0.001f;
            // 冻结地表显著降低入渗。
            var thaw = 0.2f + 0.8f * (float)Noise.SmoothStep(-6, 4, grid.Temperature[i]);
            var recharge = potential * (0.08f + 0.35f * permeabilityValue) * thaw;
            // 冰川覆盖区与地表水体按弱入渗处理。
            if (grid.GlacierThickness[i] > 1f) recharge *= 0.15f;
            infiltration[i] = recharge;
        }

        // 水位面松弛：沿渗透性扩散，受地形上界（至少 0.5 m 埋深）与海平面下界约束。
        for (var iteration = 0; iteration < RelaxationIterations; iteration++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Array.Copy(waterTable, next, length);
            for (var y = 1; y < size - 1; y++)
            for (var x = 1; x < size - 1; x++)
            {
                var index = x + y * size;
                var elevation = grid.Elevation[index];
                if (elevation <= seaLevel) continue;
                var average = (waterTable[index - 1] + waterTable[index + 1] +
                               waterTable[index - size] + waterTable[index + size]) * 0.25f;
                var rate = 0.04f + 0.12f * permeability[index];
                var value = waterTable[index] + (average - waterTable[index]) * rate;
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
            // 达西比流量（m/yr）：渗透性 × 水力梯度 × 传导尺度。
            grid.GroundwaterFlow[index] = permeability[index] * steepest * 400f;
        }
    }
}
