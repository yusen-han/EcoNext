namespace EcoNext;

/// <summary>固定模拟区的二维高度、地质、水文与材料网格。</summary>
public sealed class RegionGrid
{
    /// <summary>创建包含核心区及四周 halo 的模拟区网格。</summary>
    public RegionGrid(RegionCoordinate coordinate, int coreSize, int haloSize)
    {
        if (coreSize < 1) throw new ArgumentOutOfRangeException(nameof(coreSize));
        if (haloSize < 1) throw new ArgumentOutOfRangeException(nameof(haloSize));
        Coordinate = coordinate;
        CoreSize = coreSize;
        HaloSize = haloSize;
        Size = checked(coreSize + 2 * haloSize);
        var length = checked(Size * Size);
        BaseElevation = new double[length];
        Elevation = new double[length];
        Hardness = new double[length];
        Solubility = new double[length];
        TalusAngleDegrees = new double[length];
        StratigraphicCoordinate = new double[length];
        BedrockMaterialId = new ushort[length];
        SedimentGrainSize = new double[length];
        Precipitation = new double[length];
        Temperature = new double[length];
        Evaporation = new double[length];
        WaterDepth = new double[length];
        WaterSurface = new double[length];
        Flow = new double[length];
        GlacierThickness = new double[length];
        GlacierMelt = new double[length];
        VolcanicThickness = new double[length];
        Permeability = new double[length];
        WaterTable = new double[length];
        Infiltration = new double[length];
        GroundwaterFlow = new double[length];
        WindDeposit = new double[length];
        FractureDensity = new double[length];
        IsostaticAdjustmentMeters = new double[length];
        CrustalRootMeters = new double[length];
        BurialTemperature = new double[length];
        ThermalMaturity = new double[length];
        SoilMoisture = new double[length];
        SoilOrganicMatter = new double[length];
        SoilSalinity = new double[length];
        WeatheringIndex = new double[length];
        SoilDepthMeters = new double[length];
        SandFraction = new double[length];
        SiltFraction = new double[length];
        ClayFraction = new double[length];
        BulkDensityKgPerCubicMeter = new double[length];
        SoilPh = new double[length];
        CationExchangeCapacityCmolPerKilogram = new double[length];
        TotalNitrogenGramsPerKilogram = new double[length];
        AvailablePhosphorusMilligramsPerKilogram = new double[length];
        AvailablePotassiumMilligramsPerKilogram = new double[length];
        WiltingPoint = new double[length];
        FieldCapacity = new double[length];
        SaturationMoisture = new double[length];
        WaterTableDepthMeters = new double[length];
        DrainageIndex = new double[length];
        NearSurfaceTemperatureCelsius = new double[length];
        GrowingDegreeDays = new double[length];
        FrostFreeDays = new double[length];
        MinimumTemperatureCelsius = new double[length];
        SolarIllumination = new double[length];
        WindSpeedMetersPerSecond = new double[length];
        WindExposure = new double[length];
        SurfaceStability = new double[length];
        SaltInputRate = new double[length];
        SaltLeachingRate = new double[length];
        SaltStorageChangeRate = new double[length];
    }

