namespace EcoNext.Processes;

public sealed class VoxelMaterialProcess : ISoilFormationProcess
{
    private static readonly ushort[] MixMaterials =
    [
        VoxelMaterials.Granite, VoxelMaterials.Basalt, VoxelMaterials.Andesite, VoxelMaterials.Tuff,
        VoxelMaterials.Sandstone, VoxelMaterials.Limestone, VoxelMaterials.Shale,
        VoxelMaterials.Marble, VoxelMaterials.Gneiss
    ];

    public string Id => "terrain.voxel.material";
    public int Version => 6;
    public IReadOnlyList<string> Dependencies { get; } = ["terrain.voxel.density"];
    public IReadOnlyList<string> ProvidedFields { get; } = ["voxel.material", "voxel.soil"];

    public void Execute(VoxelBuildContext context, CancellationToken cancellationToken)
    {
        var definition = context.World.Definition;
        var settings = definition.Settings;
        var seed = settings.Seed;
        for (var y = 0; y < context.StorageSize; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var globalY = context.GlobalSampleY(y);
            var worldY = definition.GetWorldY(globalY);
            for (var x = 0; x < context.StorageSize; x++)
            {
                var globalX = context.GlobalSampleX(x);
                var worldX = definition.GetWorldX(globalX);
                var region = context.RegionSampler.Sample(globalX, globalY);
                var macro = context.World.SampleMacro(worldX, worldY);
                var tectonic = context.World.SampleTectonics(worldX, worldY);
                var climate = new ClimateSample(region.TemperatureCelsius, 101325, 0.5, default,
                    region.PrecipitationMillimetersPerYear, region.EvaporationMillimetersPerYear, 0, 0);
                var volcanicBase = region.ElevationMeters - region.VolcanicThicknessMeters;
                var moisture = Noise.Clamp01(region.PrecipitationMillimetersPerYear /
                    Math.Max(300, 900 + Math.Max(0, region.TemperatureCelsius) * 55));
                var deposition = Noise.SmoothStep(1.1, 0.04, region.Slope) *
                                 Noise.SmoothStep(1.0, 8.0, region.Flow);
                // 成土速率函数（Heimsath 稳态土壤厚度）：h = (1/k)·ln(1 + k·P0/(ρ_s·E))，
                // 成土速率 P0 随湿度与岩性渗透性增大，侵蚀速率 E 由坡度与水流强度估计。
                var soilProduction = 4e-4 * (0.2 + 0.8 * moisture) * (0.4 + 0.6 * region.Permeability);
                var erosionRate = 1e-5 * region.Slope * (1 + 0.5 * Math.Sqrt(Math.Max(0, region.Flow) / 1e5));
                const double soilDecayK = 3.3; // 1/m，成土速率随深度指数衰减的特征深度约 0.3 m
                var soilDepth = Math.Min(6.0, Math.Log(1 + soilDecayK * soilProduction / Math.Max(1e-6, erosionRate)) / soilDecayK) +
                                deposition * 0.8 + region.WindDepositMeters * 0.5;
                soilDepth *= 1 - Noise.SmoothStep(0.35, 1.8, region.Slope);
                for (var z = 0; z < context.StorageSize; z++)
                {
                    var worldZ = context.WorldZ(z);
                    var density = context.GetDensity(x, y, z);
                    var index = context.StorageIndex(x, y, z);
                    if (density <= 0)
                    {
                        context.MaterialIds[index] = worldZ <= settings.SeaLevelMeters
                            ? VoxelMaterials.SaltWater
                            : region.WaterDepthMeters > 0 && worldZ <= region.WaterSurfaceElevationMeters
                                ? VoxelMaterials.FreshWater
                                : VoxelMaterials.Air;
                        continue;
                    }

                    var geology = context.World.Geology.Sample(new GeologySampleContext(definition,
                        new WorldPosition(worldX, worldY, worldZ), macro)
                    {
                        Tectonics = tectonic,
                        Climate = climate
                    });
                    var depth = region.ElevationMeters - worldZ;
                    // 岩性按连续占比与空间连贯的岩相噪声选择：同一位置可呈现多种岩性，但不会退化为逐体素随机噪点。
                    var sampled = SelectFromMix(geology.LithologyMix, worldX, worldY, worldZ, seed);
                    var bedrock = sampled != 0 ? sampled : geology.BedrockMaterialId;
                    var material = bedrock;
                    var iceTop = region.ElevationMeters + region.GlacierIceThicknessMeters;
                    if (region.GlacierIceThicknessMeters > 0 && worldZ > region.ElevationMeters + 0.01)
                    {
                        // 冰川冰体：顶部一层为雪，其下为冰。
                        material = worldZ > iceTop - settings.VerticalVoxelSizeMeters * 0.6
                            ? VoxelMaterials.Snow
                            : VoxelMaterials.Ice;
                    }
                    else if (region.VolcanicThicknessMeters > 0 && worldZ > volcanicBase - 0.01)
                    {
                        // 火山机构/熔岩台地：使用火山过程写入的火山岩。
                        material = region.BedrockMaterialId;
                    }
                    else if (depth <= soilDepth)
                    {
                        material = SelectSurfaceMaterial(region, settings.SeaLevelMeters, moisture, deposition, bedrock);
                    }
                    if (!context.Palette.Contains(material)) throw new InvalidOperationException($"Material ID {material} is not in the configured palette.");
                    context.MaterialIds[index] = material;
                }
            }
        }
    }

