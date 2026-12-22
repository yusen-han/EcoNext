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
7. 地形精度（体素尺寸）由调用方配置，支持 `0.25 m`、`0.5 m` 等细粒度与自定义值；不同精度下宏观地形与物理过程结果一致。
8. 支持调用方传入植物列表的生态位模拟：按环境因子适应度与资源竞争自然生成植被组成，不以离散群系掩码驱动地形或植被。
9. 地貌细节覆盖到分米级局地特征（洞穴石柱、雅丹与风蚀蘑菇、河曲等），全部由物理过程涌现，不使用形态模板、硬编码规则或掩码。
10. 植被群系（热带雨林、温带阔叶林、寒带苔原等）由物种竞争与环境筛选自然涌现，不按气候带或群系硬编码。

## 3. 硬性约束

- 保持独立类库，不引入平台 API 或 UI 框架。
- 不使用生物群系掩码或宏观地形标签掩码；Worley 噪声仅允许用于板块构造系统，不得直接用于驱动地形高度。
- 不以“山地”“盆地”“森林”等离散标签直接切换高度或生成规则。
- 海洋、大陆、山地、丘陵、盆地和高原由连续物理场共同形成。
- 未加载区域不能被当作平地、空气或零水流区域。
- 已输出区块在同一世界定义下保持不变；扩展只揭示新区域。
- 首版未实现的自然过程必须保留明确接口和能力状态，不能以空实现冒充已完成模拟。
- 生态位模拟的植物列表、适应度参数与生态单元分辨率由调用方提供；群系名、优势种等标签只能是只读派生结果，不得反向作为地形或植被的生成规则；物种定义不得包含“所属群系/气候带”字段。
- 禁止形态模板、硬编码地貌生成规则、掩码与“已知地貌反推地形”；所有地貌（含洞穴石钟乳/石笋/石柱、雅丹与风蚀蘑菇、河曲等分米级特征）必须由守恒律、动力学、热力学与化学平衡演化涌现；过程参数只能是物理量、材料属性、初始/边界条件，不得以目标形态参数驱动。
- 精度覆盖：区块物理尺寸恒为 `64 m × 64 m × 64 m`；调用方按世界统一指定体素尺寸（如 `0.25 m`、`0.5 m`，可到 `0.05 m`），未压缩时每区块采样数为 `N³`（`N = 64 / 体素尺寸`，0.5 m→`128³`，0.25 m→`256³`）。所有区块生成时都按调用方精度完整计算 `N³` 个采样，准备输出时按内容丰富度对**整个区块**统一减少采样数（有损压缩：纯空气/纯水/单一材料块存 1 个样本，低丰富度块整块减采样，高丰富度块保持 `N³`），每个区块只用一种输出采样数；压缩不反向影响模拟结果且误差可控。
- 范围之外：不做硬盘持久化存储（存储接口仅提供内存实现，持久化由调用端负责）；不做季节与短期天气更替（由调用端场景决定，库内只做稳态气候与长期地质演化）。
- 地质时间 `WorldSettings.GeologicalTimeYears` 仅作为各过程推演次数与强度（侵蚀、溶蚀、风积、火山生长等）的参考，不用于切换地貌类型或阶段；地貌由过程物理自然涌现。

## 4. 当前实现范围

### 4.1 宏观地形与地质