    /// <summary>获取模拟区坐标。</summary>
    public RegionCoordinate Coordinate { get; }
    /// <summary>获取核心区每轴采样数。</summary>
    public int CoreSize { get; }
    /// <summary>获取每侧 halo 采样数。</summary>
    public int HaloSize { get; }
    /// <summary>获取包含 halo 的网格每轴采样数。</summary>
    public int Size { get; }
    /// <summary>获取区域演化前的基准高程（米）。</summary>
    public double[] BaseElevation { get; }
    /// <summary>获取当前地表高程（米）。</summary>
    public double[] Elevation { get; }
    /// <summary>获取岩石硬度。</summary>
    public double[] Hardness { get; }
    /// <summary>获取岩石溶解度。</summary>
    public double[] Solubility { get; }
    /// <summary>获取安息角（度）。</summary>
    public double[] TalusAngleDegrees { get; }
    /// <summary>获取连续地层坐标。</summary>
    public double[] StratigraphicCoordinate { get; }
    /// <summary>获取基岩材料 ID。</summary>
    public ushort[] BedrockMaterialId { get; }
    /// <summary>获取沉积物粒径（米）。</summary>
    public double[] SedimentGrainSize { get; }
    /// <summary>获取年降水量（mm/yr）。</summary>
    public double[] Precipitation { get; }
    /// <summary>获取气温（摄氏度）。</summary>
    public double[] Temperature { get; }
    /// <summary>年潜在蒸发量（mm/yr）。</summary>
    public double[] Evaporation { get; }
    /// <summary>获取地表水深（米）。</summary>
    public double[] WaterDepth { get; }
    /// <summary>获取水面高程（米）。</summary>
    public double[] WaterSurface { get; }
    /// <summary>获取地表径流强度。</summary>
    public double[] Flow { get; }
    /// <summary>冰川冰厚度（米），0 表示无冰川。</summary>
    public double[] GlacierThickness { get; }
    /// <summary>冰川年融水量（m/yr 水当量），作为下游径流补给。</summary>
    public double[] GlacierMelt { get; }
    /// <summary>火山机构/熔岩台地相对基底的新增高程（米），0 表示非火山岩区。</summary>
    public double[] VolcanicThickness { get; }
    /// <summary>渗透性（0..1），由岩性占比加权得到。</summary>
    public double[] Permeability { get; }
    /// <summary>地下水位高程（米）。</summary>
    public double[] WaterTable { get; }
    /// <summary>地下水年入渗补给量（m/yr，水当量）。</summary>
    public double[] Infiltration { get; }
    /// <summary>地下水比流量（m/yr，达西通量大小）。</summary>
    public double[] GroundwaterFlow { get; }
    /// <summary>风成沉积厚度（米），0 表示无风成沉积。</summary>
    public double[] WindDeposit { get; }
    /// <summary>断层与节理密度（0..1），影响侵蚀与岩溶各向异性。</summary>
    public double[] FractureDensity { get; }
    /// <summary>均衡调整量（米，向下为正的挠曲量）；零表示未做均衡补偿。</summary>
    public double[] IsostaticAdjustmentMeters { get; }
    /// <summary>地壳根厚度（米），由 Airy 均衡给出。</summary>
    public double[] CrustalRootMeters { get; }
    /// <summary>埋藏温度（摄氏度）。</summary>
    public double[] BurialTemperature { get; }
    /// <summary>热成熟度（0..1）。</summary>
    public double[] ThermalMaturity { get; }
    /// <summary>岩浆过程累计供给量（m³）。</summary>
    public double MagmaSuppliedCubicMeters { get; set; }
    /// <summary>岩浆过程累计喷发量（m³）。</summary>
    public double MagmaEruptedCubicMeters { get; set; }
    /// <summary>喷发结束时仍储存于岩浆房中的岩浆量（m³）。</summary>
    public double MagmaStoredCubicMeters { get; set; }
    /// <summary>在模拟区内堆积的喷发产物总量（m³）。</summary>
    public double MagmaDepositedCubicMeters { get; set; }
    /// <summary>输出模拟区（核心区外）的喷发产物量（m³）。</summary>
    public double MagmaExportedCubicMeters { get; set; }
    /// <summary>破火山口塌陷体积（m³）。</summary>
    public double CalderaCollapseCubicMeters { get; set; }
    /// <summary>土壤体积含水量（0..1）。</summary>
    public double[] SoilMoisture { get; }
    /// <summary>土壤有机质面密度（kg/m²）。</summary>
    public double[] SoilOrganicMatter { get; }
    /// <summary>土壤盐分（dS/m）。</summary>
    public double[] SoilSalinity { get; }
    /// <summary>化学风化强度指数（0..1）。</summary>
    public double[] WeatheringIndex { get; }
    /// <summary>环境因子场：SoilDepthMeters。</summary>
    public double[] SoilDepthMeters { get; }
    /// <summary>环境因子场：SandFraction。</summary>
    public double[] SandFraction { get; }
    /// <summary>环境因子场：SiltFraction。</summary>
    public double[] SiltFraction { get; }
    /// <summary>环境因子场：ClayFraction。</summary>
    public double[] ClayFraction { get; }
    /// <summary>环境因子场：BulkDensityKgPerCubicMeter。</summary>
    public double[] BulkDensityKgPerCubicMeter { get; }
    /// <summary>环境因子场：SoilPh。</summary>
    public double[] SoilPh { get; }
    /// <summary>环境因子场：CationExchangeCapacityCmolPerKilogram。</summary>
    public double[] CationExchangeCapacityCmolPerKilogram { get; }
    /// <summary>环境因子场：TotalNitrogenGramsPerKilogram。</summary>
    public double[] TotalNitrogenGramsPerKilogram { get; }
    /// <summary>环境因子场：AvailablePhosphorusMilligramsPerKilogram。</summary>
    public double[] AvailablePhosphorusMilligramsPerKilogram { get; }
    /// <summary>环境因子场：AvailablePotassiumMilligramsPerKilogram。</summary>
    public double[] AvailablePotassiumMilligramsPerKilogram { get; }
    /// <summary>环境因子场：WiltingPoint。</summary>
    public double[] WiltingPoint { get; }
    /// <summary>环境因子场：FieldCapacity。</summary>
    public double[] FieldCapacity { get; }
    /// <summary>环境因子场：SaturationMoisture。</summary>
    public double[] SaturationMoisture { get; }
    /// <summary>环境因子场：WaterTableDepthMeters。</summary>
    public double[] WaterTableDepthMeters { get; }
    /// <summary>环境因子场：DrainageIndex。</summary>
    public double[] DrainageIndex { get; }
    /// <summary>环境因子场：NearSurfaceTemperatureCelsius。</summary>
    public double[] NearSurfaceTemperatureCelsius { get; }
    /// <summary>环境因子场：GrowingDegreeDays。</summary>
    public double[] GrowingDegreeDays { get; }
    /// <summary>环境因子场：FrostFreeDays。</summary>
    public double[] FrostFreeDays { get; }
    /// <summary>环境因子场：MinimumTemperatureCelsius。</summary>
    public double[] MinimumTemperatureCelsius { get; }
    /// <summary>环境因子场：SolarIllumination。</summary>
    public double[] SolarIllumination { get; }
    /// <summary>环境因子场：WindSpeedMetersPerSecond。</summary>
    public double[] WindSpeedMetersPerSecond { get; }
    /// <summary>环境因子场：WindExposure。</summary>
    public double[] WindExposure { get; }
    /// <summary>环境因子场：SurfaceStability。</summary>
    public double[] SurfaceStability { get; }
    /// <summary>环境因子场：SaltInputRate。</summary>
    public double[] SaltInputRate { get; }
    /// <summary>环境因子场：SaltLeachingRate。</summary>
    public double[] SaltLeachingRate { get; }
    /// <summary>环境因子场：SaltStorageChangeRate。</summary>
    public double[] SaltStorageChangeRate { get; }
    /// <summary>滑坡/泥石流侵蚀体积（m³，核心区）。</summary>
    public double LandslideErodedCubicMeters { get; set; }
    /// <summary>滑坡/泥石流堆积体积（m³，核心区）。</summary>
    public double LandslideDepositedCubicMeters { get; set; }
    /// <summary>沿岸输沙侵蚀体积（m³，核心区）。</summary>
    public double CoastalErodedCubicMeters { get; set; }
    /// <summary>沿岸输沙沉积体积（m³，核心区）。</summary>
    public double CoastalDepositedCubicMeters { get; set; }
    /// <summary>沿岸输沙输出核心区体积（m³）。</summary>
    public double CoastalExportedCubicMeters { get; set; }
    /// <summary>冰川累积体积（m³ 冰当量，核心区）。</summary>
    public double GlacierAccumulationCubicMeters { get; set; }
    /// <summary>冰川消融体积（m³ 冰当量，核心区）。</summary>
    public double GlacierAblationCubicMeters { get; set; }
    /// <summary>冰川崩解入海体积（m³ 冰当量）。</summary>
    public double GlacierCalvedCubicMeters { get; set; }
    /// <summary>期末冰川冰体积（m³ 冰当量，全模拟网格）。</summary>
    public double GlacierIceVolumeCubicMeters { get; set; }
    /// <summary>沙尘起沙量（kg，核心区）。</summary>
    public double DustEmittedKilograms { get; set; }
    /// <summary>沙尘沉降量（kg，核心区）。</summary>
    public double DustDepositedKilograms { get; set; }
    /// <summary>年降水总体积（m³/yr，核心区）。</summary>
    public double HydrologyPrecipitationCubicMetersPerYear { get; set; }
    /// <summary>年实际蒸散发总体积（m³/yr，核心区，含湖面蒸发）。</summary>
    public double HydrologyEvaporationCubicMetersPerYear { get; set; }
    /// <summary>年入渗补给总体积（m³/yr，核心区）。</summary>
    public double HydrologyInfiltrationCubicMetersPerYear { get; set; }
    /// <summary>年流出模拟区（含河道与地下）总体积（m³/yr）。</summary>
    public double HydrologyOutflowCubicMetersPerYear { get; set; }
    /// <summary>年湖泊蓄水变化总体积（m³/yr，核心区，正为蓄水增加）。</summary>
    public double HydrologyStorageChangeCubicMetersPerYear { get; set; }
    /// <summary>年融雪径流总体积（m³/yr，核心区）。</summary>
    public double HydrologyMeltCubicMetersPerYear { get; set; }
    /// <summary>年邻区边界入流总体积（m³/yr）。</summary>
    public double HydrologyBoundaryInflowCubicMetersPerYear { get; set; }
    /// <summary>河曲迁移外岸侵蚀体积（m³，核心区）。</summary>
    public double MeanderErodedCubicMeters { get; set; }
    /// <summary>河曲迁移内岸点坝沉积体积（m³，核心区）。</summary>
    public double MeanderDepositedCubicMeters { get; set; }
    /// <summary>截弯取直次数（区域网格简化实现，中心线模拟器给出完整物理统计）。</summary>
    public int MeanderCutoffCount { get; set; }

