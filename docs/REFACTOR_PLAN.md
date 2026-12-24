# EcoNext 世界求解架构重构计划（无限世界 · 惰性分层瓦片）

> 状态：Phase 0–2 基础设施（解析梯度、惰性瓦片框架）与 Phase 4/5 旧路径清理已完成；**Phase 3/4 的“L0 单一真源”目标未达成**——v0.14.1 为恢复细尺度河网重新引入区域级全局水文（`PhysicalSurfaceHydrology`），与 L0 形成双套水文并在区域边界带与 `RegionSampler` 两处混合；输出截图可见区域边界直缝、河网截断、悬空河面、点阵湖泊与 128 m 块状晕渲。后续按 §6 Phase 6（v0.15–v0.19）收敛，诊断见 `docs/ROADMAP.md §5.1`。
> 约束确认：必须同时满足 **无限世界、确定性、物理真实、无缝**；缓存**只允许内存**（允许操作系统虚拟内存换页，代码内不调用磁盘）。
> 本文档自包含，可跨对话直接作为实施依据。

## 1. 背景与问题根因

当前地形由 `TerrainWorld` 按 4096 m 区域（256² @ 16 m 模拟格，带 384 m halo）**各自独立求解**区域级过程。已确认的问题：

- 非局部/全局过程（优先队列填洼、D8/D-∞ 汇流、迭代河流侵蚀、FFT 均衡）在每个区域上独立收敛，相邻区域在边界附近得到不同的水位、流量、洼地填平结果与侵蚀量。
- 采样端临时加入的“区域边界带交叉淡入”只能把硬边抹成 384 m 斜坡，仍有落差感；且仅混合了高程/水面/水深/流量，材质选择的其余驱动场（风积、粒径、土壤等）仍会在边界跳变，形成直线材料接缝。
- 填洼以区域域边界为出口，被边界截断的洼地被抬升为贴边巨型湖；小洼地都成湖导致碎片化。
- 小区域上离散流向 + 河槽刻蚀造成河流沿网格方向过直、沿边界的假河道。
- 逐点递推梯度不可行：流量是上游汇水区积分（散度累积量）、湖泊水位是填洼 min–max 泛函、侵蚀依赖汇流拓扑；它们在分水岭/湖岸/溢流口处不连续，不是可积的保守场。

## 2. 目标与硬约束

| 约束 | 定义 |
| --- | --- |
| 无限世界 | 任意世界坐标（含负坐标、任意远）都可由 `SampleXXX` 按需得到结果，无固定世界边界、无需整世界预计算 |
| 确定性 | 同一 `WorldSettings` + 管线下，任意查询顺序、并发度、缓存命中/清空后结果**逐位一致**；瓦片结果只由 (seed, 层级, 瓦片坐标) 决定 |
| 物理真实 | 水文/侵蚀/湖泊只用守恒律与物理参数驱动，不得引入形态模板、经验偏移或按目标形态调参；质量/水量收支可闭合 |
| 无缝 | 相邻瓦片、相邻区域、相邻区块边界处场连续，无直线接缝、无落差台阶、无网格对齐河道；这是架构性质，不靠后处理淡入掩盖 |
| 仅内存缓存 | 缓存只放内存（允许 OS 换页）；不读写磁盘；缓存淘汰不得改变结果 |
| API 调整（无兼容包袱） | 项目尚未发布，不保留兼容层：允许直接修改、重命名、删除公共 API 与旧路径（旧版水文管线、`CreateLegacyV03`、`CoarseDrainageModel`、`RegionBoundaryState` 等）。**任何公共 API 变更必须在同一次改动中同步修改 Core、Viewer、Headless、EcoNext.Tests 四处**，并保证整个解决方案构建与测试通过 |

## 3. 目标架构

### 3.1 解析层（Analytic / 无状态，纯函数）

所有**局部可解析**的场保持 `SampleXXX(x, z)` 纯函数，不建网格、不缓存：

- 宏观地形 `ContinuousMacroTerrainModel`（fBm/Simplex 叠加）：新增解析梯度 `SampleMacroWithGradient(x, z)`，用于坡向、光照、材质坡度、流向初值、流线追踪；输出与有限差分兼容。
- 气候、大气、洋流：`AnalyticClimateModel` / `AnalyticAtmosphereModel` / `AnalyticOceanCirculationModel` 保持点采样。
- 地质分层与岩性（`LayeredGeologyModel` 的列缓存只依赖坐标）、体素细节噪声。
- 这些场天然连续、无限、无需预计算；**气候/宏观地形/大气/洋流已经是这种形态**，重构中保持不变并补齐梯度输出。