- 使用带种子坐标平移的分形 Simplex 噪声（2D/3D）、多尺度域扭曲和连续山脊函数；大陆场 4 倍频（130 km），构造带 5 倍频，山脊 6 倍频，并叠加丘陵/山间起伏/细部/冲沟/中尺度切割（~850 m）五个层次，近海平面抑制起伏以保持海岸线连续。
- 板块构造 `PlateTectonicsModel` v2 实现 `ITectonicModel` 与 `ITectonicProcess`（默认启用）：以带多尺度域扭曲与边界扰动的 Worley 细胞（约 200 km）划分岩石圈板块，按约定 Worley 噪声仅用于板块系统；由相邻板块速度差与边界法线判定会聚、张裂、转换边界，输出板块 ID、地壳性质与厚度、抬升/沉降速率、火山活动（俯冲弧、张裂脊、地幔柱热点）与地震活动。启用 `TectonicEvolutionEnabled` 时板块随地质时间平移（物质点回溯）并按欧拉角速度旋转，边界类型随时间改变；洋壳年龄由距扩张脊距离与半扩张速率估算，热沉降按半空间冷却模型 `d = 2500 + 350√(age/Myr)` 给出并加深洋盆。`TerrainWorld.SampleTectonics` 可供外部读取。
- 以连续分形场与地壳厚度、海陆地壳比例、构造抬升、沉降、侵蚀基准面、起伏潜力和沉积供给构建宏观地形（初始/边界条件，不是形态模板）。板块构造仅作为地下应力、火山活动与造山运动的数据指导：其抬升/沉降权重经噪声平滑混合后放大或抑制既有连续地形的造山与沉降强度，不直接决定陆洋格局、海岸线或高度边界。
- 陆地连续性：大陆噪声采用较少的倍频与更大的特征尺度，造山仅在大陆度足够高的区域生效；靠近海平面的高频细节被平滑压制，避免海陆边界碎裂成大量细小岛屿。
- 地下水稳态 Darcy 求解（有限差分、调和平均传导率）。
- 岩浆房—喷发过程 `MagmaEruptionProcess`（`terrain.volcanic.eruption` v1）：由构造火山活动与簇状场给出连续熔融供给，在供给局部极大处形成岩浆房并按汇水面积补给；岩浆压缩升压达到围岩抗拉强度（10 MPa）时破裂喷发，喷出至残余压力，事件按发生时间排序执行。产物按硅含量与挥发分连续分配为熔岩流（宾汉屈服应力决定厚度与流动半径，沿坡铺展）、火山碎屑密度流（库仑摩擦角 32° 停止）与火山灰（Stokes 沉降 + 风漂移）；喷出体积超过岩浆房体积 5% 时顶板失稳塌陷形成破火山口。火山锥、盾状体、火山口与破火山口均由堆积、塌陷与后续侵蚀自然形成，不使用形态模板。记录岩浆供给/喷发/储存/堆积/输出与塌陷体积收支。旧版形态模板 `VolcanicProcess` 仅保留于兼容管线。
- 连续岩性分型 `LayeredGeologyModel` v4：由降水/蒸发、海陆位置、气温、火山活动、构造抬升、埋深与沉积供给等物理条件平滑加权出花岗岩、玄武岩、安山岩、凝灰岩、砂岩、石灰岩、页岩、大理岩、片麻岩、岩盐、石膏、含有机质泥岩、冲积物、洪积物 14 种岩性的连续占比（`GeologySample.LithologyMix`），不产生离散硬边界；同一位置可同时存在多种岩性，硬度、溶解度、安息角、粒径与渗透性按占比加权；体素按占比与空间连贯的岩相噪声选取岩性。`DiagenesisEnabled` 时埋藏温度（地表温度 + 地温梯度×深度）、Lopatin 温度—时间指数与连续变质程度驱动成岩变质演化，并析出蒸发岩、含有机质泥岩、冲积物、洪积物；`FractureAnisotropyEnabled` 时输出断层节理密度，增强河流侵蚀与岩溶。
- 均衡 `IsostasyProcess`（`terrain.geology.isostasy` v1）：在区域地表演化后按地表载荷变化求解 Airy 均衡与岩石圈弹性薄板挠曲 `D∇⁴w + (ρm − ρinfill)g·w = q`（FFT 双调和求解 + 恢复系数残差修正；挠曲特征长度不小于区域尺度时退化为局部 Airy），剥蚀卸载回弹、沉积/火山加载沉降，记录地壳根厚度与均衡调整量，与侵蚀/沉积双向耦合。
- 海陆及各类地貌由连续场和侵蚀演化涌现，不输出驱动地形的生物群系标签，也不使用地貌枚举或判断路由；地貌差异由水流、下渗、风蚀、重力滑塌等物理过程作用于不同岩性而自然体现。

### 4.2 气候与大气

`AnalyticAtmosphereModel` 实现 `IAtmosphereModel`（默认启用）：

- 纬向辐射平衡给出海平面温度与标准大气压高公式 `P = P0(1 - Lh/T0)^(gM/(RL))` 给出气压，叠加三圈环流气压带。
- 近地面风由气压梯度力—科氏力地转平衡求得，并经 Ekman 摩擦衰减与偏向低压；输出气温、气压、相对湿度与风矢量。
- 湿度由 Clausius-Clapeyron 饱和水汽压与上升/下沉带、海洋性、迎风坡抬升共同确定；`TerrainWorld.SampleAtmosphere` 可供外部读取。

`AnalyticClimateModel` 消费大气与洋流采样：

- 由大气模型提供气温、气压、湿度与风速，叠加海表温度距平的海洋性调节。
- 降水由饱和比湿与风速构成的水汽供给、迎风坡抬升与雨影（约 3 km 上风距离）计算；潜在蒸发用 Hargreaves 公式（天文辐射按纬度估算），融雪用度日模型。
- 输出降水、蒸发、相对湿度、积雪与融雪；蒸发作为潜在蒸发量写入区域网格参与产流计算。
- 能力标志开启海洋耦合，仍关闭季节与天气。

### 4.3 侵蚀、沉积与水文

