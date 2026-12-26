# 变更日志

## 0.17.0 - 2026-12-26

### 新增与变更

- **河道分级宽深（Strahler + 水力几何）**：L0 构建无环单向接收树，河网起始按临界集水面积 `A_crit ∝ Q_ref·R^(-0.5)` 随局地比径流调节；Strahler 分级按上游支链最大两级计算。满槽流量取 `Q_bf = 2·Q_mean`，河宽按下游水力几何 `W ∝ Q_bf^0.5` 并受坡度峡谷约束，河深由 Manning 正常水深与 Leopold–Maddock 标度 `D ∝ Q_bf^0.4` 融合。
- **平滑河曲中心线与解析横断面**：河道不再以 32 m 粗格圆盘刻蚀，而是在 L0 内提取「主支流延续长链」（干流穿汇流点连续不断链），采用沿局部法向的曲率迁移 `v_n ∝ κ`（曲率平滑、位移限幅、曲线拉普拉斯扩散与定弧长重采样）消除格点折角并避免弦线回折；查询时按解析中心线抛物线横断面求值，多段采用 C1 平滑最大刻蚀与权重水面/水深合成（概率并集横断面覆盖），中心水深为水力深度、水边趋于 0；水面锚定平滑中心线局部地面并限制最大槽深，避免深槽峡谷；解析河槽不做瓦片边界 taper，跨边界合并相邻瓦片河网段。`FlowDirection` 在河道内平滑切换为中心线切向。
- **像素足迹抗锯齿与单一水面语义**：L0 背景高程用 Catmull-Rom 插值，河道按像素足迹做断面积守恒（`D·W`）低通展开，细精度还原真实河宽、粗精度不断流；`RegionSampler` 在精确世界坐标应用 L0 河槽，区域高程增量细节在 `ChannelValleyInfluence`（30–60 m 宽谷平滑过渡权重）下自然衰减到河槽为 0，避免窄河边缘切出陡坎护城河。水深无硬阈值截断，查看器按连续水深场双线性插值并以平滑覆盖率与水色混合。
- **产流物理修正（Budyko–Fu）**：L0 不再用潜在蒸发全额扣光降水（原做法在 `PET ≥ P` 的湿润区算出全年零径流、河网只剩干流），改用 Fu 方程（ω=2.6）估算受供水约束的实际蒸散发，剩余水量进入产流；L0 对外 `Flow` 改为沿单向下游树的汇流比径流（m/yr），沿 `receiver` 单调不减，纵剖面凹度与 Hack 标度检验稳定通过。
- **冲积扇与河口三角洲泥沙沉积**：冲积扇由坡脚输沙能力跌落触发，粗粒推移与细粒悬移两组分按不同迁移/沉降速率搬运分选并归一为地质时间堆积厚度；三角洲从追踪到真实海/湖岸线的河口射流出发，做有限体积对称面通量平流—湍流扩散—按 Stokes/Schiller–Naumann 沉降速度沉降的两类粒径羽流模拟，再按相对供给份额填充水深容积水体形成三角洲平原与前缘。体素材料按连续沉积覆盖权重与分选粒径 D50 区分 `Gravel/Proluvium`（洪积粗粒）、`Sand`（砂质河口坝/边滩）、`Alluvium/Clay`（河漫滩与三角洲泥滩）。
- **查看器、概览与 API 同步**：`OverviewSampler` 的概览不再退回纯宏观高程，直接采样 L0 水深、流量与连续水面，并按像素足迹叠加冲积扇/三角洲沉积色调；概览逐像素绘制（Viewer 概览位图线性插值），地块按整数对齐拼接。修复 Headless `RenderTiles` 把每块采样数当米换算视口导致地块偏移数倍的 bug，以及河曲初始条件微扰（尺度随河宽）避免直线谷底死板直河。
- **新增公开成员**（Core/Viewer/Headless/Tests 已同步）：`CoarseHydrologySample` 新增 `ChannelInfluence`、`ChannelDischargeMetersPerSecond`、`ChannelWidthMeters`、`ChannelOrder`、`SedimentDepositFraction`、`ProluviumFraction`、`DepositedGrainSizeMeters`；`RegionSample` 新增前 5 项对应水文/沉积字段中的 `ChannelDischargeMetersPerSecond`、`ChannelWidthMeters`、`ChannelOrder`、`SedimentDepositFraction`、`ProluviumFraction`；`TerrainWorld.SampleCoarseHydrology(x, y, footprintMeters)` 重载；`HydrologyPhysics.SettlingVelocityMetersPerSecond` 与 `MeanderDominantWavelengthMeters`。
- **版本与测试**：`SurfaceHydrologyProcess` 升至 v19，`VoxelMaterialProcess` 升至 v14；新增 `RiverChannelTests` 与公开字段缓存/并行逐位一致性断言；L0 瓦片内存布局压缩至约 68 B/节点 + 解析段索引；黄金快照更新。

## 0.15.0 - 2026-12-25

### 变更

