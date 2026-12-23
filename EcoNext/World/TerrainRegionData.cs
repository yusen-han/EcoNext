namespace EcoNext;

/// <summary>一个水平位置的区域演化、地质、气候与水文采样。</summary>
/// <param name="ElevationMeters">地表高程，单位米。</param>
/// <param name="WaterSurfaceElevationMeters">水面高程，单位米。</param>
/// <param name="WaterDepthMeters">水深，单位米。</param>
/// <param name="Flow">等效地表径流深度，单位米/年。</param>
/// <param name="Slope">无量纲地表坡度。</param>
/// <param name="RockHardness">岩石硬度。</param>
/// <param name="RockSolubility">岩石溶解度。</param>
/// <param name="TalusAngleDegrees">安息角，单位度。</param>
/// <param name="StratigraphicCoordinate">连续地层坐标。</param>
/// <param name="BedrockMaterialId">优势基岩材料 ID。</param>
/// <param name="SedimentGrainSizeMeters">沉积物粒径，单位米。</param>
/// <param name="PrecipitationMillimetersPerYear">年降水量，单位毫米/年。</param>
/// <param name="TemperatureCelsius">气温，单位摄氏度。</param>
public readonly record struct RegionSample(
    double ElevationMeters,
    double WaterSurfaceElevationMeters,
    double WaterDepthMeters,
    double Flow,
    double Slope,
    double RockHardness,
    double RockSolubility,
    double TalusAngleDegrees,
    double StratigraphicCoordinate,
    ushort BedrockMaterialId,
    double SedimentGrainSizeMeters,
    double PrecipitationMillimetersPerYear,
    double TemperatureCelsius)
{
    /// <summary>冰川冰厚度（米），0 表示无冰川。</summary>
    public double GlacierIceThicknessMeters { get; init; }
    /// <summary>火山机构/熔岩台地厚度（米），0 表示非火山岩区。</summary>
    public double VolcanicThicknessMeters { get; init; }
    /// <summary>年潜在蒸发量（mm/yr）。</summary>
    public double EvaporationMillimetersPerYear { get; init; }
    /// <summary>渗透性（0..1）。</summary>
    public double Permeability { get; init; }
    /// <summary>地下水位高程（米）。</summary>
    public double WaterTableElevationMeters { get; init; }
    /// <summary>地下水年入渗补给量（mm/yr 水当量）。</summary>
    public double InfiltrationMillimetersPerYear { get; init; }
    /// <summary>风成沉积厚度（米）。</summary>
    public double WindDepositMeters { get; init; }
    /// <summary>断层与节理密度（0..1）。</summary>
    public double FractureDensity { get; init; }
    /// <summary>埋藏温度（摄氏度）。</summary>
    public double BurialTemperatureCelsius { get; init; }
    /// <summary>热成熟度（0..1）。</summary>
    public double ThermalMaturity { get; init; }
    /// <summary>地壳根厚度（米）。</summary>
    public double CrustalRootThicknessMeters { get; init; }
    /// <summary>均衡调整量（米，向下为正的挠曲量）。</summary>
    public double IsostaticAdjustmentMeters { get; init; }
    /// <summary>土壤体积含水量（0..1）。</summary>
    public double SoilMoisture { get; init; }
    /// <summary>土壤有机质面密度（kg/m²）。</summary>
    public double SoilOrganicMatterKgPerSquareMeter { get; init; }
    /// <summary>土壤盐分（电导率 dS/m）。</summary>
    public double SoilSalinityDecisiemensPerMeter { get; init; }
    /// <summary>化学风化强度指数（0..1）。</summary>
    public double WeatheringIndex { get; init; }
    /// <summary>环境因子：SoilDepthMeters。</summary>
    public double SoilDepthMeters { get; init; }
    /// <summary>环境因子：SandFraction。</summary>
    public double SandFraction { get; init; }
    /// <summary>环境因子：SiltFraction。</summary>
    public double SiltFraction { get; init; }
    /// <summary>环境因子：ClayFraction。</summary>
    public double ClayFraction { get; init; }
    /// <summary>环境因子：BulkDensityKgPerCubicMeter。</summary>
    public double BulkDensityKgPerCubicMeter { get; init; }
    /// <summary>环境因子：SoilPh。</summary>
    public double SoilPh { get; init; }
    /// <summary>环境因子：CationExchangeCapacityCmolPerKilogram。</summary>
    public double CationExchangeCapacityCmolPerKilogram { get; init; }
    /// <summary>环境因子：TotalNitrogenGramsPerKilogram。</summary>
    public double TotalNitrogenGramsPerKilogram { get; init; }
    /// <summary>环境因子：AvailablePhosphorusMilligramsPerKilogram。</summary>
    public double AvailablePhosphorusMilligramsPerKilogram { get; init; }
    /// <summary>环境因子：AvailablePotassiumMilligramsPerKilogram。</summary>
    public double AvailablePotassiumMilligramsPerKilogram { get; init; }
    /// <summary>环境因子：WiltingPoint。</summary>
    public double WiltingPoint { get; init; }
    /// <summary>环境因子：FieldCapacity。</summary>
    public double FieldCapacity { get; init; }
    /// <summary>环境因子：SaturationMoisture。</summary>
    public double SaturationMoisture { get; init; }
    /// <summary>环境因子：WaterTableDepthMeters。</summary>
    public double WaterTableDepthMeters { get; init; }
    /// <summary>环境因子：DrainageIndex。</summary>
    public double DrainageIndex { get; init; }
    /// <summary>环境因子：NearSurfaceTemperatureCelsius。</summary>
    public double NearSurfaceTemperatureCelsius { get; init; }
    /// <summary>环境因子：GrowingDegreeDays。</summary>
    public double GrowingDegreeDays { get; init; }
    /// <summary>环境因子：FrostFreeDays。</summary>
    public double FrostFreeDays { get; init; }
    /// <summary>环境因子：MinimumTemperatureCelsius。</summary>
    public double MinimumTemperatureCelsius { get; init; }
    /// <summary>环境因子：SolarIllumination。</summary>
    public double SolarIllumination { get; init; }
    /// <summary>环境因子：WindSpeedMetersPerSecond。</summary>
    public double WindSpeedMetersPerSecond { get; init; }
    /// <summary>环境因子：WindExposure。</summary>
    public double WindExposure { get; init; }
    /// <summary>环境因子：SurfaceStability。</summary>
    public double SurfaceStability { get; init; }
    /// <summary>环境因子：SaltInputRate。</summary>
    public double SaltInputRate { get; init; }
    /// <summary>环境因子：SaltLeachingRate。</summary>
    public double SaltLeachingRate { get; init; }
    /// <summary>环境因子：SaltStorageChangeRate。</summary>
    public double SaltStorageChangeRate { get; init; }
}