### 3.2 惰性分层瓦片求解层（Lazy Hierarchical Tile Solver）

非局部场（侵蚀后高程、水位/水深、流量、湖泊、均衡、土壤等）由**分层瓦片**按需求解。核心原则：

1. **瓦片是纯函数**：`SolveTile(level, tileX, tileY)` 只依赖世界种子、解析层、以及**更粗层级**的瓦片插值结果；**不读取同层相邻瓦片**，不依赖缓存状态、时间、线程调度。
2. **边界条件自粗向细传递**：每层瓦片边界格点的值由解析层或更粗层插值给出（相邻瓦片在同一条共享边界上取到同一函数值），细层只求解内部增量，并把细节在边界带内平滑收敛到边界值（细节在边界处严格为 0）。由此相邻瓦片在边界处值严格相等，实现构造性无缝。
3. **层级划分**（默认值，可通过 `WorldSettings` 调整）：
   - **L0 粗层**：大块（建议 16–32 km）× 粗格距（建议 128 m，可按精度预算在 64–256 m 间选）。承担全部非局部过程：填洼/溢流、D-∞ 汇流、湖泊识别与水位、迭代河流侵蚀、均衡、跨区土壤/环境基底。块边界条件来自解析宏观地形（边界高程 = 宏观高程，水面 = 海平面/宏观开放边界）；块边界处非局部细节（湖泊/河道）在边界带内按解析基线收敛，避免跨块硬接缝。
   - **L1 区域层**（保留 4 km 区域 / 256² @ 16 m）：边界条件从 L0 双线性插值（高程、水位、流量、地下水位、沉积物粒径等）；只做**严格局部**的细化过程（局部坡面/细沟细化、土壤、环境因子、成岩等），模板半径 ≤ halo；细节在区域边界带收敛到 L0 基线，因此相邻区域天然一致。
   - **L2 区块层**（64 m 体素区块）：不变。体素采样读 L1（连续场）+ 解析细节噪声；`VoxelMaterialProcess` 等只依赖连续场与局部噪声。
4. **直接删除的旧方案**（无兼容包袱，不做保留或转接）：`RegionSampler` 的跨区域交叉淡入、`TerrainRegionData` 的 halo 保留与邻区触发、`PhysicalSurfaceHydrology` 的区域级全局求解与单点边界入流、`CoarseDrainageModel`、`RegionBoundaryState`、旧版非物理地表水文路径（`PhysicalHydrologyEnabled = false` 分支）及 `LegacyMeanderOffsetEnabled`、`TerrainPipeline.CreateLegacyV03()`。删除后同步清理 Viewer / Headless / Tests 中的引用。

### 3.3 水文与侵蚀算法（在 L0 上求解）

- **填洼**：优先队列填洼（含海平面），边界条件取块边界解析基线；记录溢流父指针与“通向块边界”标记。
- **湖泊**：只保留溢流口在求解域内、4 连通面积 ≥ 阈值的封闭洼地；域边界截断的洼地沿父指针流出，不成湖；湖泊水位按 `Δh = (Q_in − E·A)/A` 演化并计入蒸发与蓄水收支。
- **汇流**：D-∞ 扇区连续流向（或 MFD），消除网格方向锁定与直线河道。
- **侵蚀**：流功率侵蚀 + 分级泥沙输运在 L0 上迭代（固定迭代数、固定归约顺序），输出质量守恒；L1 仅做局部细化（小步数、边界条件固定），不改变流域拓扑。
- **不引入**任何跨块单点入流、经验曲流偏移、形态模板。
- 水量/泥沙收支在 L0 瓦片内闭合；L1 只做守恒的局部搬运。

### 3.4 材质与地表场

- 材质选择仅使用**连续场**：L0/L1 插值后的高程、水位/水深、流量、坡度、沉积物粒径 + 解析气候 + 局部噪声；禁止依赖区域级独立求解量。
- 保证相邻区域/瓦片在同一位置看到同一驱动场，材料类别自然连续。

