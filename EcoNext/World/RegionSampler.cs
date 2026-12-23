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
        var a = SampleSimulation(x0, y0);
        var b = SampleSimulation(x0 + 1, y0);
        var c = SampleSimulation(x0, y0 + 1);
        var d = SampleSimulation(x0 + 1, y0 + 1);
        return new RegionSample(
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
    }

    /// <summary>读取指定世界坐标处的统一环境场采样。</summary>
    public EcoNext.Environment.EnvironmentSample SampleEnvironment(double worldX, double worldY) =>
        _world.SampleEnvironment(worldX, worldY);

    /// <summary>读取指定世界坐标处的植被汇总；未配置植被时抛 <see cref="InvalidOperationException"/>。</summary>
    public EcoNext.Ecology.VegetationSample SampleVegetation(double worldX, double worldY) =>
        _world.SampleVegetation(worldX, worldY);

    private RegionSample SampleSimulation(long simulationX, long simulationY)
    {
        var definition = _world.Definition;
        var size = definition.RegionSize;
        var regionCoordinate = GridMath.GetRegionCoordinate(simulationX, simulationY, size);
        var region = _world.GetRegion(regionCoordinate);
        var localX = GridMath.FloorMod(simulationX, size);
        var localY = GridMath.FloorMod(simulationY, size);
        var sample = region.SampleLocal(localX, localY);

        // 区域边界带内对高程与水文场做跨区域交叉淡入：各区域独立求解时，填洼/汇流等全局量在边界处存在差异，
        // 直接拼接会形成直线接缝；用相邻区域自身求解的 halo 值平滑过渡，既保持各自结果又消除硬边。
        var band = Math.Min(definition.RegionHaloSize, size / 2);
        if (band > 0 && (localX < band || localX >= size - band || localY < band || localY >= size - band))
        {
            var cell = SampleHydrologyCell(simulationX, simulationY, band);
            var elevation = cell.Elevation;
            var waterSurface = Math.Max(cell.WaterSurface, elevation);
            var waterDepth = Math.Max(0, waterSurface - elevation);
            // 淡入后接近零的薄膜水深按 0 处理，避免陆地上出现亚体素水膜。
            var minimumDepth = Math.Min(0.5, definition.VoxelSizeMeters * 0.5);
            if (waterDepth > 0 && waterDepth < minimumDepth)
            {
                waterDepth = 0;
                waterSurface = elevation;
            }

            var left = SampleHydrologyCell(simulationX - 1, simulationY, band).Elevation;
            var right = SampleHydrologyCell(simulationX + 1, simulationY, band).Elevation;
            var down = SampleHydrologyCell(simulationX, simulationY - 1, band).Elevation;
            var up = SampleHydrologyCell(simulationX, simulationY + 1, band).Elevation;
            var slope = Math.Sqrt(Math.Pow(right - left, 2) + Math.Pow(up - down, 2)) * 0.5;
            sample = sample with
            {
                ElevationMeters = elevation,
                WaterSurfaceElevationMeters = waterSurface,
                WaterDepthMeters = waterDepth,
                Flow = cell.Flow,
                Slope = slope
            };
        }

        return sample with { Slope = sample.Slope / definition.SimulationVoxelSizeMeters };
    }

    /// <summary>
    /// 读取模拟格处的（含区域边界淡入）高程、水面、水深与流量：以本区解为主，在距区域核心边界 band 格内
    /// 与相邻区域自身求解的 halo 结果按平滑权重融合（边界处各占一半，向内平滑过渡到本区解）。
    /// </summary>
    private (double Elevation, double WaterSurface, double WaterDepth, double Flow) SampleHydrologyCell(
        long simulationX, long simulationY, int band)
    {
        var definition = _world.Definition;
        var size = definition.RegionSize;
        var halo = definition.RegionHaloSize;
        var regionX = (int)GridMath.FloorDiv(simulationX, size);
        var regionY = (int)GridMath.FloorDiv(simulationY, size);
        var localX = (int)(simulationX - (long)regionX * size);
        var localY = (int)(simulationY - (long)regionY * size);
        var own = _world.GetRegion(new RegionCoordinate(regionX, regionY))
            .HydrologyAtGrid(halo + localX, halo + localY);

        var weightX = 1.0;
        var weightY = 1.0;
        var shiftX = 0;
        var shiftY = 0;
        if (localX < band)
        {
            weightX = 0.5 + 0.5 * SmoothStep((localX + 0.5) / band);
            shiftX = -1;
        }
        else if (localX >= size - band)
        {
            weightX = 0.5 + 0.5 * SmoothStep((size - 1 - localX + 0.5) / band);
            shiftX = 1;
        }

        if (localY < band)
        {
            weightY = 0.5 + 0.5 * SmoothStep((localY + 0.5) / band);
            shiftY = -1;
        }
        else if (localY >= size - band)
        {
            weightY = 0.5 + 0.5 * SmoothStep((size - 1 - localY + 0.5) / band);
            shiftY = 1;
        }

        if (shiftX == 0 && shiftY == 0) return own;

        var ownWeight = weightX * weightY;
        var elevation = own.Elevation * ownWeight;
        var waterSurface = own.WaterSurface * ownWeight;
        var waterDepth = own.WaterDepth * ownWeight;
        var flow = own.Flow * ownWeight;

        if (shiftX != 0)
        {
            var weight = (1 - weightX) * weightY;
            var other = _world.GetRegion(new RegionCoordinate(regionX + shiftX, regionY))
                .HydrologyAtGrid(halo + localX - shiftX * size, halo + localY);
            elevation += other.Elevation * weight;
            waterSurface += other.WaterSurface * weight;
            waterDepth += other.WaterDepth * weight;
            flow += other.Flow * weight;
        }

        if (shiftY != 0)
        {
            var weight = weightX * (1 - weightY);
            var other = _world.GetRegion(new RegionCoordinate(regionX, regionY + shiftY))
                .HydrologyAtGrid(halo + localX, halo + localY - shiftY * size);
            elevation += other.Elevation * weight;
            waterSurface += other.WaterSurface * weight;
            waterDepth += other.WaterDepth * weight;
            flow += other.Flow * weight;
        }

        if (shiftX != 0 && shiftY != 0)
        {
            var weight = (1 - weightX) * (1 - weightY);
            var other = _world.GetRegion(new RegionCoordinate(regionX + shiftX, regionY + shiftY))
                .HydrologyAtGrid(halo + localX - shiftX * size, halo + localY - shiftY * size);
            elevation += other.Elevation * weight;
            waterSurface += other.WaterSurface * weight;
            waterDepth += other.WaterDepth * weight;
            flow += other.Flow * weight;
        }

        return (elevation, waterSurface, waterDepth, flow);
    }

    private static double SmoothStep(double t) => t * t * (3 - 2 * t);

    private static double Bilerp(double a, double b, double c, double d, double tx, double ty) =>
        Noise.Lerp(Noise.Lerp(a, b, tx), Noise.Lerp(c, d, tx), ty);
}
