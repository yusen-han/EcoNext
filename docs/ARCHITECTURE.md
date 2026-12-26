# EcoNext 架构与技术说明

本文描述 EcoNext 的整体架构、三级执行模型、坐标与数据布局、确定性/缓存/并发机制以及扩展方式。各算法的数学原理与实现细节见 [ALGORITHMS.md](ALGORITHMS.md)，公共 API 见 [API.md](API.md)。

## 1. 设计目标与约束

1. **独立类库**：`EcoNext` 不引用任何平台 API、UI 框架或第三方包，只使用 .NET 基础类库（`System.Numerics`、`System.Security.Cryptography`、`System.Threading.Channels` 等）。
2. **连续物理场驱动**：不使用生物群系掩码、宏观地形标签掩码或地貌枚举；陆洋、山地、盆地、高原由连续场与侵蚀演化涌现。Worley 噪声只允许在板块构造系统中使用。
3. **三维体素输出**：输出逐体素密度（`double`）与材料 ID（`ushort`），密度 > 0 为实体、< 0 为空气或水、0 为地表界面。
4. **确定性**：同一 `WorldSettings` + 同一管线在同一 .NET 运行时上产生一致结果，与请求顺序、并发方式、缓存状态无关。
5. **可扩展**：气候、地质、地貌、水文过程均通过契约接口替换或追加，管线构建期完成依赖校验。
6. **按需局部扩展**：已输出区块保持不变；向水平边界外扩展只揭示新区域，共享边界无接缝。

## 2. 分层架构

```
┌──────────────────────────────────────────────────────────────────────┐
│ 调用端（EcoNext.Viewer / EcoNext.Headless / 用户代码）                │
└───────────────────────────────┬──────────────────────────────────────┘
                                │ TerrainWorld
┌───────────────────────────────▼──────────────────────────────────────┐
│ 世界层 WorldScaleContext / WorldDefinition                            │
│  不可变世界定义、全局坐标换算、宏观地形、板块构造、气候、大气、洋流、  │
│  地下水解析模型、L0 惰性粗层瓦片（WorldTileSolver）                   │
└───────────────────────────────┬──────────────────────────────────────┘
                                │ RegionSampler / WorldTileSolver
┌───────────────────────────────▼──────────────────────────────────────┐
│ 区域层 RegionScaleContext / RegionGrid                                │
│  固定世界坐标的模拟区（RegionSize × RegionSize + halo）：初始化 → 岩浆喷发  │
│  → 河流侵蚀 → 滑塌 → 海岸 → 冰川 → 风成 → 地下水 → 地表水文 → 河曲 → 均衡 → 土壤 → 环境场 │
└───────────────────────────────┬──────────────────────────────────────┘
                                │ TerrainRegionData / RegionSample
┌───────────────────────────────▼──────────────────────────────────────┐
│ 体素层 VoxelBuildContext / VoxelSampleContext / VoxelChunk            │
│  64 m 区块，N³ + halo 1：密度 → 材料与土壤 → 岩溶 → 次生沉积 → 磨蚀 → 压缩 │
└──────────────────────────────────────────────────────────────────────┘
```

### 2.1 世界层

- `WorldSettings`：不可变初始化记录（种子、统一体素精度、模拟网格、高程范围、压缩误差、缓存容量、地质时间等），`Validate()` 在创建世界时检查全部范围。
- `WorldDefinition`：由 `WorldSettings` 与管线指纹生成的不可变定义。区块物理边长恒为 64 m，`SamplesPerChunk = round(64 / VoxelSizeMeters)`，`VerticalChunkCount` 由垂直范围除以 64 m 推导。
- 输出精度与区域求解解耦：`SimulationVoxelSizeMeters`、`RegionSizeMeters` 和 `RegionHaloMeters` 决定模拟网格；`RegionSize` 是模拟采样数而非输出体素数。
- `WorldScaleContext`：世界层服务聚合点，向区域/体素过程提供 `SampleMacro`、`SampleMacroGradient`、`SampleTectonics`、`SampleClimate`、`SampleAtmosphere`、`SampleOceanCurrent`。
- `WorldTileSolver`：L0 惰性粗层瓦片求解器（Budyko–Fu 产流、填洼、D-∞ 汇流、Strahler 分级河网、解析河槽与三角洲/冲积扇沉积、湖泊），仅内存 LRU 缓存；旧 `CoarseDrainageModel` 已删除。

