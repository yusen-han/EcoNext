# EcoNext

EcoNext 是一个独立的 C# 程序化地形生成库（`.NET 11`）。它以确定性的噪声场、解析式气候/大气/洋流模型和一套地貌演化过程，从零生成具有地理因果关系的地形，并输出三维体素密度场与逐体素材料，可用于渲染、网格提取、寻路、模拟与持久化。

核心库本身不依赖平台 API、UI 框架、真实 DEM 或任何第三方包，只使用 .NET 自带能力与项目内实现的算法。仓库另含一个 WinForms 地形查看器 `EcoNext.Viewer` 和一个无窗口截图工具 `EcoNext.Headless`，用于调试、观察与自动化截图；查看器仅在自身项目引用 Silk.NET 2.23.0（MIT）作为 Direct2D/Direct3D 11 渲染后端。

## 特性概览

- **分形噪声**：2D/3D Simplex 噪声、Fbm、Ridged 噪声、确定性哈希；Worley 细胞噪声仅用于板块构造系统。
- **板块构造**：Worley 细胞划分岩石圈板块，判定会聚 / 张裂 / 转换边界与地幔柱热点，输出地壳性质、抬升沉降、火山与地震活动；板块随地质时间平移与欧拉旋转，边界类型随时间改变，洋壳年龄驱动半空间冷却热沉降。
- **宏观地形**：域扭曲分形场决定陆洋格局与海岸线；板块构造只作为地下应力与造山/火山的数据指导，经噪声平滑混合后放大或抑制既有地形，不直接决定陆洋边界。
- **连续岩性分型**：由降水/蒸发、海陆位置、气温、火山、构造抬升、埋深与沉积供给平滑加权 14 种岩性的连续占比，无离散硬边界；力学、溶蚀、粒径与渗透性按占比加权；埋深—温度—时间成岩变质演化并新增蒸发岩、含有机质泥岩、冲积物与洪积物；断层节理密度增强侵蚀与岩溶。
- **岩浆房—喷发过程**：连续熔融供给、岩浆房压缩升压与破裂喷发旋回；宾汉熔岩流、库仑摩擦火山碎屑流、Stokes 火山灰沉降与顶板塌陷形成破火山口，形态由堆积与塌陷涌现，无形态模板。
- **均衡**：Airy 均衡 + 岩石圈弹性薄板挠曲，剥蚀卸载回弹、沉积/火山加载沉降，并记录地壳根厚度。
- **气候与大气**：解析式三圈环流（气压带、风带、湿度带）、地转风 + Ekman 偏转、大洋环流（风应力 Ekman 流 + 热盐流 + 中尺度涡旋）；地表能量平衡（短波/长波/感热/潜热）求解地表温度，反照率随海冰与积雪变化，云量、降水效率与能量限制潜在蒸发，地形加速与粗糙度风场，输出降水、蒸发、气温、积雪与融雪。
- **侵蚀、沉积与水文**：Green-Ampt 入渗与超渗/蓄满产流、临界起动剪应力 + Manning 河槽宽深、湖泊蒸发与水位演化、可闭合水量收支；河流功率侵蚀与 Shields 起动的悬移/推移质分级输运（Exner 守恒）；无限边坡安全系数触发滑坡与沿程摩擦沉积；SMB 风浪 + CERC 沿岸输沙收支；Glen 冰流与冰川物质平衡守恒；Bagnold 风成输沙与 Gillette 沙尘；Darcy 稳态地下水与基流。
- **土壤与岩溶**：Heimsath 稳态成土厚度函数；土壤雏形（水分、风化、有机质、盐分）；土壤 CO₂/温度/流速/饱和度控制的方解石溶蚀 + 三维裂隙网络 + 梁弯曲顶板塌陷形成溶洞；洞穴次生沉积（石钟乳/石笋/石柱）由裂隙滴率、CO₂ 脱气与质量守恒生长。
- **局地地貌**：高度衰减跃移通量与硬度/缺陷控制的风蚀磨蚀（掏蚀与上覆硬层保护形成风蚀蘑菇/雅丹状差异侵蚀）；弯道环流外岸侧蚀与内岸点坝沉积的河曲迁移、模态增长波长与截弯牛角湖模拟。
- **噪声质量**：Simplex 16 方向单位梯度 + 倍频旋转 Fbm/Ridged，消除地表网格伪影；公开 `TerrainNoise` 入口与 SIMD 批量接口。
- **SIMD 内核**：批量噪声（AVX2 哈希 + 梯度 gather）、批量正常水深（四路并行二分 + 向量 Halley 立方根）、均衡 FFT 蝶形/频域/残差、地表产流 8 路向量化；非 AVX2 平台自动回退。
- **耦合闭环**：气候↔地形、水文↔侵蚀多轮迭代（`CoupledIterations`，轮次间按演化后高程刷新区域气候，参与过程分摊迭代时间保持总地质时间守恒）。
- **地表环境场**：土壤质地/容重/持水特征/pH/CEC/氮磷钾/厚度/排水指数、盐分与氮素收支、近地表温度、GDD、无霜期、极端低温、坡向光照与地形遮蔽、风暴露、地表稳定性；统一 `EnvironmentSample` 与生态单元网格 `EcoCellGrid`（默认 4 m，与体素精度解耦）。
- **生态位模拟与植被**：调用方物种列表（通用性状 + 强类型适应度曲线，不含群系/气候带字段），按限制因子/加权几何平均、冠层光照衰减、根系水分养分竞争、扩散限制、空间排斥与干扰更新演替，输出逐物种组成与结构（覆盖度、LAI、生物量、碳、冠层高度、株数密度、优势种、功能型占比）；群系为竞争涌现结果，无群系掩码；`VegetationWorld` 按模拟区缓存且缓存键含物种/配置指纹。
- **地质时间**：`WorldSettings.GeologicalTimeYears` 只调节各过程的迭代次数与强度，不切换地貌阶段；洞穴等特征随时间自然形成、成熟与塌陷消失。
- **三维体素与压缩**：区块物理尺寸固定为 `64 m` 立方，统一精度完整生成 `N³` 采样 + 1 格 halo；输出按整块内容使用单样本、统一降采样或全精度表示，并可惰性上采样读取。内置 25 种材料。
- **流式生成与缓存**：固定世界坐标的模拟区与输出区块分离，支持正负坐标动态扩展、并行流式生成、确定性缓存键与可替换存储接口。
- **图形化查看器**：正上方正交投影 2D 地图（Direct2D 渲染，缩放、平移、种子与精度切换、地貌/环境/植被调试图层、低倍宏观概览）与透视投影 3D 地形视图（Marching Cubes 网格 + Direct3D 11，支持洞穴线框调试）；支持输出采样数、压缩误差诊断和无窗口截图。

