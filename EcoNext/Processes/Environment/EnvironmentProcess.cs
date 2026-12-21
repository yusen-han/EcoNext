using EcoNext.Environment;

namespace EcoNext.Processes;

/// <summary>
/// 地表环境因子场过程：在土壤雏形基础上计算土壤理化（厚度、质地、容重、持水特征、pH、CEC、氮磷钾）、
/// 盐分收支与电导率、微气候（近地表温度、GDD、无霜期、极端低温、坡向光照与地形遮蔽、风暴露）与坡度稳定性，
/// 写入区域网格供 <see cref="TerrainWorld.SampleEnvironment"/> 与生态单元网格查询。所有因子连续且不依赖植被。
/// </summary>
public sealed class EnvironmentProcess : IRegionScaleProcess
{
    /// <inheritdoc/>
    public string Id => "terrain.environment.fields";
    /// <inheritdoc/>
    public int Version => 2;
    /// <inheritdoc/>
    public IReadOnlyList<string> Dependencies { get; } = ["terrain.soil.genesis"];
    /// <inheritdoc/>
    public IReadOnlyList<string> ProvidedFields { get; } = ["region.environment"];
    /// <inheritdoc/>
    public TerrainProcessCapabilities Capabilities { get; } = new() { ParticipatesInCoupling = true };