### 2.2 区域层

- `RegionGrid`：`(RegionSize + 2·Halo)²` 的二维高度/属性网格，包含高程、基准高程、硬度、溶解度、安息角、地层坐标、基岩材料、粒径、降水、气温、蒸发、渗透性、地下水位、入渗、地下水流量、地表水深度/水面、流量、冰川厚度/融水、火山厚度、风积厚度、断层节理密度、均衡调整量、地壳根厚度、埋藏温度、热成熟度、土壤水分/有机质/盐分/风化指数等字段，以及火山、滑坡、海岸、冰川、沙尘与水量收支诊断标量。
- `RegionScaleContext`：区域过程共享上下文，包含 `World`、`Coordinate`、`Grid` 与可写的 `MassBalance`。
- `TerrainRegionData`：区域求解完成后只复制核心区（不含 halo）的字段，供 `RegionSampler` 按全局采样坐标读取。

`RegionSampler` 先将全局输出采样换算为模拟采样坐标：`simulation = global * VoxelSizeMeters / SimulationVoxelSizeMeters`。模拟区按模拟坐标划分：`regionX = floorDiv(simulationX, RegionSize)`，负坐标使用数学向下取整，非整数位置在四个模拟格点间双线性插值。

### 2.3 体素层

- `VoxelBuildContext`：完整存储路径的构建上下文，存储区为 `(N + 2)³`，提供可写密度、材料与坐标换算。
- `IVoxelSampleProcess`：纯函数逐采样路径；默认密度、材料和岩溶过程同时实现两种执行接口。全部过程支持逐采样时，按列共享区域计算并直接流入压缩器。
- `ChunkRepresentation`：实际缓存的常量、降采样或全精度表示，保存 N、M、局部材料、内容指纹与最大误差。
- `VoxelChunk`：不可变输出。`Core`、`StorageDensities`、`StorageMaterialIds` 与 `GetCell` 惰性上采样到原始 N 精度；`Representation` 提供压缩数据。
- `VoxelVolume`：核心体素批量只读数据，布局为 X 最快、Y 次之、Z 最慢。

## 3. 数据流与执行顺序

### 3.1 创建世界

`TerrainWorld.Create(settings, pipeline?, chunkStore?, worldStateStore?)`：

1. `settings.Validate()`。
2. 默认管线 `TerrainPipeline.CreateDefault()` 或调用方提供的管线。
3. 生成 `WorldDefinition`（配置指纹 + 管线指纹）。
4. 构造 `WorldScaleContext`，绑定边界提供器（`GetRegionBoundaries`），执行所有 `IWorldScaleProcess`（默认板块构造的 `Execute` 为空，仅用于注册与指纹）。

### 3.2 生成区块

`GenerateChunkAsync(coord)`：

1. 校验 Z 范围与取消。
2. 先查 `IChunkStore`（键为 `ConfigurationFingerprint + coord`），命中即返回。
3. 在 `_chunks` 字典中用 `Lazy<Task<VoxelChunk>>`（`ExecutionAndPublication`）合并并发请求；构建失败时移除该条目以允许重试，单个等待者取消不影响共享任务或其他等待者。
4. `BuildChunk` 执行体素过程并校验有限密度和合法材料；全部过程实现 `IVoxelSampleProcess` 时逐采样生成，否则使用完整可写存储。
5. 完整 `N³` 生成结束后执行整块减采样，将 `ChunkRepresentation` 写入 `IChunkStore` 并返回。

### 3.3 体素过程读取区域数据

体素过程通过 `RegionSampler.Sample(globalSampleX, globalSampleY)` 读取区域结果。采样首次触发对应模拟区的求解（`GetRegion`，同样用 `Lazy<Task<TerrainRegionData>>` 合并并发）。区域求解内部按 `Pipeline.RegionScaleProcesses` 顺序执行全部区域过程。