    /// <summary>取得含 halo 网格坐标的连续数组索引。</summary>
    public int Index(int x, int y)
    {
        if ((uint)x >= (uint)Size) throw new ArgumentOutOfRangeException(nameof(x));
        if ((uint)y >= (uint)Size) throw new ArgumentOutOfRangeException(nameof(y));
        return x + y * Size;
    }

    /// <summary>取得核心网格坐标的连续数组索引。</summary>
    public int CoreIndex(int x, int y) => Index(x + HaloSize, y + HaloSize);

    /// <summary>判断含 halo 网格坐标是否位于核心区。</summary>
    public bool IsCore(int x, int y) =>
        x >= HaloSize && y >= HaloSize && x < HaloSize + CoreSize && y < HaloSize + CoreSize;

    /// <summary>将网格 X 坐标换算为全局采样坐标。</summary>
    public long GlobalSampleX(int x) => (long)Coordinate.X * CoreSize + x - HaloSize;
    /// <summary>将网格 Y 坐标换算为全局采样坐标。</summary>
    public long GlobalSampleY(int y) => (long)Coordinate.Y * CoreSize + y - HaloSize;
}

/// <summary>区域水力侵蚀与沉积的体积质量收支。</summary>
/// <param name="Eroded">侵蚀体积。</param>
/// <param name="Deposited">沉积体积。</param>
/// <param name="Exported">输出模拟区的沉积物体积。</param>
/// <param name="Suspended">以悬移质输出的体积。</param>
/// <param name="BoundaryAdjustment">区域边界混合产生的高程调整量之和。</param>
/// <param name="Residual">收支残差。</param>
public sealed record RegionMassBalance(
    double Eroded,
    double Deposited,
    double Exported,
    double Suspended,
    double BoundaryAdjustment,
    double Residual);

