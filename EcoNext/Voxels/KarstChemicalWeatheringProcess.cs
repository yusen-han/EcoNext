namespace EcoNext.Processes;

/// <summary>
/// 岩溶化学溶蚀：以灰岩溶蚀速率常数、岩石可溶性、入渗补给与地下水饱和带分布计算累计溶蚀深度，
/// 沿三维裂隙网络（连续噪声场）扩展溶洞；当溶洞顶板厚度小于梁弯曲破坏临界厚度
/// t_crit = ρ·g·a²/σ_t 时发生塌陷并被角砾回填，因此年轻地貌少洞、成熟期成洞、老年期浅层溶洞塌陷消失。
/// 所有强度由地质时间与物理参数决定，不依赖地貌阶段枚举。
/// </summary>
public sealed class KarstChemicalWeatheringProcess : IChemicalWeatheringProcess, IVoxelSampleProcess
{
    private const double BaseDissolutionRate = 2e-5;
    private const double RockDensity = 2650;
    private const double Gravity = 9.81;
    private const double TensileStrength = 2e6;
    private const double FractureMinimum = 0.25;
    private const double ReferenceScaleMeters = 16;

    /// <inheritdoc/>
    public string Id => "terrain.voxel.karst";
    /// <inheritdoc/>
    public int Version => 7;
    /// <inheritdoc/>
    public IReadOnlyList<string> Dependencies { get; } = ["terrain.voxel.material"];
    /// <inheritdoc/>
    public IReadOnlyList<string> ProvidedFields { get; } = ["voxel.chemical_weathering"];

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
    public VoxelCell Sample(VoxelSampleContext context, CancellationToken cancellationToken)
    {
        var definition = context.World.Definition;
        var settings = definition.Settings;
        var previous = context.PreviousCell;
        if (settings.CaveStrength <= 0 || settings.GeologicalTimeYears <= 0 || previous.Density <= 0)
            return previous;
        var region = context.Region;
        var position = context.Position;
        var depth = region.ElevationMeters - position.Z;
        var minimumDepth = Math.Max(30, ReferenceScaleMeters * 4);
        if (depth < minimumDepth || depth > 1400) return previous;
        var geologyContext = new GeologySampleContext(definition, position, context.Column.Macro)
        {
            Tectonics = context.Column.Tectonics,
            Climate = context.Column.Climate
        };
        var geology = context.World.Geology is LayeredGeologyModel layered
            ? layered.Sample(geologyContext, context.Column.GeologyColumn)
            : context.World.Geology.Sample(geologyContext);
        if (geology.Solubility < 0.15) return previous;

        var belowWater = position.Z <= region.WaterTableElevationMeters;
        var distanceToWater = Math.Abs(position.Z - region.WaterTableElevationMeters);
        var zoneFactor = belowWater
            ? 0.45 + 0.55 * Math.Exp(-distanceToWater / (ReferenceScaleMeters * 8))
            : Math.Exp(-distanceToWater / (ReferenceScaleMeters * 4));
        double dissolutionDepth;
        if (settings.PhysicalSurfaceProcessesEnabled)
        {
            var precipitation = region.PrecipitationMillimetersPerYear;
            var evaporation = region.EvaporationMillimetersPerYear;
            var moisture = Noise.Clamp01(precipitation / Math.Max(80, precipitation + evaporation));
            var pco2 = KarstPhysics.SoilPco2Atm(region.TemperatureCelsius, moisture);
            // 饱和带接近饱和（溶解减缓），包气带不饱和（溶解较快）。
            var saturation = belowWater ? 0.55 + 0.35 * (1 - zoneFactor) : 0.1 + 0.15 * (1 - zoneFactor);
            var rate = KarstPhysics.DissolutionRateMetersPerYear(region.TemperatureCelsius, pco2, region.Flow, saturation);
            dissolutionDepth = rate * geology.Solubility * context.Column.RechargeFactor * zoneFactor *
                               settings.GeologicalTimeYears * settings.CaveStrength;
        }
        else
        {
            dissolutionDepth = BaseDissolutionRate * geology.Solubility * context.Column.RechargeFactor * zoneFactor *
                               settings.GeologicalTimeYears * settings.CaveStrength;
        }

        if (dissolutionDepth <= 1e-4) return previous;

        var fracture = Noise.Fbm3(position.X / 220, position.Y / 220, position.Z / 140, settings.Seed + 151, 3) * 0.5 + 0.5;
        // 断层与节理带提高裂隙密度，使岩溶沿构造薄弱带优先发育。
        if (settings.FractureAnisotropyEnabled)
            fracture = Noise.Clamp01(fracture + 0.3 * region.FractureDensity);
        if (fracture < FractureMinimum) return previous;
        var requiredWidth = ReferenceScaleMeters * (1 - fracture);
        if (dissolutionDepth < requiredWidth) return previous;

        var halfSpan = ReferenceScaleMeters * (0.5 + 1.5 * fracture);
        var criticalThickness = RockDensity * Gravity * halfSpan * halfSpan / TensileStrength;
        var roof = region.ElevationMeters - position.Z - ReferenceScaleMeters;
        if (roof < criticalThickness)
            return new VoxelCell((double)(ReferenceScaleMeters * 0.2), geology.BedrockMaterialId);
        return new VoxelCell((double)(-ReferenceScaleMeters * 0.25),
            belowWater ? VoxelMaterials.FreshWater : VoxelMaterials.Air);
    }
}