## 仓库结构

```
EcoNext/                 核心类库（net11.0，无 UI 依赖）
  Abstractions/          世界定义、坐标、过程契约与采样结构
  Internal/              噪声（Simplex/Fbm/Ridged/Worley/哈希）与网格工具
  Processes/
    Geology/             板块构造、宏观地形、连续岩性分型、区域初始化
    Volcanic/            火山过程
    Atmosphere/          解析式大气环流
    Ocean/               解析式大洋环流
    Climate/             解析式气候模型
    Erosion/             水力侵蚀与泥沙输运、重力滑塌
    Coastal/             海岸侵蚀与浅海沉积
    Glacial/             冰川物质平衡、冰流与磨蚀
    Aeolian/             风成侵蚀与输运
    Hydrology/           区域地下水（Darcy）与地表水文（填洼/D8/河网）
    Soil/                土壤雏形（水分、风化、有机质、盐分）
    Environment/         地表环境因子场
    Caves/               洞穴次生沉积
  Environment/           环境因子物理、统一 EnvironmentSample、生态单元网格
  Ecology/               植物物种与适应度曲线、生态位模拟器、植被网格/查询会话、示例物种池
  Voxels/                体素密度、材料与土壤、岩溶化学溶蚀、材料调色板
  World/                 世界级上下文、区域网格、过程管线、采样器、地质时间
  Streaming/             区块存储接口与内存实现
EcoNext.Viewer/          WinForms 地形查看器（net11.0-windows，Silk.NET Direct2D/Direct3D 11 渲染）
EcoNext.Headless/        无窗口命令行截图工具
EcoNext.Tests/           MSTest 自动化验收与黄金快照
.github/workflows/       Windows/.NET 11 持续集成
CHANGELOG.md             版本变更记录
docs/
  ARCHITECTURE.md        架构、数据流、确定性、缓存与扩展机制
  ALGORITHMS.md          全部算法的原理、公式、参数与实现位置
  API.md                 公共 API、配置项、材料表与示例
  ROADMAP.md             版本计划：v0.3 至 v0.10 及后续演进的目标、范围与验收标准
  PERFORMANCE.md         多精度生成、压缩与吞吐实测基线
PRD.md                   产品需求与验收标准
EcoNext.slnx             解决方案
```

## 环境要求

- .NET SDK 11（`net11.0`）
- 查看器与无窗口截图工具仅支持 Windows（WinForms，`net11.0-windows`）
- 核心库跨平台

## 构建与测试

```bash
dotnet build EcoNext.slnx -c Release
dotnet test EcoNext.slnx -c Release --no-build
# 或仅构建核心库
dotnet build EcoNext/EcoNext.csproj -c Release
```