/// <summary>区域级过程共享的世界、网格、边界与质量收支上下文。</summary>
public sealed class RegionScaleContext
{
    internal RegionScaleContext(
        WorldScaleContext world,
        RegionCoordinate coordinate,
        RegionGrid grid,
        RegionBoundaryState boundaries)
    {
        World = world;
        Coordinate = coordinate;
        Grid = grid;
        Boundaries = boundaries;
    }

    /// <summary>获取当前世界上下文。</summary>
    public WorldScaleContext World { get; }
    /// <summary>获取当前模拟区坐标。</summary>
    public RegionCoordinate Coordinate { get; }
    /// <summary>获取可写模拟区网格。</summary>
    public RegionGrid Grid { get; }
    /// <summary>获取四边共享边界状态。</summary>
    public RegionBoundaryState Boundaries { get; }
    /// <summary>获取或设置区域质量收支。</summary>
    public RegionMassBalance MassBalance { get; set; } = new(0, 0, 0, 0, 0, 0);
    /// <summary>当前耦合闭环轮次（从 0 开始）。</summary>
    public int CouplingRound { get; internal set; }
    /// <summary>耦合闭环总轮数。</summary>
    public int CouplingRounds { get; internal set; } = 1;
    internal TerrainRegionData? Result { get; set; }
}