## 4. 接口与数据结构草案

```csharp
// 解析层
public interface IAnalyticField { }
public readonly record struct MacroGradient(double Elevation, double GradX, double GradY);

// 瓦片标识（纯函数键）
public readonly record struct TileKey(int Level, int TileX, int TileY);

// 分层求解器（内部）
internal interface ITileSolver
{
    // 纯函数：只依赖 seed、解析层、粗层插值；不读同层邻居
    TileState Solve(TileKey key, CancellationToken cancellationToken);
}

// 世界级粗场（L0 输出，供 L1 插值）
internal sealed class CoarseTileState
{
    // 高程、水面、水深、流量、地下水位、湖泊掩码、沉积物粒径、土壤/环境基底 …
}

// 缓存（仅内存）
internal sealed class TileCache<TKey, TValue>
{
    // 线程安全 LRU / 软引用；MaxBytes 由 WorldSettings 配置；淘汰仅丢弃，结果可重算且逐位一致
}
```

- `RegionSampler.Sample*` 可保留函数名但允许调整签名与返回值；内部改为：解析场直接采样，非局部场查 L1 瓦片（首次触达触发 L0→L1 纯函数求解并缓存）。
- `TerrainRegionData` 退化为 L1 瓦片输出（不再保留 halo 与跨区淡入）；不再需要的类型/成员直接删除。
- 删除 `RegionBoundaryState`、`CoarseDrainageModel`、旧版地表水文路径与 `CreateLegacyV03`；`IChunkStore` / `IWorldStateStore` 若无必要也一并简化。
- 新过程加入管线指纹；`terrain.hydrology.surface`、`terrain.geology.isostasy`、侵蚀过程、`terrain.region.initialize` 等递增 `Version`。
- **API 变更清单**：每次改动在提交说明与 `CHANGELOG.md` 中列出改/删的公共类型与成员，并确认 Core / Viewer / Headless / EcoNext.Tests 四处已同步更新。

## 5. 确定性、无缝与缓存规则（实施红线）

1. 瓦片求解禁止读取同层邻居、全局可变状态、当前时间、随机数、线程 ID、环境相关分支（SIMD 与标量必须逐位一致）。
2. 浮点归约顺序固定（按索引/固定分块），并行只允许无归约的独立格计算。
3. 边界条件函数必须只依赖 (seed, 层级, 全局坐标)；细节在瓦片边界带严格归零。
4. 缓存淘汰、并发查询顺序、`ClearVolatileCaches()` 前后结果逐位一致。
5. 不调用 `File`/`Directory`/临时文件/内存映射文件；只使用托管数组与 OS 分页。
6. 所有过程必须保持守恒测试（水/泥沙/质量）与单调性/解析解测试。

## 6. 分阶段实施计划

### Phase 0 — 度量与回归护栏（先做）✅ 已完成
- 新增边界连续性指标测试：跨 L1/L0 边界相邻格高程/水面/流量跳变、材料类别翻转率、湖泊连通块数与小水体占比、河道直行段占比。
- 新增确定性测试：乱序/并行/清缓存重建逐位一致；缓存淘汰不影响结果。
- 记录当前基线；后续每阶段对比。
- **产出**：`EcoNext.Tests/RefactorGuardTests.cs`、`docs/REFACTOR_BASELINE.md`（区域边界跳变比、湖泊碎片化、确定性基线）。

### Phase 1 — 解析层补齐 ✅ 已完成
- 宏观地形新增解析梯度输出 `MacroGradient`（与现有采样逐位兼容）；确认气候/大气/洋流/地质均为纯函数。
- 验收：梯度与中心差分在容差内一致；采样确定性测试通过。
- **产出**：`Noise.Simplex2WithGradient/Fbm2WithGradient/Ridged2WithGradient`、`Dual2` 前向自动微分、`IMacroTerrainModel.SampleGradient`、`TerrainWorld.SampleMacroWithGradient`、`TerrainNoise.*WithGradient`；高程与标量采样逐位一致，中心差分最大相对误差 `1.27e-3`。

