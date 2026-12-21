namespace EcoNext.Processes;

/// <summary>
/// 旧版火山过程（v0.3 兼容）：按火山类型套用层状火山/盾状火山/破火山口形态模板并写入熔岩台地。
/// 该实现包含形态模板，不再注册到默认管线，仅供 <see cref="TerrainPipelineBuilder.CreateLegacyV03"/> 复现 v0.3 输出；
/// 默认管线使用物理化的 <see cref="MagmaEruptionProcess"/>。
/// </summary>
public sealed class VolcanicProcess : IVolcanicProcess
{
    /// <inheritdoc/>
    public string Id => "terrain.volcanic.arcs";
    /// <inheritdoc/>
    public int Version => 4;
    /// <inheritdoc/>
    public IReadOnlyList<string> Dependencies { get; } = ["terrain.region.initialize"];
    /// <inheritdoc/>
    public IReadOnlyList<string> ProvidedFields { get; } = ["region.volcanism"];
    /// <inheritdoc/>
    public TerrainProcessCapabilities Capabilities { get; } = new()
    {
        UsesMorphologyTemplate = true,
        UnimplementedScope = "Legacy v0.3 shape-template volcanism; replaced in default pipeline by terrain.volcanic.eruption."
    };

    private const double CenterSpacingMeters = 3000;
    private const double MinimumActivity = 0.12;
    private const double LavaDensity = 2600;
    private const double Gravity = 9.81;

