# EcoNext

EcoNext 是一个独立的 C# 程序化地形生成库（`.NET 11`），以确定性的地貌演化过程创建自然地形，输出三维体素密度场与逐体素材料，可用于渲染、网格提取、寻路、模拟与持久化。

库不依赖平台 API、UI 框架、真实 DEM 或第三方包，仅使用 .NET 自带能力和项目内实现的算法。仓库另含一个独立的 WinForms 地形查看器 `EcoNext.Viewer`，用于调试与观察生成结果。

## 特性

- **分形噪声**：内置 2D/3D Simplex 噪声、Fbm、Ridged 与确定性哈希（Worley 仅用于板块系统）。
- **板块构造**：基于 Worley 细胞的岩石圈板块（Worley 噪声仅用于板块系统），判定会聚 / 张裂 / 转换边界与地幔柱热点，输出地壳性质、抬升沉降、火山与地震活动。
- **宏观地形**：连续分形场决定陆洋分布与海岸线，并抑制近海平面高频起伏以保持陆地连续；板块构造仅作为地下应力、造山与火山活动的数据指导，经噪声平滑混合后调制造山与沉降强度，不直接作用于地形边界。
- **岩性分型**：由降水/蒸发、海陆位置、气温、火山、构造抬升、埋深与沉积供给平滑加权九种岩性的连续占比，无离散硬边界；同一位置可混合多种岩性，力学、溶蚀、粒径与渗透性按占比加权。
- **火山过程**：生成层状火山、盾状火山、破火山口与熔岩台地，写入火山岩性。
- **气候与大气**：解析式三圈大气环流（气压带、风带、湿度带）与洋流模型，气候模型叠加迎风坡抬升与雨影，输出降水、蒸发、气温、积雪与融雪。
- **侵蚀、沉积与水文**：河流功率侵蚀 `E=K·A^m·S^n` 与输沙能力（Exner）淤积、坡面扩散与安息角滑塌、SMB 风浪波功率海岸侵蚀、Glen 流变冰川与磨蚀、Bagnold 风成输沙、Darcy 稳态地下水与基流、D8 汇流河网与湖泊。地貌由这些物理过程作用于不同岩性差异而涌现，不使用地貌枚举。
- **土壤与岩溶**：Heimsath 稳态成土厚度函数；灰岩溶蚀速率驱动的裂隙溶洞与梁弯曲顶板塌陷。
- **地质时间**：`WorldSettings.GeologicalTimeYears` 只调节各过程的推演次数与强度，不切换地貌阶段；洞穴等特征随时间自然形成、成熟与塌陷消失。季节、短期天气与硬盘持久化不在库内实现，由调用端负责。
- **三维体素**：`64³` 区块核心 + 1 格 halo，逐体素密度与材料（花岗岩、玄武岩、安山岩、凝灰岩、砂岩、石灰岩、页岩、大理岩、片麻岩、土壤、沙、砾石、雪、冰、淡水、咸水、黏土、草皮等）。
- **流式生成与缓存**：固定世界坐标的模拟区与输出区块分离，支持正负坐标动态扩展、并行流式生成、确定性缓存键与可替换存储接口。
- **图形化查看器**：正上方正交投影，支持缩放、平移、种子切换、13 个调试图层与低倍宏观概览。

## 仓库结构

```
EcoNext/                核心类库（net11.0，无 UI 依赖）
  Abstractions/         世界定义、坐标、过程契约与采样结构
  Processes/            各类自然过程
    Geology/            宏观地形、板块构造、层状地质与岩性分型
    Volcanic/           火山过程
    Climate/            解析式气候模型
    Atmosphere/         解析式大气环流
    Ocean/              解析式大洋环流
    Erosion/            水力侵蚀、重力滑塌
    Coastal/            海岸侵蚀
    Glacial/            冰川与冰川侵蚀
    Hydrology/          地表水文（D8 汇流、河网、湖泊）
  Voxels/               体素密度、材料、岩溶化学溶蚀、材料调色板
  World/                世界级上下文、区域网格、过程管线、采样器
  Streaming/            区块与世界状态存储
  Internal/             噪声（含仅板块系统使用的 Worley）与网格工具
EcoNext.Viewer/         WinForms 地形查看器（net11.0-windows）
EcoNext.Headless/       无窗口命令行截图工具（复用查看器瓦片/概览渲染）
PRD.md                  产品需求与实现说明
EcoNext.slnx            解决方案
```

## 环境要求

- .NET SDK 11（`net11.0`）
- 查看器仅支持 Windows（WinForms，`net11.0-windows`）

## 构建

```bash
dotnet build EcoNext.slnx -c Release
# 或仅构建核心库
dotnet build EcoNext/EcoNext.csproj -c Release
```

## 快速开始