internal sealed class TerrainRegionData
{
    private TerrainRegionData(RegionScaleContext context)
    {
        Coordinate = context.Coordinate;
        Size = context.Grid.CoreSize;
        Halo = context.Grid.HaloSize;
        // 保留含 halo 的整块求解结果（仅水文与高程场），用于相邻区域边界带的交叉淡入，消除独立求解造成的硬接缝。
        _gridElevation = context.Grid.Elevation;
        _gridWaterSurface = context.Grid.WaterSurface;
        _gridWaterDepth = context.Grid.WaterDepth;
        _gridFlow = context.Grid.Flow;
        Boundaries = context.Boundaries;
        MassBalance = context.MassBalance;
        var length = checked(Size * Size);
        BaseElevation = Copy(context.Grid.BaseElevation, context.Grid);
        Elevation = Copy(context.Grid.Elevation, context.Grid);
        WaterSurface = Copy(context.Grid.WaterSurface, context.Grid);
        WaterDepth = Copy(context.Grid.WaterDepth, context.Grid);
        Flow = Copy(context.Grid.Flow, context.Grid);
        GlacierThickness = Copy(context.Grid.GlacierThickness, context.Grid);
        VolcanicThickness = Copy(context.Grid.VolcanicThickness, context.Grid);
        Evaporation = Copy(context.Grid.Evaporation, context.Grid);
        Permeability = Copy(context.Grid.Permeability, context.Grid);
        WaterTable = Copy(context.Grid.WaterTable, context.Grid);
        Infiltration = Copy(context.Grid.Infiltration, context.Grid);
        WindDeposit = Copy(context.Grid.WindDeposit, context.Grid);
        FractureDensity = Copy(context.Grid.FractureDensity, context.Grid);
        IsostaticAdjustment = Copy(context.Grid.IsostaticAdjustmentMeters, context.Grid);
        CrustalRoot = Copy(context.Grid.CrustalRootMeters, context.Grid);
        BurialTemperature = Copy(context.Grid.BurialTemperature, context.Grid);
        ThermalMaturity = Copy(context.Grid.ThermalMaturity, context.Grid);
        SoilMoisture = Copy(context.Grid.SoilMoisture, context.Grid);
        SoilOrganicMatter = Copy(context.Grid.SoilOrganicMatter, context.Grid);
        SoilSalinity = Copy(context.Grid.SoilSalinity, context.Grid);
        WeatheringIndex = Copy(context.Grid.WeatheringIndex, context.Grid);
        SoilDepthMeters = Copy(context.Grid.SoilDepthMeters, context.Grid);
        SandFraction = Copy(context.Grid.SandFraction, context.Grid);
        SiltFraction = Copy(context.Grid.SiltFraction, context.Grid);
        ClayFraction = Copy(context.Grid.ClayFraction, context.Grid);
        BulkDensityKgPerCubicMeter = Copy(context.Grid.BulkDensityKgPerCubicMeter, context.Grid);
        SoilPh = Copy(context.Grid.SoilPh, context.Grid);
        CationExchangeCapacityCmolPerKilogram = Copy(context.Grid.CationExchangeCapacityCmolPerKilogram, context.Grid);
        TotalNitrogenGramsPerKilogram = Copy(context.Grid.TotalNitrogenGramsPerKilogram, context.Grid);
        AvailablePhosphorusMilligramsPerKilogram = Copy(context.Grid.AvailablePhosphorusMilligramsPerKilogram, context.Grid);
        AvailablePotassiumMilligramsPerKilogram = Copy(context.Grid.AvailablePotassiumMilligramsPerKilogram, context.Grid);
        WiltingPoint = Copy(context.Grid.WiltingPoint, context.Grid);
        FieldCapacity = Copy(context.Grid.FieldCapacity, context.Grid);
        SaturationMoisture = Copy(context.Grid.SaturationMoisture, context.Grid);
        WaterTableDepthMeters = Copy(context.Grid.WaterTableDepthMeters, context.Grid);
        DrainageIndex = Copy(context.Grid.DrainageIndex, context.Grid);
        NearSurfaceTemperatureCelsius = Copy(context.Grid.NearSurfaceTemperatureCelsius, context.Grid);
        GrowingDegreeDays = Copy(context.Grid.GrowingDegreeDays, context.Grid);
        FrostFreeDays = Copy(context.Grid.FrostFreeDays, context.Grid);
        MinimumTemperatureCelsius = Copy(context.Grid.MinimumTemperatureCelsius, context.Grid);
        SolarIllumination = Copy(context.Grid.SolarIllumination, context.Grid);
        WindSpeedMetersPerSecond = Copy(context.Grid.WindSpeedMetersPerSecond, context.Grid);
        WindExposure = Copy(context.Grid.WindExposure, context.Grid);
        SurfaceStability = Copy(context.Grid.SurfaceStability, context.Grid);
        SaltInputRate = Copy(context.Grid.SaltInputRate, context.Grid);
        SaltLeachingRate = Copy(context.Grid.SaltLeachingRate, context.Grid);
        SaltStorageChangeRate = Copy(context.Grid.SaltStorageChangeRate, context.Grid);
        Hardness = Copy(context.Grid.Hardness, context.Grid);
        Solubility = Copy(context.Grid.Solubility, context.Grid);
        TalusAngle = Copy(context.Grid.TalusAngleDegrees, context.Grid);
        StratigraphicCoordinate = Copy(context.Grid.StratigraphicCoordinate, context.Grid);
        BedrockMaterialId = new ushort[length];
        GrainSize = Copy(context.Grid.SedimentGrainSize, context.Grid);
        Precipitation = Copy(context.Grid.Precipitation, context.Grid);
        Temperature = Copy(context.Grid.Temperature, context.Grid);
        for (var y = 0; y < Size; y++)
        for (var x = 0; x < Size; x++)
            BedrockMaterialId[x + y * Size] = context.Grid.BedrockMaterialId[context.Grid.CoreIndex(x, y)];
    }