`EcoNext.Tests` 使用 MSTest，覆盖 PRD 验收、并发取消与缓存、管线校验及默认世界黄金快照。算法有意改变输出时，应递增对应过程 `Version`，记录 `CHANGELOG.md`，并用 `ECONEXT_UPDATE_GOLDEN=1 dotnet test EcoNext.Tests -c Release --filter FullyQualifiedName~GoldenSnapshotTests` 更新快照后重新运行完整测试。

## 快速开始

```csharp
using EcoNext;

using var world = TerrainWorld.Create(new WorldSettings { Seed = 5 });

// 生成单个区块
var chunk = await world.GenerateChunkAsync(new ChunkCoordinate(0, 0, 1));
VoxelCell cell = chunk.Core.GetCell(0, 0, 0);
float density = cell.Density;        // >0 实体，<0 空气/水，0 为地表界面
ushort materialId = cell.MaterialId;

// 并行流式生成一批区块（完成顺序输出，重复坐标只输出一次）
await foreach (var c in world.StreamChunksAsync(
[
    new ChunkCoordinate(1, 0, 1),
    new ChunkCoordinate(-1, 0, 1)
]))
{
    // 消费 c.Core 或带 halo 的 StorageDensities / StorageMaterialIds
}

// 按世界坐标直接采样解析模型（调试或外部可视化）
var macro = world.SampleMacroTerrain(2048, 2048);
var tectonics = world.SampleTectonics(2048, 2048);
var climate = world.SampleClimate(2048, 2048);
var air = world.SampleAtmosphere(2048, 2048, macro.InitialElevationMeters);
var current = world.SampleOceanCurrent(2048, 2048);
```

### 运行查看器

```bash
dotnet run --project EcoNext.Viewer -c Release
# 指定统一体素精度
dotnet run --project EcoNext.Viewer -c Release -- --voxelSize 0.5
```

- 米制视图：视口中心、缩放（`px/m`）、状态栏坐标与左下角比例尺均以米/千米表示，与体素精度无关；切换精度时保持同一物理视口。缩放范围 `0.02–1024 px/m`，滚轮以鼠标位置为锚点，左键拖动平移，`Home` 重置为居中显示一个 64 m 区块，`+`/`-` 键盘缩放。
- 视口内可见区块数/体素量超出预算或单区块小于 2 像素时自动切换为宏观概览（以区块列为单元直接采样解析模型），可查看数百公里范围；放大后自动切回精细瓦片。
- 工具栏「3D 视图」切换到透视投影渲染：区块密度场经 Marching Cubes 提取网格（支持洞穴），由 Direct3D 11 硬件管线绘制（深度缓冲、双面绘制、距离雾），线框开关用于洞穴调试；3D 模式下第二行“3D 范围”滑块调节网格覆盖范围（0 自动，1..32 区块半径）；左键拖动平移相机目标，右键拖动旋转方位/俯仰，滚轮缩放视距，Home 重置。地图与剖面视图使用 Direct2D/DirectWrite。
- 工具栏可切换 16 个图层：地表材料、高程、水深、河网流量、降水、气温、潜在蒸发、气压、相对湿度、近地面风、洋流、板块构造、火山活动、地下密度、输出采样数、压缩误差。
- 第二行滑块：地表材料图层支持“从截面向下扫描”（截面高度滑块，观察地下岩层）；地下密度图层可设置统计高度区间（如 `-200~100 m`），以该列区间内非空气、非水固体体素占比着色。
- 状态栏显示采样坐标、世界坐标、当前图层数值与加载进度。

### 无窗口截图

```bash
dotnet run --project EcoNext.Headless -c Release -- shot.png --layer Elevation --centerX 64 --centerY 64 --scale 1.26 --width 1306 --height 800
# 支持 --seed / --section / --densityMin / --densityMax / --time / --voxelSize
# 五档真实地形性能基准
dotnet run --project EcoNext.Headless -c Release -- --bench
```

`--scale` 小于 1 时使用宏观概览渲染，否则按瓦片渲染并输出 PNG。

## 默认管线

`TerrainPipeline.CreateDefault()` 启用的模型与过程（已按依赖拓扑排序）：

