namespace EcoNext;

/// <summary>按全局水平采样坐标读取已求解模拟区的连续场。</summary>
public sealed class RegionSampler
{
    private readonly TerrainWorld _world;

    internal RegionSampler(TerrainWorld world) => _world = world;

    /// <summary>读取整数全局输出采样坐标处的区域结果。</summary>
    public RegionSample Sample(long globalSampleX, long globalSampleY) =>
        Sample((double)globalSampleX, globalSampleY);

    /// <summary>以固定物理模拟网格的双线性插值读取浮点全局输出采样坐标。</summary>
    public RegionSample Sample(double globalSampleX, double globalSampleY)
    {
        var definition = _world.Definition;
        var scale = definition.VoxelSizeMeters / definition.SimulationVoxelSizeMeters;
        var simulationX = globalSampleX * scale;
        var simulationY = globalSampleY * scale;
        var x0 = (long)Math.Floor(simulationX);
        var y0 = (long)Math.Floor(simulationY);
        var tx = simulationX - x0;
        var ty = simulationY - y0;
        var aNode = SampleSimulation(x0, y0);
        var bNode = SampleSimulation(x0 + 1, y0);
        var cNode = SampleSimulation(x0, y0 + 1);
        var dNode = SampleSimulation(x0 + 1, y0 + 1);
        var a = aNode.Sample;
        var b = bNode.Sample;
        var c = cNode.Sample;
        var d = dNode.Sample;
        var regionSample = new RegionSample(
            Bilerp(a.ElevationMeters, b.ElevationMeters, c.ElevationMeters, d.ElevationMeters, tx, ty),
            Bilerp(a.WaterSurfaceElevationMeters, b.WaterSurfaceElevationMeters, c.WaterSurfaceElevationMeters, d.WaterSurfaceElevationMeters, tx, ty),
            Bilerp(a.WaterDepthMeters, b.WaterDepthMeters, c.WaterDepthMeters, d.WaterDepthMeters, tx, ty),
            Bilerp(a.Flow, b.Flow, c.Flow, d.Flow, tx, ty),
            Bilerp(a.Slope, b.Slope, c.Slope, d.Slope, tx, ty),
            Bilerp(a.RockHardness, b.RockHardness, c.RockHardness, d.RockHardness, tx, ty),
            Bilerp(a.RockSolubility, b.RockSolubility, c.RockSolubility, d.RockSolubility, tx, ty),
            Bilerp(a.TalusAngleDegrees, b.TalusAngleDegrees, c.TalusAngleDegrees, d.TalusAngleDegrees, tx, ty),
            Bilerp(a.StratigraphicCoordinate, b.StratigraphicCoordinate, c.StratigraphicCoordinate, d.StratigraphicCoordinate, tx, ty),
            tx < 0.5 ? (ty < 0.5 ? a.BedrockMaterialId : c.BedrockMaterialId) : (ty < 0.5 ? b.BedrockMaterialId : d.BedrockMaterialId),
            Bilerp(a.SedimentGrainSizeMeters, b.SedimentGrainSizeMeters, c.SedimentGrainSizeMeters, d.SedimentGrainSizeMeters, tx, ty),
            Bilerp(a.PrecipitationMillimetersPerYear, b.PrecipitationMillimetersPerYear, c.PrecipitationMillimetersPerYear, d.PrecipitationMillimetersPerYear, tx, ty),
            Bilerp(a.TemperatureCelsius, b.TemperatureCelsius, c.TemperatureCelsius, d.TemperatureCelsius, tx, ty))
        {
            GlacierIceThicknessMeters = Bilerp(a.GlacierIceThicknessMeters, b.GlacierIceThicknessMeters,
                c.GlacierIceThicknessMeters, d.GlacierIceThicknessMeters, tx, ty),
            VolcanicThicknessMeters = Bilerp(a.VolcanicThicknessMeters, b.VolcanicThicknessMeters,
                c.VolcanicThicknessMeters, d.VolcanicThicknessMeters, tx, ty),
            EvaporationMillimetersPerYear = Bilerp(a.EvaporationMillimetersPerYear, b.EvaporationMillimetersPerYear,
                c.EvaporationMillimetersPerYear, d.EvaporationMillimetersPerYear, tx, ty),
            Permeability = Bilerp(a.Permeability, b.Permeability, c.Permeability, d.Permeability, tx, ty),
            WaterTableElevationMeters = Bilerp(a.WaterTableElevationMeters, b.WaterTableElevationMeters,
                c.WaterTableElevationMeters, d.WaterTableElevationMeters, tx, ty),
            InfiltrationMillimetersPerYear = Bilerp(a.InfiltrationMillimetersPerYear, b.InfiltrationMillimetersPerYear,
                c.InfiltrationMillimetersPerYear, d.InfiltrationMillimetersPerYear, tx, ty),
            WindDepositMeters = Bilerp(a.WindDepositMeters, b.WindDepositMeters, c.WindDepositMeters, d.WindDepositMeters, tx, ty),
            FractureDensity = Bilerp(a.FractureDensity, b.FractureDensity, c.FractureDensity, d.FractureDensity, tx, ty),
            BurialTemperatureCelsius = Bilerp(a.BurialTemperatureCelsius, b.BurialTemperatureCelsius, c.BurialTemperatureCelsius, d.BurialTemperatureCelsius, tx, ty),
            ThermalMaturity = Bilerp(a.ThermalMaturity, b.ThermalMaturity, c.ThermalMaturity, d.ThermalMaturity, tx, ty),
            CrustalRootThicknessMeters = Bilerp(a.CrustalRootThicknessMeters, b.CrustalRootThicknessMeters, c.CrustalRootThicknessMeters, d.CrustalRootThicknessMeters, tx, ty),
            IsostaticAdjustmentMeters = Bilerp(a.IsostaticAdjustmentMeters, b.IsostaticAdjustmentMeters, c.IsostaticAdjustmentMeters, d.IsostaticAdjustmentMeters, tx, ty),
            SoilMoisture = Bilerp(a.SoilMoisture, b.SoilMoisture, c.SoilMoisture, d.SoilMoisture, tx, ty),
            SoilOrganicMatterKgPerSquareMeter = Bilerp(a.SoilOrganicMatterKgPerSquareMeter, b.SoilOrganicMatterKgPerSquareMeter, c.SoilOrganicMatterKgPerSquareMeter, d.SoilOrganicMatterKgPerSquareMeter, tx, ty),
            SoilSalinityDecisiemensPerMeter = Bilerp(a.SoilSalinityDecisiemensPerMeter, b.SoilSalinityDecisiemensPerMeter, c.SoilSalinityDecisiemensPerMeter, d.SoilSalinityDecisiemensPerMeter, tx, ty),
            WeatheringIndex = Bilerp(a.WeatheringIndex, b.WeatheringIndex, c.WeatheringIndex, d.WeatheringIndex, tx, ty),
            SoilDepthMeters = Bilerp(a.SoilDepthMeters, b.SoilDepthMeters, c.SoilDepthMeters, d.SoilDepthMeters, tx, ty),
            SandFraction = Bilerp(a.SandFraction, b.SandFraction, c.SandFraction, d.SandFraction, tx, ty),
            SiltFraction = Bilerp(a.SiltFraction, b.SiltFraction, c.SiltFraction, d.SiltFraction, tx, ty),
            ClayFraction = Bilerp(a.ClayFraction, b.ClayFraction, c.ClayFraction, d.ClayFraction, tx, ty),
            BulkDensityKgPerCubicMeter = Bilerp(a.BulkDensityKgPerCubicMeter, b.BulkDensityKgPerCubicMeter, c.BulkDensityKgPerCubicMeter, d.BulkDensityKgPerCubicMeter, tx, ty),
            SoilPh = Bilerp(a.SoilPh, b.SoilPh, c.SoilPh, d.SoilPh, tx, ty),
            CationExchangeCapacityCmolPerKilogram = Bilerp(a.CationExchangeCapacityCmolPerKilogram, b.CationExchangeCapacityCmolPerKilogram, c.CationExchangeCapacityCmolPerKilogram, d.CationExchangeCapacityCmolPerKilogram, tx, ty),
            TotalNitrogenGramsPerKilogram = Bilerp(a.TotalNitrogenGramsPerKilogram, b.TotalNitrogenGramsPerKilogram, c.TotalNitrogenGramsPerKilogram, d.TotalNitrogenGramsPerKilogram, tx, ty),
            AvailablePhosphorusMilligramsPerKilogram = Bilerp(a.AvailablePhosphorusMilligramsPerKilogram, b.AvailablePhosphorusMilligramsPerKilogram, c.AvailablePhosphorusMilligramsPerKilogram, d.AvailablePhosphorusMilligramsPerKilogram, tx, ty),
            AvailablePotassiumMilligramsPerKilogram = Bilerp(a.AvailablePotassiumMilligramsPerKilogram, b.AvailablePotassiumMilligramsPerKilogram, c.AvailablePotassiumMilligramsPerKilogram, d.AvailablePotassiumMilligramsPerKilogram, tx, ty),
            WiltingPoint = Bilerp(a.WiltingPoint, b.WiltingPoint, c.WiltingPoint, d.WiltingPoint, tx, ty),
            FieldCapacity = Bilerp(a.FieldCapacity, b.FieldCapacity, c.FieldCapacity, d.FieldCapacity, tx, ty),
            SaturationMoisture = Bilerp(a.SaturationMoisture, b.SaturationMoisture, c.SaturationMoisture, d.SaturationMoisture, tx, ty),
            WaterTableDepthMeters = Bilerp(a.WaterTableDepthMeters, b.WaterTableDepthMeters, c.WaterTableDepthMeters, d.WaterTableDepthMeters, tx, ty),
            DrainageIndex = Bilerp(a.DrainageIndex, b.DrainageIndex, c.DrainageIndex, d.DrainageIndex, tx, ty),
            NearSurfaceTemperatureCelsius = Bilerp(a.NearSurfaceTemperatureCelsius, b.NearSurfaceTemperatureCelsius, c.NearSurfaceTemperatureCelsius, d.NearSurfaceTemperatureCelsius, tx, ty),
            GrowingDegreeDays = Bilerp(a.GrowingDegreeDays, b.GrowingDegreeDays, c.GrowingDegreeDays, d.GrowingDegreeDays, tx, ty),
            FrostFreeDays = Bilerp(a.FrostFreeDays, b.FrostFreeDays, c.FrostFreeDays, d.FrostFreeDays, tx, ty),
            MinimumTemperatureCelsius = Bilerp(a.MinimumTemperatureCelsius, b.MinimumTemperatureCelsius, c.MinimumTemperatureCelsius, d.MinimumTemperatureCelsius, tx, ty),
            SolarIllumination = Bilerp(a.SolarIllumination, b.SolarIllumination, c.SolarIllumination, d.SolarIllumination, tx, ty),
            WindSpeedMetersPerSecond = Bilerp(a.WindSpeedMetersPerSecond, b.WindSpeedMetersPerSecond, c.WindSpeedMetersPerSecond, d.WindSpeedMetersPerSecond, tx, ty),
            WindExposure = Bilerp(a.WindExposure, b.WindExposure, c.WindExposure, d.WindExposure, tx, ty),
            SurfaceStability = Bilerp(a.SurfaceStability, b.SurfaceStability, c.SurfaceStability, d.SurfaceStability, tx, ty),
            SaltInputRate = Bilerp(a.SaltInputRate, b.SaltInputRate, c.SaltInputRate, d.SaltInputRate, tx, ty),
            SaltLeachingRate = Bilerp(a.SaltLeachingRate, b.SaltLeachingRate, c.SaltLeachingRate, d.SaltLeachingRate, tx, ty),
            SaltStorageChangeRate = Bilerp(a.SaltStorageChangeRate, b.SaltStorageChangeRate, c.SaltStorageChangeRate, d.SaltStorageChangeRate, tx, ty),
        };

        // 在精确世界坐标读取 L0 解析河槽与连续水面：避免先按 16 m 模拟格采样再双线性插值把窄河道抹成断续点线。
        var worldX = globalSampleX * definition.VoxelSizeMeters;
        var worldY = globalSampleY * definition.VoxelSizeMeters;
        var coarse = _world.SampleCoarseHydrology(worldX, worldY, definition.VoxelSizeMeters);
        var detail = Bilerp(aNode.Detail, bNode.Detail, cNode.Detail, dNode.Detail, tx, ty);
        var weight = Bilerp(aNode.Weight, bNode.Weight, cNode.Weight, dNode.Weight, tx, ty);
        var detailFactor = (1.0 - coarse.ChannelValleyInfluence) * (1.0 - Noise.SmoothStep(0.1, 0.5, coarse.LakeFraction));
        var elevation = coarse.ElevationMeters + detail * weight * detailFactor;
        var water = ResolveSurfaceWater(coarse, elevation, definition.VoxelSizeMeters, definition.Settings.SeaLevelMeters);

        double flow = 0.0;
        if (elevation > definition.Settings.SeaLevelMeters && coarse.LakeFraction <= 0.01)
        {
            var coarseArea = definition.Settings.CoarseCellSizeMeters * definition.Settings.CoarseCellSizeMeters;
            var simArea = definition.SimulationVoxelSizeMeters * definition.SimulationVoxelSizeMeters;
            flow = Math.Max(0.0, coarse.Flow) * coarseArea / simArea;
        }

        var sedimentWeight = Noise.SmoothStep(0.08, 0.45, coarse.SedimentDepositFraction);
        var geologyGrain = Bilerp(a.SedimentGrainSizeMeters, b.SedimentGrainSizeMeters, c.SedimentGrainSizeMeters,
            d.SedimentGrainSizeMeters, tx, ty);
        var grain = coarse.DepositedGrainSizeMeters > 1e-7 && sedimentWeight > 0
            ? Math.Max(1e-6, Noise.Lerp(geologyGrain, coarse.DepositedGrainSizeMeters, sedimentWeight))
            : geologyGrain;
        var regionSlope = Bilerp(a.Slope, b.Slope, c.Slope, d.Slope, tx, ty) / definition.SimulationVoxelSizeMeters;
        var slope = regionSlope * weight + coarse.Slope * (1 - weight);

        return regionSample with
        {
            ElevationMeters = elevation,
            WaterSurfaceElevationMeters = water.Surface,
            WaterDepthMeters = water.Depth,
            Flow = flow,
            Slope = slope,
            SedimentGrainSizeMeters = grain,
            ChannelDischargeMetersPerSecond = elevation > definition.Settings.SeaLevelMeters && coarse.LakeFraction <= 0.01
                ? coarse.ChannelDischargeMetersPerSecond : 0.0,
            ChannelWidthMeters = coarse.ChannelWidthMeters,
            ChannelOrder = coarse.ChannelOrder,
            SedimentDepositFraction = coarse.SedimentDepositFraction,
            ProluviumFraction = coarse.ProluviumFraction
        };
    }