    private readonly double[] _gridElevation;
    private readonly double[] _gridWaterSurface;
    private readonly double[] _gridWaterDepth;
    private readonly double[] _gridFlow;

    public RegionCoordinate Coordinate { get; }
    public int Size { get; }
    public int Halo { get; }
    public RegionBoundaryState Boundaries { get; }
    public RegionMassBalance MassBalance { get; }
    public double[] BaseElevation { get; }
    public double[] Elevation { get; }
    public double[] WaterSurface { get; }
    public double[] WaterDepth { get; }
    public double[] Flow { get; }
    public double[] GlacierThickness { get; }
    public double[] VolcanicThickness { get; }
    public double[] Evaporation { get; }
    public double[] Permeability { get; }
    public double[] WaterTable { get; }
    public double[] Infiltration { get; }
    public double[] WindDeposit { get; }
    public double[] FractureDensity { get; }
    public double[] IsostaticAdjustment { get; }
    public double[] CrustalRoot { get; }
    public double[] BurialTemperature { get; }
    public double[] ThermalMaturity { get; }
    public double[] SoilMoisture { get; }
    public double[] SoilOrganicMatter { get; }
    public double[] SoilSalinity { get; }
    public double[] WeatheringIndex { get; }
    public double[] SoilDepthMeters { get; }
    public double[] SandFraction { get; }
    public double[] SiltFraction { get; }
    public double[] ClayFraction { get; }
    public double[] BulkDensityKgPerCubicMeter { get; }
    public double[] SoilPh { get; }
    public double[] CationExchangeCapacityCmolPerKilogram { get; }
    public double[] TotalNitrogenGramsPerKilogram { get; }
    public double[] AvailablePhosphorusMilligramsPerKilogram { get; }
    public double[] AvailablePotassiumMilligramsPerKilogram { get; }
    public double[] WiltingPoint { get; }
    public double[] FieldCapacity { get; }
    public double[] SaturationMoisture { get; }
    public double[] WaterTableDepthMeters { get; }
    public double[] DrainageIndex { get; }
    public double[] NearSurfaceTemperatureCelsius { get; }
    public double[] GrowingDegreeDays { get; }
    public double[] FrostFreeDays { get; }
    public double[] MinimumTemperatureCelsius { get; }
    public double[] SolarIllumination { get; }
    public double[] WindSpeedMetersPerSecond { get; }
    public double[] WindExposure { get; }
    public double[] SurfaceStability { get; }
    public double[] SaltInputRate { get; }
    public double[] SaltLeachingRate { get; }
    public double[] SaltStorageChangeRate { get; }
    public double[] Hardness { get; }
    public double[] Solubility { get; }
    public double[] TalusAngle { get; }
    public double[] StratigraphicCoordinate { get; }
    public ushort[] BedrockMaterialId { get; }
    public double[] GrainSize { get; }
    public double[] Precipitation { get; }
    public double[] Temperature { get; }