- 水力侵蚀与泥沙输运 `FluvialErosionProcess`：优先队列填洼后，以多流向（MFD，按坡度^1.1 分配）计算汇流面积，D8 负责泥沙输移路径；河流功率侵蚀 `E = K·A^m·S^n`（K 随岩性硬度降低，并按断层节理密度提高抗蚀性降低幅度 `×(1 + 0.6·fracture)`），输沙能力 `Qc = Kc·A^m·S^n` 控制淤积（Exner 质量守恒），细沙按悬浮比例输出；时间步由地质时间与迭代次数决定。
- 记录侵蚀、沉积、输出、悬移和边界修正的质量收支。
- 重力滑塌 `MassWastingProcess`：线性坡面扩散 `∂h/∂t = D∇²h`（D 随硬度与渗透性变化，显式 Courant 限制）与临界坡角滑塌联合演化。
- 海岸过程 `CoastalErosionProcess`：由风场与风区长度用 SMB 风浪公式求有效波高与周期，深水波功率 `P = ρg²H_s²T/(64π)` 经岸线暴露度修正作用于海崖，后退速率由岩石破碎能密度与硬度、崖高决定；波基面以上按波能冲刷或沉积并分选粒径。
- 冰川过程 `GlacialErosionProcess`：度日模型计算积累/消融；冰流采用 Glen 流变定律（n=3）深度平均流速 `u = (2A/(n+2))(ρg)^n H^(n+1) S^n` 沿最陡表面坡向输运（入海崩解）；磨蚀量与滑动速度成正比，冰缘与消融区沉积冰碛。
- 风成过程 `AeolianErosionProcess`：Bagnold 跃移理论计算临界摩擦速度 `u*t = A√((ρs-ρa)/ρa·g·d)`、摩擦速度 `u* = √Cd·U` 与输沙率 `Q = C(ρa/g)u*³(1-(u*t/u*)²)`，沿风向输运并在风速降低处沉积，风选粒径并记录风积厚度。
- 地下水 `GroundwaterProcess` 与 `AnalyticGroundwaterModel`：按降水/蒸发、渗透性与冻结条件计算入渗；以达西稳态方程 `∇·(T∇h) + R = 0`（T = K·饱和厚度，K 由渗透性对数映射 10⁻⁸..10⁻² m/s）求解地下水位，输出达西比流量；地表水文扣除入渗并以基流回归河道。
- 地表水文 `SurfaceHydrologyProcess`：优先队列填洼后按 D8 最陡下降累积流量，邻区入流注入边界最低洼的出口格；河道横断面随流量渐宽渐深，源头以干谷过渡到有水河段；初始流量取地表有效径流 `max(0, 降水 - 0.55 × 潜在蒸发)` 扣除地下水入渗后加上基流回归与冰川融水，干旱区径流为零；累计流量超过阈值（`7×10⁵ m³/yr`）才形成河道，按流量确定河宽（1–4.5 体素）与河深，下切河谷并写入水面，使河流以淡水体素呈现；湖泊需自然水深超过阈值且存在有效径流，浅海保证至少一个体素水深，干洼地保持干地。默认不再使用沿程正弦式曲流经验偏移（旧行为仅兼容管线启用）；v0.5 物理化实现（Green-Ampt 入渗、临界剪应力/Manning 河槽、湖泊蒸发与水量收支）见 4.3.2。
- 粗尺度排水模型为模拟区提供有符号的共享水位、水流和沉积通量。
- 化学溶蚀 `KarstChemicalWeatheringProcess`：按灰岩溶蚀速率常数、可溶性、入渗补给与潜流带分布计算累计溶蚀深度，沿三维裂隙网络（叠加断层节理密度）扩展溶洞；顶板厚度小于梁弯曲临界厚度 `t_crit = ρga²/σ_t` 时塌陷并被角砾回填，因此洞穴随地质时间自然经历形成、成熟与塌陷消失。
- 土壤形成：体素材料过程按 Heimsath 稳态成土厚度函数 `h = (1/k)·ln(1 + k·P0/(ρs·E))` 计算土层厚度，成土速率随湿度与渗透性增大、随侵蚀速率与坡度减小。

### 4.3.1 洋流

`AnalyticOceanCirculationModel` 实现 `IOceanCirculationModel`：

- 风应力 `τ = ρa·Cd·|U|·U` 驱动 Ekman 表层流 `u = τ/(ρw·f·D)`（北半球右偏 45°、南半球左偏），叠加纬向风生环流带与中尺度涡旋。
- 热盐密度流由温度与盐度密度异常 `ρ' = ρ0(-αT' + βS')` 驱动；输出海表温度（含向极暖流增温、向赤道寒流降温）与盐度。
- 默认管线启用，并向气候模型与海岸过程提供采样；`TerrainWorld.SampleOceanCurrent` 可供外部读取。

### 4.3.2 物理化气候、水文与地表过程（v0.5）