**耦合闭环（v0.5）**：`WorldSettings.CoupledIterations`（默认 2，1–5）控制气候↔地形、水文↔侵蚀的重复轮次。第 0 轮执行全部区域过程；若管线存在 `Capabilities.ParticipatesInCoupling` 的过程（河流侵蚀、重力地貌、地下水、地表水文、均衡、土壤），后续轮次只重执行这些过程，并在轮次之间按当前演化后高程重新采样区域气候（2 格步长采样后双线性插值，更新降水、气温、蒸发）。参与过程按轮次均分迭代次数与单步时间，总地质时间守恒；均衡记录上次调整量并只施加增量，地下水为稳态幂等重算。若管线无参与过程则自动退化为 1 轮。

区域过程内部也会调用 `world.SampleMacro/SampleClimate/SampleTectonics/SampleAtmosphere/SampleOceanCurrent` 等世界层解析模型；这些模型都是纯函数，无隐藏状态，因此区域求解可安全并发。

### 3.4 流式批量生成

`StreamChunksAsync(coords)`：

- 对坐标去重并校验；
- 用无界 `Channel<VoxelChunk>`（单读多写）汇集结果；
- `Parallel.ForEachAsync` 以 `MaxConcurrentChunks` 并发调用 `GenerateChunkAsync`，完成即写入通道，因此输出顺序为完成顺序；
- 消费方提前退出时取消生产者并等待收尾。

### 3.5 缓存与清理

- `_regions`：模拟区结果缓存（内存）。
- `_chunks`：仅保留正在构建的区块任务，完成并写入存储后移除。
- `IChunkStore`：区块持久化抽象，默认 `MemoryChunkStore` 按压缩表示字节数执行线程安全 LRU 淘汰。
- `ClearVolatileCaches()`：清空 `_chunks`、`_regions` 与 `IChunkStore` 中当前世界指纹的数据，世界定义保持不变，可按需重建。
- `Dispose()`：取消内部 `CancellationTokenSource`，终止所有后台构建。

## 4. 坐标系统与数据布局

- 水平坐标：全局输出采样坐标 `(long gx, gy)` 支持正负整数；世界坐标 `X = gx * Definition.VoxelSizeMeters`，Y 同理。`RegionSampler` 先换算为独立模拟网格坐标，再双线性采样。
- 纬度约定：`latitude = Y / 111320.0`（度），北半球 Y 为正。
- 垂直坐标：`Z = MinimumElevationMeters + (chunk.Z * N + localZ) * VoxelSizeMeters`，每个 Z 区块覆盖固定 64 m。
- 区块原点 `VoxelChunk.Origin` 是核心区 `(0,0,0)` 体素中心对应的世界坐标。
- 原始精度视图布局：`index = x + (N+2) * (y + (N+2) * z)`；压缩表示使用各自的 M+2 布局，常量块仅一项。
- 体素语义：`Density > 0` 实体，`Density < 0` 非实体（空气或水），`0` 为界面；水体的材料 ID 为 `FreshWater`/`SaltWater`，密度同样为负。
- halo：每个区块在六个方向各多计算 1 格，用于跨区块等值面提取与边界一致性；相邻区块共享采样点的密度与材料逐体素一致，因为所有过程都是全局采样坐标的纯函数。

## 5. 确定性保证

1. **无随机数生成器**：所有随机性来自 `Noise.Hash(x, y, z, seed)` 与由其派生的 `Hash01`，种子参与哈希与坐标偏移。
2. **纯函数模型**：宏观地形、板块构造、气候、大气、洋流、地下水解析模型都是 `(position, definition) -> sample` 的纯函数（宏观地形另提供解析梯度）；区域过程只依赖当前模拟区网格与粗尺度边界；体素过程只依赖区域采样与世界层解析模型。
   **惰性分层瓦片（重构中）**：`WorldTileSolver` 以 `(seed, level, tileX, tileY)` 纯函数按需求解 L0 粗层瓦片，`TileCache` 仅内存 LRU；L0 已承载 Budyko–Fu 产流、填洼、单树汇流、湖泊、解析中心线河槽（Strahler 分级宽深与曲率迁移平滑）与三角洲/冲积扇沉积，边界带 512 m 细节按解析基线归零；`RegionSampler` 的水位/水深/流量读 L0，区域解只保留在边界带内收敛到 L0 的局部高程细节。L0 侵蚀与均衡、旧区域水文路径删除见 `docs/REFACTOR_PLAN.md` Phase 3/4。