    /// <summary>读取指定世界坐标处的统一环境场采样。</summary>
    public EcoNext.Environment.EnvironmentSample SampleEnvironment(double worldX, double worldY) =>
        _world.SampleEnvironment(worldX, worldY);

    /// <summary>读取指定世界坐标处的植被汇总；未配置植被时抛 <see cref="InvalidOperationException"/>。</summary>
    public EcoNext.Ecology.VegetationSample SampleVegetation(double worldX, double worldY) =>
        _world.SampleVegetation(worldX, worldY);

    private readonly record struct SimulationNode(RegionSample Sample, double Detail, double Weight);

    private SimulationNode SampleSimulation(long simulationX, long simulationY)
    {
        var definition = _world.Definition;
        var size = definition.RegionSize;
        var regionCoordinate = GridMath.GetRegionCoordinate(simulationX, simulationY, size);
        var region = _world.GetRegion(regionCoordinate);
        var localX = GridMath.FloorMod(simulationX, size);
        var localY = GridMath.FloorMod(simulationY, size);
        var index = localX + localY * size;
        var sample = region.SampleLocal(localX, localY);

        var worldX = simulationX * definition.SimulationVoxelSizeMeters;
        var worldY = simulationY * definition.SimulationVoxelSizeMeters;
        var coarse = _world.SampleCoarseHydrology(worldX, worldY);
        var band = Math.Min(definition.RegionHaloSize, size / 2);
        var weight = 1.0;
        if (band > 0)
        {
            var distance = Math.Min(Math.Min(localX + 0.5, size - 0.5 - localX),
                Math.Min(localY + 0.5, size - 0.5 - localY));
            var t = Math.Clamp((distance - 0.5) / band, 0, 1);
            weight = t * t * (3 - 2 * t);
        }

        var detail = sample.ElevationMeters - region.BaseElevation[index];
        var detailFactor = (1.0 - coarse.ChannelValleyInfluence) * (1.0 - Noise.SmoothStep(0.1, 0.5, coarse.LakeFraction));
        var elevation = coarse.ElevationMeters + detail * weight * detailFactor;
        var water = ResolveSurfaceWater(coarse, elevation, definition.VoxelSizeMeters,
            definition.Settings.SeaLevelMeters);
        double flow = 0.0;
        if (elevation > definition.Settings.SeaLevelMeters && coarse.LakeFraction <= 0.01)
        {
            var coarseArea = definition.Settings.CoarseCellSizeMeters * definition.Settings.CoarseCellSizeMeters;
            var simArea = definition.SimulationVoxelSizeMeters * definition.SimulationVoxelSizeMeters;
            flow = Math.Max(0.0, coarse.Flow) * coarseArea / simArea;
        }

        var regionSlope = sample.Slope / definition.SimulationVoxelSizeMeters;
        var slope = regionSlope * weight + coarse.Slope * (1 - weight);
        var result = sample with
        {
            ElevationMeters = elevation,
            WaterSurfaceElevationMeters = water.Surface,
            WaterDepthMeters = water.Depth,
            Flow = flow,
            Slope = slope,
            ChannelDischargeMetersPerSecond = flow > 0 ? coarse.ChannelDischargeMetersPerSecond : 0,
            ChannelWidthMeters = coarse.ChannelWidthMeters,
            ChannelOrder = coarse.ChannelOrder,
            SedimentDepositFraction = coarse.SedimentDepositFraction,
            ProluviumFraction = coarse.ProluviumFraction
        };
        return new SimulationNode(result, detail, weight);
    }

