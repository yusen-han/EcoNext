namespace EcoNext;

/// <summary>单次区块构建内由同一线程按列复用的中间量缓存，避免在相邻体素过程中重复计算列级与同层地质采样。</summary>
internal sealed class VoxelColumnScratch
{
    public double GeologyWorldZ = double.NaN;
    public GeologySample Geology;
    public bool SurfaceCoverComputed;
    public double SurfaceSnow;
    public double SurfaceWobble;
    public double SurfaceShore;
    public double SurfaceAridity;
    public double SurfaceExposed;
}

/// <summary>可由纯函数体素过程实现的逐采样扩展契约。</summary>
public interface IVoxelSampleProcess : ITerrainProcess
{
    /// <summary>根据当前位置、区域场和前序过程结果计算一个体素。</summary>
    VoxelCell Sample(VoxelSampleContext context, CancellationToken cancellationToken);
}

/// <summary>逐采样体素过程的位置、前序结果和共享列数据访问上下文。</summary>
public sealed class VoxelSampleContext
{
    private VoxelColumnData _column;
    private WorldPosition _cachedPosition;
    private bool _hasCachedPosition;

    internal VoxelSampleContext(WorldScaleContext world, RegionSampler sampler, MaterialPalette palette,
        ChunkCoordinate coordinate, int x, int y, int z, VoxelCell previousCell, VoxelColumnData column)
    {
        World = world;
        RegionSampler = sampler;
        Palette = palette;
        Coordinate = coordinate;
        X = x;
        Y = y;
        Z = z;
        PreviousCell = previousCell;
        _column = column;
        Scratch = new VoxelColumnScratch();
    }

    /// <summary>获取当前世界上下文。</summary>
    public WorldScaleContext World { get; }
    /// <summary>获取区域采样器。</summary>
    public RegionSampler RegionSampler { get; }
    /// <summary>获取材料调色板。</summary>
    public MaterialPalette Palette { get; }
    /// <summary>获取区块坐标。</summary>
    public ChunkCoordinate Coordinate { get; }
    /// <summary>获取相对区块核心的 X 采样坐标，halo 为 -1 或 N。</summary>
    public int X { get; private set; }
    /// <summary>获取相对区块核心的 Y 采样坐标，halo 为 -1 或 N。</summary>
    public int Y { get; private set; }
    /// <summary>获取相对区块核心的 Z 采样坐标，halo 为 -1 或 N。</summary>
    public int Z { get; private set; }
    /// <summary>获取当前体素中心的世界坐标。</summary>
    public WorldPosition Position
    {
        get
        {
            if (!_hasCachedPosition)
            {
                _cachedPosition = new WorldPosition(
                    _column.WorldX,
                    _column.WorldY,
                    World.Definition.GetWorldZ(Coordinate, Z));
                _hasCachedPosition = true;
            }

            return _cachedPosition;
        }
    }
    /// <summary>获取当前位置的区域场采样。</summary>
    public RegionSample Region => _column.Region;
    /// <summary>获取前序体素过程的输出。</summary>
    public VoxelCell PreviousCell { get; private set; }
    internal VoxelColumnData Column => _column;
    internal VoxelColumnScratch Scratch { get; }
    internal void SetPreviousCell(VoxelCell cell) => PreviousCell = cell;

    /// <summary>按列复用采样上下文时切换到新列与位置，并丢弃已缓存的世界坐标。</summary>
    internal void Reset(int x, int y, int z, VoxelCell previousCell, VoxelColumnData column)
    {
        X = x;
        Y = y;
        Z = z;
        PreviousCell = previousCell;
        _column = column;
        _hasCachedPosition = false;
    }

    /// <summary>取当前体素位置的地质采样，同一列同一层在相邻体素过程间复用。</summary>
    internal GeologySample SampleGeology()
    {
        var worldZ = Position.Z;
        var scratch = Scratch;
        if (scratch.GeologyWorldZ == worldZ) return scratch.Geology;
        var geologyContext = new GeologySampleContext(World.Definition, Position, _column.Macro)
        {
            Tectonics = _column.Tectonics,
            Climate = _column.Climate
        };
        var geology = World.Geology is Processes.LayeredGeologyModel layered
            ? layered.Sample(geologyContext, _column.GeologyColumn)
            : World.Geology.Sample(geologyContext);
        scratch.Geology = geology;
        scratch.GeologyWorldZ = worldZ;
        return geology;
    }
}