3. **迭代顺序固定**：所有数组遍历顺序固定，排序使用显式确定性比较器（按高程降序，平局按索引升序）。
4. **并行无共享写**：每个模拟区、每个区块在独立对象上构建；`Lazy` 保证同一键只计算一次。
5. **缓存键包含指纹**：配置指纹（所有 `WorldSettings` 字段的 SHA-256）与管线指纹（按 Id 排序的 `Id:Version` 列表 + 材料调色板属性，SHA-256）组合，任何参数或过程版本变化都会使旧缓存失效。

## 6. 管线与扩展机制

### 6.1 过程元数据

每个过程实现 `ITerrainProcess`：

- `Id`：稳定唯一标识（如 `terrain.erosion.fluvial`）。
- `Version`：行为或输出变化时递增，进入管线指纹。
- `Dependencies`：依赖的过程 ID 列表。
- `ProvidedFields`：提供的字段名，用于冲突检测。
- `Capabilities`：`IsImplemented`、`SupportsSeasons`、`SupportsWeather`、`SupportsOceanCoupling`、`RequiresNonLocalDrainage`、`UsesMorphologyTemplate`（默认管线必须为 false）、`UnimplementedScope`（显式声明的能力缺口）。

### 6.2 构建期校验

`TerrainPipelineBuilder.Build()` 收集全部过程（宏观地形、地质、气候、可选的大气/洋流/地下水/板块、世界级、区域级、体素级），随后：

1. 检查 `Id` 非空且唯一；
2. 检查 `ProvidedFields` 无重复归属；
3. 检查每个 `Dependencies` 中的 ID 均已注册；
4. 用三色 DFS 检测循环依赖并生成拓扑序；
5. 按拓扑序排列世界级、区域级、体素级过程列表（每层内部只按依赖排序）；
6. 计算管线指纹。

### 6.3 契约报告

`TerrainPipeline.Contracts` 对 18 个契约接口逐一报告是否存在 `Capabilities.IsImplemented = true` 的注册实现。默认管线全部为 `IsImplemented = true`，且不存在 `UsesMorphologyTemplate = true` 的过程（审计清单见 [PROCESS_AUTHENTICITY.md](PROCESS_AUTHENTICITY.md)）。未实现的自然过程应保留接口并如实报告，不得以空实现冒充。

### 6.4 扩展方式

- 替换模型：`UseMacroTerrainModel`、`UseTectonicModel`、`UseGeologyModel`、`UseClimateModel`、`UseAtmosphereModel`、`UseOceanCirculationModel`、`UseGroundwaterModel`、`UseMaterialPalette`。
- 追加过程：`AddWorldScaleProcess`、`AddRegionScaleProcess`、`AddVoxelScaleProcess`。
- 替换/移除过程：`ReplaceRegionProcess(id, p)`、`ReplaceVoxelProcess(id, p)`、`RemoveProcess(id)`。
- 自定义区域过程在 `Execute(RegionScaleContext, CancellationToken)` 中读写 `context.Grid`；自定义体素过程在 `Execute(VoxelBuildContext, CancellationToken)` 中读写 `Densities`/`MaterialIds`。

## 7. 模拟区边界一致性