- **水文单一真源（v0.15/v0.16）**：删除区域级全局填洼/汇流/湖泊与区域结果混合；L0 粗层瓦片（默认 32 m 格距、瓦片原点偏移半块）统一求解产流、3 步 D-∞ 侵蚀、FFT 挠曲均衡、填洼、湖泊（连通湖统一水位/收支）、D-∞ 汇流与滞回掩码河槽刻蚀（3×3 平滑）；L1 `SurfaceHydrologyProcess`（v18）只读取 L0 水位/水深/流量，`RegionSampler` 直接使用 L0 高程/湖面/流量并叠加边界带收敛到 0 的局部细节。
- **输出一致性**：删除 `RegionSampler` 二次混合与 `PhysicalSurfaceHydrology` 全局求解；`WaterDepth = WaterSurface − Elevation` 精确成立；海洋与湖泊静水格 `Flow = 0`；L0 高程改用 Catmull-Rom 双三次插值消除粗格面片。
- **水体与材料视觉**：`TerrainTileBuilder` 地表水改由连续水深场亚像素平滑着色（消除 16 m 点阵/斜线湖泊与河道）；湖岸按 L0 湖面与地形求交并带平滑权重；地表材料增加陡坡基岩、雪线噪声、河谷冲积与气候驱动的植被预览分色；补齐岩盐/石膏/有机泥岩/冲积物/洪积物/方解石显示颜色。
- **性能与测试**：L0 采样改为逐节点宏观高程 + 网格差分梯度 + 隔点气候/岩性插值；更新黄金快照、序列化过程版本（18）与护栏基线（边界高程/水面/流量跳变比 1.46/1.46/2.08、湖泊 591 格/4 块/碎片 0、水量/泥沙收支残差 8.3e-15/1.9e-14）；105 项测试通过。

## 0.14.2 - 2026-12-24

### 修复

- 修复区域采样把「区域水面 − L0 融合高程」的基准差异误当成浅水的问题：`RegionSampler` 改为保持区域水文水深、按融合高程平移水面，消除陆地上碎片化蓝色水膜/沙斑；并保证 `WaterDepth = WaterSurface − Elevation` 精确一致。
- 区域地表水文：成湖阈值取 `max(2 m, 体素尺寸)`，湖泊蒸发后不足一个输出体素的水深按干地处理；主河道保证 2.5 倍体素深，避免体素化后河流断续。
- `VoxelMaterialProcess` 仅在地表水达到至少一个体素深度时把表层判为水下沉积（Sand/Clay），避免亚体素浅坑造成大面积沙色斑块。
- 区域边界条件改用 L0 高程（不取 L0 湖面），避免粗格湖面抬高整个区域形成伪湖泊；黄金快照同步更新；105 项测试通过。

## 0.14.1 - 2026-12-24

### 修复

- 恢复区域级局地河网：`SurfaceHydrologyProcess`（v17）重新在区域网格上执行物理地表水文（填洼、D-∞ 汇流、湖泊与河槽刻蚀），但求解域外圈边界条件取 L0 水面、结果在区域边界带与 L0 平滑融合；`RegionSampler` 对水位/水深/流量同样按边界带权重在 L0 与局地解之间融合，修复“只剩粗格水场、细尺度水文流向消失”的问题。
- 修正 `RegionSampler` 坡度融合的量纲错误（区域坡度先除以模拟格距再与 L0 解析坡度融合）。
- 修复 L0 粗格河道刻蚀过宽导致的连片浅水：成湖阈值按 `max(2 m, 8% 格距)` 过滤广域浅盆地，河道改为通道格 1 m 代表深度、窄半径刻蚀，恢复清晰的河网与陆地；L0 湖泊统计 44 格 / 2 连通块 / 碎片 0。
- 测试：105 项全部通过；黄金快照与序列化版本（`terrain.hydrology.surface = 17`）同步更新。

## 0.14.0 - 2026-12-24

### 变更

- 完善三项保留简化：
  - L0 侵蚀改为 **3 步 D-∞ 汇流驱动的流功率侵蚀 + 输沙能力淤积**（与水文共用连续流向扇区），多步下仍保持河流纵剖面 Hack 关系与湖泊分布。
  - L0 均衡改为 **整块瓦片 FFT 岩石圈挠曲**（`IsostasyPhysics.SolveFlexural`，默认 16 km 瓦片下退化为 Airy，挠曲特征长度小于瓦片尺度时产生真实挠曲扩散）；新增挠曲均衡边界连续性测试。
  - 区域级 `SurfaceHydrologyProcess`（v16）改为直接读取 L0 水位/水深/流量并输出局部水量诊断，不再做区域填洼/汇流/湖泊/刻蚀；删除 `PhysicalSurfaceHydrology.cs`；区域细节把地表抬至水面附近时清除亚体素水膜（河曲迁移后同样过滤）。
- 实测：边界高程/水面/流量跳变比 1.07/1.09/1.39；L0 湖泊 46 格 / 2 连通块 / 碎片 0；水量相对残差 1.8e-15、泥沙相对残差 3.1e-15；黄金快照与序列化版本断言同步更新。
- 测试：105 项全部通过；构建零错误零警告。

## 0.13.2 - 2026-12-24

### 变更

- `CoarseTileBalance` 补充泥沙收支字段（侵蚀、淤积、输出、悬移输出与残差），`GetCoarseTileBalance` 可直接校验 L0 瓦片泥沙守恒（实测相对残差 2.2e-15）。
- 新增 L0 水文采样确定性测试：清空缓存逆序、禁用缓存与 8 线程并行下 `CoarseHydrologySample` 逐位一致。
- 文档同步；104 项测试全部通过。

## 0.13.1 - 2026-12-23

### 变更

- 完成 L0 粗层侵蚀与均衡：`WorldTileSolver` 在产流后执行按粗格标定的单步弱流功率侵蚀 + 输沙能力淤积（Exner 守恒），输出高程叠加相对解析基底的 Airy 均衡挠曲；侵蚀增量与均衡量在 1024 m 边界带归零，共享边界保持解析基线。
- 实测：边界高程/水面/流量跳变比 1.07/1.09/0.20；L0 湖泊 59 格 / 3 连通块 / 碎片 0；瓦片水量收支相对残差 1.9e-15；河流纵剖面通过粗格物理区间断言；黄金快照同步更新。
- 测试：103 项全部通过；构建零错误零警告。

## 0.13.0 - 2026-12-23

