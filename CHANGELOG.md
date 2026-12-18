# 变更日志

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
