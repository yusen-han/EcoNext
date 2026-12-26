# EcoNext 公共 API 参考

命名空间：`EcoNext`（模型/过程实现在 `EcoNext.Processes`，内部工具在 `EcoNext` 内部可见）。查看器命名空间 `EcoNext.Viewer`。

## 1. 创建世界

```csharp
public static TerrainWorld Create(
    WorldSettings settings,
    TerrainPipeline? pipeline = null,
    IChunkStore? chunkStore = null);
```

`TerrainWorld` 实现 `IDisposable`。`using var world = ...` 会在释放时取消所有后台构建任务。

### WorldSettings

| 属性 | 类型 | 默认值 | 说明 |
| --- | --- | --- | --- |
| `Seed` | `int` | `5` | 世界种子 |
| `VoxelSizeMeters` | `double` | `16` | 世界统一体素尺寸；支持 16/8/4/2/1/0.5/0.25/0.125/0.0625/0.05 m 及自定义值，读取为 `64/N` 归一化间距 |
| `SamplesPerAxis` | `int` | `4` | 只读完整生成采样数 N；0.5 m→128、0.25 m→256 |
| `SimulationVoxelSizeMeters` | `double` | `16` | 独立区域模拟网格间距（米） |
| `RegionSizeMeters` | `double` | `4096` | 模拟区物理边长（米） |
| `RegionHaloMeters` | `double` | `384` | 模拟区 halo 物理宽度（米） |
| `ChunkCompressionEnabled` | `bool` | `true` | 是否在完整生成后执行整块减采样 |
| `CompressionDensityToleranceMeters` | `double` | `0.25` | 上采样允许的最大密度绝对误差（米） |
| `MaxCacheSizeBytes` | `long` | `1e9` | 默认内存缓存的压缩字节上限；0 禁用 |
| `TileCacheBudgetBytes` | `long` | `512 MB` | L0 粗层瓦片内存缓存预算（仅内存、LRU 淘汰）；0 禁用 |
| `CoarseTileSizeMeters` | `double` | `16384` | L0 粗层瓦片边长（米），须为 `CoarseCellSizeMeters` 的 2–1024 整数倍 |
| `CoarseCellSizeMeters` | `double` | `32` | L0 粗层格距（米） |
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
| `TectonicEvolutionEnabled` | `bool` | `true` | 板块随地质时间平移/旋转演化与洋壳热沉降；false 退化为静态板块场 |
| `IsostasyEnabled` | `bool` | `true` | Airy 均衡 + 岩石圈挠曲补偿 |
| `DiagenesisEnabled` | `bool` | `true` | 埋藏温度—时间成岩变质与新岩性（蒸发岩/有机质泥岩/冲积物/洪积物） |
| `EruptionPhysicsEnabled` | `bool` | `true` | 岩浆房—喷发物理过程（关闭时默认管线不产生火山堆积） |
| `FractureAnisotropyEnabled` | `bool` | `true` | 断层节理密度影响河流侵蚀与岩溶 |
| `IsostasyElasticThicknessMeters` | `double` | `20000` | 岩石圈有效弹性厚度 Te（0..200000 m） |
| `CrustDensityKgPerCubicMeter` | `double` | `2700` | 地壳密度（1500..3500） |
| `MantleDensityKgPerCubicMeter` | `double` | `3300` | 地幔密度（大于地壳密度且 ≤4500） |
| `GeothermalGradientKelvinPerMeter` | `double` | `0.025` | 地温梯度（0.005..0.2 K/m） |
| `TimeStepYears` | `double` | `0` | 显式时间步长（年）；0 为自动，用于时间步收敛验证 |
| `PhysicalClimateEnabled` | `bool` | `true` | 能量平衡气候、反照率/云/海冰、地形风场 |
| `PhysicalSurfaceProcessesEnabled` | `bool` | `true` | 滑坡力学、沿岸输沙收支、冰川物质平衡、沙尘、岩溶化学 |
| `SoilGenesisEnabled` | `bool` | `true` | 土壤雏形（水分、风化、有机质、盐分） |
| `CoupledIterations` | `int` | `2` | 气候↔地形、水文↔侵蚀耦合闭环轮数（1..5） |
| `SpeleothemEnabled` | `bool` | `true` | 洞穴次生沉积（石钟乳/石笋/石柱） |
| `AbrasionEnabled` | `bool` | `true` | 风成磨蚀（近地面掏蚀/风蚀蘑菇/雅丹） |
| `MeanderMigrationEnabled` | `bool` | `true` | 河曲迁移与截弯取直 |
| `EcoCellSizeMeters` | `double` | `4` | 生态单元网格边长（1..4096 m），与体素精度解耦 |
| `MaxConcurrentChunks` | `int` | `CPU/2` | 并行流式生成最大并发（1..256） |

`ChunkSize`、`HorizontalVoxelSizeMeters`、`VerticalVoxelSizeMeters`、`RegionSizeInChunks`、`RegionHaloSize` 是兼容配置入口，内部统一换算到上述物理模型。`Validate()` 检查全部范围、归一化采样数和数组尺寸。`TerrainWorld.Create` 自动调用 `Validate()`。

`TerrainResolution.Meters16`、`Meters8`、`Meters4`、`Meters2`、`Meters1`、`Meters0_5`、`Meters0_25`、`Meters0_125`、`Meters0_0625`、`Meters0_05` 是可直接赋给 `VoxelSizeMeters` 的预设，例如 `VoxelSizeMeters = TerrainResolution.Meters0_5`。

### WorldDefinition