- 每个模拟区带 `RegionHaloSize`（默认 24）格 halo，区域过程在完整网格（核心 + halo）上计算；`TerrainRegionData` 输出核心区。
- 非局部场（填洼、D-∞ 汇流、湖泊、河槽刻蚀、侵蚀、挠曲均衡）由 L0 惰性粗层瓦片 `WorldTileSolver` 唯一求解（默认 32 m 格距 / 16 km 瓦片、512 m 边界带细节归零、仅内存 LRU 缓存，单瓦片基础数组约 68 B/节点 + 解析段索引）；`SampleCoarseHydrology` 对外提供 L0 连续场（背景高程双三次插值、湖格恒水面延拓插值、最近河段解析抛物线横断面与像素足迹低通、流向在河道内取中心线切向）。
- 区域水文 `SurfaceHydrologyProcess`（v19）只读取 L0 水面/水深/流量并同步到区域网格；`RegionSampler` 在精确世界坐标读取 L0 解析河槽与独立水面，局部高程细节在区域边界带收敛到 0 且在河槽/湖床核心归零，避免区域噪声刺穿水面；河道与湖泊水深平滑到水边、不做硬阈值截断；不再有区域级填洼/汇流或结果混合。
- `MassWastingProcess` 在最后对核心区做边界混合：边缘 `transition` 格内将高程向 `BaseElevation` 平滑拉回，使侵蚀位移在模拟区边缘连续归零，并把调整量记入 `MassBalance.BoundaryAdjustment`。
- 区域过程从 `TerrainRegionData` 输出时只保留核心区，`RegionSampler` 对任意全局采样坐标映射到对应模拟区的核心区，因此负坐标与跨区采样一致。

## 8. 地质时间的统一作用

`GeologicalTime` 内部工具把所有时间相关过程统一到 `WorldSettings.GeologicalTimeYears`：

- `Scale = clamp(GeologicalTimeYears / 1_000_000, 0.05, 100)`；
- `Iterations = clamp(round(baseIterations * sqrt(Scale)), 1, maxIterations)`；
- `StepYears = GeologicalTimeYears / iterations`（地质时间为 0 时为 0）。

时间只改变迭代次数、单步年数或强度系数，不切换地貌阶段或类型；`WorldSettings.TimeStepYears` 可显式固定时间步长用于时间步收敛验证。各过程的具体用法见 ALGORITHMS.md。

## 8.1 v0.4 能力开关与兼容管线

- `WorldSettings` 新增开关：`TectonicEvolutionEnabled`、`IsostasyEnabled`、`DiagenesisEnabled`、`EruptionPhysicsEnabled`、`FractureAnisotropyEnabled`（默认均开启）及物理参数 `IsostasyElasticThicknessMeters`、`CrustDensityKgPerCubicMeter`、`MantleDensityKgPerCubicMeter`、`GeothermalGradientKelvinPerMeter`、`TimeStepYears`。
- 默认管线注册 `MagmaEruptionProcess` 与 `IsostasyProcess`，不再注册形态模板 `VolcanicProcess`；地表水文默认关闭曲流经验偏移。
- `TerrainPipeline.CreateLegacyV03()` 保留旧版结构实现（旧形态模板火山与曲流经验偏移）；v0.6 噪声优化改变全部输出并更新黄金快照为 `Snapshots/v0.6.json`，不再保留 v0.3 逐区块兼容回归。

## 8.2 v0.5 物理化开关

- `PhysicalClimateEnabled`（地表能量平衡、反照率、云/海冰、地形风场）、`PhysicalHydrologyEnabled`（Green-Ampt、Manning 河槽、湖泊蒸发、分级泥沙）、`PhysicalSurfaceProcessesEnabled`（滑坡力学、沿岸输沙、冰川物质平衡、沙尘、岩溶化学）、`SoilGenesisEnabled`（土壤雏形）、`CoupledIterations`（耦合轮数）。
- 默认管线区域顺序新增 `SoilProcess`（依赖 `terrain.geology.isostasy`）；关闭全部 v0.5 开关并设 `CoupledIterations = 1` 时各过程回到 v0.4 及更早的兼容实现。

## 8.3 v0.6 局地地貌过程与噪声

