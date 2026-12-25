namespace EcoNext.Processes;

/// <summary>按连续岩性、土壤形成、水文和地表覆盖条件为体素赋予材料。</summary>
public sealed class VoxelMaterialProcess : ISoilFormationProcess, IVoxelSampleProcess
{
    internal const double MinimumSurfaceCoverMeters = 18.4;
    private const double SnowCoverDepthMeters = 9.6;
    // 保留等值面附近的真实负密度幅值，避免 Marching Cubes 线性插值把地表压缩到体素顶面形成台阶；
    // 远离地表的空气仍钳制到固定常数以保持纯空气区块可压缩。
    private const double NonSolidDensityFloorMeters = 32.0;

    private static readonly ushort[] MixMaterials =
    [
        VoxelMaterials.Granite, VoxelMaterials.Basalt, VoxelMaterials.Andesite, VoxelMaterials.Tuff,
        VoxelMaterials.Sandstone, VoxelMaterials.Limestone, VoxelMaterials.Shale,
        VoxelMaterials.Marble, VoxelMaterials.Gneiss,
        VoxelMaterials.RockSalt, VoxelMaterials.Gypsum, VoxelMaterials.OrganicMudstone,
        VoxelMaterials.Alluvium, VoxelMaterials.Proluvium
    ];

    /// <inheritdoc/>
    public string Id => "terrain.voxel.material";
    /// <inheritdoc/>
    public int Version => 13;
    /// <inheritdoc/>
    public IReadOnlyList<string> Dependencies { get; } = ["terrain.voxel.density"];
    /// <inheritdoc/>
    public IReadOnlyList<string> ProvidedFields { get; } = ["voxel.material", "voxel.soil"];

    /// <inheritdoc/>
    public void Execute(VoxelBuildContext context, CancellationToken cancellationToken)
    {
        for (var y = -1; y <= context.CoreSize; y++)
        for (var x = -1; x <= context.CoreSize; x++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var column = new VoxelColumnData(context.World, context.RegionSampler, context.Coordinate, x, y);
            for (var z = -1; z <= context.CoreSize; z++)
            {
                var sampleContext = new VoxelSampleContext(context.World, context.RegionSampler, context.Palette,
                    context.Coordinate, x, y, z, new VoxelCell(context.GetDensity(x + 1, y + 1, z + 1),
                        context.GetMaterialId(x + 1, y + 1, z + 1)), column);
                var cell = Sample(sampleContext, cancellationToken);
                context.SetDensity(x + 1, y + 1, z + 1, cell.Density);
                context.SetMaterialId(x + 1, y + 1, z + 1, cell.MaterialId);
            }
        }
    }