    private static (double Surface, double Depth) ResolveSurfaceWater(CoarseHydrologySample coarse,
        double elevation, double voxelSize, double seaLevel)
    {
        if (elevation < seaLevel) return (seaLevel, Math.Max(0.0, seaLevel - elevation));
        if (coarse.LakeFraction > 0.01)
        {
            var t = Math.Clamp((coarse.LakeFraction - 0.01) / 0.34, 0.0, 1.0);
            var gate = t * t * (3.0 - 2.0 * t);
            var lakeDepth = Math.Max(0.0, (coarse.WaterSurfaceElevationMeters - elevation) * gate);
            var surface = elevation + lakeDepth;
            return (surface, Math.Max(0.0, surface - elevation));
        }

        // 河道：水深不超过 L0 抛物线横断面水深，也不因局部低洼岸坡外溢成宽片假水；向水边平滑归零。
        var riverDepth = coarse.ChannelDischargeMetersPerSecond > 1e-6
            ? Math.Min(coarse.WaterDepthMeters, Math.Max(0.0, coarse.WaterSurfaceElevationMeters - elevation))
            : 0.0;
        var riverSurface = elevation + riverDepth;
        return (riverSurface, Math.Max(0.0, riverSurface - elevation));
    }

    private static double Bilerp(double a, double b, double c, double d, double tx, double ty) =>
        Noise.Lerp(Noise.Lerp(a, b, tx), Noise.Lerp(c, d, tx), ty);
}