```csharp
using EcoNext;

using var world = TerrainWorld.Create(new WorldSettings { Seed = 5 });

// 生成单个区块
var chunk = await world.GenerateChunkAsync(new ChunkCoordinate(0, 0, 1));
VoxelCell cell = chunk.Core.GetCell(0, 0, 0);
float density = cell.Density;
ushort materialId = cell.MaterialId;

// 并行流式生成一批区块
await foreach (var c in world.StreamChunksAsync(
[
    new ChunkCoordinate(1, 0, 1),
    new ChunkCoordinate(-1, 0, 1)
]))
{
    // 消费 c.Core 或带 halo 的 StorageDensities / StorageMaterialIds
}

// 按世界坐标直接采样解析模型（用于调试或外部可视化）
var macro = world.SampleMacroTerrain(2048, 2048);
var tectonics = world.SampleTectonics(2048, 2048);
var climate = world.SampleClimate(2048, 2048);
var air = world.SampleAtmosphere(2048, 2048, macro.InitialElevationMeters);
var current = world.SampleOceanCurrent(2048, 2048);
```

### 运行查看器

```bash
dotnet run --project EcoNext.Viewer -c Release
```

- 滚轮以鼠标位置为锚点缩放（`0.0625–64 px/体素`），左键拖动平移，`Home` 重置视图。
- 缩放低于 `1 px/体素` 时自动切换为宏观概览，可查看数百公里范围。

### 无窗口截图

```bash
dotnet run --project EcoNext.Headless -c Release -- shot.png --layer Elevation --centerX 64 --centerY 64 --scale 1.26 --width 1306 --height 800
# 支持 --seed / --section / --densityMin / --densityMax / --time
```
- 工具栏可切换图层：地表材料、高程、水深、河网流量、降水、气温、潜在蒸发、气压、相对湿度、近地面风、洋流、板块构造、火山活动、地下密度。
- 第二行滑块：地表材料支持“从截面向下扫描”（截面高度）；地下密度可设置统计高度区间（如 `-200~100 m`），以非空气、非水固体体素占比着色。
- 状态栏显示采样坐标、世界坐标、当前图层数值与加载进度。

## 默认管线

`TerrainPipeline.CreateDefault()` 启用的模型与过程（按依赖排序）：

| 阶段 | 实现 | 说明 |
| --- | --- | --- |
| 板块构造 | `PlateTectonicsModel` | `ITectonicModel` / `ITectonicProcess` |
| 宏观地形 | `ContinuousMacroTerrainModel` | `IMacroTerrainModel`，消费板块采样 |
| 地质岩性 | `LayeredGeologyModel` | `IGeologyModel`，连续岩性占比分型 |
| 气候 | `AnalyticClimateModel` | `IClimateModel`，消费大气与洋流 |
| 大气 | `AnalyticAtmosphereModel` | `IAtmosphereModel` |
| 洋流 | `AnalyticOceanCirculationModel` | `IOceanCirculationModel` |
| 地下水 | `AnalyticGroundwaterModel` + `GroundwaterProcess` | `IGroundwaterModel`，入渗补给与地下水位 |
| 区域过程 | `RegionInitializationProcess` → `VolcanicProcess` → `FluvialErosionProcess` → `MassWastingProcess` → `CoastalErosionProcess` → `GlacialErosionProcess` → `AeolianErosionProcess` → `GroundwaterProcess` → `SurfaceHydrologyProcess` | 区域网格初始化、火山、侵蚀、风成、地下水、水文 |
| 体素过程 | `VoxelDensityProcess` → `VoxelMaterialProcess` → `KarstChemicalWeatheringProcess` | 密度、材料与土壤、岩溶洞穴 |

默认配置：种子 `5`，地质时间 `1,000,000` 年，区块核心 `64³` + halo `1`，体素尺寸 `32 m`，模拟区 `2×2` 区块 + 区域 halo `16`，垂直范围 `-2048..4096 m`，海平面 `0 m`。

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

已定义的扩展契约包括：

- 气候与耦合：`IClimateModel`、`IAtmosphereModel`、`IOceanCirculationModel`
- 地质：`ITectonicProcess`、`ITectonicModel`、`IVolcanicProcess`
- 地貌过程：`IFluvialErosionProcess`、`IMassWastingProcess`、`IGlacialProcess`、`ICoastalProcess`、`IAeolianProcess`、`IChemicalWeatheringProcess`
- 水文与沉积：`ISurfaceHydrologyModel`、`IGroundwaterModel`、`ISedimentTransportProcess`、`ISoilFormationProcess`
- 数据存储：`IChunkStore`、`IWorldStateStore`

`TerrainPipeline.Contracts` 报告各契约是否已有注册实现；默认管线已为所有已定义契约提供实现。

## 文档

更完整的定位、约束、实现范围与验收标准见 [PRD.md](PRD.md)。
