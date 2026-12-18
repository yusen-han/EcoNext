namespace EcoNext.Processes;

/// <summary>
/// 岩溶化学溶蚀：以灰岩溶蚀速率常数、岩石可溶性、入渗补给与地下水饱和带分布计算累计溶蚀深度，
/// 沿三维裂隙网络（连续噪声场）扩展溶洞；当溶洞顶板厚度小于梁弯曲破坏临界厚度
/// t_crit = ρ·g·a²/σ_t 时发生塌陷并被角砾回填，因此年轻地貌少洞、成熟期成洞、老年期浅层溶洞塌陷消失。
/// 所有强度由地质时间与物理参数决定，不依赖地貌阶段枚举。
/// </summary>
public sealed class KarstChemicalWeatheringProcess : IChemicalWeatheringProcess
{
    private const double BaseDissolutionRate = 2e-5;     // m/yr，灰岩溶蚀速率基准（约 0.02 mm/yr）
    private const double RockDensity = 2650;              // kg/m³
    private const double Gravity = 9.81;                  // m/s²
    private const double TensileStrength = 2e6;           // Pa，灰岩抗拉强度
    private const double FractureMinimum = 0.25;

    /// <inheritdoc/>
    public string Id => "terrain.voxel.karst";
    /// <inheritdoc/>
    public int Version => 2;
    /// <inheritdoc/>
    public IReadOnlyList<string> Dependencies { get; } = ["terrain.voxel.material"];
    /// <inheritdoc/>
    public IReadOnlyList<string> ProvidedFields { get; } = ["voxel.chemical_weathering"];

    /// <inheritdoc/>
    public void Execute(VoxelBuildContext context, CancellationToken cancellationToken)
    {
        var definition = context.World.Definition;
        var settings = definition.Settings;
        if (settings.CaveStrength <= 0 || settings.GeologicalTimeYears <= 0) return;
        var timeYears = settings.GeologicalTimeYears;
        var vertical = settings.VerticalVoxelSizeMeters;
        var minimumDepth = Math.Max(30, vertical * 4);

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
                // 入渗补给强度：降水越多、渗透性越高，岩溶作用越强。
                var rechargeFactor = Math.Clamp(0.2 + region.PrecipitationMillimetersPerYear / 1200.0, 0.1, 1.6) *
                                     (0.5 + 0.5 * region.Permeability);
                var waterTable = region.WaterTableElevationMeters;
                for (var z = 0; z < context.StorageSize; z++)
                {
                    var index = context.StorageIndex(x, y, z);
                    if (context.Densities[index] <= 0) continue;
                    var worldZ = context.WorldZ(z);
                    var depth = region.ElevationMeters - worldZ;
                    if (depth < minimumDepth || depth > 1400) continue;
                    var position = new WorldPosition(worldX, worldY, worldZ);
                    var geology = context.World.Geology.Sample(new GeologySampleContext(definition, position, macro)
                    {
                        Tectonics = tectonic,
                        Climate = climate
                    });
                    if (geology.Solubility < 0.15) continue;

                    // 地下水位附近（潜流带）与饱和带溶蚀最强，包气带随深度减弱。
                    var belowWater = worldZ <= waterTable;
                    var distanceToWater = Math.Abs(worldZ - waterTable);
                    var zoneFactor = belowWater
                        ? 0.45 + 0.55 * Math.Exp(-distanceToWater / (vertical * 8))
                        : Math.Exp(-distanceToWater / (vertical * 4));
                    var dissolutionDepth = BaseDissolutionRate * geology.Solubility * rechargeFactor * zoneFactor *
                                           timeYears * settings.CaveStrength;
                    if (dissolutionDepth <= 1e-4) continue;

                    // 连续裂隙网络：裂隙开度由三维噪声给出，溶蚀深度超过所需张开宽度时形成溶洞。
                    var fracture = Noise.Fbm3(worldX / 220, worldY / 220, worldZ / 140, settings.Seed + 151, 3) * 0.5 + 0.5;
                    if (fracture < FractureMinimum) continue;
                    var requiredWidth = vertical * (1 - fracture);
                    if (dissolutionDepth < requiredWidth) continue;

                    // 顶板稳定性：溶洞半跨度 a 随裂隙开度增大，按梁弯曲应力计算临界顶板厚度。
                    var halfSpan = vertical * (0.5 + 1.5 * fracture);
                    var criticalThickness = RockDensity * Gravity * halfSpan * halfSpan / TensileStrength;
                    var roof = region.ElevationMeters - worldZ - vertical;
                    if (roof < criticalThickness)
                    {
                        // 顶板失稳塌陷：角砾回填，溶洞消失。
                        context.Densities[index] = (float)(vertical * 0.2);
                        context.MaterialIds[index] = geology.BedrockMaterialId;
                        continue;
                    }

                    context.Densities[index] = (float)(-vertical * 0.25);
                    context.MaterialIds[index] = belowWater ? VoxelMaterials.FreshWater : VoxelMaterials.Air;
                }
            }
        }
    }
}
