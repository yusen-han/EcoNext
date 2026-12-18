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
        BaseElevation = new float[length];
        Elevation = new float[length];
        Hardness = new float[length];
        Solubility = new float[length];
        TalusAngleDegrees = new float[length];
        StratigraphicCoordinate = new float[length];
        BedrockMaterialId = new ushort[length];
        SedimentGrainSize = new float[length];
        Precipitation = new float[length];
        Temperature = new float[length];
        Evaporation = new float[length];
        WaterDepth = new float[length];
        WaterSurface = new float[length];
        Flow = new float[length];
        GlacierThickness = new float[length];
        GlacierMelt = new float[length];
        VolcanicThickness = new float[length];
        Permeability = new float[length];
        WaterTable = new float[length];
        Infiltration = new float[length];
        GroundwaterFlow = new float[length];
        WindDeposit = new float[length];
        FractureDensity = new float[length];
        IsostaticAdjustmentMeters = new float[length];
        CrustalRootMeters = new float[length];
        BurialTemperature = new float[length];
        ThermalMaturity = new float[length];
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
    public float[] BaseElevation { get; }
    /// <summary>获取当前地表高程（米）。</summary>
    public float[] Elevation { get; }
    /// <summary>获取岩石硬度。</summary>
    public float[] Hardness { get; }
    /// <summary>获取岩石溶解度。</summary>
    public float[] Solubility { get; }
    /// <summary>获取安息角（度）。</summary>
    public float[] TalusAngleDegrees { get; }
    /// <summary>获取连续地层坐标。</summary>
    public float[] StratigraphicCoordinate { get; }
    /// <summary>获取基岩材料 ID。</summary>
    public ushort[] BedrockMaterialId { get; }
    /// <summary>获取沉积物粒径（米）。</summary>
    public float[] SedimentGrainSize { get; }
    /// <summary>获取年降水量（mm/yr）。</summary>
    public float[] Precipitation { get; }
    /// <summary>获取气温（摄氏度）。</summary>
    public float[] Temperature { get; }
    /// <summary>年潜在蒸发量（mm/yr）。</summary>
    public float[] Evaporation { get; }
    /// <summary>获取地表水深（米）。</summary>
    public float[] WaterDepth { get; }
    /// <summary>获取水面高程（米）。</summary>
    public float[] WaterSurface { get; }
    /// <summary>获取地表径流强度。</summary>
    public float[] Flow { get; }
    /// <summary>冰川冰厚度（米），0 表示无冰川。</summary>
    public float[] GlacierThickness { get; }
    /// <summary>冰川年融水量（m/yr 水当量），作为下游径流补给。</summary>
    public float[] GlacierMelt { get; }
    /// <summary>火山机构/熔岩台地相对基底的新增高程（米），0 表示非火山岩区。</summary>
    public float[] VolcanicThickness { get; }
    /// <summary>渗透性（0..1），由岩性占比加权得到。</summary>
    public float[] Permeability { get; }
    /// <summary>地下水位高程（米）。</summary>
    public float[] WaterTable { get; }
    /// <summary>地下水年入渗补给量（m/yr，水当量）。</summary>
    public float[] Infiltration { get; }
    /// <summary>地下水比流量（m/yr，达西通量大小）。</summary>
    public float[] GroundwaterFlow { get; }
    /// <summary>风成沉积厚度（米），0 表示无风成沉积。</summary>
    public float[] WindDeposit { get; }
    /// <summary>断层与节理密度（0..1），影响侵蚀与岩溶各向异性。</summary>
    public float[] FractureDensity { get; }
    /// <summary>均衡调整量（米，向下为正的挠曲量）；零表示未做均衡补偿。</summary>
    public float[] IsostaticAdjustmentMeters { get; }
    /// <summary>地壳根厚度（米），由 Airy 均衡给出。</summary>
    public float[] CrustalRootMeters { get; }
    /// <summary>埋藏温度（摄氏度）。</summary>
    public float[] BurialTemperature { get; }
    /// <summary>热成熟度（0..1）。</summary>
    public float[] ThermalMaturity { get; }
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
    internal TerrainRegionData? Result { get; set; }
}