### 变更

- 重构 Phase 4/5 清理（无兼容包袱，API 同步修改 Core / Viewer / Headless / Tests）：
  - 删除旧版非物理地表水文分支、`SurfaceHydrologyProcess.LegacyMeanderOffsetEnabled`、`FluvialErosionProcess` 与 `GroundwaterProcess` 的旧兼容分支；地表水文、河流侵蚀、地下水入渗统一走物理实现。
  - 删除 `CoarseDrainageModel`、`BoundaryFlux`、`RegionBoundaryState`、`IWorldStateStore`、`MemoryWorldStateStore`、`WorldScaleContext.GetBoundaryState/SetBoundaryProvider`、`RegionScaleContext.Boundaries`、`TerrainRegionData.Halo/Boundaries` 及 halo 水文缓存；`TerrainWorld.Create` 移除 `worldStateStore` 参数。
  - 删除 `TerrainPipeline.CreateLegacyV03()` / `TerrainPipelineBuilder.CreateLegacyV03()` 与形态模板 `VolcanicProcess`；`WorldSettings` 移除 `PhysicalHydrologyEnabled`。
  - 移除已废弃的边界通量测试与存储隔离测试，更新 `SolidEarthTests` 默认管线断言；黄金快照指纹同步更新。
- 测试：103 项全部通过；构建零错误零警告。

## 0.12.2 - 2026-12-23

### 变更

- 重构 Phase 3（L0 粗层水文）：`WorldTileSolver` 在粗层瓦片上求解产流、填洼、封闭洼地湖泊（4 连通 ≥ 4 粗格，按连通湖统一水位与收支）、D-∞ 汇流与河槽刻蚀；非局部细节在 1024 m 边界带归零，相邻瓦片共享边界值严格一致。
- `RegionSampler` 的水位/水深/流量改读 L0，区域高程只保留相对解析基底、在 384 m 边界带内收敛到 L0 的局部细节；删除区域边界交叉淡入与按需构建邻区逻辑。
- 实测：区域边界高程/水面/流量跳变比 1.29/3.59/18.87 → 1.07/1.04/1.54；L0 湖泊碎片块 0/6；瓦片水量收支相对残差 1.8e-15；黄金快照同步更新。
- 新增公共 API：`CoarseHydrologySample`（含 `IsLake`）、`CoarseTileBalance`、`TerrainWorld.SampleCoarseHydrology`、`GetCoarseTileBalance`；同步更新 `PipelineTests.CustomRegionProcessExecutes` 与河流 Hack 测试（改为采样 L0 输出场）；105 项测试通过。

## 0.12.1 - 2026-12-23

### 变更

- 重构 Phase 0（度量护栏）：新增 `RefactorGuardTests` 与 `docs/REFACTOR_BASELINE.md`，度量区域边界高程/水面/流量跳变比、湖泊碎片化与采样确定性基线。
- 重构 Phase 1（解析层）：新增 2D 噪声（Simplex/Fbm/Ridged）解析梯度、`Dual2` 前向自动微分与宏观地形解析梯度 `SampleMacroWithGradient`；高程与标量采样逐位一致，与中心差分最大相对误差 `1.27e-3`。
- 重构 Phase 2（惰性瓦片框架）：新增 `TileKey`、仅内存字节预算 LRU `TileCache`、`WorldTileSolver` 与 L0 解析基线瓦片 `SampleCoarseBaseline`；`WorldSettings` 新增 `TileCacheBudgetBytes`（默认 512 MB）、`CoarseTileSizeMeters`（默认 16384）、`CoarseCellSizeMeters`（默认 128）并纳入配置指纹；黄金快照指纹同步更新。
- 新增公共 API：`MacroGradient`、`TileKey`、`TerrainWorld.SampleMacroWithGradient`、`SampleCoarseBaseline`、`CachedCoarseTileCount/Bytes`、`TerrainNoise.Simplex2WithGradient/Fbm2WithGradient/Ridged2WithGradient`、`IMacroTerrainModel.SampleGradient`（默认抛 `NotSupportedException`）；Core 已实现，Viewer/Headless/Tests 无破坏性引用变更。

## 0.12.0 - 2026-12-23

### 变更

- 地表水文修复（`terrain.hydrology.surface` v15）：D-∞ 连续流向汇流（缓解河流沿 8 方向过直）；湖泊仅保留溢流口在求解域内且连通面积 ≥ 4 格的封闭洼地，消除贴边巨型湖与碎片化小湖；移除区域边界单点入流注入（消除边界直线河道与流量尖峰）；河槽刻蚀与写回覆盖含 halo 的整块求解域。
- 区域边界一致性：`TerrainRegionData` 保留含 halo 的高程/水面/水深/流量，`RegionSampler` 在区域边界带与相邻区域交叉淡入，消除水文与地表材料在区域边界处的直线接缝；黄金快照同步更新。
- 查看器：删除宏观概览自动切换，改为顶部工具栏“概览”按钮手动切换（关闭时始终显示精细瓦片）。
- 基准工具改用区域内陆区块 `(8, 8)` 并将首次采样触发的区域求解计入生成耗时；`docs/PERFORMANCE.md` 同步。

## 0.11.2 - 2026-12-23

### 变更

- 查看器地图改为米制视图：`TerrainMapControl` 视口中心、缩放（`0.02–1024 px/m`）、鼠标坐标、区块边界 halo 宽度与状态栏全部以米/千米表示，与体素精度解耦；切换精度/种子/时间保持同一物理视口；`Home` 重置为居中显示一个 64 m 区块；左下角新增 1/2/5×10ⁿ 米制比例尺；概览切换改为按可见区块数/体素预算与最小像素判断。`PanBySamples` 更名为 `PanByMeters`，`SectionProfileControl` 与 `Terrain3DControl.BindWorld` 同步改用世界米坐标。