internal sealed class VoxelColumnData
{
    public VoxelColumnData(WorldScaleContext world, RegionSampler sampler, ChunkCoordinate coordinate, int x, int y)
    {
        var definition = world.Definition;
        var globalX = definition.GetGlobalSampleX(coordinate, x);
        var globalY = definition.GetGlobalSampleY(coordinate, y);
        var worldX = definition.GetWorldX(globalX);
        var worldY = definition.GetWorldY(globalY);
        WorldX = worldX;
        WorldY = worldY;
        Region = sampler.Sample(globalX, globalY);
        Macro = world.SampleMacro(worldX, worldY);
        Tectonics = world.SampleTectonics(worldX, worldY);
        GeologyColumn = world.Geology is Processes.LayeredGeologyModel
            ? Processes.LayeredGeologyModel.CreateColumnCache(world.Definition, worldX, worldY)
            : default;
        var surfaceTalusSlope = Math.Tan(Region.TalusAngleDegrees * Math.PI / 180);
        var exposed = Noise.SmoothStep(surfaceTalusSlope * 0.12, surfaceTalusSlope * 0.85, Region.Slope);
        var densityAmplitude = Processes.VoxelDensityProcess.DetailAmplitudeMeters *
                               world.Definition.Settings.SurfaceDetailStrength *
                               exposed * (0.5 + Region.RockHardness * 0.5);
        var iceThickness = Region.GlacierIceThicknessMeters;
        if (iceThickness > 0) densityAmplitude *= 0.3;
        DensityAmplitude = densityAmplitude;
        DensitySurfaceElevation = Region.ElevationMeters + iceThickness;
        Climate = new ClimateSample(Region.TemperatureCelsius, 101325, 0.5, default,
            Region.PrecipitationMillimetersPerYear, Region.EvaporationMillimetersPerYear, 0, 0);
        VolcanicBase = Region.ElevationMeters - Region.VolcanicThicknessMeters;
        Moisture = Noise.Clamp01(Region.PrecipitationMillimetersPerYear /
            Math.Max(300, 900 + Math.Max(0, Region.TemperatureCelsius) * 55));
        Deposition = Noise.SmoothStep(0.10, 0.02, Region.Slope) * Noise.SmoothStep(600.0, 1500.0, Region.Flow);
        var soilProduction = 4e-4 * (0.2 + 0.8 * Moisture) * (0.4 + 0.6 * Region.Permeability);
        var erosionRate = 1e-5 * Region.Slope * (1 + 0.5 * Math.Sqrt(Math.Max(0, Region.Flow) / 1e5));
        const double soilDecayK = 3.3;
        var soilDepth = Math.Min(8.0,
            Math.Log(1 + soilDecayK * soilProduction / Math.Max(1e-6, erosionRate)) / soilDecayK) +
            Deposition * 1.2 + Region.WindDepositMeters * 0.5;
        SoilDepth = Math.Max(soilDepth * (1 - Noise.SmoothStep(0.45, 1.9, Region.Slope)),
            Processes.VoxelMaterialProcess.MinimumSurfaceCoverMeters);
        RechargeFactor = Math.Clamp(0.2 + Region.PrecipitationMillimetersPerYear / 1200.0, 0.1, 1.6) *
            (0.5 + 0.5 * Region.Permeability);
    }

    public double WorldX { get; }
    public double WorldY { get; }
    public RegionSample Region { get; }
    public MacroTerrainSample Macro { get; }
    public TectonicSample Tectonics { get; }
    public ClimateSample Climate { get; }
    public double VolcanicBase { get; }
    public double Moisture { get; }
    public double Deposition { get; }
    public double SoilDepth { get; }
    public double RechargeFactor { get; }
    public double DensityAmplitude { get; }
    public double DensitySurfaceElevation { get; }
    public Processes.LayeredGeologyModel.ColumnCache GeologyColumn { get; }
}