    /// <inheritdoc/>
    public void Execute(RegionScaleContext context, CancellationToken cancellationToken)
    {
        var grid = context.Grid;
        var world = context.World;
        var definition = world.Definition;
        var settings = definition.Settings;
        var seed = settings.Seed;
        var minimum = settings.MinimumElevationMeters + definition.SimulationVoxelSizeMeters;
        var maximum = settings.MaximumElevationMeters - definition.SimulationVoxelSizeMeters;
        // 火山机构生长时间：地质时间越长，喷发堆积体越成熟（高度随时间的 0.15 次幂增长）。
        var timeFactor = Math.Pow(GeologicalTime.Scale(settings), 0.15);

        for (var y = 0; y < grid.Size; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var worldY = definition.GetWorldY(grid.GlobalSampleY(y));
            for (var x = 0; x < grid.Size; x++)
            {
                var index = grid.Index(x, y);
                var worldX = definition.GetWorldX(grid.GlobalSampleX(x));
                var tectonic = world.SampleTectonics(worldX, worldY);
                // 局部簇状调制：火山沿弧呈簇分布，而不是在整个火山省内均匀铺开。
                var cluster = 0.5 + 0.5 * Noise.Fbm2(worldX / 4200, worldY / 4200, seed + 359, 3);
                var activity = tectonic.VolcanicActivity * (0.35 + 0.65 * cluster);
                if (activity < MinimumActivity) continue;

                var relief = 0.0;
                ushort rock = VoxelMaterials.Basalt;
                var cellX = (long)Math.Floor(worldX / CenterSpacingMeters);
                var cellY = (long)Math.Floor(worldY / CenterSpacingMeters);
                // 邻近 3×3 网格单元内的火山中心，取最高者（避免中心叠加产生尖刺）。
                for (var gy = cellY - 1; gy <= cellY + 1; gy++)
                for (var gx = cellX - 1; gx <= cellX + 1; gx++)
                {
                    if (Noise.Hash01(gx, gy, 1, seed + 311) > 0.10 + 0.40 * activity) continue;
                    var cx = (gx + 0.15 + Noise.Hash01(gx, gy, 2, seed + 313) * 0.7) * CenterSpacingMeters;
                    var cy = (gy + 0.15 + Noise.Hash01(gx, gy, 3, seed + 317) * 0.7) * CenterSpacingMeters;
                    var dx = worldX - cx;
                    var dy = worldY - cy;
                    var distance = Math.Sqrt(dx * dx + dy * dy);
                    var kind = Noise.Hash01(gx, gy, 5, seed + 331);
                    var radius = 260 + Noise.Hash01(gx, gy, 4, seed + 319) * 360;
                    var height = (260 + Noise.Hash01(gx, gy, 6, seed + 337) * 380) * (0.55 + 0.45 * activity) * timeFactor;
                    var flankNoise = 0.92 + 0.16 * (0.5 + 0.5 * Noise.Fbm2(worldX / 260, worldY / 260, seed + 347, 3));

                    double candidate = 0;
                    ushort candidateRock;
                    if (kind < 0.2)
                    {
                        // 盾状火山：宽缓低角度，玄武岩为主。
                        radius *= 1.5;
                        height *= 0.85;
                        candidateRock = VoxelMaterials.Basalt;
                        if (distance < radius)
                        {
                            var r = distance / radius;
                            candidate = height * Math.Pow(1 - r, 2.0) * flankNoise;
                        }
                    }
                    else
                    {
                        var r = distance / radius;
                        if (r >= 1)
                        {
                            candidateRock = VoxelMaterials.Andesite;
                            continue;
                        }

                        if (kind > 0.82)
                        {
                            // 破火山口：锥体中央塌陷，顶部为凝灰岩。
                            candidateRock = VoxelMaterials.Tuff;
                            candidate = height * Math.Pow(1 - r, 1.35);
                            if (r < 0.34) candidate -= height * 0.55 * (1 - r / 0.34 * (r / 0.34));
                        }
                        else
                        {
                            // 层状火山：陡峭锥体 + 顶部火山口，内安山岩外凝灰岩。
                            candidateRock = r < 0.55 ? VoxelMaterials.Andesite : VoxelMaterials.Tuff;
                            candidate = height * Math.Pow(1 - r, 1.35);
                            if (r < 0.16) candidate -= height * 0.18 * (1 - (r / 0.16) * (r / 0.16));
                        }

                        candidate *= flankNoise;
                    }

                    if (candidate > relief)
                    {
                        relief = candidate;
                        rock = candidateRock;
                    }
                }

                // 熔岩台地：高火山活动区的低起伏玄武岩被覆；熔岩流长度由宾汉屈服强度
                // L = ρ·g·h²/(2·τy) 给出，控制熔岩台地的空间尺度（平滑斑块，不铺满整个火山省）。
                if (activity > 0.3)
                {
                    var flowThickness = 1 + 3 * (activity - 0.3);
                    var yieldStrength = 800 + 1200 * (1 - activity);
                    var runout = LavaDensity * Gravity * flowThickness * flowThickness / (2 * yieldStrength);
                    var patchScale = Math.Clamp(runout * 3, 400, 2500);
                    var patch = Noise.SmoothStep(-0.25, 0.25,
                        Noise.Fbm2(worldX / patchScale, worldY / patchScale, seed + 353, 3));
                    var lava = (activity - 0.3) * 32 * patch *
                               (0.6 + 0.4 * Noise.Fbm2(worldX / 900, worldY / 900, seed + 349, 3));
                    if (lava > relief)
                    {
                        relief = lava;
                        rock = VoxelMaterials.Basalt;
                    }
                }

                if (relief <= 3) continue;
                var elevation = Math.Clamp(grid.Elevation[index] + relief, minimum, maximum);
                var added = elevation - grid.Elevation[index];
                if (added <= 0) continue;

                grid.Elevation[index] = (double)elevation;
                grid.VolcanicThickness[index] += (double)added;
                grid.BedrockMaterialId[index] = rock;
                var properties = Lithology.Of(rock);
                grid.Hardness[index] = (double)properties.Hardness;
                grid.Solubility[index] = (double)properties.Solubility;
                grid.TalusAngleDegrees[index] = (double)properties.TalusAngleDegrees;
                grid.SedimentGrainSize[index] = (double)Math.Max(grid.SedimentGrainSize[index], properties.GrainSizeMeters);
            }
        }
    }
}