- `Settings`：原始 `WorldSettings`。
- `ConfigurationFingerprint`：`配置 SHA-256 : 管线 SHA-256`，用作缓存键。
- `SamplesPerChunk` / `VoxelSizeMeters`：完整生成采样数 N 与归一化间距。
- `SimulationVoxelSizeMeters` / `RegionSize` / `RegionHaloSize`：独立模拟网格的间距、核心与 halo 采样数。
- `RegionPhysicalSizeMeters`：模拟区实际物理边长。
- `VerticalChunkCount`：`ceil((Max − Min) / 64 m)`，默认 `96`。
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
| `SampleMacroWithGradient(x, y)` | `MacroGradient`（高程 + 解析梯度 `GradX/GradY`） |
| `SampleCoarseBaseline(x, y)` | `MacroGradient`（L0 解析基线瓦片，粗格双线性插值；任意坐标可按需查询） |
| `SampleCoarseHydrology(x, y)` / `SampleCoarseHydrology(x, y, footprintMeters)` | `CoarseHydrologySample`（L0 解析河槽/湖泊/海洋连续高程、水面、水深、流量；含 `IsLake`、`LakeFraction`、`ChannelInfluence`、`ChannelDischargeMetersPerSecond`（满槽 Q m³/s）、`ChannelWidthMeters`（满槽河宽 m）、`ChannelOrder`（Strahler 级，非河道 0）、`SedimentDepositFraction`、`ProluviumFraction`、`DepositedGrainSizeMeters`；`footprintMeters` 为像素低通足迹宽度） |
| `GetCoarseTileBalance(tileX, tileY)` | `CoarseTileBalance`（L0 瓦片水量收支，用于守恒校验） |
| `CachedCoarseTileCount` / `CachedCoarseTileBytes` | 内存瓦片缓存诊断计数 |
| `SampleTectonics(x, y)` | `TectonicSample` |
| `SampleClimate(x, y)` | `ClimateSample`（按宏观初始高程） |
| `SampleAtmosphere(x, y, elevation = 0)` | `AtmosphereSample?` |
| `SampleOceanCurrent(x, y, time = 0)` | `OceanCurrentSample?` |

### 解析层类型

- `MacroGradient(double Elevation, double GradX, double GradY)`：宏观高程与解析梯度，提供 `Slope`、`DownhillX/Y`。
- `TileKey(int Level, int TileX, int TileY)`：分层瓦片纯函数键。
- `CoarseHydrologySample` 的 `Flow` 为 L0 单向下游树汇流比径流（m/yr），沿 `receiver` 单调不减；海洋/湖泊静水区对外 `RegionSample.Flow = 0`。`CoarseTileBalance`：L0 粗层瓦片收支；`CoarseTileBalance` 含水量收支及 `Eroded/Deposited/ExportedSediment/SuspendedSedimentCubicMeters`、`SedimentBalanceResidual`。
- `TerrainNoise.Simplex2WithGradient / Fbm2WithGradient / Ridged2WithGradient`：噪声值及其解析梯度。

### RegionSampler

- `RegionSample Sample(long globalSampleX, long globalSampleY)`：按原始输出采样坐标读取，并映射到独立模拟网格。
- `RegionSample Sample(double globalSampleX, double globalSampleY)`：区域场按模拟网格双线性插值，同时在精确世界坐标（`globalSample * VoxelSizeMeters`）应用 L0 解析河槽与像素足迹（取输出体素尺寸）平滑水面，恒等 `WaterDepth = WaterSurface − Elevation`。

### RegionSample 字段

`ElevationMeters`、`WaterSurfaceElevationMeters`、`WaterDepthMeters`、`Flow`、`Slope`、`RockHardness`、`RockSolubility`、`TalusAngleDegrees`、`StratigraphicCoordinate`、`BedrockMaterialId`、`SedimentGrainSizeMeters`、`PrecipitationMillimetersPerYear`、`TemperatureCelsius`；以及 init 属性 `GlacierIceThicknessMeters`、`VolcanicThicknessMeters`、`EvaporationMillimetersPerYear`、`Permeability`、`WaterTableElevationMeters`、`InfiltrationMillimetersPerYear`（mm/yr 水当量）、`WindDepositMeters`、`FractureDensity`、`BurialTemperatureCelsius`、`ThermalMaturity`、`CrustalRootThicknessMeters`、`IsostaticAdjustmentMeters`（向下为正的挠曲量）。

`RegionSample` 的 init 属性另含：`FractureDensity`、`BurialTemperatureCelsius`、`ThermalMaturity`、`CrustalRootThicknessMeters`、`IsostaticAdjustmentMeters`、`SoilMoisture`、`SoilOrganicMatterKgPerSquareMeter`、`SoilSalinityDecisiemensPerMeter`、`WeatheringIndex`，以及环境场字段：`SoilDepthMeters`、`SandFraction`、`SiltFraction`、`ClayFraction`、`BulkDensityKgPerCubicMeter`、`SoilPh`、`CationExchangeCapacityCmolPerKilogram`、`TotalNitrogenGramsPerKilogram`、`AvailablePhosphorusMilligramsPerKilogram`、`AvailablePotassiumMilligramsPerKilogram`、`WiltingPoint`、`FieldCapacity`、`SaturationMoisture`、`WaterTableDepthMeters`、`DrainageIndex`、`NearSurfaceTemperatureCelsius`、`GrowingDegreeDays`、`FrostFreeDays`、`MinimumTemperatureCelsius`、`SolarIllumination`、`WindSpeedMetersPerSecond`、`WindExposure`、`SurfaceStability`、`SaltInputRate`、`SaltLeachingRate`、`SaltStorageChangeRate`，以及河道与沉积字段 `ChannelDischargeMetersPerSecond`（满槽流量 m³/s）、`ChannelWidthMeters`（满槽河宽 m）、`ChannelOrder`（Strahler 级）、`SedimentDepositFraction`（0..1）、`ProluviumFraction`（0..1）。