| 阶段 | 实现 | 契约 / 说明 |
| --- | --- | --- |
| 板块构造 | `PlateTectonicsModel` | `ITectonicModel` / `ITectonicProcess`，输出板块边界、抬升沉降、火山与地震活动、洋壳年龄与热沉降 |
| 宏观地形 | `ContinuousMacroTerrainModel` | `IMacroTerrainModel`，消费板块采样（含洋壳热沉降） |
| 地质岩性 | `LayeredGeologyModel` | `IGeologyModel`，14 种岩性连续占比、成岩变质与断层节理密度 |
| 气候 | `AnalyticClimateModel` | `IClimateModel`，消费大气与洋流采样 |
| 大气 | `AnalyticAtmosphereModel` | `IAtmosphereModel` |
| 洋流 | `AnalyticOceanCirculationModel` | `IOceanCirculationModel` |
| 地下水（解析） | `AnalyticGroundwaterModel` | `IGroundwaterModel`，世界尺度点查询 |
| 区域过程 | `RegionInitializationProcess` → `MagmaEruptionProcess` → `FluvialErosionProcess` → `MassWastingProcess` → `CoastalErosionProcess` → `GlacialErosionProcess` → `AeolianErosionProcess` → `GroundwaterProcess` → `SurfaceHydrologyProcess` → `MeanderMigrationProcess` → `IsostasyProcess` → `SoilProcess` → `EnvironmentProcess` | 区域网格初始化、岩浆喷发、分级泥沙侵蚀、边坡力学、海岸收支、冰川、风成沙尘、地下水、物理水文、河曲迁移、均衡、土壤雏形、地表环境场 |
| 体素过程 | `VoxelDensityProcess` → `VoxelMaterialProcess` → `KarstChemicalWeatheringProcess` → `SpeleothemProcess` → `AeolianAbrasionProcess` | 密度、材料与土壤、岩溶化学溶洞、洞穴次生沉积、风蚀磨蚀 |

默认配置：种子 `5`，地质时间 `1,000,000` 年，64 m 区块以 `16 m` 精度完整生成 `4³` 核心采样 + halo `1`，模拟区物理尺寸 `4096 m`、模拟间距 `16 m`、halo `384 m`，垂直范围 `-2048..4096 m`（96 个垂直区块），海平面 `0 m`。v0.4–v0.6 能力开关（板块演化、均衡、成岩变质、喷发物理、断层各向异性、物理气候/水文/地表过程、土壤雏形、洞穴次生沉积、风蚀磨蚀、河曲迁移）默认全部开启，`CoupledIterations = 2`；旧版形态模板火山与经验曲流偏移仅保留于 `TerrainPipeline.CreateLegacyV03()` 旧结构管线。

## 扩展方式

```csharp
var pipeline = TerrainPipelineBuilder.CreateDefault()
    .UseClimateModel(customClimate)
    .UseTectonicModel(customTectonics)
    .AddRegionScaleProcess(customRegionProcess)
    .Build();

using var world = TerrainWorld.Create(new WorldSettings(), pipeline);
```

过程需提供稳定的 `Id`、`Version`、`Dependencies` 与 `ProvidedFields`。管线构建时会检查重复 ID、字段冲突、缺失依赖与循环依赖；行为或输出变化时应递增版本，使缓存指纹同步更新。

已定义的扩展契约：

- 气候与耦合：`IClimateModel`、`IAtmosphereModel`、`IOceanCirculationModel`
- 地质：`ITectonicProcess`、`ITectonicModel`、`IVolcanicProcess`、`IIsostasyProcess`
- 地貌过程：`IFluvialErosionProcess`、`IMassWastingProcess`、`IGlacialProcess`、`ICoastalProcess`、`IAeolianProcess`、`IChemicalWeatheringProcess`
- 水文与沉积：`ISurfaceHydrologyModel`、`IGroundwaterModel`、`ISedimentTransportProcess`、`ISoilFormationProcess`
- 数据存储：`IChunkStore`、`IWorldStateStore`

`TerrainPipeline.Contracts` 报告各契约是否已有注册实现；默认管线已为所有已定义契约提供实现。

## 文档

- [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)：分层架构、世界/区域/体素三级数据流、确定性、缓存与并行模型、扩展机制。
- [docs/ALGORITHMS.md](docs/ALGORITHMS.md)：逐一讲解库内全部算法（噪声、板块构造、宏观地形、岩性、火山、大气、洋流、气候、侵蚀、水文、地下水、岩溶、体素、渲染等）。
- [docs/API.md](docs/API.md)：公共 API、配置项、材料表、过程清单与使用示例。
- [docs/ROADMAP.md](docs/ROADMAP.md)：版本计划（当前 v0.10 及后续演进）。
- [docs/PROCESS_AUTHENTICITY.md](docs/PROCESS_AUTHENTICITY.md)：去伪模拟审计清单、v0.4–v0.8 处置结果与显式声明的能力缺口。
- [docs/PERFORMANCE.md](docs/PERFORMANCE.md)：多精度生成、压缩与吞吐实测基线。
- [CHANGELOG.md](CHANGELOG.md)：版本变更与过程基线更新记录。
- [PRD.md](PRD.md)：产品定位、约束、实现范围与验收标准。
