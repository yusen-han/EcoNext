# 过程真实性清单（v0.4 去伪模拟审计）

本清单逐一审计默认管线中的每个模型与过程，记录其物理依据、发现的形态模板/经验形状/离散阈值路由及处置结果。原则：默认管线不得保留形态模板或“按地貌类型套形状”的代码；本版本不能物理化的能力必须以接口 + 能力状态（`TerrainProcessCapabilities.UnimplementedScope`）+ 文档显式声明缺口，并在后续版本替换。

自动化护栏：`SolidEarthTests.DefaultPipelineContainsNoMorphologyTemplates` 断言默认管线所有过程 `UsesMorphologyTemplate == false` 且 `IsImplemented == true`；旧版模板实现仅存在于 `TerrainPipeline.CreateLegacyV03()`，用于验证“新能力关闭时输出与 v0.3 一致”。

## 1. 审计结果总表

| 过程 / 模型 | 位置 | 审计发现 | 处置 | 现状 |
| --- | --- | --- | --- | --- |
| `ContinuousMacroTerrainModel` | `Processes/Geology/ContinuousMacroTerrainModel.cs` | 多尺度分形初始起伏；无地貌类型标签或形状模板 | 保留为初始/边界条件（非地貌模板）；板块只提供抬升/沉降/热沉降驱动 | 物理初始条件，`v7` |
| `PlateTectonicsModel` | `Processes/Geology/PlateTectonicsModel.cs` | Worley 细胞边界为直线平分线；板块速度/边界类型静态 | 增加多尺度扭曲与边界距离扰动；板块随地质时间平移与欧拉旋转，边界类型随时间改变；新增洋壳年龄与半空间冷却热沉降 | 已替换，`v2`；剩余为连续参数化近似 |
| `LayeredGeologyModel` | `Processes/Geology/LayeredGeologyModel.cs` | 岩类占比为连续经验权重（无离散硬边界）；缺少埋深—温度—时间成岩变质与蒸发岩/有机质/冲积洪积物 | 接入 `DiagenesisPhysics`（埋藏温度、Lopatin TTI 成熟度、连续变质程度）；新增岩盐、石膏、含有机质泥岩、冲积物、洪积物；新增断层节理密度 | 已替换，`v4`；权重系数为连续参数化（v0.5 土壤/风化物理化后重标定） |
| `VolcanicProcess`（旧） | `Processes/Volcanic/VolcanicProcess.cs` | **形态模板**：按类型哈希套用盾状/层状/破火山口半径—高度形状公式、火山口与塌陷凹坑公式、熔岩台地噪声斑块 | 从默认管线移除并标记 `UsesMorphologyTemplate = true`，仅保留于 `CreateLegacyV03()` | 已替换 |
| `MagmaEruptionProcess` | `Processes/Volcanic/MagmaEruptionProcess.cs` | — | 新增：岩浆房供给—压缩升压—破裂喷发旋回；熔岩流（宾汉屈服应力 + 体积守恒）、火山碎屑密度流（库仑摩擦停止）、火山灰（Stokes 沉降 + 风漂移）、破火山口顶板塌陷 | 新物理模型，`v1`；形态由堆积/塌陷/侵蚀涌现 |
| `SurfaceHydrologyProcess` | `Processes/Hydrology/SurfaceHydrologyProcess.cs` | **经验形态偏移**：河道中心沿程正弦式噪声偏移（伪曲流）；河道宽度/深度经验幂律、河道流量与湖深阈值 | 默认关闭曲流偏移（仅兼容管线启用）；河宽/河深幂律、D8 提取、阈值列为 `UnimplementedScope`，留待 v0.5 Manning/浅水方程与 v0.6 弯道环流替换 | 部分物理化，`v9` |
| `FluvialErosionProcess` | `Processes/Erosion/FluvialErosionProcess.cs` | 河流功率定律形式物理，但 `K`、悬移比例、`1e-5` 坡度截断为经验参数；单粒径输沙 | 接入断层节理各向异性（`erodibility × (1 + 0.6·fracture)`）；分级泥沙与系数标定列为缺口（v0.5） | 保留 + 增强，`v7` |
| `MassWastingProcess` | `Processes/Erosion/MassWastingProcess.cs` | 坡面扩散与安息角滑塌为物理临界条件（安息角为材料属性）；搬运松弛系数为数值参数；缺孔隙水压/抗剪强度触发 | 保留；滑坡/泥石流力学触发列为缺口（v0.5） | 物理近似，`v4` |
| `CoastalErosionProcess` | `Processes/Coastal/CoastalErosionProcess.cs` | SMB 风浪经验公式 + 崖后退；无沿岸输沙收支 | 保留；沿岸输沙与沉积物收支列为缺口（v0.5） | 物理近似 |
| `GlacialErosionProcess` | `Processes/Glacial/GlacialErosionProcess.cs` | 度日模型 + Glen 流变；无冰川物质平衡/冰碛 | 保留；物质平衡与冰碛列为缺口（v0.5） | 物理近似 |
| `AeolianErosionProcess` | `Processes/Aeolian/AeolianErosionProcess.cs` | Bagnold 跃移输沙；无磨蚀/掏蚀/蘑菇机制 | 保留；磨蚀率与风蚀蘑菇列为缺口（v0.6） | 物理近似 |
| `GroundwaterProcess` / `AnalyticGroundwaterModel` | `Processes/Hydrology/` | 达西稳态有限差分/解析；入渗为经验比例 | 保留；Green-Ampt/Richards 入渗列为缺口（v0.5） | 物理模型 |
| `AnalyticAtmosphereModel` / `AnalyticClimateModel` / `AnalyticOceanCirculationModel` | `Processes/Atmosphere|Climate|Ocean/` | 解析辐射/地转风/Ekman 环流近似；无地表能量平衡、云微物理、海冰反照率 | 保留；物理化列为缺口（v0.5） | 物理近似 |
| `KarstChemicalWeatheringProcess` | `Voxels/KarstChemicalWeatheringProcess.cs` | 溶蚀速率常数 + 裂隙噪声场 + 顶板梁弯曲临界厚度塌陷（物理）；无滴水化学 | 接入断层节理密度（`fracture += 0.3·FractureDensity`）；次生沉积（石钟乳/石笋/石柱）列为缺口（v0.6） | 增强，`v4` |
| `VoxelDensityProcess` | `Voxels/VoxelDensityProcess.cs` | 地表细节噪声用于体素几何细节，不是地貌类型模板 | 保留（几何细节表示） | 保留，`v4` |
| `VoxelMaterialProcess` | `Voxels/VoxelMaterialProcess.cs` | 按坡度/温湿/沉积环境连续选择覆盖材料，无标签路由；部分覆盖规则经验 | 纳入新岩性（岩盐/石膏/有机质泥岩/冲积物/洪积物）；土壤物理化列为缺口（v0.5/v0.7） | 增强，`v9` |
| `IsostasyProcess` / `IsostasyPhysics` | `Processes/Geology/IsostasyProcess.cs`、`IsostasyPhysics.cs` | — | 新增：Airy 均衡 + 弹性薄板挠曲（FFT 双调和求解 + 恢复系数残差修正），与侵蚀/沉积/火山载荷双向耦合 | 新物理模型，`v1` |
| `DiagenesisPhysics` | `Processes/Geology/DiagenesisPhysics.cs` | — | 新增：埋藏温度、Lopatin 温度—时间指数、连续变质程度、蒸发岩沉淀潜势 | 新物理模型 |
| `RegionInitializationProcess` | `Processes/Geology/RegionInitializationProcess.cs` | — | 写入断层节理密度、埋藏温度、热成熟度 | 增强，`v3` |