`RegionGrid` 另暴露诊断标量：火山质量收支（`MagmaSuppliedCubicMeters` 等 6 项）；滑坡 `LandslideErodedCubicMeters` / `LandslideDepositedCubicMeters`；海岸 `CoastalErodedCubicMeters` / `CoastalDepositedCubicMeters` / `CoastalExportedCubicMeters`；冰川 `GlacierAccumulationCubicMeters` / `GlacierAblationCubicMeters` / `GlacierCalvedCubicMeters` / `GlacierIceVolumeCubicMeters`；沙尘 `DustEmittedKilograms` / `DustDepositedKilograms`；水量收支 `HydrologyPrecipitationCubicMetersPerYear`、`HydrologyMeltCubicMetersPerYear`、`HydrologyBoundaryInflowCubicMetersPerYear`、`HydrologyEvaporationCubicMetersPerYear`、`HydrologyInfiltrationCubicMetersPerYear`、`HydrologyOutflowCubicMetersPerYear`、`HydrologyStorageChangeCubicMetersPerYear`；河曲 `MeanderErodedCubicMeters`、`MeanderDepositedCubicMeters`、`MeanderCutoffCount`。`RegionScaleContext` 另含 `CouplingRound` / `CouplingRounds`。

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
| `CoreSize` / `HaloSize` / `StorageSize` | 原始精度 N / 1 / N+2 |
| `Origin` | 核心 `(0,0,0)` 体素中心的世界坐标 |
| `HorizontalVoxelSizeMeters` / `VerticalVoxelSizeMeters` | 原始统一体素尺寸 |
| `Representation` | 实际缓存的 `ChunkRepresentation` |
| `OutputSampleCountPerAxis` / `EffectiveVoxelSizeMeters` | 输出 M 与压缩核心有效间距 |
| `CacheFingerprint` / `CompressedSizeInBytes` | 含 M 和内容哈希的缓存标识 / 压缩字节数 |
| `Palette` | `MaterialPalette` |
| `StorageDensities` / `StorageMaterialIds` | 惰性上采样的完整 halo 只读存储 |
| `Core` | 惰性提取的原始精度 `VoxelVolume` |
| `GetCell(x, y, z)` / `GetDensity` / `GetMaterialId` | 按原始精度接受 `-1..CoreSize` |
| `GetSamplePosition(x, y, z)` | 相对核心原点的世界坐标 |

### ChunkRepresentation / ChunkCompression

- `Kind`：`Constant`、`Downsampled`、`Full`。
- `SourceSampleCountPerAxis` / `SampleCountPerAxis`：N / M；常量块只存 1 个密度与材料样本，其余表示含 M 核心和一格输出 halo。
- `Densities`、`MaterialIds`、`LocalMaterialIds`：压缩数据与局部材料集合。
- `ContentFingerprint`、`CompressionRatio`、`MaxDensityErrorMeters`、`MaterialMismatchCount`：内容哈希与误差指标。
- `GetCell` 读取压缩核心；`SampleSource` 按原始 N 精度上采样读取，密度三线性插值、材料取最近样本。
- `ChunkCompression.Compress` 可独立压缩完整 `(N+2)³` 存储；每个候选逐原始采样验证密度容差和材料一致性。

### VoxelVolume / VoxelCell

- `VoxelVolume`：`SizeX/Y/Z`、`Origin`、体素尺寸、`Palette`、`Densities`、`MaterialIds`、`GetCell/GetDensity/GetMaterialId`（仅核心坐标 `0..Size−1`）。
- `VoxelCell(double Density, ushort MaterialId)`。

### 序列化 `EcoNext.Serialization`

- `TerrainWorld.CaptureSnapshotAsync(coordinates, cancellationToken)`（扩展方法，`using EcoNext.Serialization`）：生成并捕获指定区块为 `TerrainSnapshot`，按坐标排序保证输出确定；元数据含种子、世界配置/管线指纹、过程 ID→版本表、物种列表指纹、体素/模拟间距、高程范围、区块采样数、垂直区块数与材料调色板。
- `TerrainSnapshot.Write(Stream)` / `TerrainSnapshot.Read(Stream)`：小端序版本化二进制（魔术 `ECNX` + `FormatVersion = 1`），每个区块直接写入 `ChunkRepresentation` 的 `Constant` / `Downsampled` / `Full` 压缩表示（含非恒定块 halo 样本、最大密度误差、材料不一致计数与内容 SHA-256 指纹）；读取时校验头、尺寸、指纹与调色板引用，错误或截断抛 `InvalidDataException`，不负责文件落盘。
- `TerrainSnapshot.ImportInto(TerrainWorld)`：校验世界指纹一致后把区块写入目标世界区块存储，后续 `GenerateChunkAsync` 直接命中快照区块；指纹不一致抛 `InvalidOperationException`。`ImportInto(IChunkStore)` 按快照指纹写入任意存储。
- 快照不保存植被网格（由 `SpeciesFingerprint` 标识的同一物种/配置与环境场重新生成一致）。

### 查询接口 `EcoNext.Query`