## 0.11.1 - 2026-12-23

### 变更

- 细精度（0.25 m / 0.5 m）生成与查看器路径优化（逐位输出不变，无公共 API 变更）：区块单遍生成后直接压缩、校验并行化；体素采样按列并行并复用上下文，材质与岩溶共享地质采样、地表覆盖按列缓存、单色岩性跳过噪声；修复列缓存 `Count` 锁竞争；河流侵蚀填洼改用单调基数堆、并行流向计算并去除冗余幂运算；关键热路径启用 `AggressiveOptimization`；查看器细精度区块串行构建与限容缓存、地表瓦片扫描余量 64 m → 16 m、密度图层不再复制核心数组。0.25 m 基准生成 9.48 s → 5.52 s，压缩 0.67 s → 0.21 s，稳态区块生成 2.5 s → 1.0 s。

## 0.11.0 - 2026-12-22

### 新增

- 3D 视图范围可调：`Terrain3DControl` 新增 `MeshRadiusChunks`（0 自动，1..32 固定区块半径）与 `MaxMeshRadiusChunks = 32`；自动模式按体素精度与网格预算选择半径并提升粗精度默认覆盖（16 m 体素约 1.1 km），固定模式按指定区块数生成网格；绑定世界时视距按覆盖范围适配，状态栏显示当前覆盖公里数。
- 查看器 3D 模式新增“3D 范围”滑块栏（与 2D 细节栏切换显示），实时显示区块半径与覆盖跨度；固定大范围在细体素精度下重建较慢，由用户按需选择。

## 0.10.1 - 2026-12-22

### 修复

- 修复 3D 视图在粗精度（如 16 m）下地表呈台阶状、海拔不连续：`VoxelMaterialProcess` 不再把所有非实体体素密度一律钳制为 `-1`，而是保留地表附近 `32 m` 范围内的真实负密度梯度（更远处仍钳制为常数以保持纯空气区块压缩），使 Marching Cubes 在跨越地表的格边上按真实密度比例插值；过程版本递增至 `v13`，黄金快照同步，`MeshingTests` 新增连续地表高程回归测试。

## 0.10.0 - 2026-12-22

### 变更

- 等值面网格提取：`TerrainWorld.GenerateMeshAsync` 改用 `MarchingCubesMesher`（经典 Marching Cubes 查找表，格边去重、规范立方体梯度法线、跨区块 halo 无缝），支持洞穴与封闭空腔提取；`SurfaceNetsMesher` 保留兼容；`MeshingTests` 新增洞穴空腔提取与朝向空腔内部的法线/绕序验证。
- 查看器渲染后端：地图 `TerrainMapControl` 与剖面 `SectionProfileControl` 改用 Silk.NET Direct2D（HWND RenderTarget + DirectWrite 文本/图例），3D `Terrain3DControl` 改用 Silk.NET Direct3D 11（交换链、顶点/索引/常量缓冲、HLSL 编译、深度缓冲、双面绘制、距离雾与线框模式），便于洞穴内部调试；PNG 导出继续返回 `Bitmap`，`SectionProfileControl` 新增 `RenderToBitmap()`；`Wireframe` 属性与工具栏“线框”开关联动。Silk.NET 包仅在 `EcoNext.Viewer` 引用（Direct3D11/Direct2D/Direct3D.Compilers/DXGI 2.23.0，MIT），核心库不新增第三方依赖。

## 0.9.0 - 2026-12-22

### 新增

- Viewer 工具链：3D 视图改用 Surface Nets 网格（区块原生精度 + halo 无缝拼接、按地表高程限定垂直区块范围、法线光照与材料着色）；新增垂直剖面视图 `SectionProfileControl`（基岩/地层、土壤、地下水位、地表水、冠层与根系，悬停列信息）；参数面板新增地质时间与物种列表选择（勾选后按新物种重建世界）；地图可叠加区块网格、当前区块核心与 1 体素 halo 边界；2D/3D 视图支持导出 PNG。
- 等值面网格提取（`EcoNext.Meshing`）：`SurfaceNetsMesher` 从区块密度场输出 `TerrainMesh`（顶点、外法线、逐顶点材料、三角形索引），利用区块 halo 保证相邻区块边界无缝；`TerrainWorld.GenerateMeshAsync` 提供区块生成到网格的一站式异步接口；`MeshingTests` 覆盖拓扑/法线一致性、边界无缝与常量区块空网格。
- 查询 API（`EcoNext.Query`）：`QueryColumnAsync` 垂直列剖面、`RaycastAsync` 射线步进命中（含二分细化与梯度法线）、`SearchVoxelsAsync` 包围盒 + 材料/高程/密度/数量过滤；`VegetationWorld.QueryRange` 植被范围检索；`RegionSampler.SampleEnvironment` / `SampleVegetation` 打通环境场与植被采样；`QueryTests` 覆盖列一致性、射线命中/反向/嵌入、过滤与植被范围。
- 序列化（`EcoNext.Serialization`）：`CaptureSnapshotAsync` 捕获版本化 `TerrainSnapshot`（种子、世界指纹、过程版本、物种指纹、调色板与区块压缩表示/halo），`Write`/`Read` 小端二进制往返并校验内容指纹与尺寸，`ImportInto(TerrainWorld)` 将快照区块导入指纹匹配的世界存储；`SerializationTests` 覆盖往返一致、导入后与重新生成一致及非法/截断数据拒绝。
- Headless 工具链：统一 `HeadlessOptions` 参数解析（`--key value`/`--key=value`、校验与用法提示），新增 `--seeds` 多种子批量截图与 `--export-obj` Surface Nets 网格 OBJ 导出（`--chunkX/--chunkY/--chunkZ/--objRadius`），基准共用同一解析。
- 植被反馈与生态动态（`EcoNext.Ecology`，`NicheSimulator.ModelVersion = 2`）：`SpeciesFeedbackTraits` 与 `VegetationFeedback`/`VegetationGrid.GetFeedback` 输出反照率、蒸腾、截留、地表粗糙度、根系固土、凋落物/可燃物、凋落物输入与成土输入；`VegetationFeedbackCoupler` 将反馈应用到环境采样；`VegetationWorld.GetCoupledGrid`/`SampleCoupled` 实现环境场↔植被闭环迭代（首轮与未耦合逐单元一致，按容差或轮数收敛，确定性缓存）；新增凋落物积累/分解与确定性火灾起火—扩散—火后更新（默认关闭，`FireIgnitionProbabilityPerYear` 开启），燃烧损失计入累计损失保持生物量收支守恒；`EcologyFeedbackTests` 覆盖反馈聚合/耦合、参数校验、火灾扩散与守恒、闭环收敛与确定性。

