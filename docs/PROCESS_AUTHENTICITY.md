# 过程真实性清单（v0.4 去伪模拟审计）

本清单逐一审计默认管线中的每个模型与过程，记录其物理依据、发现的形态模板/经验形状/离散阈值路由及处置结果。原则：默认管线不得保留形态模板或“按地貌类型套形状”的代码；本版本不能物理化的能力必须以接口 + 能力状态（`TerrainProcessCapabilities.UnimplementedScope`）+ 文档显式声明缺口，并在后续版本替换。

自动化护栏：`SolidEarthTests.DefaultPipelineContainsNoMorphologyTemplates` 断言默认管线所有过程 `UsesMorphologyTemplate == false` 且 `IsImplemented == true`；旧版模板实现仅存在于 `TerrainPipeline.CreateLegacyV03()` 旧结构管线（v0.6 噪声优化后不再作为 v0.3 输出回归基线）。

## 1. 审计结果总表

| 过程 / 模型 | 位置 | 审计发现 | 处置 | 现状 |
| --- | --- | --- | --- | --- |
| `ContinuousMacroTerrainModel` | `Processes/Geology/ContinuousMacroTerrainModel.cs` | 多尺度分形初始起伏；无地貌类型标签或形状模板 | 保留为初始/边界条件（非地貌模板）；板块只提供抬升/沉降/热沉降驱动 | 物理初始条件，`v7` |
| `PlateTectonicsModel` | `Processes/Geology/PlateTectonicsModel.cs` | Worley 细胞边界为直线平分线；板块速度/边界类型静态 | 增加多尺度扭曲与边界距离扰动；板块随地质时间平移与欧拉旋转，边界类型随时间改变；新增洋壳年龄与半空间冷却热沉降 | 已替换，`v2`；剩余为连续参数化近似 |
| `LayeredGeologyModel` | `Processes/Geology/LayeredGeologyModel.cs` | 岩类占比为连续经验权重（无离散硬边界）；缺少埋深—温度—时间成岩变质与蒸发岩/有机质/冲积洪积物 | 接入 `DiagenesisPhysics`（埋藏温度、Lopatin TTI 成熟度、连续变质程度）；新增岩盐、石膏、含有机质泥岩、冲积物、洪积物；新增断层节理密度 | 已替换，`v4`；权重系数为连续参数化（v0.5 土壤/风化物理化后重标定） |
| `VolcanicProcess`（旧） | `Processes/Volcanic/VolcanicProcess.cs` | **形态模板**：按类型哈希套用盾状/层状/破火山口半径—高度形状公式、火山口与塌陷凹坑公式、熔岩台地噪声斑块 | 从默认管线移除并标记 `UsesMorphologyTemplate = true`，仅保留于 `CreateLegacyV03()` | 已替换 |
| `MagmaEruptionProcess` | `Processes/Volcanic/MagmaEruptionProcess.cs` | — | 新增：岩浆房供给—压缩升压—破裂喷发旋回；熔岩流（宾汉屈服应力 + 体积守恒）、火山碎屑密度流（库仑摩擦停止）、火山灰（Stokes 沉降 + 风漂移）、破火山口顶板塌陷 | 新物理模型，`v1`；形态由堆积/塌陷/侵蚀涌现 |
| `SurfaceHydrologyProcess` | `Processes/Hydrology/SurfaceHydrologyProcess.cs` | **经验形态偏移**：河道中心沿程正弦式噪声偏移（伪曲流）；河道宽度/深度经验幂律、河道流量与湖深阈值 | v0.4 默认关闭曲流偏移（仅兼容管线启用）；v0.5 默认切换物理路径（`PhysicalSurfaceHydrology`）：Green-Ampt 产流、临界剪应力 + Manning 河槽、湖泊蒸发与水量收支；旧经验路径仅在 `PhysicalHydrologyEnabled = false` 时保留 | 物理化，`v15`；D-∞ 汇流、封闭洼地湖泊过滤与区域边界带淡入；浅水漫滩洪水路由简化为洼地蓄水 |
| `FluvialErosionProcess` | `Processes/Erosion/FluvialErosionProcess.cs` | 河流功率定律形式物理，但单粒径输沙 | v0.4 接入断层节理各向异性；v0.5 默认切换 `PhysicalFluvialErosion`：Shields 起动判别 + 悬移/推移质分级输运与 Exner 守恒；系数为物理标定量级 | 物理化，`v8`；多粒径床沙分选仍简化 |
| `MassWastingProcess` | `Processes/Erosion/MassWastingProcess.cs` | 坡面扩散与安息角滑塌为物理临界条件；缺孔隙水压/抗剪强度触发 | v0.5 默认切换 `PhysicalMassWasting`：无限边坡安全系数（黏聚力/内摩擦角/孔隙水压）触发滑坡、沿程摩擦停止沉积与质量守恒；冻融/湿度相关蠕移 | 物理化，`v5` |
| `CoastalErosionProcess` | `Processes/Coastal/CoastalErosionProcess.cs` | SMB 风浪经验公式 + 崖后退；无沿岸输沙收支 | v0.5 默认切换 `PhysicalCoastalErosion`：SMB 风浪、CERC 沿岸输沙率、通量梯度侵蚀/沉积与收支 | 物理化，`v5`；沙嘴/潟湖形态演化仍简化 |
| `GlacialErosionProcess` | `Processes/Glacial/GlacialErosionProcess.cs` | 度日模型 + Glen 流变；无冰川物质平衡/冰碛 | v0.5 默认切换 `PhysicalGlacier`：Glen 冰流、度日物质平衡、ELA、崩解与严格冰量守恒 | 物理化，`v4` |
| `AeolianErosionProcess` | `Processes/Aeolian/AeolianErosionProcess.cs` | Bagnold 跃移输沙；无磨蚀/掏蚀/蘑菇机制 | v0.5 增加 Gillette 粉尘释放与沉降收支；磨蚀驱动雅丹/风蚀蘑菇列为缺口（v0.6） | 物理近似，`v4` |
| `GroundwaterProcess` / `AnalyticGroundwaterModel` | `Processes/Hydrology/` | 达西稳态有限差分/解析；入渗为经验比例 | v0.5 入渗改为 Green-Ampt 容量（吸力水头随细粒含量增大），与地表蓄满产流耦合迭代 | 物理模型，`v4` |
| `AnalyticAtmosphereModel` / `AnalyticClimateModel` / `AnalyticOceanCirculationModel` | `Processes/Atmosphere|Climate|Ocean/` | 解析辐射/地转风/Ekman 环流近似 | v0.5 加入地表能量平衡（短波/长波/感热/潜热）、反照率（海冰/积雪）、云量与降水效率、能量限制蒸发、粗糙度与地形风场 | 物理化，`v5`/`v3`；云微物理仍为参数化 |
| `KarstChemicalWeatheringProcess` | `Voxels/KarstChemicalWeatheringProcess.cs` | 溶蚀速率常数 + 裂隙噪声场 + 顶板梁弯曲临界厚度塌陷（物理） | v0.4 接入断层节理密度；v0.5 默认使用 `KarstPhysics`：土壤 CO₂、方解石平衡浓度、温度/流速/饱和度控制溶蚀 | 物理化，`v5`；次生沉积（石钟乳/石笋/石柱）列为缺口（v0.6） |
| `SoilProcess` / `SoilPhysics` | `Processes/Soil/SoilProcess.cs` | — | v0.5 新增：水分桶、化学风化强度、有机质稳态、盐分（风化/浓缩/淋洗/海盐） | 土壤雏形，`v2` |
| `SpeleothemProcess` / `SpeleothemPhysics` | `Processes/Caves/` | — | v0.6 新增：裂隙滴率、土壤 CO₂—洞穴脱气水化学、质量守恒沉积速率、石钟乳/石笋/石柱与滴点竞争 | 物理模型，`v1`；只在既有岩溶空腔中沉积 |
| `AeolianAbrasionProcess` / `AbrasionPhysics` | `Processes/Aeolian/` | — | v0.6 新增：高度衰减跃移通量、硬度/缺陷控制磨蚀、迎风面侧向掏蚀与硬层保护 | 物理模型，`v1` |
| `MeanderMigrationProcess` / `MeanderPhysics` | `Processes/Hydrology/` | — | v0.6 新增：弯道环流强化剪切、岸体抗冲性侧蚀、点坝沉积守恒；中心线模态增长给出波长与截弯牛轭湖 | 物理模型，`v1`；区域网格截弯检测简化 |
| `EnvironmentProcess` / `EnvironmentPhysics` | `Processes/Environment/`、`Environment/` | — | v0.7 新增：土壤质地/持水/理化/盐分与氮素收支、微气候/GDD/光照/风暴露/稳定性 | 环境场，`v1`；连续公式，无分类标签 |
| `NicheSimulator` / `VegetationWorld` | `Ecology/` | — | v0.8 新增：物种性状与适应度曲线、冠层遮阴、根系资源竞争、扩散、干扰更新与演替；群系由竞争涌现，无群系掩码。v0.9 新增：凋落物/可燃物积累与分解成土、确定性火灾扩散与火后更新、植被反馈性状与逐单元反馈量、环境场↔植被闭环耦合（`VegetationFeedbackCoupler`/`GetCoupledGrid`），默认关闭火灾且首轮耦合与未耦合一致 | 生态位模型，`ModelVersion=2`；非地形/体素过程，不改变地貌输出 |
| `SurfaceHydrologyProcess`（河道表示） | `Processes/Hydrology/` | 物理宽深在粗网格下亚体素导致河流不可见 | v0.7 修复：河道单元按物理宽深并以不小于一个模拟格宽/深的代表河槽刻蚀 | 物理 + 网格表示，`v14` |
| `VoxelDensityProcess` | `Voxels/VoxelDensityProcess.cs` | 地表细节噪声用于体素几何细节，不是地貌类型模板 | 保留（几何细节表示） | 保留，`v4` |
| `VoxelMaterialProcess` | `Voxels/VoxelMaterialProcess.cs` | 按坡度/温湿/沉积环境连续选择覆盖材料，无标签路由；部分覆盖规则经验 | 纳入新岩性（岩盐/石膏/有机质泥岩/冲积物/洪积物）；土壤物理化列为缺口（v0.5/v0.7）；非实体密度保留 `−32 m` 以内的真实负密度幅值 | 增强，`v13` |
| `IsostasyProcess` / `IsostasyPhysics` | `Processes/Geology/IsostasyProcess.cs`、`IsostasyPhysics.cs` | — | 新增：Airy 均衡 + 弹性薄板挠曲（FFT 双调和求解 + 恢复系数残差修正），与侵蚀/沉积/火山载荷双向耦合 | 新物理模型，`v3` |
| `DiagenesisPhysics` | `Processes/Geology/DiagenesisPhysics.cs` | — | 新增：埋藏温度、Lopatin 温度—时间指数、连续变质程度、蒸发岩沉淀潜势 | 新物理模型 |
| `RegionInitializationProcess` | `Processes/Geology/RegionInitializationProcess.cs` | — | 写入断层节理密度、埋藏温度、热成熟度 | 增强，`v3` |