- `TerrainWorld.QueryColumnAsync(worldX, worldY, cancellationToken)`：返回 `VoxelColumn`，包含整列原始精度密度/材料（`Densities`、`MaterialIds`、`Count`、`OriginZ`、`GetElevationMeters`、`GetCell`、`SurfaceIndex`、`SurfaceElevationMeters`）；查询位置取最近体素中心。
- `TerrainWorld.RaycastAsync(origin, direction, maxDistanceMeters = 1024, cancellationToken)`：`direction` 自动归一化，沿射线以半体素步进+二分细化寻找进入实体的首个表面，返回 `RaycastHit(Position, Normal, MaterialId, DistanceMeters, Chunk)`；法线由密度场梯度反方向给出，起点已在实体内返回距离 0 命中，未命中返回 `null`。
- `TerrainWorld.SearchVoxelsAsync(bounds, filter, cancellationToken)`：在 `WorldBounds` 内按 `VoxelQueryFilter`（`MaterialIds`、`MinimumElevationMeters`、`MaximumElevationMeters`、`MinimumDensity`、`MaximumDensity`、`Limit`）检索原始精度核心样本，返回 `VoxelQueryMatch(Chunk, Position, Cell)`；只返回区块核心样本，不会重复计算 halo。
- `VegetationWorld.QueryRange(minX, minY, maxX, maxY, predicate)`：遍历与矩形相交生态单元，返回满足条件的 `VegetationQueryMatch(CellX, CellY, WorldX, WorldY, Sample)`。
- `RegionSampler.SampleEnvironment(worldX, worldY)` / `SampleVegetation(worldX, worldY)`：通过采样器直接访问环境场与植被汇总。

### 等值面网格 `EcoNext.Meshing`

- `MeshVertex(WorldPosition Position, double NormalX, double NormalY, double NormalZ, ushort MaterialId)`：顶点世界坐标、指向实体外侧的单位法线、表面材料 ID。
- `TerrainMesh`：`Vertices`（`ReadOnlyMemory<MeshVertex>`）、`Indices`（每三个一组逆时针三角形）、`VertexCount`、`TriangleCount`、`IsEmpty`。
- `MarchingCubesMesher.Build(VoxelChunk chunk, CancellationToken)`：对区块原始精度密度场做 Marching Cubes，处理 halo 覆盖的 `(N+1)³` 立方体，顶点按格边去重并线性插值，法线取三线性密度场梯度反方向（洞穴内壁同样指向空腔一侧），材料取格边密度更高的实体端点；相邻区块共享格边，因此边界顶点坐标、法线与材料一致；`Constant` 区块返回空网格；支持洞穴、悬垂与封闭空腔。
- `SurfaceNetsMesher.Build(VoxelChunk chunk, CancellationToken)`：保留的旧版 Surface Nets 提取器，供兼容调用；`TerrainWorld.GenerateMeshAsync` 默认使用 Marching Cubes。
- `TerrainWorld.GenerateMeshAsync(ChunkCoordinate, CancellationToken)`：生成区块并返回其 `TerrainMesh`。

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
| 19 | `RockSalt` | Rock salt | 0.25 | 0.95 | 38 | |
| 20 | `Gypsum` | Gypsum | 0.30 | 0.75 | 36 | |
| 21 | `OrganicMudstone` | Organic mudstone | 0.30 | 0.05 | 30 | |
| 22 | `Alluvium` | Alluvium | 0.12 | 0.02 | 28 | |
| 23 | `Proluvium` | Proluvium | 0.22 | 0.03 | 36 | |
| 24 | `Calcite` | Calcite | 0.55 | 0.85 | 35 | |

`MaterialPalette.Default` 提供上表全部 25 种材料；自定义调色板必须包含 ID 0 的空气，ID 不得重复，名称不得为空。`Get(id)` 未知 ID 抛出 `ArgumentOutOfRangeException`。

岩性物性表（`Lithology.cs`，用于岩性分型加权与过程参数）：每种岩石另有粒径（m）与渗透性（0..1），例如花岗岩 `(0.03, 0.05)`、玄武岩 `(0.025, 0.16)`、安山岩 `(0.02, 0.12)`、凝灰岩 `(0.006, 0.42)`、砂岩 `(0.008, 0.55)`、石灰岩 `(0.004, 0.50)`、页岩 `(0.0008, 0.08)`、大理岩 `(0.02, 0.14)`、片麻岩 `(0.025, 0.04)`、岩盐 `(0.01, 0.02)`、石膏 `(0.008, 0.05)`、含有机质泥岩 `(0.0006, 0.06)`、冲积物 `(0.006, 0.45)`、洪积物 `(0.03, 0.35)`、次生方解石 `(0.002, 0.45)`。

## 4. 采样结构