- 地表能量平衡 `EnergyBalancePhysics`（`AnalyticClimateModel` v5、`AnalyticAtmosphereModel` v3）：纬度年平均太阳短波辐射 `S0/4·(1 − 0.48·P2(sinφ))`；反照率由海面/陆面、积雪与海冰覆盖连续给出；云量由相对湿度、地形抬升与海洋性连续确定；地表温度由 `(1−α)S + L↓ − εσTs⁴ − H − LE = 0`（整体空气动力学显热/潜热、Clausius-Clapeyron 饱和比湿）二分求解；净辐射限制潜在蒸发（`W/m² × 12.87 → mm/yr`）；云量提高降水效率，温度驱动对流增强；`ClimateSample` 输出反照率、地表温度、云量、海冰与净辐射。风场叠加地形加速因子与粗糙度长度（海面/冰雪/植被），输出摩擦速度与风速。
- 物理化水文（`HydrologyPhysics`、`PhysicalSurfaceHydrology`，`SurfaceHydrologyProcess` v10、`GroundwaterProcess` v4）：Green-Ampt 累积入渗隐式方程 `F = Ks·t + ψ·Δθ·ln(1 + F/(ψ·Δθ))`（牛顿迭代）计算入渗补给；超渗产流与蓄满产流（地下水位接近地表时不再入渗）；河槽水深由临界起动剪应力 `τc = 5 + 50·hardness`（Pa）给出 `d = τc/(ρgS)`，河宽由 Manning 宽断面关系 `w = Q·n/(d^(5/3)·S^(1/2))` 给出，仅在核心区刻蚀；湖泊按 `Δh = (Q_in − E·A)/A` 演化水位并计入蒸发；输出可闭合的陆面水量收支（降水+融雪+边界入流 = 蒸散发+净入渗+出流+蓄水变化）。
- 分级泥沙输运（`PhysicalFluvialErosion`，`FluvialErosionProcess` v8）：按当地产流与汇流面积估算流量，由 Manning 正常水深求边界剪应力 `τ = ρg·d·S`，与 Shields 临界剪应力 `τc = 0.047·(ρs−ρw)·g·d_i` 比较得到细粒（悬移，0.5 mm）与粗粒（推移质，20 mm）的起动与输沙能力；侵蚀按床沙组成分配，淤积按各类来沙超出能力计算，保持 Exner 质量守恒并分类输出。
- 边坡力学与重力地貌（`SlopeStabilityPhysics`、`PhysicalMassWasting`，`MassWastingProcess` v5）：无限边坡安全系数 `FS = [c′ + (γz·cos²β − u)·tanφ]/(γz·sinβ·cosβ)`，黏聚力由硬度给出、φ 为安息角、孔隙水压力由地下水位高出滑面水头给出；FS<1 时失稳，失稳体积沿最陡下降路径搬运至坡度小于残余摩擦（0.6φ）并沉积为松散堆积；坡面蠕移扩散系数随冻融循环与土壤含水率增大。
- 海岸物理（`CoastalPhysics`、`PhysicalCoastalErosion`，`CoastalErosionProcess` v5）：SMB 风浪、CERC 沿岸输沙率 `Q = K·P_ls/((ρs−ρw)g(1−p))`，`P_ls = E·Cg·sinα·cosα`；沿岸输沙通量梯度驱动侵蚀（发散）与沉积（收敛），记录侵蚀/沉积/输出体积收支。
- 冰川物理（`GlacialPhysics`、`PhysicalGlacier`，`GlacialErosionProcess` v4）：Glen 流变冰流 `u = (2A/(n+2))(ρg)^n H^(n+1) S^n`、度日物质平衡与平衡线高度 `ELA = (T_sea − T_melt)/Γ`；逐年累计积累/消融、入海崩解，严格满足 `积累 − 消融 − 崩解 = 期末冰体积`。
- 风成物理（`AeolianPhysics`，`AeolianErosionProcess` v4）：Bagnold 临界摩擦速度与跃移输沙率、Gillette 粉尘释放通量 `F = α·Q·细粒含量`，记录沙尘释放与沉降量。
- 岩溶化学（`KarstPhysics`，`KarstChemicalWeatheringProcess` v5）：土壤 CO₂ 分压随温湿增大，方解石平衡浓度 `Ceq = (K1·Kc·KH·Pco2/(4·K2))^(1/3)`（随 CO₂ 立方根增大、随温度升高降低），溶蚀速率由温度、CO₂、流速强化与饱和度 `(1−Ω)` 共同控制。
- 土壤雏形（`SoilPhysics`、`SoilProcess`）：土壤水分桶模型、化学风化强度、有机质稳态平衡（生产力/温度依赖分解）、盐分（风化盐基、蒸发浓缩、降水淋洗、海盐沉降）；`RegionSample` 新增 `SoilMoisture`、`SoilOrganicMatterKgPerSquareMeter`、`SoilSalinityDecisiemensPerMeter`、`WeatheringIndex`。
- 耦合闭环：`CoupledIterations`（默认 2，可配 1–5）在区域求解中对参与过程（河流侵蚀、重力地貌、地下水、地表水文、均衡）按轮次分摊迭代时间并重复执行，轮次间按演化后高程重采样区域气候（气温直减、地形抬升降水、蒸发），保持确定性与守恒；`RegionGrid` 记录滑坡、海岸、冰川、沙尘与水量收支诊断标量。

### 4.4 三维体素与材料

- 区块物理尺寸固定为 `64 m × 64 m × 64 m`；世界统一 `VoxelSizeMeters`，每轴完整生成 `N = round(64 / 体素尺寸)` 个采样，实际间距为 `64 / N`。
- 核心与 halo 先按原始精度完整计算；输出时按整块内容和误差容限选择单样本常量、统一减采样或全精度表示。
- `ChunkRepresentation` 提供压缩数据、输出采样数、内容指纹与误差统计；`Core`、存储读取与 `GetCell` 可惰性上采样到原始精度。
- 默认体素过程支持逐采样执行，纯内容块无需长期保留完整中间数组；包含自定义完整存储过程时仍执行全部原始采样。
- halo 是核心区外的重叠采样层，用于跨区块等值面提取和边界一致性检查。
- 密度正值表示实体，负值表示空气或水，零值表示地形界面。
- 核心区与存储区均采用 X 最快、Y 其次、Z 最后的连续布局。
- 地下按地层逐体素赋岩性，地表按坡度、温湿度和沉积环境赋覆盖材料。
- 内置空气、花岗岩、玄武岩、安山岩、凝灰岩、砂岩、石灰岩、页岩、大理岩、片麻岩、岩盐、石膏、含有机质泥岩、冲积物、洪积物、次生方解石、土壤、沙、砾石、雪、冰、淡水、咸水、黏土和草皮 25 种材料。
- 水体与水下固体河床分别表达。