## 2. v0.4 已完成的替换

1. **形态模板火山 → 岩浆房—喷发物理**：删除按类型套用锥体/盾状/破火山口公式的默认实现；新过程由熔融供给、岩浆压缩升压、围岩破裂、宾汉熔岩流、库仑摩擦碎屑流、Stokes 灰沉降与顶板塌陷演化出火山机构。
2. **经验曲流偏移**：从默认地表水文移除沿程正弦式河道偏移；旧行为仅在兼容管线保留。
3. **板块演化与热沉降**：板块速度、边界类型随地质时间变化；洋壳年龄驱动 `d = 2500 + 350√(age/Myr)` 热沉降；边界叠加多尺度扭曲与扰动，无直线边界伪影。
4. **均衡**：Airy + 岩石圈挠曲，剥蚀卸载回弹、沉积/火山加载沉降，并记录地壳根厚度。
5. **成岩变质与新岩性**：埋深—温度—时间连续演化；新增蒸发岩（岩盐、石膏）、含有机质泥岩、冲积物、洪积物；断层节理各向异性影响河流侵蚀与岩溶。

## 2.1 v0.5 已完成的物理化替换

1. **气候**：地表能量平衡求解地表温度、反照率（海冰/积雪）、云量与降水效率、能量限制潜在蒸发、地形加速与粗糙度风场。
2. **水文**：Green-Ampt 入渗与蓄满/超渗产流、临界剪应力 + Manning 河槽宽深、湖泊蒸发水位、可闭合陆面水量收支；分级泥沙（悬移/推移质 Shields 起动）与 Exner 守恒。
3. **地表过程**：无限边坡安全系数触发滑坡与沿程摩擦沉积（质量守恒）、CERC 沿岸输沙收支、Glen 冰流与冰川物质平衡守恒、Gillette 沙尘通量、土壤 CO₂/温度/流速/饱和度控制的岩溶化学。
4. **耦合闭环**：气候↔地形、水文↔侵蚀多轮迭代（轮次间刷新气候，参与过程分摊迭代时间）。
5. **土壤雏形**：水分、风化、有机质、盐分连续场。