    public static TerrainRegionData FromContext(RegionScaleContext context) => new(context);

    /// <summary>按求解网格坐标（含 halo，范围 0 至 Size + 2·Halo - 1）读取高程、水面、水深与流量。</summary>
    internal (double Elevation, double WaterSurface, double WaterDepth, double Flow) HydrologyAtGrid(int gridX, int gridY)
    {
        var index = gridX + gridY * (Size + 2 * Halo);
        return (_gridElevation[index], _gridWaterSurface[index], _gridWaterDepth[index], _gridFlow[index]);
    }

    public RegionSample SampleLocal(int x, int y)
    {
        var index = x + y * Size;
        var left = Elevation[Math.Max(0, x - 1) + y * Size];
        var right = Elevation[Math.Min(Size - 1, x + 1) + y * Size];
        var down = Elevation[x + Math.Max(0, y - 1) * Size];
        var up = Elevation[x + Math.Min(Size - 1, y + 1) * Size];
        var slope = Math.Sqrt(Math.Pow(right - left, 2) + Math.Pow(up - down, 2)) * 0.5;
        return new RegionSample(Elevation[index], WaterSurface[index], WaterDepth[index], Flow[index], slope,
            Hardness[index], Solubility[index], TalusAngle[index], StratigraphicCoordinate[index],
            BedrockMaterialId[index], GrainSize[index], Precipitation[index], Temperature[index])
        {
            GlacierIceThicknessMeters = GlacierThickness[index],
            VolcanicThicknessMeters = VolcanicThickness[index],
            EvaporationMillimetersPerYear = Evaporation[index],
            Permeability = Permeability[index],
            WaterTableElevationMeters = WaterTable[index],
            InfiltrationMillimetersPerYear = Infiltration[index] * 1000.0,
            WindDepositMeters = WindDeposit[index],
            FractureDensity = FractureDensity[index],
            BurialTemperatureCelsius = BurialTemperature[index],
            ThermalMaturity = ThermalMaturity[index],
            CrustalRootThicknessMeters = CrustalRoot[index],
            IsostaticAdjustmentMeters = IsostaticAdjustment[index],
            SoilMoisture = SoilMoisture[index],
            SoilOrganicMatterKgPerSquareMeter = SoilOrganicMatter[index],
            SoilSalinityDecisiemensPerMeter = SoilSalinity[index],
            WeatheringIndex = WeatheringIndex[index],
            SoilDepthMeters = SoilDepthMeters[index],
            SandFraction = SandFraction[index],
            SiltFraction = SiltFraction[index],
            ClayFraction = ClayFraction[index],
            BulkDensityKgPerCubicMeter = BulkDensityKgPerCubicMeter[index],
            SoilPh = SoilPh[index],
            CationExchangeCapacityCmolPerKilogram = CationExchangeCapacityCmolPerKilogram[index],
            TotalNitrogenGramsPerKilogram = TotalNitrogenGramsPerKilogram[index],
            AvailablePhosphorusMilligramsPerKilogram = AvailablePhosphorusMilligramsPerKilogram[index],
            AvailablePotassiumMilligramsPerKilogram = AvailablePotassiumMilligramsPerKilogram[index],
            WiltingPoint = WiltingPoint[index],
            FieldCapacity = FieldCapacity[index],
            SaturationMoisture = SaturationMoisture[index],
            WaterTableDepthMeters = WaterTableDepthMeters[index],
            DrainageIndex = DrainageIndex[index],
            NearSurfaceTemperatureCelsius = NearSurfaceTemperatureCelsius[index],
            GrowingDegreeDays = GrowingDegreeDays[index],
            FrostFreeDays = FrostFreeDays[index],
            MinimumTemperatureCelsius = MinimumTemperatureCelsius[index],
            SolarIllumination = SolarIllumination[index],
            WindSpeedMetersPerSecond = WindSpeedMetersPerSecond[index],
            WindExposure = WindExposure[index],
            SurfaceStability = SurfaceStability[index],
            SaltInputRate = SaltInputRate[index],
            SaltLeachingRate = SaltLeachingRate[index],
            SaltStorageChangeRate = SaltStorageChangeRate[index],
        };
    }

    private static double[] Copy(double[] source, RegionGrid grid)
    {
        var result = new double[grid.CoreSize * grid.CoreSize];
        for (var y = 0; y < grid.CoreSize; y++)
        for (var x = 0; x < grid.CoreSize; x++)
            result[x + y * grid.CoreSize] = source[grid.CoreIndex(x, y)];
        return result;
    }
}
