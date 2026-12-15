# EcoNext 地形生成器 PRD

## 1. 产品定位

EcoNext 是一个独立的 C# 地形生成库，目标框架为 `.NET 11`。它以确定性的程序生成和地貌演化过程创建自然地形，输出三维体素密度场及逐体素材料，供渲染、网格提取、寻路、模拟和持久化系统使用。

库不依赖平台 API、UI 框架、真实 DEM 或第三方包，仅使用 .NET 自带能力和项目内实现的算法。

## 2. 产品目标

1. 地形具有连续的地理、地质和水文因果关系。
2. 输出真正的三维密度数据，每个体素均可绑定材料。
3. 同一世界首次生成后，可按需向水平边界外局部扩展。
4. 扩展结果与请求顺序、并发方式和缓存状态无关，共享边界无接缝。
5. 气候、地质和地貌过程可替换、可组合、可扩展。
6. 相同世界定义在同一 .NET 运行时上生成一致结果。

## 3. 硬性约束

- 保持独立类库，不引入平台 API 或 UI 框架。
- 不使用生物群系掩码、宏观地形标签掩码或 Worley 噪声驱动地形。
- 不以“山地”“盆地”“森林”等离散标签直接切换高度或生成规则。
- 海洋、大陆、山地、丘陵、盆地和高原由连续物理场共同形成。
- 未加载区域不能被当作平地、空气或零水流区域。
- 已输出区块在同一世界定义下保持不变；扩展只揭示新区域。
- 首版未实现的自然过程必须保留明确接口和能力状态，不能以空实现冒充已完成模拟。

## 4. 当前实现范围

### 4.1 宏观地形与地质

- 使用带种子坐标平移的分形噪声、域扭曲和连续山脊函数。
- 以地壳厚度、海陆地壳比例、构造抬升、沉降、侵蚀基准面、起伏潜力和沉积供给构建宏观地形。
- 通过褶皱、地层坐标和岩性差异控制抗蚀性、溶解性、安息角及沉积粒径。
- 海陆及各类地貌由连续场和侵蚀演化涌现，不输出驱动地形的生物群系标签。

### 4.2 气候与大气

`AnalyticAtmosphereModel` 实现 `IAtmosphereModel`（默认启用）：

- 三圈环流：赤道低压、副热带高压、副极地低压、极地高压的气压带。
- 近地面风带：信风（东风）、西风带（西风）、极地东风，经向分量随环流圈交替并按半球翻转；叠加盛行风与涡旋扰动。
- 湿度带：上升带（赤道、60°）湿润，下沉带（30°、极地）干燥，海洋性与迎风坡抬升增湿。
- 输出气温、气压、相对湿度与风矢量；`TerrainWorld.SampleAtmosphere` 可供外部读取。

`AnalyticClimateModel` 消费大气与洋流采样：

- 由大气模型提供气温、气压、湿度与风速，叠加海表温度距平的海洋性调节。
- 非线性水汽供给叠加迎风坡抬升与雨影（约 3 km 上风距离），形成湿润山地与背风干旱区的显著降水差异。
- 输出降水、蒸发、相对湿度、积雪与融雪；蒸发作为潜在蒸发量写入区域网格参与产流计算。
- 能力标志开启海洋耦合，仍关闭季节与天气。

### 4.3 侵蚀、沉积与水文

- 水力侵蚀根据坡度、水流、挟沙能力和岩石硬度进行侵蚀与沉积。
- 记录侵蚀、沉积、输出、悬移和边界修正的质量收支。
- 重力滑塌按岩性安息角搬运物质，形成坡面碎屑和山麓过渡。
- 海岸过程 `CoastalErosionProcess`：以邻域开阔度、洋流流速、海陆地壳比例与近地面风速计算波浪能量；对海崖向海平面略下方侵蚀后退，在浅水高能区冲刷、低能区沉积，并按能量分选沉积物粒径。
- 地表水文 `SurfaceHydrologyProcess`：优先队列填洼后按 D8 最陡下降累积流量，并汇入粗尺度边界入流。初始流量取有效径流 `max(0, 降水 - 0.55 × 潜在蒸发)`，干旱区径流为零；累计流量超过阈值（`7×10⁵ m³/yr`）才形成河道，按流量确定河宽（1–4.5 体素）与河深，下切河谷并写入水面，使河流以淡水体素呈现；湖泊需自然水深超过阈值且存在有效径流，浅海保证至少一个体素水深，干洼地保持干地。
- 粗尺度排水模型为模拟区提供有符号的共享水位、水流和沉积通量。
- 化学溶蚀仅在可溶岩、适当深度和地下水条件满足的位置生成受限洞穴。