- `MacroTerrainSample(CrustalThicknessMeters, OceanicCrustFraction, UpliftRateMetersPerYear, SubsidenceRateMetersPerYear, BaseLevelMeters, ReliefPotential, SedimentSupply, InitialElevationMeters)`
- `TectonicSample(PlateId, BoundaryKind, BoundaryDistanceMeters, ConvergenceRate, ShearRate, OceanicCrustFraction, CrustalThicknessMeters, UpliftRateMetersPerYear, SubsidenceRateMetersPerYear, VolcanicActivity, SeismicActivity)`，init 属性 `OceanicCrustAgeYears`、`ThermalSubsidenceMeters`；`PlateBoundaryKind ∈ { Interior, Divergent, Convergent, Transform }`
- `AtmosphereSample(TemperatureCelsius, PressurePascals, RelativeHumidity, WindMetersPerSecond)`，init 属性 `RoughnessLengthMeters`、`FrictionVelocityMetersPerSecond`、`WindSpeedMetersPerSecond`
- `ClimateSample(TemperatureCelsius, PressurePascals, RelativeHumidity, WindMetersPerSecond, PrecipitationMillimetersPerYear, EvaporationMillimetersPerYear, SnowAccumulationMillimetersPerYear, SnowMeltMillimetersPerYear)`，init 属性 `SurfaceAlbedo`、`SurfaceTemperatureCelsius`、`CloudFraction`、`SeaIceFraction`、`NetRadiationWattsPerSquareMeter`
- `OceanCurrentSample(CurrentMetersPerSecond, TemperatureCelsius, Salinity)`
- `GroundwaterSample(WaterTableElevationMeters, Saturation, FlowMetersPerYear)`
- `GeologySample(Hardness, Solubility, TalusAngleDegrees, StratigraphicCoordinate, BedrockMaterialId, SedimentGrainSizeMeters)`，init 属性 `Lithology`、`LithologyMix`、`Permeability`、`BurialTemperatureCelsius`、`ThermalMaturity`、`MetamorphicGrade`、`FractureDensity`
- `LithologyMix(Granite, Basalt, Andesite, Tuff, Sandstone, Limestone, Shale, Marble, Gneiss)`，init 属性 `RockSalt`、`Gypsum`、`OrganicMudstone`、`Alluvium`、`Proluvium`：`Get(materialId)`、`Total`、`DominantMaterialId()`
- 物理模型静态类：`DiagenesisPhysics`（`BurialTemperature`、`ThermalTimeIndex`、`ThermalMaturity`、`MetamorphicGrade`、`EvaporitePotential`）、`IsostasyPhysics`（`AiryDeflectionMeters`、`FlexuralRigidity`、`FlexuralLengthMeters`、`SolveFlexural`）、`MagmaEruptionPhysics`（`SilicaFraction`、`VolatileMassFraction`、`YieldStrengthPascals`、`LavaFlowThicknessMeters`、`LavaRunoutMeters`、`ExplosiveFraction`、`AshSettlingVelocity`、`AshFallLengthMeters`）、`EnergyBalancePhysics`（`AnnualMeanInsolation`、`SurfaceAlbedo`、`CloudFraction`、`SeaIceFraction`、`SolveSurfaceTemperatureCelsius`、`NetRadiation`、`RoughnessLengthMeters`、`TopographicWindFactor`、`FrictionVelocity`）、`HydrologyPhysics`（`GreenAmptCumulativeInfiltration`、`GreenAmptRate`、`ManningVelocity`、`ManningDischarge`、`NormalDepthMeters`、`NormalDepthMetersBatch`、`CriticalShearStressPascals`、`BankfullDepthMeters`、`BankfullWidthMeters`、`LakeLevelChangeMeters`）、`SlopeStabilityPhysics`（`FactorOfSafety`、`CriticalSlopeAngleRadians`、`PorePressurePascals`、`CreepDiffusivity`）、`CoastalPhysics`（`SignificantWaveHeight`、`WavePeriod`、`WavePower`、`LongshoreTransportRate`）、`GlacialPhysics`（`IceVelocityMetersPerYear`、`SurfaceMassBalanceMetersPerYear`、`EquilibriumLineAltitudeMeters`）、`AeolianPhysics`（`ThresholdFrictionVelocity`、`SaltationFluxKgPerMeterSecond`、`DustEmissionFluxKgPerSquareMeterSecond`）、`KarstPhysics`（`SoilPco2Atm`、`CalciteEquilibriumConcentration`、`DissolutionRateMetersPerYear`）、`SoilPhysics`（`SoilMoisture`、`WeatheringIndex`、`OrganicMatterKgPerSquareMeter`、`SalinityDecisiemensPerMeter`）、`SpeleothemPhysics`（`DripRateLitersPerYear`、`DripCalciumMolPerLiter`、`SupersaturationMolPerLiter`、`DepositionRateMetersPerYear`、`GrowthLengthMeters`、`ColumnRadiusMeters`、`Simulate` → `SpeleothemStatistics`）、`AbrasionPhysics`（`FluxAtHeight`、`AbrasionRateMetersPerYear`、`SimulateOutcrop` → `AbrasionOutcropStatistics`）、`MeanderPhysics`（`OuterBankShearStressPascals`、`BankErosionRateMetersPerYear`、`MigrationRateMetersPerYear`、`SimulateCenterline` → `MeanderStatistics`）
- 上下文：`GeologySampleContext(Definition, Position, MacroTerrain){ Tectonics, Climate }`、`ClimateSampleContext(Definition, Position, Time, OceanicCrustFraction, UpwindSlope, UpwindOceanicFraction){ Ocean, Atmosphere }`、`GroundwaterSampleContext(Definition, Position, SurfaceElevationMeters, RockSolubility, PrecipitationMillimetersPerYear)`
- 收支：`RegionMassBalance(Eroded, Deposited, Exported, Suspended, BoundaryAdjustment, Residual)`

## 5. 过程契约

