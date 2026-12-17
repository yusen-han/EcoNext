# EcoNext 公共 API 参考

命名空间：`EcoNext`（模型/过程实现在 `EcoNext.Processes`，内部工具在 `EcoNext` 内部可见）。查看器命名空间 `EcoNext.Viewer`。

## 1. 创建世界

```csharp
public static TerrainWorld Create(
    WorldSettings settings,
    TerrainPipeline? pipeline = null,
    IChunkStore? chunkStore = null,
    IWorldStateStore? worldStateStore = null);
```

`TerrainWorld` 实现 `IDisposable`。`using var world = ...` 会在释放时取消所有后台构建任务。

### WorldSettings

| 属性 | 类型 | 默认值 | 说明 |
| --- | --- | --- | --- |
| `Seed` | `int` | `5` | 世界种子 |
| `ChunkSize` | `int` | `64` | 区块核心边长（4..1024） |
| `RegionSizeInChunks` | `int` | `4` | 模拟区边长（区块数，1..32） |
| `RegionHaloSize` | `int` | `24` | 区域网格 halo（2..128） |
| `HorizontalVoxelSizeMeters` | `double` | `16` | 水平体素尺寸 |
| `VerticalVoxelSizeMeters` | `double` | `16` | 垂直体素尺寸 |
| `MinimumElevationMeters` | `double` | `-2048` | 垂直范围下限 |
| `MaximumElevationMeters` | `double` | `4096` | 垂直范围上限 |
| `SeaLevelMeters` | `double` | `0` | 海平面 |
| `ErosionIterations` | `int` | `12` | 保留的水力侵蚀迭代配置（0..1000） |
| `MassWastingIterations` | `int` | `4` | 保留的滑塌迭代配置（0..100） |
| `DropletLifetime` | `int` | `32` | 保留的雨滴寿命配置（1..512） |
| `CaveStrength` | `double` | `0.65` | 岩溶强度系数（0..1，0 关闭岩溶） |
| `SurfaceDetailStrength` | `double` | `0.5` | 体素表面细节强度（0..1） |
| `PrevailingWind` | `Vector2` | `(0.8, 0.6)` 归一化 | 盛行风方向 |
| `BasePrecipitationMillimeters` | `double` | `1000` | 基准年降水量 |
| `GeologicalTimeYears` | `double` | `1_000_000` | 地质演化时间（0..1e9） |
| `MaxConcurrentChunks` | `int` | `CPU/2` | 并行流式生成最大并发（1..256） |

`Validate()` 会检查以上全部约束，并校验 `ChunkSize*RegionSizeInChunks + 2*RegionHaloSize` 与 `(ChunkSize+2)³` 不发生溢出。`TerrainWorld.Create` 自动调用 `Validate()`。

### WorldDefinition

- `Settings`：原始 `WorldSettings`。
- `ConfigurationFingerprint`：`配置 SHA-256 : 管线 SHA-256`，用作缓存键。
- `RegionSize`：`ChunkSize * RegionSizeInChunks`。
- `VerticalChunkCount`：`ceil((Max − Min) / (ChunkSize * VerticalVoxelSize))`，默认 `ceil(6144/2048) = 3`。
- `GetGlobalSampleX/Y(chunk, local)`、`GetWorldX/Y(globalSample)`、`GetWorldZ(chunk, localZ)`、`ValidateChunkCoordinate(coord)`。

## 2. 生成与采样

### TerrainWorld 成员

| 成员 | 说明 |
| --- | --- |
| `Definition` | `WorldDefinition` |
| `Sampler` | `RegionSampler`，按全局采样坐标读取区域结果 |
| `GenerateChunkAsync(ChunkCoordinate, CancellationToken)` | 生成或取得一个区块 |
| `StreamChunksAsync(IEnumerable<ChunkCoordinate>, CancellationToken)` | 并行流式生成，完成顺序输出，重复坐标只输出一次 |
| `ClearVolatileCaches()` | 清空区块/模拟区缓存与区块存储，保留世界定义 |
| `SampleMacroTerrain(x, y)` | `MacroTerrainSample` |
| `SampleTectonics(x, y)` | `TectonicSample` |
| `SampleClimate(x, y)` | `ClimateSample`（按宏观初始高程） |
| `SampleAtmosphere(x, y, elevation = 0)` | `AtmosphereSample?` |
| `SampleOceanCurrent(x, y, time = 0)` | `OceanCurrentSample?` |