- 默认管线新增区域过程 `MeanderMigrationProcess`（依赖 `terrain.hydrology.surface`）与体素过程 `SpeleothemProcess`（依赖 `terrain.voxel.karst`）、`AeolianAbrasionProcess`（依赖 `terrain.voxel.karst`，内部按序调用岩溶与次生沉积判定固体剖面）；均保持 `IVoxelSampleProcess` 纯采样路径，默认管线仍为全逐采样管线。
- 次生沉积与磨蚀过程通过 `ConditionalWeakTable` 按列对象缓存列剖面/风场，仅在洞穴空腔或干旱区近地面体素按需计算邻列，避免粗精度区块产生额外开销；关闭对应开关时过程直接返回前序结果，不残留任何形态。
- 噪声实现：16 单位梯度表 + 倍频旋转（见 ALGORITHMS §1.9），公开入口 `TerrainNoise`。

## 8.4 v0.7 地表环境场

- 默认管线区域顺序新增 `EnvironmentProcess`（依赖 `terrain.soil.genesis`，参与耦合闭环，幂等重算环境因子场）。
- `TerrainWorld` 新增 `EcoCells`（`EcoCellGrid`，边长 `EcoCellSizeMeters` 默认 4 m）与 `SampleEnvironment` / `SampleEnvironmentCell`；环境场与体素精度解耦。
- Viewer `MapLayer` 新增 8 个环境因子图层，精细瓦片经 `SampleEnvironment` 采样，宏观概览用解析气候近似。

## 8.5 v0.8 生态位模拟与植被

- 新增 `EcoNext.Ecology` 命名空间：`PlantSpecies`/`PlantSpeciesBuilder`、`SpeciesFitnessProfile`/`FitnessCurve`/`IFitnessFunction`、`EcologySettings`、`NicheSimulator`、`VegetationGrid`/`VegetationSample`、`VegetationWorld`、`ExampleSpeciesPool`。
- 生态位模拟与地貌过程解耦：不注册为区域/体素过程，不改变地形与体素输出；`TerrainWorld.SetVegetation` 建立植被会话，`SampleVegetation`/`SampleVegetationCell` 按需计算并缓存模拟区植被网格（固定物理模拟间距，独立于体素精度），`ClearVolatileCaches` 清理缓存。
- `NicheSimulator` 在模拟区网格上以并行逐单元更新 + 双缓冲生物量数组实现确定性演替；结果仅依赖物种列表、配置与环境场，不含群系/气候带规则或掩码；物种列表或性状变化改变指纹并使缓存失效。
- 体素材料过程不再放置 `GrassSod`（材料仍保留在调色板），Viewer/Headless 新增 5 个植被图层并默认加载 `ExampleSpeciesPool`。

## 8.6 v0.9/v0.10 网格提取与消费接口

- 新增 `EcoNext.Meshing` 命名空间：`MarchingCubesMesher.Build(VoxelChunk)` 用 Marching Cubes 将区块密度场提取为 `TerrainMesh`（顶点、法线、逐顶点材料、三角形索引），在原始精度 `(N+2)³` halo 存储上遍历 `(N+1)³` 立方体；顶点以全局格边低坐标端点为键去重，规范立方体梯度给出跨区块一致的法线，可表达洞穴与内部空腔；`SurfaceNetsMesher` 保留为兼容提取器。
- `TerrainWorld.GenerateMeshAsync` 封装“生成区块 + 网格提取”；`Constant` 区块直接返回空网格；核心库不依赖任何图形/UI API。
- 测试覆盖：网格拓扑与法线—绕序一致性、正/负坐标相邻区块边界面顶点一致、常量区块空网格、封闭洞穴空腔提取与朝向空腔内部的法线。
- 新增 `EcoNext.Query` 查询接口：`QueryColumnAsync`（整列密度/材料与地表定位）、`RaycastAsync`（半体素步进 + 二分细化 + 密度梯度法线）、`SearchVoxelsAsync`（包围盒与材料/高程/密度/数量过滤）、`VegetationWorld.QueryRange`（植被范围检索）；`RegionSampler` 转发环境场与植被采样。查询全部按需生成并复用区块缓存，不改变模拟输出。
- 新增 `EcoNext.Serialization`：`TerrainSnapshot` 以版本化二进制保存世界元数据（种子、指纹、过程版本、物种指纹、调色板）与区块压缩表示（含 halo 与内容指纹）；`ImportInto(TerrainWorld)` 在指纹匹配时把区块导入世界存储，命中后与重新生成逐样本一致。
- 植被反馈与生态动态：`SpeciesFeedbackTraits` 定义逐物种反照率/蒸腾/截留/粗糙度/固土性状，`VegetationGrid.GetFeedback` 聚合成 `VegetationFeedback`；`VegetationFeedbackCoupler.Apply` 将其映射为环境采样调整（温度/GDD、土壤水与持水、有机质/养分/土层、风速与稳定性）。`NicheSimulator` 增加凋落物池与分解成土、可选确定性火灾（起火—4 邻域扩散—耐火差异—火后更新），燃烧损失计入累计损失保持生物量守恒。闭环耦合由 `VegetationWorld.GetCoupledGrid`/`SampleCoupled` 以“环境→植被→反馈环境→植被”迭代实现，首轮即未耦合基线，按生物量相对变化收敛或达到最大轮数，结果按区块与配置指纹缓存；地形区域过程与体素输出保持不变。