| 契约 | 层级 | 默认实现 | Id / Version |
| --- | --- | --- | --- |
| `IMacroTerrainModel` | 世界 | `ContinuousMacroTerrainModel` | `terrain.macro.continuous` v9 |
| `ITectonicModel` + `ITectonicProcess` | 世界 | `PlateTectonicsModel` | `terrain.tectonic.plates` v4 |
| `IGeologyModel` | 世界 | `LayeredGeologyModel` | `terrain.geology.layered` v6 |
| `IAtmosphereModel` | 世界 | `AnalyticAtmosphereModel` | `terrain.atmosphere.analytic` v5 |
| `IOceanCirculationModel` | 世界 | `AnalyticOceanCirculationModel` | `terrain.ocean.analytic` v4 |
| `IClimateModel` | 世界 | `AnalyticClimateModel` | `terrain.climate.analytic` v7 |
| `IGroundwaterModel` | 世界 | `AnalyticGroundwaterModel` | `terrain.groundwater.analytic` v2 |
| `IVolcanicProcess` | 区域 | `MagmaEruptionProcess` | `terrain.volcanic.eruption` v3 |
| `IRegionScaleProcess`（初始化） | 区域 | `RegionInitializationProcess` | `terrain.region.initialize` v5 |
| `IFluvialErosionProcess` + `ISedimentTransportProcess` | 区域 | `FluvialErosionProcess` | `terrain.erosion.fluvial` v10 |
| `IMassWastingProcess` | 区域 | `MassWastingProcess` | `terrain.erosion.mass_wasting` v7 |
| `ICoastalProcess` | 区域 | `CoastalErosionProcess` | `terrain.coastal.marine` v7 |
| `IGlacialProcess` | 区域 | `GlacialErosionProcess` | `terrain.glacial.ice` v6 |
| `IAeolianProcess` | 区域 | `AeolianErosionProcess` | `terrain.erosion.aeolian` v6 |
| `IGroundwaterModel` 区域过程 | 区域 | `GroundwaterProcess` | `terrain.groundwater.recharge` v6 |
| `ISurfaceHydrologyModel` | 区域 | `SurfaceHydrologyProcess` | `terrain.hydrology.surface` v14 |
| `IIsostasyProcess` | 区域 | `IsostasyProcess` | `terrain.geology.isostasy` v4 |
| 土壤雏形 | 区域 | `SoilProcess` | `terrain.soil.genesis` v3 |
| 河曲迁移 | 区域 | `MeanderMigrationProcess` | `terrain.hydrology.meander` v2 |
| 地表环境场 | 区域 | `EnvironmentProcess` | `terrain.environment.fields` v2 |
| `IVoxelScaleProcess` + `IVoxelSampleProcess`（密度） | 体素 | `VoxelDensityProcess` | `terrain.voxel.density` v6 |
| `ISoilFormationProcess` + `IVoxelSampleProcess`（材料） | 体素 | `VoxelMaterialProcess` | `terrain.voxel.material` v13 |
| `IChemicalWeatheringProcess` + `IVoxelSampleProcess` | 体素 | `KarstChemicalWeatheringProcess` | `terrain.voxel.karst` v7 |
| `IVoxelScaleProcess` + `IVoxelSampleProcess`（洞穴次生沉积） | 体素 | `SpeleothemProcess` | `terrain.voxel.speleothem` v2 |
| `IVoxelScaleProcess` + `IVoxelSampleProcess`（风蚀磨蚀） | 体素 | `AeolianAbrasionProcess` | `terrain.voxel.abrasion` v2 |

旧版 `VolcanicProcess` 与 `CreateLegacyV03()` 兼容管线已删除。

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