    /// <inheritdoc/>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    public VoxelCell Sample(VoxelSampleContext context, CancellationToken cancellationToken)
    {
        var definition = context.World.Definition;
        var settings = definition.Settings;
        var region = context.Region;
        var position = context.Position;
        var density = context.PreviousCell.Density;
        if (density <= 0)
        {
            var nonSolid = position.Z <= settings.SeaLevelMeters
                ? VoxelMaterials.SaltWater
                : region.WaterDepthMeters > 0 && position.Z <= region.WaterSurfaceElevationMeters
                    ? VoxelMaterials.FreshWater
                    : VoxelMaterials.Air;
            return new VoxelCell(Math.Max(density, -NonSolidDensityFloorMeters), nonSolid);
        }

        var geology = context.SampleGeology();
        var depth = region.ElevationMeters - position.Z;
        var sampled = SelectFromMix(geology.LithologyMix, position.X, position.Y, position.Z, settings.Seed);
        var bedrock = sampled != 0 ? sampled : geology.BedrockMaterialId;
        var material = bedrock;
        var iceTop = region.ElevationMeters + region.GlacierIceThicknessMeters;
        if (region.GlacierIceThicknessMeters > 0 && position.Z > region.ElevationMeters + 0.01)
        {
            material = position.Z > iceTop - SnowCoverDepthMeters ? VoxelMaterials.Snow : VoxelMaterials.Ice;
        }
        else if (region.VolcanicThicknessMeters > 0 && position.Z > context.Column.VolcanicBase - 0.01)
        {
            material = region.BedrockMaterialId;
        }
        else if (depth <= context.Column.SoilDepth)
        {
            material = SelectSurfaceMaterial(context.Scratch, context.Column, settings.SeaLevelMeters, bedrock,
                settings.Seed, settings.VoxelSizeMeters);
        }
        if (!context.Palette.Contains(material))
            throw new InvalidOperationException($"Material ID {material} is not in the configured palette.");
        return new VoxelCell(density, material);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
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
        if (count == 1) return candidates[0];
        var best = candidates[0];
        var bestScore = double.MinValue;
        for (var i = 0; i < count; i++)
        {
            var material = candidates[i];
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

    private static ushort SelectSurfaceMaterial(VoxelColumnScratch scratch, VoxelColumnData column,
        double seaLevel, ushort bedrockMaterialId, int seed, double voxelSize)
    {
        var region = column.Region;
        // 地表覆盖判据只依赖列级量（区域场、坐标），每列只计算一次并在该列所有体素间复用。
        if (!scratch.SurfaceCoverComputed)
        {
            var worldX = column.WorldX;
            var worldY = column.WorldY;
            scratch.SurfaceSnow = Noise.SmoothStep(3, -6, region.TemperatureCelsius +
                                                   Noise.Fbm2(worldX / 1800, worldY / 1800, seed + 719, 3) * 7);
            scratch.SurfaceWobble = Noise.Fbm2(worldX / 1400, worldY / 1400, seed + 701, 4) * 0.20 +
                                    Noise.Fbm2(worldX / 260, worldY / 260, seed + 709, 3) * 0.07;
            scratch.SurfaceShore = (1 - Noise.SmoothStep(1.5, 9, Math.Abs(region.ElevationMeters - seaLevel))) *
                                   (1 - Noise.SmoothStep(0.15, 0.45, region.Slope));
            scratch.SurfaceAridity = Noise.SmoothStep(550, 120, region.PrecipitationMillimetersPerYear) *
                                     Noise.SmoothStep(8, 28, region.TemperatureCelsius);
            scratch.SurfaceExposed = Noise.SmoothStep(0.32, 0.90, region.Slope);
            scratch.SurfaceCoverComputed = true;
        }
        var wobble = scratch.SurfaceWobble;
        var aridity = scratch.SurfaceAridity;
        if (scratch.SurfaceSnow > 0.55)
            return region.TemperatureCelsius < -18 ? VoxelMaterials.Ice : VoxelMaterials.Snow;
        if (scratch.SurfaceShore > 0.5 + wobble * 0.4 || aridity > 0.62 + wobble) return VoxelMaterials.Sand;
        if (region.WindDepositMeters > 0.35 && aridity > 0.2) return VoxelMaterials.Sand;
        // 河谷/河漫滩冲积：流量较大的低坡度谷底按沉积物粒径给出沙/黏土。
        if (region.Flow > 120 && region.Slope < 0.07 && region.WaterDepthMeters <= 0.1)
        {
            if (region.SedimentGrainSizeMeters < 0.0006) return VoxelMaterials.Clay;
            return VoxelMaterials.Sand;
        }
        if (column.Deposition > 0.62 + wobble * 0.3 || region.WaterDepthMeters > 0.1)
        {
            if (region.SedimentGrainSizeMeters < 0.0006) return VoxelMaterials.Clay;
            return VoxelMaterials.Sand;
        }
        // 陡坡基岩裸露：坡度越大越易出露，按地质岩性着色，形成山体岩石与土壤的自然分带。
        if (scratch.SurfaceExposed > 0.48 + wobble * 0.16) return bedrockMaterialId;
        return VoxelMaterials.Soil;
    }
}