### RegionSampler

- `RegionSample Sample(long globalSampleX, long globalSampleY)`：整数格点采样，`Slope` 为无量纲坡度。
- `RegionSample Sample(double globalSampleX, double globalSampleY)`：双线性插值采样。

### RegionSample 字段

`ElevationMeters`、`WaterSurfaceElevationMeters`、`WaterDepthMeters`、`Flow`、`Slope`、`RockHardness`、`RockSolubility`、`TalusAngleDegrees`、`StratigraphicCoordinate`、`BedrockMaterialId`、`SedimentGrainSizeMeters`、`PrecipitationMillimetersPerYear`、`TemperatureCelsius`；以及 init 属性 `GlacierIceThicknessMeters`、`VolcanicThicknessMeters`、`EvaporationMillimetersPerYear`、`Permeability`、`WaterTableElevationMeters`、`InfiltrationMillimetersPerYear`（mm/yr 水当量）、`WindDepositMeters`。

## 3. 体素数据

### 坐标类型

- `WorldPosition(double X, double Y, double Z)`
- `ChunkCoordinate(int X, int Y, int Z)`：水平任意整数，`Z ∈ [0, VerticalChunkCount−1]`
- `RegionCoordinate(int X, int Y)`

### VoxelChunk

| 成员 | 说明 |
| --- | --- |
| `Coordinate` | 区块坐标 |
| `WorldFingerprint` | 世界指纹 |
| `CoreSize` / `HaloSize` / `StorageSize` | 64 / 1 / 66 |
| `Origin` | 核心 `(0,0,0)` 体素中心的世界坐标 |
| `HorizontalVoxelSizeMeters` / `VerticalVoxelSizeMeters` | 体素尺寸 |
| `Palette` | `MaterialPalette` |
| `StorageDensities` / `StorageMaterialIds` | 含 halo 的只读存储（`ReadOnlyMemory<T>`） |
| `Core` | 惰性提取的 `VoxelVolume`（仅核心区） |
| `GetCell(x, y, z)` / `GetDensity` / `GetMaterialId` | 接受 `-1..CoreSize` 的 halo 坐标 |
| `GetSamplePosition(x, y, z)` | 相对核心原点的世界坐标 |

### VoxelVolume / VoxelCell

- `VoxelVolume`：`SizeX/Y/Z`、`Origin`、体素尺寸、`Palette`、`Densities`、`MaterialIds`、`GetCell/GetDensity/GetMaterialId`（仅核心坐标 `0..Size−1`）。
- `VoxelCell(float Density, ushort MaterialId)`。

### 材料表 `VoxelMaterials` / `MaterialPalette`

| ID | 常量 | 名称 | 硬度 | 溶解度 | 安息角(°) | 流体/空气 |
| --- | --- | --- | --- | --- | --- | --- |
| 0 | `Air` | Air | 0 | 0 | 0 | 空气 |
| 1 | `Granite` | Granite | 0.92 | 0.01 | 42 | |
| 2 | `Basalt` | Basalt | 0.86 | 0.02 | 40 | |
| 3 | `Sandstone` | Sandstone | 0.48 | 0.08 | 34 | |
| 4 | `Limestone` | Limestone | 0.58 | 0.90 | 38 | |
| 5 | `Shale` | Shale | 0.35 | 0.04 | 29 | |
| 6 | `Soil` | Soil | 0.12 | 0.03 | 30 | |
| 7 | `Sand` | Sand | 0.08 | 0 | 32 | |
| 8 | `Gravel` | Gravel | 0.20 | 0.02 | 36 | |
| 9 | `Snow` | Snow | 0.04 | 0 | 28 | |
| 10 | `Ice` | Ice | 0.30 | 0 | 36 | |
| 11 | `FreshWater` | Fresh water | 0 | 0 | 0 | 流体 |
| 12 | `SaltWater` | Salt water | 0 | 0 | 0 | 流体 |
| 13 | `Clay` | Clay | 0.10 | 0.02 | 24 | |
| 14 | `GrassSod` | Grass sod | 0.14 | 0.03 | 31 | |
| 15 | `Andesite` | Andesite | 0.80 | 0.03 | 39 | |
| 16 | `Tuff` | Tuff | 0.30 | 0.05 | 32 | |
| 17 | `Marble` | Marble | 0.62 | 0.82 | 39 | |
| 18 | `Gneiss` | Gneiss | 0.88 | 0.01 | 41 | |