### 4.4.1 分米级局地地貌与噪声优化（v0.6）

- **噪声优化**：2D/3D Simplex 使用 16 个单位梯度表并按 hash 低 4 位均匀选取；Fbm2/Fbm3/Ridged2 每个倍频按固定角度旋转（2D 0.5 rad，3D 0.6/0.4 rad）打破轴向对齐，消除地表网格/棋盘伪影；新增公开噪声入口 `TerrainNoise`；重标定默认视野原点偏移使默认种子保持海岸、山地与河网。
- **洞穴次生沉积** `SpeleothemPhysics` / `SpeleothemProcess`（`terrain.voxel.speleothem` v1，默认启用，依赖 `terrain.voxel.karst`）：仅在既有岩溶空腔（空气或充水）中运行；由列剖面确定洞顶/洞底，裂隙开度与上覆水头给出滴率 `Q = P·recharge·aperture·head`（L/yr），邻列洞顶形态控制汇聚与滴点竞争；渗流水钙浓度由土壤 CO₂ 平衡给出，进入洞穴后按洞穴 CO₂ 分压（2 倍大气）脱气形成过饱和 `ΔC`；沉积速率 `R = Q·ΔC·M/ρ·脱气强化` 换算为轴向生长长度，石钟乳向下、石笋向上（0.8 倍），相遇形成石柱，柱径由体积守恒 `r = √(V/(πH))` 给出；新增材料 `Calcite`（ID 24）。
- **风蚀磨蚀** `AbrasionPhysics` / `AeolianAbrasionProcess`（`terrain.voxel.abrasion` v1，默认启用）：跃移通量随高度指数衰减 `q(h)=q0·exp(−h/0.35m)`；磨蚀速率 `∝ q(h)·(1−hardness)²·(0.5+defect)`；在干旱区沿迎风面侧向磨蚀，仅对距迎风面不超过磨蚀深度的实体生效，上覆硬层保护、下伏软层优先掏蚀形成风蚀蘑菇/雅丹状差异侵蚀；不含形状模板。
- **河曲迁移** `MeanderPhysics` / `MeanderMigrationProcess`（`terrain.hydrology.meander` v1，默认启用，依赖 `terrain.hydrology.surface`）：弯道外岸剪切应力 `τ = ρg·d·S·(1+2W/R)`，超过临界剪应力部分按河岸抗冲性给出侧蚀速率；区域网格上外岸侵蚀后退、内岸点坝沉积且沉积体积不超过侵蚀体积，边缘平滑衰减避免区域接缝；中心线模拟器以精确模态增长算子 `σ(k)=A·k²−B·k⁴` 得到最快增长波长 `λ*≈10.9·W`，颈部间距小于 1.2W 时截弯取直形成牛轭湖。
- 新增开关 `SpeleothemEnabled`、`AbrasionEnabled`、`MeanderMigrationEnabled`（默认开启）；关闭后对应过程不产生任何残留形态；`RegionGrid` 新增 `MeanderErodedCubicMeters`、`MeanderDepositedCubicMeters`、`MeanderCutoffCount`。
- 地表草皮材料不再由体素过程拼贴（`GrassSod` 保留在调色板中但默认不放置），地表植被由 v0.8 生态位模拟作为独立场输出。

### 4.4.2 土壤与地表环境场（v0.7）

- 命名空间 `EcoNext.Environment`：`EnvironmentPhysics` 提供全部连续环境因子公式（土壤质地三相比、容重/孔隙度、凋萎点—田间持水量—饱和含水率、pH、CEC、全氮、有效磷钾、土壤厚度、排水指数、盐分收支与电导率、氮素收支、近地表温度、GDD、无霜期、极端最低温、坡向光照 + 地形遮蔽、风暴露、地表稳定性）；`EnvironmentSample` 为统一因子向量；`EcoCellGrid` 为与体素精度解耦的生态单元网格（`WorldSettings.EcoCellSizeMeters` 默认 4 m，≥1 m）。
- `EnvironmentProcess`（`terrain.environment.fields` v1，依赖 `terrain.soil.genesis`，参与耦合闭环）在区域网格上计算：土壤质地/容重/持水特征/厚度/pH/CEC/氮磷钾；盐分收支（海盐沉降、风化盐基、毛细上升、降水淋洗）与电导率；微气候（近地表温度、GDD、无霜期、极端低温、坡向光照与地形遮蔽、风暴露）；坡度稳定性与排水指数；写入 25 个区域字段与盐分收支速率。
- `TerrainWorld.SampleEnvironment(worldX, worldY)` 连续查询；`SampleEnvironmentCell(cellX, cellY)` 按生态单元中心查询。
- 盐分/氮素收支满足 `蓄量变化 = 输入 − 输出`；所有因子连续、确定、无 NaN、不依赖植被；与体素精度解耦（0.5 m 与 4 m 世界环境场一致）。
- Viewer 新增 8 个环境图层：近地表气温、GDD、地表光照、风暴露度、土壤含水量、土壤 pH、土壤质地、土壤盐分；概览以解析气候近似，精细瓦片由 `SampleEnvironment` 提供。