## 0.8.0 - 2026-12-20

### 新增

- 生态位模拟与植被（`EcoNext.Ecology` 命名空间）：
  - `PlantSpecies`（稳定 ID、名称、功能型与通用生理/生态性状，不含群系/气候带字段）与 `PlantSpeciesBuilder`；`SpeciesFitnessProfile` 对温度、GDD、极端低温、降水、土壤水分、地下水埋深、光照、土壤厚度/质地/氮磷钾/pH/盐分、坡度、稳定性、风暴露提供强类型适应度响应；`IFitnessFunction` 与 `FitnessCurve`（分段线性/高斯、`Unconstrained`、自定义函数）。
  - `EcologySettings`（生态时间、时间步、冠层消光、限制因子最小律/加权几何平均、因子权重、竞争与干扰强度、背景种子雨、定殖系数、碳占比）；`NicheSimulator`（`ModelVersion = 1`）按生态单元确定性模拟：静态适应度预计算、冠层 Beer–Lambert 遮阴、根系深度重叠的水分/养分竞争、扩散限制、空间占位/竞争排斥、生长—死亡—定殖、坡面/风/洪水/冰川/火灾干扰更新；`VegetationGrid` / `VegetationSample` 输出逐物种覆盖度、生物量、株数密度及总覆盖度、LAI、冠层高度、物种丰富度、优势种、功能型占比、干扰率，并记录累计生产/损失与碳储量；无群系掩码。
  - `VegetationWorld` 与 `TerrainWorld.SetVegetation` / `SampleVegetation` / `SampleVegetationCell`：按模拟区缓存植被网格（固定物理模拟间距，与体素精度解耦），缓存键包含模型版本、物种列表与配置指纹；`ClearVolatileCaches` 清除植被缓存；修改物种列表/性状/配置使指纹变化并失效。
  - `ExampleSpeciesPool`：仅含通用性状与适应度曲线的示例物种池（常绿阔叶乔木、落叶阔叶乔木、耐寒针叶乔木、矮灌木、苔藓、地衣、禾草、旱生灌木、湿生草本）。
- Viewer/Headless 新增 5 个植被图层：植被覆盖度、叶面积指数、优势物种、物种丰富度、乔木生物量占比；Viewer/Headless 默认加载示例物种池。
- `SimdTests`/`EcologyTests`（11 项）：示例物种池沿温度—水分梯度涌现雨林/落叶林/针叶林/苔原/干旱稀疏植被结构、更换物种池与性状改变分布、空列表裸地、生物量/碳/生产收支守恒、确定性、植被缓存失效与 0.5 m vs 4 m 精度一致性、适应度曲线与校验。
- 文档与计划：`docs/ROADMAP.md` 移除 `v1.0` 发布冻结条目，改为不设发布冻结的持续迭代；`v0.8` 标记完成。

### 变更

- 体素材料过程不再生成草皮材料（`GrassSod` 保留在调色板中但默认不放置），地表植被由生态位模拟独立输出；`VoxelMaterialProcess` 版本递增至 `v11`，黄金快照更新为 `Snapshots/v0.8.json`。
- `EnvironmentSample` 新增 `PrecipitationMillimetersPerYear`、`WaterDepthMeters`、`GlacierIceThicknessMeters` 字段供生态位模拟使用。

### 修复

- 修复均衡调整后干地残留约 `1e-6 m` 浮点舍入水深，导致中高精度地表材料出现网格状黏土/沙斑块与散落淡水体素：`IsostasyProcess` 改为按水面与高程差重算水深（无水体格严格为 0），黄金快照同步更新；`SolidEarthTests` 新增水深一致性回归测试。
- 修复物理化水文在低流量/陡坡河段将亚体素浅水（毫米至厘米级）保留为水面，导致体素地表细节噪声坑被渲染成碎片化 `FreshWater` 像素：`PhysicalSurfaceHydrology` 非静水河槽水深不足一个输出体素时仅刻蚀干谷（`WaterDepth = 0`），`SurfaceHydrologyProcess` 版本递增至 `v14`，黄金快照同步更新；`PhysicalWorldTests` 新增亚体素水膜回归测试。
- 核心模拟库全面双精度化：区域网格/结果场、体素密度与连通网格、生态位与植被状态、采样缓存等 `float`/`MathF` 均改为 `double`/`Math`；仅保留 `System.Numerics.Vector2` 公共接口边界与查看器图形/光栅化所需的 `float`。受影响管线过程版本递增，黄金快照同步更新。

### 性能优化（输出不变）