`MaterialPalette.Default` 提供上表全部 19 种材料；自定义调色板必须包含 ID 0 的空气，ID 不得重复，名称不得为空。`Get(id)` 未知 ID 抛出 `ArgumentOutOfRangeException`。

岩性物性表（`Lithology.cs`，用于岩性分型加权与过程参数）：每种岩石另有粒径（m）与渗透性（0..1），例如花岗岩 `(0.03, 0.05)`、玄武岩 `(0.025, 0.16)`、安山岩 `(0.02, 0.12)`、凝灰岩 `(0.006, 0.42)`、砂岩 `(0.008, 0.55)`、石灰岩 `(0.004, 0.50)`、页岩 `(0.0008, 0.08)`、大理岩 `(0.02, 0.14)`、片麻岩 `(0.025, 0.04)`。

## 4. 采样结构

- `MacroTerrainSample(CrustalThicknessMeters, OceanicCrustFraction, UpliftRateMetersPerYear, SubsidenceRateMetersPerYear, BaseLevelMeters, ReliefPotential, SedimentSupply, InitialElevationMeters)`
- `TectonicSample(PlateId, BoundaryKind, BoundaryDistanceMeters, ConvergenceRate, ShearRate, OceanicCrustFraction, CrustalThicknessMeters, UpliftRateMetersPerYear, SubsidenceRateMetersPerYear, VolcanicActivity, SeismicActivity)`，`PlateBoundaryKind ∈ { Interior, Divergent, Convergent, Transform }`
- `AtmosphereSample(TemperatureCelsius, PressurePascals, RelativeHumidity, WindMetersPerSecond)`
- `ClimateSample(TemperatureCelsius, PressurePascals, RelativeHumidity, WindMetersPerSecond, PrecipitationMillimetersPerYear, EvaporationMillimetersPerYear, SnowAccumulationMillimetersPerYear, SnowMeltMillimetersPerYear)`
- `OceanCurrentSample(CurrentMetersPerSecond, TemperatureCelsius, Salinity)`
- `GroundwaterSample(WaterTableElevationMeters, Saturation, FlowMetersPerYear)`
- `GeologySample(Hardness, Solubility, TalusAngleDegrees, StratigraphicCoordinate, BedrockMaterialId, SedimentGrainSizeMeters)`，init 属性 `Lithology`、`LithologyMix`、`Permeability`
- `LithologyMix(Granite, Basalt, Andesite, Tuff, Sandstone, Limestone, Shale, Marble, Gneiss)`：`Get(materialId)`、`Total`、`DominantMaterialId()`
- 上下文：`GeologySampleContext(Definition, Position, MacroTerrain){ Tectonics, Climate }`、`ClimateSampleContext(Definition, Position, Time, OceanicCrustFraction, UpwindSlope, UpwindOceanicFraction){ Ocean, Atmosphere }`、`GroundwaterSampleContext(Definition, Position, SurfaceElevationMeters, RockSolubility, PrecipitationMillimetersPerYear)`
- 边界：`BoundaryFlux(WaterFlow, SedimentFlow, WaterSurfaceElevationMeters, DirectionX, DirectionY)`、`RegionBoundaryState(Coordinate, West, East, South, North)`、`RegionMassBalance(Eroded, Deposited, Exported, Suspended, BoundaryAdjustment, Residual)`

## 5. 过程契约