### Phase 2 — 惰性分层瓦片框架 ✅ 已完成（解析基线瓦片）
- 新增 `TileKey`、`TileCache`（仅内存、按字节 LRU/软引用、线程安全）、`ITileSolver` 与 `WorldTileSolver` 调度；`WorldSettings` 增加 `TileCacheBudgetBytes`、`CoarseTileSizeMeters`、`CoarseCellSizeMeters` 等配置（带校验与指纹）。
- 先用“解析基线 + 局部噪声”假瓦片验证：任意坐标可查、边界连续、无邻居依赖、缓存淘汰无影响。
- 验收：无限坐标查询（含负坐标与远坐标）通过；并发/乱序/清缓存逐位一致。
- **产出**：`TileKey`、仅内存 LRU `TileCache<TKey,TValue>`、`WorldTileSolver`（L0 解析基线瓦片：粗格双线性插值宏观高程与解析梯度，纯函数、不读同层邻居）、`WorldSettings.TileCacheBudgetBytes/CoarseTileSizeMeters/CoarseCellSizeMeters`（校验并进入配置指纹）、`TerrainWorld.SampleCoarseBaseline` 与缓存诊断属性。测试覆盖无限坐标、跨瓦片/跨格连续、缓存淘汰/清空/并行逐位一致。

### Phase 3 — L0 粗层水文与侵蚀 ✅ 已完成
- 实现 L0 粗层求解：填洼（块边界 = 解析基线）、D-∞ 汇流、湖泊（封闭洼地 + 连通面积过滤 + 溢流 + 蒸发水位）、迭代侵蚀与泥沙收支、均衡。
- 移除 `PhysicalSurfaceHydrology` 区域级全局部分与边界单点入流；`RegionSampler` 的水位/水深/流量改读 L0 插值。
- 验收：L0 瓦片内水量/泥沙收支闭合；跨 L0 块边界场连续；湖泊连通性统计改善（碎片化小湖基本消失）；无贴边巨型湖。
- **已完成**：`WorldTileSolver.SolveTile` 在粗层求解产流、填洼、湖泊（按连通湖统一水位与收支）、D-∞ 汇流、河槽刻蚀；非局部细节在 1024 m 边界带归零，共享边界值由解析基线唯一确定；`RegionSampler` 改为读取 L0 高程/水位/水深/流量，区域解只保留在边界带内收敛到 L0 的局部细节；`TerrainWorld.SampleCoarseHydrology/GetCoarseTileBalance` 与 `CoarseHydrologySample/CoarseTileBalance`。实测边界跳变比 1.07/1.04/1.54、湖泊碎片 0/6、收支相对残差 1.8e-15。
- **侵蚀与均衡**：L0 瓦片在产流后执行 3 步 D-∞ 汇流驱动的流功率侵蚀 + 输沙能力淤积（Exner 守恒，与水文共用同一连续流向扇区），并在输出高程上叠加整块瓦片 FFT 岩石圈挠曲均衡（`IsostasyPhysics.SolveFlexural`，挠曲特征长度小于瓦片尺度时产生真实挠曲扩散，否则退化为 Airy）；侵蚀增量与均衡量在边界带归零。区域级 `SurfaceHydrologyProcess`（v17）以 L0 为外圈边界条件执行局地物理水文，结果在边界带与 L0 融合；`RegionSampler` 同步融合水位/水深/流量。

### Phase 4 — L1 区域细化与采样切换 ✅ 已完成
- L1 区域以 L0 边界条件运行局部细化过程；删除 `RegionSampler` 跨区淡入、`TerrainRegionData` halo 保留与相关邻区触发逻辑。
- 材质/环境/土壤只依赖连续场；移除对区域级独立量的依赖。
- 验收：跨区域边界高程/水面/材料无跳变；截图复核无直线接缝；黄金快照同步更新；全部测试通过。

### Phase 5 — 清理、性能与文档（文档/版本/旧代码清理 ✅ 已完成）
- 清理旧路径与死代码（`CoarseDrainageModel` 物理路径、旧版 `SurfaceHydrologyProcess` 明确标注仅兼容管线）。
- 性能：L0/L1 瓦片并行求解、按需预热、缓存命中率与内存峰值实测；`--bench` 增加“首次查询延迟 / 缓存命中查询 / 内存峰值”指标。
- 更新 `docs/ALGORITHMS.md`、`docs/ARCHITECTURE.md`、`docs/PERFORMANCE.md`、`docs/API.md`、`PRD.md`、`README.md`、`CHANGELOG.md`，版本号递增（建议 `0.13.0`）。
- 验收：性能预算达标（见 §7），全测试通过，人工验证默认种子/其他种子/负坐标/细精度。