- 区域求解并行化与热点精简：区块所需模拟区并行构建，区域初始化/气候刷新/均衡/风场/环境/火山供源逐格并行；正常水深分块并行、非活跃车道跳过与收敛提前退出；填洼缓冲复用与稳定基数排序；地表岩性列级噪声预计算。基准生成耗时降至约 1/7（0.25 m：61.2 s → 8.6 s），0.25 m 流式吞吐提升约 10 倍；全过程版本与黄金快照不变，全部测试通过。

## 0.7.1 - 2026-12-19

### 性能优化（核心算法库 SIMD）

- 新增 `SimdMath` 数组内核（`Vector<T>`）：float 数组逐元素累加、double 数组逐元素除法/乘法（标量或逐元素），保持逐通道运算顺序与舍入。
- 噪声新增 SIMD 批量接口：`TerrainNoise.Simplex2Batch`、`Simplex3Batch`、`Fbm2Batch`、`Fbm3Batch`、`Ridged2Batch`；2D 路径使用 AVX2 快速 64 位乘法与 `Avx2.GatherVector256` 梯度查表（其余平台回退跨平台 `Vector<T>` 实现），所有批量结果与标量逐位一致。
- 水文新增 `HydrologyPhysics.NormalDepthMetersBatch`：AVX2 四路并行二分法求解正常水深，水力学半径 2/3 次幂采用位运算初值 + 2 次 Halley 向量迭代（相对误差 < 1e-12）；`PhysicalFluvialErosion` 将正常水深计算从拓扑主循环中拆出并批量求解，主循环仅处理通量收支。
- `IsostasyPhysics`：FFT 蝶形按 k 维向量化并预展开旋转因子、频域乘法/逆变换缩放/残差计算与 Airy 局部均衡向量化；行拷贝改用 `Array.Copy`。
- `PhysicalSurfaceHydrology`：产流（蓄满/超渗、蒸散、基流）按 8 路 float 向量化，水量收支仍按索引顺序标量累加保持舍入一致。
- `PhysicalMassWasting` 坡面蠕移高程更新改用 SIMD 数组累加；`PhysicalFluvialErosion` 最终高程回写改用 `Array.Copy`。
- 新增 `SimdTests`（4 项）：批量噪声与标量逐位一致（含大坐标回退与尾部长度）、批量正常水深与标量误差 < 1e-9、退化输入与长度校验。
- 黄金快照 `Snapshots/v0.7.json` 与全部 74 项测试保持一致。

## 0.7.0 - 2026-12-19

### 新增

- 地表环境场（`EcoNext.Environment` 命名空间）：`EnvironmentPhysics` 连续公式（土壤质地/容重/孔隙度/持水特征、pH、CEC、全氮、有效磷钾、土壤厚度、排水指数、盐分收支与电导率、氮素收支、近地表温度、GDD、无霜期、极端低温、坡向光照与地形遮蔽、风暴露、地表稳定性）；`EnvironmentSample` 统一因子向量；`EcoCellGrid` 生态单元网格（默认 4 m，与体素精度解耦）。
- `EnvironmentProcess`（`terrain.environment.fields` v1，依赖 `terrain.soil.genesis`，参与耦合闭环）：区域环境因子场计算并写入 `RegionGrid`/`RegionSample` 25 个环境字段与盐分收支速率。
- `TerrainWorld.SampleEnvironment(worldX, worldY)` 与 `SampleEnvironmentCell(cellX, cellY)`；`WorldSettings.EcoCellSizeMeters`（默认 4 m，1..4096）。
- Viewer 新增 8 个环境因子图层：近地表气温、生长度日 GDD、地表光照、风暴露度、土壤含水量、土壤 pH、土壤质地（黏粒占比）、土壤盐分。
- 测试 `EnvironmentTests`（4 项）：土壤理化连续性/单调性、盐分与氮素收支守恒、微气候/光照/风/稳定性响应、环境场有限性与 0.5 m vs 4 m 精度一致性；`Snapshots/v0.7.json`。

### 修复

- 修复河流在物理水文与噪声优化后不可见：河道在网格分辨率下按临界剪应力—Manning 宽深计算，并以不小于一个模拟格宽/深的代表河槽刻蚀（流量 ≥ 7×10⁵ m³/yr 的河道单元），使河流在粗精度世界以淡水体素呈现；`SurfaceHydrologyProcess` 递增至 v12。

## 0.6.2 - 2026-12-19

### 修复

- 修复查看器远距离缩小时宏观概览全黑：概览渲染按视口范围自适应选择步长（每像素覆盖若干区块列）使像素数始终不超过上限，并支持跨步长覆盖判断与按步长缓存；不再因请求像素数超过 `MaxOverviewCells` 直接放弃渲染。

## 0.6.1 - 2026-12-19

### 性能优化（查看器与调度接口，核心算法不变）

- 查看器瓦片垂直区块按区域地表/水面/冰面高程裁剪扫描范围，不再为每个瓦片列生成全部 96 个垂直区块；地下密度图层仅生成统计区间覆盖的区块。
- 查看器并行度提升：世界按精度/内存预算设置区块并发（粗精度用满 CPU 核数）；瓦片内垂直区块并行请求；视口及外扩一圈模拟区在后台并行预热；提高瓦片并发与待处理上限，合并瓦片完成后的界面刷新。
- 视口平移/缩放时取消已离开视口的过期瓦片请求，释放并发额度；提高工作线程最小数量避免线程池饥饿。
- 核心接口调度优化（不改变输出，黄金快照与全部 66 项测试一致）：`TerrainWorld` 区域求解改为同步惰性构建避免 `Task.Run` + 阻塞等待；`GenerateChunkAsync` 增加全局区块并发闸门（遵循 `MaxConcurrentChunks`）；按全局列缓存 `VoxelColumnData` 复用区域/宏观/构造/气候采样；逐采样区块缓存压缩候选与校验阶段的体素结果。
- 修复次生沉积与风蚀过程列剖面缓存键为全局坐标并线程安全化，以支持共享列与并行区块构建。