### 4.3.1 洋流

`AnalyticOceanCirculationModel` 实现 `IOceanCirculationModel`：

- 纬向风生流带：赤道至 30° 向西、30°–60° 向东、60° 以上向西。
- 盛行风漂流、科氏偏转（北右南左）与中尺度涡旋扰动。
- 输出海表温度（含向极暖流增温、向赤道寒流降温）与盐度（副热带高盐、赤道与高纬偏淡）。
- 默认管线启用，并向气候模型与海岸过程提供采样；`TerrainWorld.SampleOceanCurrent` 可供外部读取。

### 4.4 三维体素与材料

- 默认区块核心为 `64×64×64`，带一格完整 halo。
- halo 是核心区外的重叠采样层，用于跨区块等值面提取和边界一致性检查。
- 密度正值表示实体，负值表示空气或水，零值表示地形界面。
- 核心区与存储区均采用 X 最快、Y 其次、Z 最后的连续布局。
- 地下按地层逐体素赋岩性，地表按坡度、温湿度和沉积环境赋覆盖材料。
- 内置空气、花岗岩、玄武岩、砂岩、石灰岩、页岩、土壤、沙、砾石、雪、冰、淡水、咸水、黏土和草皮材料。
- 水体与水下固体河床分别表达。

### 4.5 流式生成与缓存

- 固定世界坐标的模拟区与输出区块分离；同一模拟区只计算一次。
- 侵蚀位移在模拟区边缘连续归零，相邻区域共享同一基准。
- 单块生成、批量异步流和后续局部扩展共用同一世界会话。
- 并发请求合并相同依赖，输出顺序为完成顺序。
- 缓存键包含世界种子、参数指纹、过程 ID/版本和全局坐标。
- 提供内存区块/边界状态存储及可替换的持久化接口。
- 支持取消和可重建缓存清理。

### 4.6 图形化测试工具

- `EcoNext.Viewer` 为独立的 WinForms 可执行项目，不向类库引入任何 UI 依赖。
- 采用正上方垂直正交投影：每个体素列取最上层非空气体素决定材料颜色，地表水按水深渐变着色，陆地区域叠加西北光源晕渲。
- 支持滚轮以鼠标位置为锚点缩放（0.0625–64 px/体素）、左键拖动平移、种子切换与视图重置；视口内区块按需异步生成并缓存。
- 缩放低于 1 px/体素时切换为宏观概览：以区块列为单元直接采样解析模型（宏观地形、气候、大气、洋流）着色，可查看数百公里范围；放大后自动切回精细瓦片。
- 工具栏可切换调试图层：地表材料、高程、水深、河网流量、降水、气温、潜在蒸发、气压、相对湿度、近地面风、洋流；风与洋流图层叠加方向箭头，并显示对应色带图例。
- 状态栏显示光标处采样坐标、世界坐标、当前图层数值（材料、高程、水深、气温、气压、湿度、风速/风向、洋流流速/流向、水温盐度等）及加载进度。

## 5. 分层架构

### 世界层

负责不可变世界定义、全局坐标、宏观地形、地质、气候和粗尺度排水。

主要类型：`WorldDefinition`、`WorldScaleContext`、`IMacroTerrainModel`、`IGeologyModel`、`IClimateModel`。

### 区域层

负责固定模拟区中的高度演化、侵蚀、沉积、水文和共享边界状态。

主要类型：`RegionGrid`、`RegionScaleContext`、`RegionBoundaryState`、`IRegionScaleProcess`。

### 体素层

负责密度、材料、土壤覆盖和化学溶蚀，可按切片或区块独立执行。

主要类型：`VoxelBuildContext`、`VoxelChunk`、`VoxelVolume`、`IVoxelScaleProcess`。

### 流式与过程管线

`TerrainWorld` 管理世界会话、依赖调度、缓存和异步输出。`TerrainPipelineBuilder` 管理过程注册、替换、依赖排序、字段冲突及循环依赖检查。

## 6. 公共 API

### 6.1 创建与扩展世界