## 9. 查看器与无窗口工具

`EcoNext.Headless` 仅引用核心库；`EcoNext.Viewer` 引用核心库，并仅在自身项目引用 Silk.NET 2.23.0（`Direct3D11`、`Direct2D`、`Direct3D.Compilers`、`DXGI`，MIT）获取 GPU 渲染能力，不反向影响类库：

- `TerrainMapControl`：WinForms 控件，米制视图：维护视口中心（世界米）与缩放（px/m），左下角绘制米制比例尺。视口内按 64 m 区块异步生成 `TerrainTile`，用信号量限制并发，按到视口中心的距离优先请求；顶部工具栏“概览”按钮手动切换：启用时由 `OverviewSampler` 直接采样解析模型生成宏观概览，关闭时始终显示精细瓦片。绘制使用 Direct2D HWND RenderTarget（`D2DSurface` 封装 COM 资源、DirectWrite 文本、位图上传缓存与 `Bitmap` 导出）；PNG 导出使用内存 DC RenderTarget。
- `TerrainTileBuilder`：对区块列的所有 Z 区块做俯视扫描，生成材料/标量/地下密度位图；光照使用含外圈 1 像素的连续高程场以避免瓦片接缝。
- `MapLayers`：图层名称、图例、数值格式化、色带插值与板块着色。
- `Terrain3DControl`：按相机目标所在区块列采样四角地表高程确定垂直区块范围，调用 `TerrainWorld.GenerateMeshAsync` 并行提取 Marching Cubes 网格并合并为 GPU 顶点/索引缓冲；网格半径由 `MeshRadiusChunks` 控制（0 自动：按体素精度与网格预算选择，固定值 1..32 区块），`BindWorld` 按覆盖范围适配默认视距；Direct3D 11 设备与交换链渲染（HLSL 编译着色器、常量缓冲、深度缓冲、无背面剔除双面绘制、距离雾、线框模式），支持离屏纹理读回导出 PNG。
- `SectionProfileControl`：联动地图视口沿中心 X 轴采样 `RegionSampler` 与 `VegetationWorld`（水平窗宽限制为一个模拟区），使用 Direct2D + DirectWrite 绘制分层剖面、地下水位、水体、冠层与根系；`MainForm` 组织参数面板（种子/体素/地质时间/物种列表）、3D 切换、线框开关、3D 范围滑块、区块边界与剖面开关及 PNG 导出。
- `EcoNext.Headless`：统一 `HeadlessOptions` 解析参数（支持 `--key=value`），构造 `TerrainWorld`，按 scale 选择瓦片或概览路径输出 PNG；`--seeds` 批量输出多种子截图；`--export-obj` 调用 `TerrainWorld.GenerateMeshAsync`（Marching Cubes 网格）导出指定区块范围的 Wavefront OBJ（顶点/法线/三角面与逐面材料）。