`TerrainProcessCapabilities`：`IsImplemented`（默认 true）、`SupportsSeasons`、`SupportsWeather`、`SupportsOceanCoupling`、`RequiresNonLocalDrainage`、`UsesMorphologyTemplate`（默认管线必须为 false）、`UnimplementedScope`（尚未物理化的能力缺口说明）、`ParticipatesInCoupling`（是否参与耦合闭环重执行）。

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
- `TerrainNoise`：公开确定性噪声入口（`Simplex2/3`、`Fbm2/3`、`Ridged2`）及 SIMD 批量入口（`Simplex2Batch`、`Simplex3Batch`、`Fbm2Batch`、`Fbm3Batch`、`Ridged2Batch`，结果与标量逐位一致）。
- `HydrologyPhysics.SettlingVelocityMetersPerSecond(grainDiameterMeters)`：颗粒在水中沉降速度（m/s，Schiller–Naumann 阻力修正 Stokes 律）；`HydrologyPhysics.MeanderDominantWavelengthMeters(channelWidthMeters)`：河曲主导波长 λ* ≈ 10.88·W。
- `HydrologyPhysics.NormalDepthMetersBatch(discharges, widthMeters, roughness, slopes, maximumDepthMeters, results)`：批量正常水深（AVX2 四路并行二分法，非 AVX2 回退标量）。
- `EcoNext.Environment`：`EnvironmentSample`（统一环境因子向量）、`EnvironmentPhysics`（连续公式：`SoilTexture`、`BulkDensityKgPerCubicMeter`、`Porosity`、`WaterRetention`、`SoilPh`、`CationExchangeCapacity`、`TotalNitrogen`、`AvailablePhosphorus`、`AvailablePotassium`、`SoilDepthMeters`、`DrainageIndex`、`SaltBudget`、`SalinityFromBudget`、`NitrogenBudget`、`NearSurfaceTemperature`、`GrowingDegreeDays`、`SeasonalAmplitude`、`MinimumTemperature`、`FrostFreeDays`、`SolarIllumination`、`WindExposure`、`SurfaceStability`）、`EcoCellGrid`（`CellSizeMeters`、`WorldToCellX/Y`、`CellCenterWorldX/Y`、`SampleCell`）。
- `EcoNext.Serialization`：`TerrainSnapshot`（`Write`/`Read`/`ImportInto`）与 `CaptureSnapshotAsync` 版本化区块快照二进制。
- `EcoNext.Query`：`VoxelColumn`（`QueryColumnAsync`）、`TerrainQueries.RaycastAsync`（`RaycastHit`）、`WorldBounds`、`VoxelQueryFilter`、`VoxelQueryMatch` 与 `SearchVoxelsAsync`；`RegionSampler` 新增 `SampleEnvironment` / `SampleVegetation`；`VegetationWorld.QueryRange` 按范围检索植被。
- `EcoNext.Meshing`：`MeshVertex`、`TerrainMesh`、`MarchingCubesMesher.Build(chunk, cancellationToken)`（`SurfaceNetsMesher` 保留兼容）；`TerrainWorld.GenerateMeshAsync` 生成区块并提取无缝等值面网格。
- `EcoNext.Ecology`：`PlantFunctionalType`（Tree/Shrub/Herb/Grass/Moss/Lichen）、`IFitnessFunction`、`FitnessCurve`（`Linear`、`Gaussian`、`Unconstrained`）、`SpeciesFitnessProfile`（17 项环境因子响应）、`SpeciesFeedbackTraits`（`Albedo`、`TranspirationMillimetersPerYear`、`InterceptionFraction`、`SurfaceRoughnessMeters`、`RootCohesionKilopascals`）、`PlantSpecies`（含 `Feedback`）、`PlantSpeciesBuilder`（含 `Feedback`）、`EcologySettings`（`EcologicalYears`、`TimeStepYears`、`LightExtinctionCoefficient`、`Aggregation`、`FactorWeights`、`CompetitionStrength`、`DisturbanceIntensity`、`BackgroundSeedRainPerYear`、`SeedEstablishmentRate`、`CarbonFraction`、`FireIgnitionProbabilityPerYear`（默认 0 关闭）、`FireSpreadProbability`、`FireSeverity`、`FireFuelThresholdKgPerSquareMeter`、`LitterFallFraction`、`LitterDecompositionRatePerYear`、`WindDirectionDegrees`）、`NicheSimulator`（`ModelVersion = 2`、`SpeciesFingerprint`、`Simulate`）、`VegetationFeedback`、`VegetationFeedbackSettings`、`VegetationFeedbackCoupler.Apply`、`VegetationGrid`（`OriginCellX/Y`、`Width/Height`、`CellSizeMeters`、`SpeciesIds`、`GetCell`、`GetFeedback`、`GetSpeciesBiomass/Coverage/StemDensity`、`TotalBiomassKgPerSquareMeter`、`TotalCarbonKgPerSquareMeter`、`TotalLitterKgPerSquareMeter`、`CumulativeProductionKgPerSquareMeter`、`CumulativeLossKgPerSquareMeter`）、`VegetationSample`、`VegetationWorld`（`Sample`、`SampleCell`、`GetFeedback`、`GetCoupledGrid`、`SampleCoupled`、`CoupledVegetationGrid`、`CoupledVegetationSample`、`GetRegionGrid`、`ClearCache`、`SpeciesFingerprint`）、`ExampleSpeciesPool.Create()`。
  - 植被反馈：`GetFeedback` 按覆盖度/LAI 聚合物种反馈性状并附带凋落物存量、可燃物载量、凋落物年输入与分解成土输入。`VegetationFeedbackCoupler.Apply` 调整近地表温度与 GDD、土壤含水量/持水参数/容重、有机质/CEC/全氮、土层厚度、风速/风暴露与地表稳定性。
  - 生态动态：模拟逐时间步积累凋落物并按温湿度分解成土；`FireIgnitionProbabilityPerYear > 0` 时按干旱与可燃物载量确定性起火，沿 4 邻域按可燃物、干旱与风向扩散，耐火性状降低损失，燃烧消耗计入累计损失保持生物量守恒，火后依靠萌发与生长自然恢复。
  - 闭环耦合：`VegetationWorld.GetCoupledGrid`/`SampleCoupled` 以环境场→植被→反馈环境场迭代，首轮与未耦合结果逐单元一致，相邻轮平均生物量相对变化不超过容差或达到最大轮数即停止，按区块与配置指纹缓存。
- `TerrainWorld.SetVegetation(species, settings)`、`Vegetation`、`SampleVegetation(worldX, worldY)`、`SampleVegetationCell(cellX, cellY)`；`ClearVolatileCaches` 同时清除植被缓存。Viewer 新增 `VegetationCoverage`、`VegetationLeafAreaIndex`、`VegetationDominantSpecies`、`VegetationSpeciesRichness`、`VegetationTreeFraction` 图层。
- `TerrainWorld.EcoCells`、`SampleEnvironment(worldX, worldY)`、`SampleEnvironmentCell(cellX, cellY)`。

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

自定义体素过程可直接读写 `context.Densities`/`context.MaterialIds`（`Span`），材料 ID 必须存在于调色板，密度必须有限，否则区块构建抛异常。纯函数过程还可实现 `IVoxelSampleProcess.Sample(VoxelSampleContext, CancellationToken)`；当全部体素过程支持该接口时，默认逐采样路径无需为纯内容块保留完整中间数组。

## 7. 存储接口

```csharp
public interface IChunkStore
{
    bool TryGet(string worldFingerprint, ChunkCoordinate coordinate, out VoxelChunk? chunk);
    void Store(string worldFingerprint, VoxelChunk chunk);
    bool Remove(string worldFingerprint, ChunkCoordinate coordinate);
    void Clear(string worldFingerprint);
}

```

内置 `MemoryChunkStore`（`ConcurrentDictionary`）。持久化由调用端实现 `IChunkStore` 并传入 `TerrainWorld.Create`。

## 8. 查看器与 Headless

### 查看器操作