| 契约 | 层级 | 默认实现 | Id / Version |
| --- | --- | --- | --- |
| `IMacroTerrainModel` | 世界 | `ContinuousMacroTerrainModel` | `terrain.macro.continuous` v4 |
| `ITectonicModel` + `ITectonicProcess` | 世界 | `PlateTectonicsModel` | `terrain.tectonic.plates` v1 |
| `IGeologyModel` | 世界 | `LayeredGeologyModel` | `terrain.geology.layered` v3 |
| `IAtmosphereModel` | 世界 | `AnalyticAtmosphereModel` | `terrain.atmosphere.analytic` v2 |
| `IOceanCirculationModel` | 世界 | `AnalyticOceanCirculationModel` | `terrain.ocean.analytic` v2 |
| `IClimateModel` | 世界 | `AnalyticClimateModel` | `terrain.climate.analytic` v4 |
| `IGroundwaterModel` | 世界 | `AnalyticGroundwaterModel` | `terrain.groundwater.analytic` v1 |
| `IVolcanicProcess` | 区域 | `VolcanicProcess` | `terrain.volcanic.arcs` v2 |
| `IRegionScaleProcess`（初始化） | 区域 | `RegionInitializationProcess` | `terrain.region.initialize` v1 |
| `IFluvialErosionProcess` + `ISedimentTransportProcess` | 区域 | `FluvialErosionProcess` | `terrain.erosion.fluvial` v4 |
| `IMassWastingProcess` | 区域 | `MassWastingProcess` | `terrain.erosion.mass_wasting` v2 |
| `ICoastalProcess` | 区域 | `CoastalErosionProcess` | `terrain.coastal.marine` v3 |
| `IGlacialProcess` | 区域 | `GlacialErosionProcess` | `terrain.glacial.ice` v2 |
| `IAeolianProcess` | 区域 | `AeolianErosionProcess` | `terrain.erosion.aeolian` v2 |
| `IGroundwaterModel` 区域过程 | 区域 | `GroundwaterProcess` | `terrain.groundwater.recharge` v2 |
| `ISurfaceHydrologyModel` | 区域 | `SurfaceHydrologyProcess` | `terrain.hydrology.surface` v6 |
| `IVoxelScaleProcess`（密度） | 体素 | `VoxelDensityProcess` | `terrain.voxel.density` v2 |
| `ISoilFormationProcess`（材料） | 体素 | `VoxelMaterialProcess` | `terrain.voxel.material` v6 |
| `IChemicalWeatheringProcess` | 体素 | `KarstChemicalWeatheringProcess` | `terrain.voxel.karst` v2 |

所有过程实现 `ITerrainProcess`：

```csharp
public interface ITerrainProcess
{
    string Id { get; }
    int Version { get; }
    IReadOnlyList<string> Dependencies { get; }
    IReadOnlyList<string> ProvidedFields { get; }
    TerrainProcessCapabilities Capabilities { get; }
}
```

`TerrainProcessCapabilities`：`IsImplemented`（默认 true）、`SupportsSeasons`、`SupportsWeather`、`SupportsOceanCoupling`、`RequiresNonLocalDrainage`。

层级执行接口：`IWorldScaleProcess.Execute(WorldScaleContext, CancellationToken)`、`IRegionScaleProcess.Execute(RegionScaleContext, CancellationToken)`、`IVoxelScaleProcess.Execute(VoxelBuildContext, CancellationToken)`。

## 6. 管线构建

```csharp
var pipeline = TerrainPipelineBuilder.CreateDefault()
    .UseClimateModel(customClimate)
    .UseTectonicModel(customTectonics)          // 传 null 可移除板块模型
    .UseMaterialPalette(customPalette)
    .AddRegionScaleProcess(new MyProcess())
    .ReplaceRegionProcess("terrain.erosion.aeolian", new MyAeolian())
    .RemoveProcess("terrain.voxel.karst")
    .Build();
```

- 模型设置方法：`UseMacroTerrainModel`、`UseTectonicModel`、`UseGeologyModel`、`UseClimateModel`、`UseAtmosphereModel`、`UseOceanCirculationModel`、`UseGroundwaterModel`、`UseMaterialPalette`。
- 过程管理：`AddWorldScaleProcess`、`AddRegionScaleProcess`、`AddVoxelScaleProcess`、`ReplaceRegionProcess(id, process)`、`ReplaceVoxelProcess(id, process)`、`RemoveProcess(id)`。
- `Build()` 校验重复 ID、字段冲突、缺失依赖与循环依赖；错误以 `InvalidOperationException`/`ArgumentException` 抛出。
- `TerrainPipeline` 属性：各模型引用、`MaterialPalette`、`WorldScaleProcesses`、`RegionScaleProcesses`、`VoxelScaleProcesses`、`Contracts`、`Fingerprint`。

### 自定义过程示例

```csharp
public sealed class RidgeBoostProcess : IRegionScaleProcess
{
    public string Id => "custom.region.ridge_boost";
    public int Version => 1;
    public IReadOnlyList<string> Dependencies => ["terrain.region.initialize"];
    public IReadOnlyList<string> ProvidedFields => ["custom.ridge_boost"];

    public void Execute(RegionScaleContext context, CancellationToken cancellationToken)
    {
        var grid = context.Grid;
        for (var y = 0; y < grid.Size; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var x = 0; x < grid.Size; x++)
            {
                var i = grid.Index(x, y);
                grid.Elevation[i] += 10f;
            }
        }
    }
}
```