    private static ushort SelectFromMix(in LithologyMix mix, double worldX, double worldY, double worldZ, int seed)
    {
        if (mix.Total <= 1e-9) return 0;
        Span<ushort> candidates = stackalloc ushort[4];
        Span<double> fractions = stackalloc double[4];
        var count = 0;
        foreach (var material in MixMaterials)
        {
            var fraction = mix.Get(material);
            if (fraction <= 0.04) continue;
            // 保留占比最高的 4 种岩性参与选择。
            if (count == 4 && fraction <= fractions[3]) continue;
            var slot = count < 4 ? count : 3;
            while (slot > 0 && fractions[slot - 1] < fraction)
            {
                fractions[slot] = fractions[slot - 1];
                candidates[slot] = candidates[slot - 1];
                slot--;
            }

            fractions[slot] = fraction;
            candidates[slot] = material;
            if (count < 4) count++;
        }

        if (count == 0) return mix.DominantMaterialId();
        var best = candidates[0];
        var bestScore = double.MinValue;
        for (var i = 0; i < count; i++)
        {
            var material = candidates[i];
            // 连续三维噪声（横向 160 m、垂向约 110 m）使不同岩性形成连续穿插的岩相。
            var n = Noise.Simplex2(worldX / 160.0 + material * 19.7,
                (worldY + worldZ * 0.7) / 160.0 - material * 11.3, seed + 613);
            var score = fractions[i] * (1.0 + 0.7 * n);
            if (score > bestScore)
            {
                bestScore = score;
                best = material;
            }
        }

        return best;
    }

    private static ushort SelectSurfaceMaterial(RegionSample region, double seaLevel,
        double moisture, double deposition, ushort bedrockMaterialId)
    {
        var snow = Noise.SmoothStep(2, -7, region.TemperatureCelsius);
        if (snow > 0.55) return region.TemperatureCelsius < -22 ? VoxelMaterials.Ice : VoxelMaterials.Snow;
        var shore = (1 - Noise.SmoothStep(5, 70, Math.Abs(region.ElevationMeters - seaLevel))) *
                    (1 - Noise.SmoothStep(0.2, 0.8, region.Slope));
        var aridity = Noise.SmoothStep(550, 120, region.PrecipitationMillimetersPerYear) *
                      Noise.SmoothStep(8, 28, region.TemperatureCelsius);
        if (shore > 0.45 || aridity > 0.62) return VoxelMaterials.Sand;
        if (region.WindDepositMeters > 0.35 && aridity > 0.2) return VoxelMaterials.Sand;
        if (deposition > 0.4 || region.WaterDepthMeters > 0)
        {
            if (region.SedimentGrainSizeMeters > 0.012) return VoxelMaterials.Gravel;
            if (region.SedimentGrainSizeMeters < 0.001) return VoxelMaterials.Clay;
            return VoxelMaterials.Sand;
        }
        var exposed = Noise.SmoothStep(0.65, 1.9, region.Slope);
        if (exposed > 0.6) return bedrockMaterialId;
        var cover = Noise.SmoothStep(-4, 12, region.TemperatureCelsius) *
                    Noise.SmoothStep(0.18, 0.65, moisture) * (1 - aridity);
        return cover > 0.42 ? VoxelMaterials.GrassSod : VoxelMaterials.Soil;
    }
}