- 滚轮缩放（锚定鼠标）、左键拖动平移、`Home` 重置、`+`/`-` 缩放。
- 工具栏参数面板：种子、体素尺寸（m）、地质时间（年）、物种列表（勾选参与生态位模拟的物种）、生成、重置视图、3D 视图切换、线框（3D 洞穴调试）、导出 PNG（当前 2D/3D 视图离屏渲染到 PNG）、图层与图例；细节栏：区块边界（网格 + 当前区块核心与 1 体素 halo 范围）、剖面视图、材料截面高度与地下密度统计区间；3D 模式另有“3D 范围”滑块栏调节网格半径并显示覆盖跨度。
- 3D 视图 `Terrain3DControl`：使用 Marching Cubes 网格（`TerrainWorld.GenerateMeshAsync`，区块原生精度 + halo 无缝拼接）经 Silk.NET Direct3D 11 硬件管线渲染（交换链、HLSL 顶点/像素着色、深度缓冲、双面绘制、顶点光照、距离雾），支持线框模式与近距相机便于洞穴内部调试；左键平移、右键旋转、滚轮缩放、`Home` 重置；公开常量 `MaxMeshRadiusChunks = 32`、属性 `Wireframe` 与 `MeshRadiusChunks`（0 为按体素精度与网格预算自动选择，1..32 为固定区块半径），以及 `BindWorld(world, centerSampleX, centerSampleY)`、`ResetView()`、`RenderToBitmap()`；状态栏显示当前网格覆盖公里数。
- 剖面视图 `SectionProfileControl`：沿地图中心 X 轴截取（水平窗宽不超过一个模拟区），用 Direct2D + DirectWrite 绘制基岩/地层、土壤层、地下水位、地表水体、冠层与根系，悬停显示列信息；公开 `Bind(map)`、`RenderToBitmap()` 与 `HoverInfoChanged` 事件。
- 地图控件 `TerrainMapControl` 使用 Direct2D HWND 渲染目标绘制瓦片、概览、矢量箭头、区块边界与标签，PNG 导出通过 Direct2D 内存 DC 目标离屏渲染。
- 图层枚举 `MapLayer`：`SurfaceMaterial`、`Elevation`、`WaterDepth`、`Flow`、`Precipitation`、`Temperature`、`Evaporation`、`Pressure`、`Humidity`、`Wind`、`OceanCurrent`、`Tectonics`、`Volcanism`、`UndergroundDensity`、`OutputSamples`、`CompressionError` 以及近地表温度/GDD/光照/风暴露/土壤/植被图层（`NearSurfaceTemperature`…`VegetationTreeFraction`）。
- 地图控件 `TerrainMapControl` 公开成员：属性 `Layer`、`SectionHeightMeters`、`DensityMinZ`、`DensityMaxZ`、`ShowChunkBoundaries`、`Seed`；方法 `LoadWorld(seed, voxelSizeMeters = 16, geologicalTimeYears = 1_000_000, species = null)`、`ResetView()`、`ZoomBy(factor)`、`PanByMeters(dx, dy)`、`RenderToBitmap()`；事件 `StatusChanged`、`ViewportChanged`。
- Viewer 仅在自身项目引用 Silk.NET 2.23.0（`Direct3D11`、`Direct2D`、`Direct3D.Compilers`、`DXGI`，MIT；DirectWrite 类型随 `Silk.NET.Direct2D` 提供）；核心库保持零第三方依赖。

### Headless 参数

| 参数 | 默认 | 说明 |
| --- | --- | --- |
| 第 1 个位置参数 | — | 输出 PNG 路径 |
| `--layer` | `SurfaceMaterial` | `MapLayer` 名称（不区分大小写） |
| `--seed` | `5` | 种子 |
| `--seeds` | — | 逗号分隔的多种子批量截图（输出路径含 `{seed}` 时替换，否则自动追加 `-seedN`） |
| `--export-obj` | — | 导出 Marching Cubes 网格到 OBJ（`--chunkX/--chunkY/--chunkZ/--objRadius` 指定区块与半径，`chunkZ` 省略时取地表附近） |
| `--centerX` / `--centerY` | `64` | 视口中心全局采样坐标 |
| `--scale` | `6` | px/体素（Headless 截图），`< 1` 使用宏观概览 |
| `--width` / `--height` | `1306` / `800` | 输出尺寸 |
| `--section` | `4096` | 材料图层截面高度（米） |
| `--densityMin` / `--densityMax` | `-200` / `100` | 地下密度统计区间（米） |
| `--time` | `1000000` | 地质时间（年） |
| `--voxelSize` | `16` | 世界统一体素尺寸（米），支持预设与自定义值 |
| `--bench` | — | 运行 16/4/1/0.5/0.25 m 真实地形性能基准，无需输出路径 |

所有 Headless 参数由统一的 `HeadlessOptions` 解析并校验，支持 `--key value` 与 `--key=value` 两种写法。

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


### 6.5 生态位模拟与植被查询

```csharp
using EcoNext.Ecology;

using var world = TerrainWorld.Create(new WorldSettings { Seed = 5 });
var vegetation = world.SetVegetation(ExampleSpeciesPool.Create(),
    new EcologySettings { EcologicalYears = 600, TimeStepYears = 10 });

VegetationSample sample = world.SampleVegetation(256, 128);
Console.WriteLine($"{sample.DominantSpeciesName}: 覆盖度 {sample.TotalCoverage:P0}, LAI {sample.LeafAreaIndex:0.0}, 生物量 {sample.AbovegroundBiomassKgPerSquareMeter:0.0} kg/m²");

// 逐物种组成
var grid = vegetation.GetRegionGrid(0, 0);
for (var s = 0; s < grid.SpeciesCount; s++)
    Console.WriteLine($"{grid.SpeciesIds[s]} 覆盖度 {grid.GetSpeciesCoverage(0, 0, s):0.00}");
```

`NicheSimulator` 也可独立用于合成环境梯度或自定义环境采样器的离线模拟。