### Phase 6 — 水文单一真源与输出一致性（v0.15–v0.19）⏳ 进行中

> 触发：v0.14.1 为恢复细尺度河网重新引入区域级全局水文（`PhysicalSurfaceHydrology`），与 L0 粗层求解形成双套水文，并在区域边界带与 `RegionSampler` 两处混合；输出截图显示区域边界直缝、河网截断、悬空河面、点阵湖泊与 128 m 块状晕渲。详细诊断见 `docs/ROADMAP.md §5.1`。

- **v0.15 止血**：单一输出语义（去除 `RegionSampler` 二次混合、水面/水深/流量不变量、海洋静水流量 = 0）、水体渲染改由连续场驱动、输出层回归测试（`OutputIntegrityTests`）。
- **v0.16 单一真源**：删除区域级填洼/汇流/湖泊；L0 输出流向/流量/水位/湖泊/河槽潜力；L1 只做严格局部河道几何与下切；删除所有混合权重与 384 m/1024 m 边界带。
- **v0.17 水体表达**：河道分级宽深、湖岸细化、河口三角洲/冲积扇、多精度一致。
- **v0.18 材料连续化**：材料只依赖连续 L0/L1 场与局部噪声，硬阈值改混合，消除 128 m 面片与斑点。
- **v0.19 验证升级**：输出层 2D 指标、河流连通性、湖泊碎片、水面不变量、Headless 多种子/多精度截图与指标输出、护栏阈值收紧。

## 7. 性能与内存预算（初始目标，实施中校准）

| 项 | 目标 |
| --- | --- |
| 首次查询 L0 粗块（如 16 km / 128 m ≈ 128² 格） | ≤ 2 s（后台线程，不阻塞 UI） |
| 首次查询 L1 区域（256² @ 16 m） | ≤ 1 s（不含 L0） |
| 缓存命中查询 `Sample` | 与当前采样同量级（微秒级） |
| 瓦片缓存默认上限 | 512 MB（可配），LRU/软引用淘汰，仅内存 |
| 0.25 m 区块生成 | 不慢于当前基线（`docs/PERFORMANCE.md`） |

## 8. 风险与待定项

1. **L0 分辨率与精度**：粗格距（64/128/256 m）影响湖岸、河槽位置精度；需用基准与视觉对比选定默认值，并允许 `WorldSettings` 调整。
2. **L0 块边界**：解析基线边界会截断跨块大河/大湖；通过加大 L0 块尺寸 + 边界带细节收敛缓解；若仍可见，再评估“按流域自适应扩展的 L0 求解域”（纯函数、可缓存），但需控制单次查询成本。
3. **侵蚀在粗网格上的标定**：流功率/泥沙参数在粗格距下需要重新校验守恒与标度律（尺度不变性测试）。
4. **黄金快照与测试**：所有输出改变，需按约定递增过程版本、更新快照与序列化版本断言。
5. **公共 API 变更面**：允许直接改删，但必须四处同步（Core / Viewer / Headless / EcoNext.Tests）且一次构建通过；新增配置项进入 `WorldSettings` 校验与 `ConfigurationFingerprint`。

## 9. 验收总清单（DoD）

- [ ] 任意世界坐标（正/负/远距离）可按需采样，无预计算、无磁盘 I/O。
- [ ] 同世界在顺序/并行/清缓存/缓存淘汰后逐体素逐位一致。
- [ ] 跨 L0/L1/区块边界无高程台阶、无水位/流量跳变、无材料直线接缝（度量测试 + 截图复核）。
- [ ] 最终输出层（`RegionSampler`）满足水面/水深/流量不变量与河网连通；16 m 图无点阵水体、4 m 图无 128 m 粗格面片（v0.15–v0.18）。
- [ ] 水文/侵蚀/湖泊满足守恒与解析/标度测试；无贴边巨型湖、无碎片化小湖、无网格方向直线河道。
- [ ] 性能与内存达到 §7 预算；`dotnet build` 零错误零警告，全部测试通过。
- [ ] 文档与黄金快照同步；所有公共 API 变更已同步修改 Core、Viewer、Headless、EcoNext.Tests 四处；本地提交并推送。