### 4.4.3 核心算法 SIMD 优化（v0.7.1）

- 批量噪声 `TerrainNoise.*Batch`（2D AVX2 哈希 + 梯度 gather，逐位一致）；批量正常水深 `HydrologyPhysics.NormalDepthMetersBatch`（四路并行二分 + 向量 Halley 立方根）；`IsostasyPhysics` FFT/频域/残差/Airy 向量化；`PhysicalSurfaceHydrology` 产流 8 路向量化；`PhysicalMassWasting`/`PhysicalFluvialErosion` 数组累加与回写向量化/块拷贝。
- 非 AVX2 平台自动回退跨平台 `Vector<T>` 或标量路径；`SimdTests` 校验批量与标量一致性，黄金快照不变。

### 4.4.4 生态位模拟与植被（v0.8）

- 命名空间 `EcoNext.Ecology`：`PlantSpecies`（稳定 ID、名称、功能型与寿命/高度/冠幅/成熟生物量/LAI/比叶面积/根系深度/生长速率/繁殖力/扩散距离/耐阴/耐火/耐干扰性状；无群系/气候带字段）与 `PlantSpeciesBuilder`；`SpeciesFitnessProfile` 覆盖温度、GDD、极端最低温、降水、土壤水分、地下水埋深、光照、土壤厚度/质地/氮磷钾/pH/盐分、坡度、地表稳定性、风暴露；`IFitnessFunction` 与 `FitnessCurve`（线性/高斯、`Unconstrained`、自定义函数）。
- `EcologySettings`：生态时间/时间步、冠层消光系数、限制因子最小律或加权几何平均、因子权重、竞争强度、干扰强度、背景种子雨、定殖系数、碳占比。
- `NicheSimulator`（`ModelVersion = 1`）：静态适应度预计算；每步计算冠层 LAI/株高与 Beer–Lambert 遮阴、按根系深度重叠的水分/养分竞争、扩散限制种子雨、空间占位与竞争排斥、生长/定殖/死亡、坡面失稳/风/洪水/冰川/火灾干扰；显式并行按单元独立更新（结果确定）。
- 输出 `VegetationGrid` / `VegetationSample`：逐物种覆盖度、生物量、株数密度，单元总覆盖度、LAI、冠层高度、地上生物量与碳、物种丰富度、优势物种、功能型占比、干扰率；记录累计生产/损失，满足 `Δ生物量 = 生产 − 损失` 且 `碳 = 生物量 × 碳占比`；不输出群系掩码。
- `VegetationWorld` 与 `TerrainWorld.SetVegetation` / `SampleVegetation` / `SampleVegetationCell`：按模拟区缓存，模拟网格为固定物理模拟间距（与体素精度解耦），缓存键含模型版本、物种列表与配置指纹；`ClearVolatileCaches` 清空植被缓存；修改物种列表、性状或配置使指纹失效。
- `ExampleSpeciesPool` 提供仅含通用性状的示例物种池；Viewer/Headless 新增植被覆盖度、LAI、优势物种、物种丰富度、乔木生物量占比 5 个图层并默认加载示例物种池。

### 4.5 流式生成与缓存

- 固定世界坐标的模拟区与输出区块分离；同一模拟区只计算一次。
- 侵蚀位移在模拟区边缘连续归零，相邻区域共享同一基准。
- 单块生成、批量异步流和后续局部扩展共用同一世界会话。
- 并发请求合并相同依赖，输出顺序为完成顺序。
- 缓存键包含世界种子、参数指纹、过程 ID/版本和全局坐标；区块另提供含输出采样数与内容哈希的缓存指纹。
- 默认内存区块存储按压缩表示字节数执行 LRU 淘汰，淘汰后重算结果一致。
- 提供内存区块/边界状态存储及可替换的持久化接口。
- 支持取消和可重建缓存清理。

### 4.6 图形化测试工具