## 2. v0.4 已完成的替换

1. **形态模板火山 → 岩浆房—喷发物理**：删除按类型套用锥体/盾状/破火山口公式的默认实现；新过程由熔融供给、岩浆压缩升压、围岩破裂、宾汉熔岩流、库仑摩擦碎屑流、Stokes 灰沉降与顶板塌陷演化出火山机构。
2. **经验曲流偏移**：从默认地表水文移除沿程正弦式河道偏移；旧行为仅在兼容管线保留。
3. **板块演化与热沉降**：板块速度、边界类型随地质时间变化；洋壳年龄驱动 `d = 2500 + 350√(age/Myr)` 热沉降；边界叠加多尺度扭曲与扰动，无直线边界伪影。
4. **均衡**：Airy + 岩石圈挠曲，剥蚀卸载回弹、沉积/火山加载沉降，并记录地壳根厚度。
5. **成岩变质与新岩性**：埋深—温度—时间连续演化；新增蒸发岩（岩盐、石膏）、含有机质泥岩、冲积物、洪积物；断层节理各向异性影响河流侵蚀与岩溶。

## 3. 显式声明的未实现能力（后续版本）

| 能力 | 当前状态 | 计划版本 |
| --- | --- | --- |
| 河道水力学（Manning/浅水）、入渗产流、分级泥沙、湖泊水位演化 | 经验幂律 + D8 提取，已写入 `UnimplementedScope` | v0.5 |
| 地表能量平衡、云微物理、海温—洋流—大气耦合、海冰反照率 | 解析近似 | v0.5 |
| 滑坡/泥石流抗剪强度与孔隙水压触发、海岸输沙收支、冰川物质平衡与冰碛、风成磨蚀 | 简化物理 | v0.5 / v0.6 |
| 洞穴次生沉积（石钟乳/石笋/石柱）、风蚀蘑菇/雅丹、河曲迁移与截弯 | 未实现（无对应默认过程） | v0.6 |
| 土壤理化与地表环境场、生态位植被 | 未实现 | v0.7 / v0.8 |

## 4. 回归保证

- 兼容管线 `TerrainPipeline.CreateLegacyV03()` + 全部 v0.4 开关关闭（`TectonicEvolutionEnabled`、`IsostasyEnabled`、`DiagenesisEnabled`、`EruptionPhysicsEnabled`、`FractureAnisotropyEnabled = false`）时，默认世界（种子 5）的区域统计与区块哈希与 `Snapshots/v0.3.json` 一致（`GoldenSnapshotTests.LegacyPipelineWithV04CapabilitiesDisabledReproducesV03Output`）。
- 新默认世界的统计与区块哈希记录于 `Snapshots/v0.4.json`。
