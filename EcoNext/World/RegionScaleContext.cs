namespace EcoNext;

public sealed class RegionGrid
{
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
    }

    public RegionCoordinate Coordinate { get; }
    public int CoreSize { get; }
    public int HaloSize { get; }
    public int Size { get; }
    public float[] BaseElevation { get; }
    public float[] Elevation { get; }
    public float[] Hardness { get; }
    public float[] Solubility { get; }
    public float[] TalusAngleDegrees { get; }
    public float[] StratigraphicCoordinate { get; }
    public ushort[] BedrockMaterialId { get; }
    public float[] SedimentGrainSize { get; }
    public float[] Precipitation { get; }
    public float[] Temperature { get; }
    /// <summary>年潜在蒸发量（mm/yr）。</summary>
    public float[] Evaporation { get; }
    public float[] WaterDepth { get; }
    public float[] WaterSurface { get; }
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

    public int Index(int x, int y)
    {
        if ((uint)x >= (uint)Size) throw new ArgumentOutOfRangeException(nameof(x));
        if ((uint)y >= (uint)Size) throw new ArgumentOutOfRangeException(nameof(y));
        return x + y * Size;
    }

    public int CoreIndex(int x, int y) => Index(x + HaloSize, y + HaloSize);

    public bool IsCore(int x, int y) =>
        x >= HaloSize && y >= HaloSize && x < HaloSize + CoreSize && y < HaloSize + CoreSize;

    public long GlobalSampleX(int x) => (long)Coordinate.X * CoreSize + x - HaloSize;
    public long GlobalSampleY(int y) => (long)Coordinate.Y * CoreSize + y - HaloSize;
}

public sealed record RegionMassBalance(
    double Eroded,
    double Deposited,
    double Exported,
    double Suspended,
    double BoundaryAdjustment,
    double Residual);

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

    public WorldScaleContext World { get; }
    public RegionCoordinate Coordinate { get; }
    public RegionGrid Grid { get; }
    public RegionBoundaryState Boundaries { get; }
    public RegionMassBalance MassBalance { get; set; } = new(0, 0, 0, 0, 0, 0);
    internal TerrainRegionData? Result { get; set; }
}