## 3. 显式声明的未实现能力（后续版本）

| 能力 | 当前状态 | 计划版本 |
| --- | --- | --- |
| 云与降水微物理、海温—洋流—大气显式耦合 | 能量平衡 + 云量参数化 + 降水效率（已声明为参数化） | 后续迭代 |
| 浅水方程漫滩洪水、多粒径床沙分选、海岸沙嘴/潟湖形态演化、冰盖动力学 | 简化物理（洼地蓄水、双粒级、CERC 收支、Glen 冰流） | 后续迭代 |
| 细沟/冲沟、沙纹与沙丘、海蚀崖与海蚀柱、喀斯特石林等可扩展局地过程 | 框架支持（物理过程 + 体素/区域扩展点），尚未逐一实现 | 后续迭代 |
| 土壤完整理化与地表环境场、生态位植被 | 土壤雏形已提供水分/有机质/盐分/风化；完整环境场与生态位未实现 | v0.7 / v0.8 |

## 4. 回归保证

- v0.6 噪声优化（16 单位梯度 + 倍频旋转）改变全部输出并重标定默认视野原点，旧 v0.3 逐区块兼容快照回归已退役；`CreateLegacyV03()` 仅保留旧结构实现。
- 默认世界（种子 5）的统计与区块哈希记录于 `Snapshots/v0.6.json`（`GoldenSnapshotTests.FixedWorldMatchesGoldenStatisticsAndChunkHashes`）；关闭 `SpeleothemEnabled` / `AbrasionEnabled` 与移除对应过程的区块逐字节一致。