```csharp
using var world = TerrainWorld.Create(new WorldSettings { Seed = 5 });

var initial = await world.GenerateChunkAsync(
    new ChunkCoordinate(0, 0, 1));

VoxelCell cell = initial.Core.GetCell(0, 0, 0);
float density = cell.Density;
ushort materialId = cell.MaterialId;

await foreach (var chunk in world.StreamChunksAsync(
[
    new ChunkCoordinate(1, 0, 1),
    new ChunkCoordinate(-1, 0, 1)
]))
{
    // 消费新区块的核心或 halo 数据
}
```

- `GenerateChunkAsync`：生成或取得一个区块。
- `StreamChunksAsync`：并行生成一批坐标并流式返回，重复坐标只输出一次。
- `ClearVolatileCaches`：清除可重建数据，保留世界定义。
- `Sampler`：读取全局高度、水面、流量、坡度和岩性采样。
- `SampleMacroTerrain`、`SampleClimate`、`SampleAtmosphere`、`SampleOceanCurrent`：按世界坐标直接采样宏观地形、气候、大气与洋流，用于调试与外部可视化。

水平坐标支持正负整数。垂直区块范围为 `0..VerticalChunkCount-1`；配置变更通过创建新世界会话表达。

### 6.2 体素数据

- `VoxelChunk.Core`：只包含核心体素的 `VoxelVolume`。
- `VoxelChunk.StorageDensities`、`StorageMaterialIds`：包含 halo 的只读存储。
- `VoxelChunk.GetCell`：按核心坐标读取，允许 `-1..CoreSize` 的 halo 坐标。
- `VoxelVolume.Densities`、`MaterialIds`：核心体素只读批量数据。
- `MaterialPalette`：材料 ID 与物理属性定义。

### 6.3 注册自定义过程

```csharp
var pipeline = TerrainPipelineBuilder.CreateDefault()
    .UseClimateModel(customClimate)
    .AddRegionScaleProcess(customRegionProcess)
    .Build();

using var world = TerrainWorld.Create(new WorldSettings(), pipeline);
```

过程需提供稳定 ID、版本、依赖和输出字段。行为或输出变化时应更新过程版本，使缓存指纹同步变化。

## 7. 扩展契约

已定义的扩展点包括：

- 气候与耦合：`IClimateModel`、`IAtmosphereModel`、`IOceanCirculationModel`。
- 地质：`ITectonicProcess`、`IVolcanicProcess`。
- 地貌过程：`IFluvialErosionProcess`、`IMassWastingProcess`、`IGlacialProcess`、`ICoastalProcess`、`IAeolianProcess`、`IChemicalWeatheringProcess`。
- 水文与沉积：`ISurfaceHydrologyModel`、`IGroundwaterModel`、`ISedimentTransportProcess`、`ISoilFormationProcess`。
- 数据存储：`IChunkStore`、`IWorldStateStore`。

`TerrainPipeline.Contracts` 报告各契约是否具有已注册实现。默认管线已启用解析式大气环流、洋流模型与海岸过程；当前未启用的冰川、风成、火山和地下水过程均保留扩展入口。

## 8. 默认配置

- 种子：`5`。
- 区块核心：`64³`，halo：`1`。
- 水平与垂直体素尺寸：`32 m`。
- 模拟区：水平 `2×2` 个区块，区域 halo：`16` 个高度采样。
- 垂直范围：`-2048..4096 m`。
- 海平面：`0 m`。
- 水力侵蚀迭代：`12`，重力滑塌迭代：`4`。
- 最大并发数可配置，不影响输出内容。

## 9. 验收标准

### 构建

```bash
dotnet build EcoNext/EcoNext.csproj -c Release
```

要求零编译错误，并处理本次变更产生的警告。

### 一致性

- 相同世界定义在顺序、并行和缓存重建后输出一致。
- 正坐标与负坐标动态扩展均一致。
- 相邻区块共享采样点的密度和材料逐体素一致。
- 不同种子产生不同地形，南北和东西坐标均参与连续场计算。

### 地理与数据有效性

- 高度、密度、流量等输出无 NaN 或无穷值。
- 材料 ID 全部存在，水面不低于对应地表。
- 共享边的水流与沉积通量大小相等、方向相反。
- 侵蚀沉积收支处于数值容差内。
- 默认区块包含地形界面两侧的实体与非实体体素。
- 自定义过程可注册执行，缺失依赖和循环依赖能被明确拒绝。

## 10. 后续演进方向

- 完整季节、天气与更精细的海陆热湿输送。
- 冰川、风成、火山和更长期的构造演化。
- 更完整的地下水、土壤发育和沉积物粒径分选。
- 可持久化世界状态及更大范围的分布式区块调度。