自定义体素过程可直接读写 `context.Densities`/`context.MaterialIds`（`Span`），材料 ID 必须存在于调色板，密度必须有限，否则区块构建抛异常。

## 7. 存储接口

```csharp
public interface IChunkStore
{
    bool TryGet(string worldFingerprint, ChunkCoordinate coordinate, out VoxelChunk? chunk);
    void Store(string worldFingerprint, VoxelChunk chunk);
    bool Remove(string worldFingerprint, ChunkCoordinate coordinate);
    void Clear(string worldFingerprint);
}

public interface IWorldStateStore
{
    bool TryGetRegionBoundaries(string worldFingerprint, RegionCoordinate coordinate, out RegionBoundaryState? state);
    void StoreRegionBoundaries(string worldFingerprint, RegionBoundaryState state);
}
```

内置 `MemoryChunkStore` 与 `MemoryWorldStateStore`（`ConcurrentDictionary`）。持久化由调用端实现上述接口并传入 `TerrainWorld.Create`。

## 8. 查看器与 Headless

### 查看器操作

- 滚轮缩放（锚定鼠标）、左键拖动平移、`Home` 重置、`+`/`-` 缩放。
- 图层枚举 `MapLayer`：`SurfaceMaterial`、`Elevation`、`WaterDepth`、`Flow`、`Precipitation`、`Temperature`、`Evaporation`、`Pressure`、`Humidity`、`Wind`、`OceanCurrent`、`Tectonics`、`Volcanism`、`UndergroundDensity`。
- 控件公开属性：`Layer`、`SectionHeightMeters`、`DensityMinZ`、`DensityMaxZ`、`Seed`；方法 `LoadWorld(seed)`、`ResetView()`、`ZoomBy(factor)`、`PanBySamples(dx, dy)`；事件 `StatusChanged`。

### Headless 参数

| 参数 | 默认 | 说明 |
| --- | --- | --- |
| 第 1 个位置参数 | — | 输出 PNG 路径 |
| `--layer` | `SurfaceMaterial` | `MapLayer` 名称（不区分大小写） |
| `--seed` | `5` | 种子 |
| `--centerX` / `--centerY` | `64` | 视口中心全局采样坐标 |
| `--scale` | `6` | px/体素，`< 1` 使用宏观概览 |
| `--width` / `--height` | `1306` / `800` | 输出尺寸 |
| `--section` | `4096` | 材料图层截面高度（米） |
| `--densityMin` / `--densityMax` | `-200` / `100` | 地下密度统计区间（米） |
| `--time` | `1000000` | 地质时间（年） |

## 9. 完整示例

```csharp
using System.Numerics;
using EcoNext;

var settings = new WorldSettings
{
    Seed = 42,
    GeologicalTimeYears = 2_000_000,
    MaxConcurrentChunks = 4
};

using var world = TerrainWorld.Create(settings);

// 1. 流式生成一片区块并统计材料
var coords = from y in Enumerable.Range(0, 2)
             from x in Enumerable.Range(0, 2)
             from z in Enumerable.Range(0, world.Definition.VerticalChunkCount)
             select new ChunkCoordinate(x, y, z);

var counts = new Dictionary<ushort, int>();
await foreach (var chunk in world.StreamChunksAsync(coords))
{
    var core = chunk.Core;
    for (var z = 0; z < core.SizeZ; z++)
    for (var y = 0; y < core.SizeY; y++)
    for (var x = 0; x < core.SizeX; x++)
    {
        var id = core.GetMaterialId(x, y, z);
        counts[id] = counts.GetValueOrDefault(id) + 1;
    }
}

// 2. 读取某点环境
var macro = world.SampleMacroTerrain(2048, 2048);
var climate = world.SampleClimate(2048, 2048);
var air = world.SampleAtmosphere(2048, 2048, macro.InitialElevationMeters);
Console.WriteLine($"初始高程 {macro.InitialElevationMeters:0} m, 降水 {climate.PrecipitationMillimetersPerYear:0} mm/yr");

// 3. 清理缓存后重新生成，结果与之前一致
world.ClearVolatileCaches();
var chunk0 = await world.GenerateChunkAsync(new ChunkCoordinate(0, 0, 1));
```