- `EcoNext.Viewer` 为独立的 WinForms 可执行项目，不向类库引入任何 UI 依赖；查看器保留 WinForms 宿主与交互，地图/剖面使用 Silk.NET Direct2D + DirectWrite，3D 视图使用 Silk.NET Direct3D 11 交换链渲染。
- 采用正上方垂直正交投影：每个体素列取最上层非空气体素决定材料颜色，地表水按水深渐变着色，陆地区域按真实世界坡度叠加西北光源晕渲；地表材料与高程瓦片以 4× 超采样逐子像素渲染（连续双线性高程法线、平滑水深渐变），缩放后仍保持细腻。
- 支持滚轮以鼠标位置为锚点缩放（0.0625–64 px/体素）、左键拖动平移、种子切换与视图重置；视口内区块按需异步生成并缓存。
- 缩放低于 0.5 px/体素时切换为宏观概览：以区块列为单元直接采样解析模型（宏观地形、气候、大气、洋流）着色，可查看数百公里范围；放大后自动切回精细瓦片。
- 3D 透视视图：调用 `TerrainWorld.GenerateMeshAsync`（Marching Cubes，区块原生精度 + halo 无缝）生成当前视野中心附近网格，由 Direct3D 11 硬件渲染（深度缓冲、双面绘制、光照着色、距离雾、线框模式便于洞穴内部调试）；左键拖动平移相机目标，右键拖动旋转视角，滚轮缩放视距。
- 工具栏可切换 16 个调试图层：地表材料、高程、水深、河网流量、降水、气温、潜在蒸发、气压、相对湿度、近地面风、洋流、板块构造、火山活动、地下密度、输出采样数、压缩误差；支持世界统一精度设置。
- 第二行滑块：地表材料图层支持“从截面向下扫描”（截面高度滑块，显示该高度以下最上层非空气体素，用于观察地下岩层）；地下密度图层可设置统计高度区间（如 `-200~100 m`），以该列区间内非空气、非水固体体素占比着色。
- 状态栏显示光标处采样坐标、世界坐标、当前图层数值（材料、高程、水深、气温、气压、湿度、风速/风向、洋流流速/流向、水温盐度等）及加载进度。
- `EcoNext.Headless` 为无窗口截图工具：支持 `--voxelSize` 与压缩诊断图层；`--bench` 输出五档精度的生成、压缩、解压、内存和流式吞吐基线。

### 4.7 测试与工程基线

- `EcoNext.Tests` 使用 MSTest 覆盖一致性、接缝、输出有效性、边界通量、质量收支、缓存、取消、自定义过程和管线校验。
- 默认世界黄金快照记录陆地与河网统计、峰高、材料计数及正负坐标区块哈希（`Snapshots/v0.8.json`）；v0.3 逐区块兼容快照已退役（`CreateLegacyV03()` 保留）。
- v0.8 生态位测试：示例物种池沿温度—水分梯度涌现雨林/落叶林/针叶林/苔原/干旱稀疏植被结构；更换物种池或性状改变分布；空列表裸地；生物量/碳/生产收支守恒；确定性；植被缓存失效与 0.5 m vs 4 m 精度一致；适应度曲线与校验。
- v0.7.1 SIMD 测试：批量噪声与标量逐位一致（含大坐标回退与尾部）、批量正常水深误差 < 1e-9、退化输入与长度校验。\n- v0.7 环境场测试：土壤理化单调性、盐分与氮素收支守恒、微气候/光照/风/稳定性响应、环境场有限性与 0.5 m vs 4 m 精度一致性、生态单元网格查询。
- v0.6 局地地貌测试：噪声范围与各向同性、石钟乳/石笋/石柱随滴率/CO₂/时间/竞争单调、硬帽软基掏蚀与蘑菇悬挑单调、河曲波长/迁移随流量与岸体抗冲性变化及截弯、关闭对应过程无残留、洞穴方解石沉积与确定性、河曲质量收支。
- v0.5 物理基准测试：能量平衡温度/反照率单调性、Green-Ampt Philip 标度、Manning 标度、区域水量收支闭合、Exner 守恒、边坡稳定与滑坡质量守恒、CERC 沿岸输沙与收支、Glen 标度与冰量守恒、沙尘收支、岩溶化学单调性、土壤理化、河流纵剖面凹形与 Hack 定律趋势。
- v0.4 物理真实性测试：默认管线无形态模板、Airy/挠曲载荷守恒与加载沉降/卸载回弹、板块演化与无直线边界、洋壳热沉降标度、成岩变质单调性与新岩性、岩浆物理单调性、喷发质量守恒与时间步收敛、4 m 与 0.5 m 新场一致。
- 核心库生成完整公共 API XML 文档，包含 `0.4.0` 版本与包元数据；GitHub Actions 在 Windows/.NET 11 上执行构建和测试。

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
- `SampleMacroTerrain`、`SampleTectonics`、`SampleClimate`、`SampleAtmosphere`、`SampleOceanCurrent`：按世界坐标直接采样宏观地形、板块构造、气候、大气与洋流，用于调试与外部可视化。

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
- 地质：`ITectonicProcess`、`ITectonicModel`、`IVolcanicProcess`、`IIsostasyProcess`。
- 地貌过程：`IFluvialErosionProcess`、`IMassWastingProcess`、`IGlacialProcess`、`ICoastalProcess`、`IAeolianProcess`、`IChemicalWeatheringProcess`。
- 水文与沉积：`ISurfaceHydrologyModel`、`IGroundwaterModel`、`ISedimentTransportProcess`、`ISoilFormationProcess`。
- 数据存储：`IChunkStore`、`IWorldStateStore`。