## 0.6.0 - 2026-12-19

### 新增

- 噪声优化：Simplex 2D/3D 改用 16 个单位梯度表（消除方向偏置），Fbm/Ridged 倍频间加入固定角度旋转打破轴向对齐，消除地表网格伪影；新增公开入口 `TerrainNoise`；重标定默认视野原点偏移（`412000, -264000`）使默认种子视野保持海岸、山地与河网。
- 洞穴次生沉积 `SpeleothemPhysics` 与 `SpeleothemProcess`（`terrain.voxel.speleothem` v1）：裂隙补给滴率、土壤 CO₂ 钙浓度、洞穴脱气过饱和与质量守恒沉积速率；石钟乳向下/石笋向上生长、相遇形成石柱，滴点按洞顶形态汇聚与竞争；新增材料 `Calcite`（24，共 25 种材料）。
- 风蚀磨蚀 `AbrasionPhysics` 与 `AeolianAbrasionProcess`（`terrain.voxel.abrasion` v1）：高度指数衰减跃移通量、硬度平方与节理缺陷控制的磨蚀速率，迎风面侧向磨蚀与上覆硬层保护自然形成掏蚀/风蚀蘑菇/雅丹状差异侵蚀。
- 河曲迁移 `MeanderPhysics` 与 `MeanderMigrationProcess`（`terrain.hydrology.meander` v1）：弯道横向环流强化外岸剪切、河岸抗冲性与临界剪应力控制侧蚀、内岸点坝沉积并守恒；中心线模拟器以精确模态增长算子给出最快增长波长（∝ 河宽）、振幅、迁移与颈部截弯取直（牛轭湖）。
- `WorldSettings` 新增 `SpeleothemEnabled`、`AbrasionEnabled`、`MeanderMigrationEnabled`（默认开启）；`RegionGrid` 新增河曲侵蚀/沉积体积与截弯次数诊断标量。
- 测试 `LocalLandformTests`（7 项）：噪声范围与各向同性、石钟乳/石笋/石柱随滴率/CO₂/时间/竞争单调、硬帽软基掏蚀与蘑菇悬挑单调、河曲波长/迁移随流量与岸体抗冲性变化及截弯、三类过程注册与关闭无残留、洞穴方解石沉积与确定性、河曲质量收支。

### 变更

- 噪声实现优化改变全部输出：递增相关过程版本（板块 v3、宏观 v8、岩性 v5、大气 v4、气候 v6、洋流 v3、区域初始化 v4、岩浆 v2、河流侵蚀 v9、滑塌 v6、海岸 v6、冰川 v5、风成 v5、水文 v11、岩溶 v6、体素密度 v5、体素材料 v10、地下水 v5、均衡 v2、土壤 v2）；黄金快照更新为 `Snapshots/v0.6.json`，移除因基线改变而失效的 v0.3 逐区块兼容回归测试与 `v0.3.json`（`CreateLegacyV03()` 保留）。
- 接缝测试在关闭整块压缩下验证原始精度逐采样一致；压缩表示的边界容差由压缩测试覆盖。
- 已知问题（暂不处理）：草皮覆盖仍存在斑点化/碎片化，待 v0.8 生态位模拟替换。

## 0.5.0 - 2026-12-18

### 新增

- 物理化气候 `EnergyBalancePhysics`：纬度太阳短波辐射、海陆/积雪/海冰反照率、云量、Stokes 型地表能量平衡求解地表温度（显热+潜热）、大气逆辐射、粗糙度与地形风场加速；`ClimateSample` 新增反照率、地表温度、云量、海冰与净辐射，`AtmosphereSample` 新增粗糙度、摩擦速度与风速。
- 物理化水文 `HydrologyPhysics` 与 `PhysicalSurfaceHydrology`：Green-Ampt 入渗、超渗/蓄满产流、临界起动剪应力 + Manning 公式的河槽宽深、湖泊蒸发—入流平衡与水位演化、可闭合陆面水量收支。
- 分级泥沙输运 `PhysicalFluvialErosion`：Shields 临界剪应力判别细粒（悬移）与粗粒（推移质）起动，分类侵蚀/淤积/输出并保持 Exner 质量守恒。
- 边坡力学 `SlopeStabilityPhysics` 与 `PhysicalMassWasting`：无限边坡安全系数（黏聚力、内摩擦角、孔隙水压力）、冻融/湿度相关蠕移、滑坡/泥石流触发与沿程搬运沉积及质量收支。
- 海岸物理 `CoastalPhysics` 与 `PhysicalCoastalErosion`：SMB 风浪、CERC 沿岸输沙率与沿岸通量梯度驱动的侵蚀/沉积/输出收支。
- 冰川物理 `GlacialPhysics` 与 `PhysicalGlacier`：Glen 冰流、度日物质平衡、平衡线高度、入海崩解与严格冰体积守恒。
- 风成物理 `AeolianPhysics`：Bagnold 临界摩擦速度、跃移输沙率与 Gillette 粉尘释放通量及沙尘沉降收支。
- 岩溶化学 `KarstPhysics`：土壤 CO₂ 分压、方解石平衡浓度（Plummer-Wigley 简化）、温度/流速/饱和度控制的溶蚀速率。
- 土壤雏形 `SoilPhysics` 与 `SoilProcess`：土壤水分桶、化学风化强度、有机质稳态平衡、盐分（风化、蒸发浓缩、淋洗、海盐）。
- 耦合闭环：`WorldSettings.CoupledIterations`（默认 2）驱动气候↔地形（按演化后高程重采样气候）与水文↔侵蚀（参与过程按轮次分摊迭代时间）闭环；`TerrainProcessCapabilities.ParticipatesInCoupling`。
- 新区域输出：`RegionSample` 新增土壤水分、有机质、盐分、风化指数；`RegionGrid` 新增滑坡/海岸/冰川/沙尘/水量收支诊断标量。
- 物理基准测试 `PhysicalWorldTests`：能量平衡、Green-Ampt、Manning 标度、水量闭合、Exner 守恒、边坡稳定与滑坡守恒、CERC 沿岸输沙、Glen 标度与冰量守恒、沙尘、岩溶化学、土壤理化、河流纵剖面凹形与 Hack 定律趋势；`Snapshots/v0.5.json`。