    /// <inheritdoc/>
    public void Execute(RegionScaleContext context, CancellationToken cancellationToken)
    {
        var grid = context.Grid;
        var world = context.World;
        var definition = world.Definition;
        var settings = definition.Settings;
        var size = grid.Size;
        var spacing = definition.SimulationVoxelSizeMeters;
        var seaLevel = settings.SeaLevelMeters;
        var centerLatitude = (grid.GlobalSampleY(size / 2) * spacing) / 111320.0;
        var hemisphere = centerLatitude >= 0 ? 1.0 : -1.0;
        // 太阳方向：水平分量指向赤道，垂直分量 0.8（高度角约 53°）。
        const double sunHorizontal = 0.6;
        const double sunVertical = 0.8;
        var sunY = -hemisphere * sunHorizontal;

        // 风场在区域尺度平滑：按 4 格步长采样后双线性插值，避免逐格大气采样开销。
        const int windStep = 4;
        var windNodes = (size - 1) / windStep + 1;
        var nodeWind = new double[windNodes * windNodes];
        Parallel.For(0, windNodes, new ParallelOptions { CancellationToken = cancellationToken }, ny =>
        {
            var y = Math.Min(size - 1, ny * windStep);
            var worldY = grid.GlobalSampleY(y) * spacing;
            for (var nx = 0; nx < windNodes; nx++)
            {
                var x = Math.Min(size - 1, nx * windStep);
                var worldX = grid.GlobalSampleX(x) * spacing;
                var air = world.SampleAtmosphere(worldX, worldY, grid.Elevation[grid.Index(x, y)]);
                nodeWind[nx + ny * windNodes] = air is { } a ? a.WindMetersPerSecond.Length() : 0.0;
            }
        });

        double WindAt(int x, int y)
        {
            var nx = Math.Min(windNodes - 2, x / windStep);
            var ny = Math.Min(windNodes - 2, y / windStep);
            var x0 = Math.Min(size - 1, nx * windStep);
            var y0 = Math.Min(size - 1, ny * windStep);
            var x1 = Math.Min(size - 1, (nx + 1) * windStep);
            var y1 = Math.Min(size - 1, (ny + 1) * windStep);
            var tx = x1 > x0 ? (x - x0) / (double)(x1 - x0) : 0.0;
            var ty = y1 > y0 ? (y - y0) / (double)(y1 - y0) : 0.0;
            var a = nodeWind[nx + ny * windNodes];
            var b = nodeWind[nx + 1 + ny * windNodes];
            var c = nodeWind[nx + (ny + 1) * windNodes];
            var d = nodeWind[nx + 1 + (ny + 1) * windNodes];
            var top = a + (b - a) * tx;
            var bottom = c + (d - c) * tx;
            return top + (bottom - top) * ty;
        }

        // 地形遮蔽：沿太阳水平方向步进检查地形是否遮挡直射光。
        double ShadingVisibility(int x, int y, double elevation)
        {
            const int steps = 10;
            var maxBlock = 0.0;
            for (var step = 1; step <= steps; step++)
            {
                var distance = step * spacing * 2;
                var tx = x;
                var ty = y + (int)Math.Round(-sunY * step * 2);
                if ((uint)ty >= (uint)size) break;
                var rayElevation = elevation + distance * (sunVertical / sunHorizontal);
                var terrain = grid.Elevation[grid.Index(tx, ty)];
                var excess = terrain - rayElevation;
                if (excess > 0)
                {
                    var block = Noise.SmoothStep(0, 8, excess);
                    if (block > maxBlock) maxBlock = block;
                }
            }

            return 1 - maxBlock;
        }

        Parallel.For(0, size, new ParallelOptions { CancellationToken = cancellationToken }, y =>
        {
            var worldY = grid.GlobalSampleY(y) * spacing;
            for (var x = 0; x < size; x++)
            {
                var index = grid.Index(x, y);
                var elevation = grid.Elevation[index];
                var worldX = grid.GlobalSampleX(x) * spacing;
                var left = grid.Elevation[grid.Index(Math.Max(0, x - 1), y)];
                var right = grid.Elevation[grid.Index(Math.Min(size - 1, x + 1), y)];
                var down = grid.Elevation[grid.Index(x, Math.Max(0, y - 1))];
                var up = grid.Elevation[grid.Index(x, Math.Min(size - 1, y + 1))];
                var dzdx = (right - left) / (2.0 * spacing);
                var dzdy = (up - down) / (2.0 * spacing);
                var slopeTan = Math.Sqrt(dzdx * dzdx + dzdy * dzdy);
                var slopeRadians = Math.Atan(slopeTan);
                var slopeDegrees = slopeRadians * 180.0 / Math.PI;

                var windSpeed = WindAt(x, y);
                var windExposure = EnvironmentPhysics.WindExposure(windSpeed, 0.5);
                var precipitation = Math.Max(0, grid.Precipitation[index]) * 0.001;
                var evaporation = Math.Max(0, grid.Evaporation[index]) * 0.001;
                var temperature = grid.Temperature[index];
                var hardness = Math.Clamp(grid.Hardness[index], 0, 1);
                var solubility = Math.Clamp(grid.Solubility[index], 0, 1);
                var permeability = Math.Clamp(grid.Permeability[index], 0, 1);
                var weathering = Noise.Clamp01(grid.WeatheringIndex[index]);
                var organic = Math.Max(0, grid.SoilOrganicMatter[index]);
                var moisture = Noise.Clamp01(grid.SoilMoisture[index]);
                var isOcean = elevation <= seaLevel;

                // 光照：坡面法线与太阳方向点积 × 地形遮蔽可见度。
                var normalLength = Math.Sqrt(dzdx * dzdx + dzdy * dzdy + 1);
                var nx = -dzdx / normalLength;
                var ny = -dzdy / normalLength;
                var nz = 1 / normalLength;
                var alignment = ny * Math.Sign(sunY);
                var illumination = EnvironmentPhysics.SolarIllumination(slopeRadians, alignment,
                    ShadingVisibility(x, y, elevation));
                var amplitude = EnvironmentPhysics.SeasonalAmplitude(precipitation, evaporation);
                var nearSurfaceTemperature = EnvironmentPhysics.NearSurfaceTemperature(temperature, illumination);

                double sand, silt, clay, bulk, porosity, wilting, field, saturation, ph, cec, nitrogen, phosphorus, potassium;
                double soilDepth, waterTableDepth, drainage, salinity;
                if (isOcean)
                {
                    sand = silt = clay = 0;
                    bulk = 1600;
                    porosity = 0.4;
                    wilting = field = saturation = 0;
                    ph = 8.1;
                    cec = 0;
                    nitrogen = phosphorus = potassium = 0;
                    soilDepth = 0;
                    waterTableDepth = 0;
                    drainage = 1;
                }
                else
                {
                    (sand, silt, clay) = EnvironmentPhysics.SoilTexture(grid.SedimentGrainSize[index], weathering);
                    bulk = EnvironmentPhysics.BulkDensityKgPerCubicMeter(clay, organic);
                    porosity = EnvironmentPhysics.Porosity(bulk);
                    (wilting, field, saturation) = EnvironmentPhysics.WaterRetention(clay, silt, porosity);
                    ph = EnvironmentPhysics.SoilPh(precipitation, evaporation, weathering, solubility);
                    cec = EnvironmentPhysics.CationExchangeCapacity(clay, organic);
                    nitrogen = EnvironmentPhysics.TotalNitrogen(organic, temperature);
                    phosphorus = EnvironmentPhysics.AvailablePhosphorus(organic, weathering, ph);
                    potassium = EnvironmentPhysics.AvailablePotassium(clay, weathering);
                    soilDepth = EnvironmentPhysics.SoilDepthMeters(precipitation, evaporation, permeability, slopeTan,
                        hardness, grid.WindDeposit[index]);
                    waterTableDepth = Math.Max(0, elevation - grid.WaterTable[index]);
                    drainage = EnvironmentPhysics.DrainageIndex(waterTableDepth, slopeTan, permeability);
                }

                var marineInfluence = isOcean ? 1.0 : Noise.SmoothStep(300, 0, Math.Abs(elevation - seaLevel));
                var saltBudget = EnvironmentPhysics.SaltBudget(precipitation, evaporation, marineInfluence, windSpeed,
                    weathering, waterTableDepth);
                salinity = isOcean
                    ? Math.Clamp(30 + 8 * marineInfluence, 0, 40)
                    : EnvironmentPhysics.SalinityFromBudget(saltBudget, precipitation, evaporation, moisture);

                grid.SoilDepthMeters[index] = (double)soilDepth;
                grid.SandFraction[index] = (double)sand;
                grid.SiltFraction[index] = (double)silt;
                grid.ClayFraction[index] = (double)clay;
                grid.BulkDensityKgPerCubicMeter[index] = (double)bulk;
                grid.SoilPh[index] = (double)ph;
                grid.CationExchangeCapacityCmolPerKilogram[index] = (double)cec;
                grid.TotalNitrogenGramsPerKilogram[index] = (double)nitrogen;
                grid.AvailablePhosphorusMilligramsPerKilogram[index] = (double)phosphorus;
                grid.AvailablePotassiumMilligramsPerKilogram[index] = (double)potassium;
                grid.WiltingPoint[index] = (double)wilting;
                grid.FieldCapacity[index] = (double)field;
                grid.SaturationMoisture[index] = (double)saturation;
                grid.WaterTableDepthMeters[index] = (double)waterTableDepth;
                grid.DrainageIndex[index] = (double)drainage;
                grid.NearSurfaceTemperatureCelsius[index] = (double)nearSurfaceTemperature;
                grid.GrowingDegreeDays[index] = (double)EnvironmentPhysics.GrowingDegreeDays(nearSurfaceTemperature);
                grid.FrostFreeDays[index] = (double)EnvironmentPhysics.FrostFreeDays(temperature, amplitude);
                grid.MinimumTemperatureCelsius[index] = (double)EnvironmentPhysics.MinimumTemperature(temperature, amplitude);
                grid.SolarIllumination[index] = (double)illumination;
                grid.WindSpeedMetersPerSecond[index] = (double)windSpeed;
                grid.WindExposure[index] = (double)windExposure;
                grid.SurfaceStability[index] = (double)EnvironmentPhysics.SurfaceStability(slopeRadians,
                    grid.TalusAngleDegrees[index] * Math.PI / 180.0, hardness);
                grid.SaltInputRate[index] = (double)saltBudget.Input;
                grid.SaltLeachingRate[index] = (double)saltBudget.Leaching;
                grid.SaltStorageChangeRate[index] = (double)saltBudget.StorageChange;
                grid.SoilSalinity[index] = (double)salinity;
            }
        });
    }
}