`TerrainPipeline.Contracts` 报告各契约是否具有已注册实现。默认管线已启用板块构造、解析式大气环流、洋流模型、地下水模型、岩浆喷发过程、均衡过程、海岸过程、冰川过程与风成过程，所有已定义契约均有默认实现。过程能力标记 `UsesMorphologyTemplate` 在默认管线中均为 false，`UnimplementedScope` 显式声明尚未物理化的能力缺口（详见 `docs/PROCESS_AUTHENTICITY.md`）。

## 8. 默认配置

- 种子：`5`。
- 地质时间：`1,000,000` 年（`WorldSettings.GeologicalTimeYears`，仅调节推演次数与过程强度）。
- 区块物理尺寸：`64 m` 立方；默认体素尺寸 `16 m`，完整生成 `4³` 核心采样，原始精度 halo：`1`。
- 模拟区：物理边长 `4096 m`，模拟间距 `16 m`，区域 halo：`384 m`。
- 压缩密度误差容限：`0.25 m`；默认压缩缓存上限：`1 GB`。
- 垂直范围：`-2048..4096 m`，共 96 个垂直区块。
- 海平面：`0 m`。
- 水力侵蚀迭代：`12`，重力滑塌迭代：`4`。
- v0.4 能力开关默认全部开启；`IsostasyElasticThicknessMeters = 20000`、地壳/地幔密度 `2700/3300 kg/m³`、地温梯度 `0.025 K/m`、`TimeStepYears = 0`（自动）。
- v0.5 能力开关默认全部开启：`PhysicalClimateEnabled`、`PhysicalHydrologyEnabled`、`PhysicalSurfaceProcessesEnabled`、`SoilGenesisEnabled`；`CoupledIterations = 2`（1–5）。
- v0.6 能力开关默认开启：`SpeleothemEnabled`、`AbrasionEnabled`、`MeanderMigrationEnabled`。
- `EcoCellSizeMeters = 4`（生态单元网格，1–4096 m）。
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
- 16/8/4/2/1/0.5/0.25 m 与自定义精度的区块物理尺寸恒为 64 m；0.5 m 为 128³、0.25 m 为 256³ 完整生成。
- 4 m 与 0.5 m 世界的共享物理采样一致；常量块精确重建，降采样块密度误差在容限内且材料无不一致。
- 默认逐采样管线与完整存储管线逐体素一致，LRU 淘汰后重算一致。

### 地理与数据有效性

- 高度、密度、流量等输出无 NaN 或无穷值。
- 材料 ID 全部存在，水面不低于对应地表。
- 共享边的水流与沉积通量大小相等、方向相反。
- 侵蚀沉积收支处于数值容差内。
- 默认区块包含地形界面两侧的实体与非实体体素。
- 自定义过程可注册执行，缺失依赖和循环依赖能被明确拒绝。
- 默认管线不含形态模板；关闭全部 v0.4 能力并使用兼容管线时输出与 v0.3 一致。
- 均衡满足载荷守恒与加载沉降/卸载回弹；喷发过程满足岩浆质量守恒与时间步收敛；洋壳热沉降随年龄平方根单调；成岩变质随埋深/温度/时间单调。
- 水量与泥沙质量守恒；Green-Ampt、Manning、Glen、CERC、Shields 等解析解/标度律校验通过；河流纵剖面凹形与 Hack 定律趋势；滑坡与冰川冰量守恒；4 m 与 0.5 m 精度下宏观一致；无新增形态模板。
- 洞穴石钟乳/石笋/石柱、风蚀掏蚀/蘑菇、河曲波长/迁移/截弯统计量随物理参数单调变化；关闭对应过程无残留形态；顺序/并行/清缓存一致。
- 生态位模拟：通用性状物种池沿气候—水分梯度涌现热带雨林/温带落叶林/寒带针叶林/苔原/干旱稀疏植被结构；更换物种池或性状改变分布而非固定映射；空列表无植被；生物量/碳/生产收支守恒；同输入确定性；缓存键随物种/配置变化失效；0.5 m 与 4 m 精度下植被宏观一致。

## 10. 后续演进方向

- 完全物理的地貌模拟：已替换形态模板火山与经验曲流偏移，加入板块演化、热沉降、Airy/挠曲均衡与成岩变质；后续继续物理化地表能量平衡气候、入渗产流与分级泥沙输运、海岸沉积物收支、冰川/风成/岩溶。
- 分米级局地地貌：洞穴次生沉积（石钟乳、石笋、石柱）、雅丹与风蚀蘑菇、河曲迁移与截弯取直等，全部由物理过程涌现。
- 土壤与环境场：土壤理化、盐分、微气候、GDD、光照、暴露度，统一输出 `EnvironmentSample`。
- 生态位模拟与植被：v0.8 已完成调用方植物列表、适应度曲线、资源竞争与演替，群系由竞争涌现；后续 v0.9 加入植被反馈气候、土壤与侵蚀、干扰动态与工具链。
- 更大范围的分布式区块调度与多线程区域求解。
- 季节、短期天气与硬盘持久化按需求由调用端实现，不属于库内目标。

版本排期与各版本验收标准见 [docs/ROADMAP.md](docs/ROADMAP.md)。