### 变更

- `WorldSettings` 新增开关：`PhysicalClimateEnabled`、`PhysicalHydrologyEnabled`、`PhysicalSurfaceProcessesEnabled`、`SoilGenesisEnabled`、`CoupledIterations`（默认开启/2 轮）；关闭并配合 `CreateLegacyV03()` 仍逐区块复现 v0.3。
- 递增过程版本：气候 v5、大气 v3、地下水 v4、河流侵蚀 v8、重力地貌 v5、海岸 v5、冰川 v4、风成 v4、地表水文 v10、岩溶 v5；均衡与土壤过程参与耦合闭环。

## 0.4.0 - 2026-12-18

### 新增

- 去伪模拟审计与《过程真实性清单》`docs/PROCESS_AUTHENTICITY.md`；`TerrainProcessCapabilities` 新增 `UsesMorphologyTemplate` 与 `UnimplementedScope`，默认管线不含形态模板。
- 板块演化：板块随地质时间平移与欧拉旋转、边界类型随时间改变、边界多尺度扭曲与扰动、洋壳年龄与半空间冷却热沉降（`TectonicSample` 新增 `OceanicCrustAgeYears`、`ThermalSubsidenceMeters`）。
- 均衡 `IsostasyProcess` 与 `IsostasyPhysics`：Airy 均衡 + 岩石圈弹性薄板挠曲（FFT 双调和求解），与侵蚀/沉积/火山载荷双向耦合。
- 成岩变质 `DiagenesisPhysics` 与新岩性（岩盐、石膏、含有机质泥岩、冲积物、洪积物，共 24 种材料）；断层节理密度影响河流侵蚀与岩溶。
- 岩浆房—喷发物理 `MagmaEruptionProcess` 与 `MagmaEruptionPhysics`：供给—压缩升压—破裂喷发旋回、宾汉熔岩流、库仑摩擦碎屑流、Stokes 火山灰沉降、破火山口顶板塌陷及质量收支。
- `WorldSettings` 新增能力开关与物理参数（`TectonicEvolutionEnabled`、`IsostasyEnabled`、`DiagenesisEnabled`、`EruptionPhysicsEnabled`、`FractureAnisotropyEnabled`、`IsostasyElasticThicknessMeters`、`CrustDensityKgPerCubicMeter`、`MantleDensityKgPerCubicMeter`、`GeothermalGradientKelvinPerMeter`、`TimeStepYears`）；`IIsostasyProcess` 契约。
- 兼容管线 `TerrainPipeline.CreateLegacyV03()`；`Snapshots/v0.4.json` 黄金快照；v0.4 物理真实性、守恒、时间步收敛、跨精度与兼容性测试。

### 变更

- 默认管线以 `MagmaEruptionProcess` 替换形态模板 `VolcanicProcess`（旧类仅用于兼容管线并标记 `UsesMorphologyTemplate`）；地表水文默认移除曲流经验偏移（旧行为仅兼容管线启用）。
- 递增过程版本：宏观地形 v7、板块构造 v2、连续岩性 v4、区域初始化 v3、河流侵蚀 v7、地表水文 v9、体素材料 v9、岩溶 v4。
- 关闭全部 v0.4 能力并使用兼容管线时，默认世界输出与 v0.3 逐区块一致。

## 0.3.0 - 2026-12-18

### 新增

- 区块物理尺寸固定为 64 m 立方，`VoxelSizeMeters` 与 `TerrainResolution` 支持预设和自定义精度，完整生成 `N³` 采样。
- 新增 `ChunkRepresentation`、`ChunkCompression` 和 `IVoxelSampleProcess`，支持常量块、整块降采样、全精度输出、原始精度惰性上采样及默认管线逐采样生成。
- 区域模拟使用独立的物理尺寸和模拟间距，体素细节与过程阈值改用固定米制参数。
- 默认内存区块缓存改为按压缩字节数限制的 LRU；新增跨精度、压缩、缓存淘汰和双执行路径一致性测试。
- Viewer/Headless 支持 `--voxelSize`，新增输出采样数与压缩误差图层；Headless 新增 `--bench`。

### 修复

- 移除查看器重复创建 3D 控件的问题。
- 递增受影响过程版本并更新默认世界黄金快照。

## 0.2.0 - 2026-12-18

### 新增

- 新增 MSTest 自动化验收，覆盖确定性、并发与缓存重建、正负坐标扩展、三维接缝、输出有效性、边界通量、质量收支、取消、自定义过程和管线校验。
- 新增默认世界的黄金快照，记录陆地与河网统计、峰高、材料计数及区块哈希。
- 新增 Windows/.NET 11 GitHub Actions CI、核心库版本与包元数据、公共 API XML 文档。

### 修复

- 取消单个区块等待者不再移除共享构建任务，避免同一区块被重复计算。
- 管线契约报告现在遵循过程的 `IsImplemented` 能力标记。
