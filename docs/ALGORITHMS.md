# EcoNext 算法详解

本文逐一讲解 EcoNext 库内实现的所有算法：每个算法给出原理/公式、代码中的具体做法、关键参数与源码位置。文档按“基础工具 → 世界层解析模型 → 区域层演化过程 → 体素层 → 渲染与采样”的顺序组织。

约定：世界坐标单位米，水平纬度按 `latitude(°) = Y / 111320` 换算；`seed` 为 `WorldSettings.Seed`；`G = 9.81 m/s²`；一年取 `31557600 s`。

---

## 1. 基础工具

### 1.1 确定性哈希 `Noise.Hash` / `Noise.Hash01`

**位置**：`EcoNext/Internal/Noise.cs`

**原理**：所有“随机”量都由坐标与种子经整数混合函数直接算出，不使用 `System.Random`，从而与调用顺序、线程调度无关。

**实现**：

- `Hash(x, y, z, seed)`：把 `seed` 与常数 `0x9e3779b9` 拼成 64 位初值，依次与 `x·0x9e3779b97f4a7c15`、`y·0xc2b2ae3d27d4eb4f`、`z·0x165667b19e3779f9` 异或后经过 SplitMix64 风格的 `Mix`（右移 30 异或、乘 `0xbf58476d1ce4e5b9`、右移 27 异或、乘 `0x94d049bb133111eb`、右移 31 异或），最后折叠为 32 位。
- `Hash(x, y, seed)` 等价于 `Hash(x, y, 0, seed)`。
- `Hash01(...) = (hash & 0x00ffffff) / 16777216.0`，返回 `[0, 1)` 的均匀小数。

**用途**：Worley 特征点抖动、板块属性（洋壳/速度/厚度/ID）、火山中心位置与类型、材料/颜色等。

### 1.2 二维 Simplex 噪声 `Noise.Simplex2`

**位置**：`Noise.cs`

**原理**：Simplex 噪声把输入平面用斜交网格（单纯形）划分，每个点只受 3 个顶点影响，相比 Perlin 噪声方向伪影更少、计算量更低。

**实现**：

1. 用 `seed` 的哈希低 16 位/高 16 位把输入坐标平移 `[0, 512)`，使不同种子产生不同的平移采样。
2. 斜交变换 `s = (x + y)·F2`，`F2 = (√3 − 1)/2`；取整得单元 `(i, j)`；反变换 `t = (i + j)·G2`，`G2 = (3 − √3)/6`，得到相对坐标 `(x0, y0)`。
3. 判断 `x0 > y0` 决定中间顶点偏移 `(i1, j1)` 为 `(1,0)` 或 `(0,1)`，计算三个顶点的相对坐标。
4. 每个顶点用 `Corner2` 计算贡献：`t = 0.5 − x² − y²`，`t ≤ 0` 则为 0，否则 `t⁴·(grad·p)`；梯度从 8 个方向（4 个轴向 + 4 个对角）按哈希低 3 位选取。
5. 结果乘 `70` 归一化到约 `[-1, 1]`。

### 1.3 三维 Simplex 噪声 `Noise.Simplex3`

**位置**：`Noise.cs`

**原理**：同上，在三维单纯形（4 个顶点）上推广。

**实现**：

1. 用种子哈希的三段 10 位分别平移 x/y/z，幅度 `[0, 256)`。
2. `s = (x+y+z)·F3`，`F3 = 1/3`；`t = (i+j+k)·G3`，`G3 = 1/6`。
3. 按 `x0, y0, z0` 的大小关系确定中间两个顶点偏移 `(i1,j1,k1)` 与 `(i2,j2,k2)`（6 种排序分支）。
4. 每个顶点用 `Corner3`：`t = 0.6 − x² − y² − z²`，`t ≤ 0` 为 0，否则 `t⁴·(grad·p)`；梯度为 12 个立方体棱方向，按 `hash % 12` 选取。
5. 结果乘 `32` 归一化。

**用途**：体素密度细节、岩溶裂隙网络。

### 1.4 分形叠加 `Noise.Fbm2` / `Noise.Fbm3`

**位置**：`Noise.cs`

**原理**：分形布朗运动（fBm）把多个倍频的噪声按振幅衰减叠加，得到多尺度起伏。

**实现**：

- `Fbm2(x, y, seed, octaves=5, lacunarity=2, gain=0.5)`：第 `i` 个倍频用种子 `seed + i·1013`，坐标每层乘 `lacunarity`，振幅乘 `gain`，最终除以振幅总和归一化到约 `[-1,1]`。
- `Fbm3(x, y, z, seed, octaves=4)`：固定 `lacunarity = 2.03`、`gain = 0.5`，每层种子 `seed + i·1597`。

**用途**：域扭曲、大陆场、造山/沉降噪声、地形细节、雨影上风采样、风场扰动、洋流涡旋、岩溶裂隙等。

### 1.5 山脊噪声 `Noise.Ridged2`

**位置**：`Noise.cs`

**原理**：`ridge = 1 − |simplex|` 在噪声零值附近形成尖锐山脊，平方后叠加各倍频，产生连续的山脉网络。

**实现**：每层 `ridge = 1 − |Simplex2(x, y, seed + i·877)|`，累加 `ridge²·amplitude`；坐标每层乘 `2.07`，振幅乘 `0.52`，最后除以振幅总和。输出约 `[0,1]`，值越高越接近山脊。

### 1.6 Worley 细胞噪声 `Noise.Worley2`

**位置**：`Noise.cs`（按项目约定**仅板块构造系统调用**）

**原理**：在整数网格中为每个单元格生成一个随机抖动特征点，查询点返回最近特征点 `F1`、次近 `F2` 以及两者所属单元格与坐标。`F2 − F1` 在细胞边界处趋近 0，天然适合描述“板块边界”。

**实现**：

1. 对查询点所在格 `(⌊x⌋, ⌊y⌋)` 遍历 3×3 邻域。
2. 每个格的特征点位置 `p = (gx + 0.08 + 0.84·Hash01(gx,gy,1,seed), gy + 0.08 + 0.84·Hash01(gx,gy,2,seed))`，抖动范围 `[0.08, 0.92]` 避免退化为规则网格。
3. 维护最小与次小欧氏距离平方及对应格坐标、特征点坐标，返回 `F1 = √d1`、`F2 = √d2`。

**输出**：`WorleySample(F1, F2, CellX, CellY, SecondCellX, SecondCellY, NearestX, NearestY, SecondX, SecondY)`。

### 1.7 插值与平滑辅助

**位置**：`Noise.cs`、`EcoNext/Internal/GridMath.cs`

- `Lerp(a, b, t) = a + (b−a)t`。
- `Clamp01(v) = clamp(v, 0, 1)`。
- `SmoothStep(min, max, value)`：归一化 `t = clamp((value−min)/(max−min), 0, 1)`，返回 `t²(3−2t)`；当 `min == max` 时退化为阶跃。注意参数顺序可为 `min > max`，此时相当于反向平滑（如 `SmoothStep(3, -5, temperature)` 在温度从 3 降到 -5 时从 0 升到 1）。
- `GridMath.FloorDiv(value, divisor)`：数学向下取整除法（处理负数），用于把全局采样坐标映射到模拟区坐标。
- `GridMath.FloorMod(value, divisor)`：数学非负取模，用于区内坐标。

### 1.8 地质时间换算 `GeologicalTime`

**位置**：`EcoNext/World/GeologicalTime.cs`

- `Scale = clamp(GeologicalTimeYears / 1_000_000, 0.05, 100)`。
- `Iterations(settings, baseIterations, maxIterations) = clamp(round(baseIterations · √Scale), 1, maxIterations)`：时间越长迭代次数越多，但受上限约束。
- `StepYears(settings, iterations) = GeologicalTimeYears / max(1, iterations)`：单步代表的地质年数；时间为 0 时为 0。

各过程用 `Scale` 做强度缩放（如火山高度 `Scale^0.15`、海岸时长 `30·√Scale`、冰川时长 `20000·√Scale`），或用 `Iterations/StepYears` 控制显式迭代。

---

### 1.9 噪声优化（v0.6）

- **梯度表**：2D 使用 16 个均匀分布单位梯度（`cos/sin(2πk/16)`），3D 使用 16 个归一化方向（12 条棱方向 + 4 条体对角方向），按 `hash & 15` 均匀选取，消除 8 梯度表的对角偏置与 `hash % 12` 的取模偏差。
- **倍频旋转**：`Fbm2` / `Ridged2` 每倍频后旋转 0.5 rad 再乘 lacunarity（2 / 2.07）；`Fbm3` 每倍频绕 z 旋转 0.6 rad、绕 x 旋转 0.4 rad 再乘 2.03，打破各倍频轴向对齐造成的地表网格/棋盘伪影。
- **公开入口**：`TerrainNoise.Simplex2/3`、`Fbm2/3`、`Ridged2` 与内部 `Noise` 使用同一实现。
- **默认视野**：`ContinuousMacroTerrainModel` 原点偏移更新为 `(412000, -264000)`，使默认种子在新噪声场下仍包含海岸、山地与河网。

### 1.10 SIMD 内核（v0.7.1）

- **批量噪声**：`Noise` 以 `Vector<double>`/`Vector256<double>` 同时处理 4 个采样点；2D Simplex 使用 AVX2 32×32→64 位乘法组合的 64 位哈希乘法与 `Avx2.GatherVector256` 梯度查表，坐标超出 int32 范围或非 AVX2 平台回退跨平台 `Vector<T>`/标量路径；所有路径逐通道保持与标量相同的运算顺序，结果逐位一致。
- **批量正常水深**：`NormalDepthMetersBatch` 将 4 个（流量, 坡度）组合放入 AVX2 通道，同步执行相同的初始水深估计、倍增上界与 60 次二分；`radius^(2/3)` 由位运算初值 + 2 次 Halley 迭代 `y ← y(y³+2x)/(2y³+x)` 给出，相对误差 < 1e-12。`PhysicalFluvialErosion` 每步迭代先批量求全部单元正常水深，再按拓扑顺序处理通量。
- **网格内核**：`IsostasyPhysics` 预展开 FFT 各级旋转因子并按 k 维四路蝶形向量化，频域乘法、残差、逆变换缩放与 Airy 局部均衡使用 `SimdMath`；`PhysicalSurfaceHydrology` 产流计算使用 `Vector256<double>`；`PhysicalMassWasting` 高程累加与 `PhysicalFluvialErosion` 回写使用向量/块拷贝。

## 2. 世界层解析模型

### 2.1 板块构造 `PlateTectonicsModel`

**位置**：`EcoNext/Processes/Geology/PlateTectonicsModel.cs`  
**接口**：`ITectonicModel`、`ITectonicProcess`；`Id = terrain.tectonic.plates`，`Version = 2`

**参数**：板块单元 `200 km`，扭曲尺度 `420 km` / 幅度 `56 km`（演化模式叠加 `130 km` / `11 km` 次级扭曲与 `62 km` / `9 km` 边界扰动），边界半宽 `52 km`，热点单元 `480 km`，热点半径 `0.075` 单元，参考速度 `0.06`（速度量纲按 m/yr 计，即 2–8 cm/yr），洋壳概率 `0.78`，欧拉角速度幅值 `2π/50 Myr`。

**时间演化（`TectonicEvolutionEnabled = true`，默认）**：

1. **板块平移回溯**：固定世界坐标处观察的板块由物质点 `p0 = p − v·t` 决定（两步迭代：先用当前位置板块速度估计位移，再取回溯位置所属板块），`t = GeologicalTimeYears`，位移上限约 180 km，使边界、造山带与裂谷随时间迁移。
2. **欧拉旋转**：板块速度方向叠加 `ω·t`（`ω = (hash(channel 8) − 0.5)·2·2π/50 Myr`），相邻板块相对速度随时间变化，从而边界类型（会聚/张裂/转换）随时间改变。
3. **弯曲边界**：`boundaryDistance = max(0, (F2−F1)/2·200km + 9km·Fbm2(x/62km, y/62km, seed+217, 3))`，消除 Worley 直线平分线伪影。
4. **洋壳年龄与热沉降**：洋壳处 `age = clamp(hash(channel 7)·40 Myr + distanceToRidge / max(0.0125, speed/2), 0, 180 Myr)`；半空间冷却模型 `ThermalSubsidence = 2500 + 350·√(age/Myr)` m；`ContinuousMacroTerrainModel` 对洋壳减去 `0.45·(ThermalSubsidence − 2500)` 加深洋盆。
5. 关闭 `TectonicEvolutionEnabled` 时退化为 v0.3 的静态板块场（不回溯、不旋转、无边界扰动与热沉降）。

**静态部分算法**：

1. **域扭曲**：`warpX/Y = Fbm2(x/WarpScale, y/WarpScale, seed+211/213, 3) · 56 km`。
2. **板块细胞**：`w = Worley2((x+warpX)/200km, (y+warpY)/200km, seed+223)`。最近特征点所属格 `(CellX, CellY)` 即当前板块；次近点所属格为相邻板块。
3. **边界距离与邻近度**：`boundaryDistance = max(0, (F2−F1)/2 · 200km)`；`proximity = SmoothStep(52km, 0, boundaryDistance)`，边界线上为 1，超过 52 km 为 0。
4. **板块属性**（由 `Hash01(cx, cy, channel, seed+227)` 决定）：
   - 洋壳：`hash(channel 3) < 0.78` 取 1，否则 0；
   - 速度：角度 `hash(channel 4)·2π`，速率 `0.02 + 0.06·hash(channel 5)`，向量 `(cosθ·s, sinθ·s)`；
   - 板块 ID：`Hash(cx, cy, seed+227) & 0x7fffffff`；
   - 地壳基准厚度通道 6。
5. **相对运动分解**：`rel = v_current − v_neighbor`；边界法线 `n` 为两特征点连线（最近点指向当前板块内部方向）单位化；`convergence = −rel·n`（>0 会聚，<0 张裂）；`shear = |rel × n|`。
6. **三类边界权重**：
   - `collision = proximity · clamp(convergence/ReferenceSpeed, 0, 1)`
   - `rifting = proximity · clamp(−convergence/ReferenceSpeed, 0, 1)`
   - `shearing = proximity · clamp(shear/ReferenceSpeed, 0, 1)`
7. **地幔柱热点**：独立 `Worley2`（坐标 `(x+warpX·0.5)/480km`），`hotSpot = SmoothStep(0.075, 0.015, F1)`。
8. **组合**：`bothOceanic = o·o'`，`bothContinental = (1−o)(1−o')`，`subduction = collision·(1−bothContinental)`，`collisionOrogeny = collision·(0.35 + 0.65·bothContinental)`。
9. **抬升速率**（m/yr）：
   `uplift = collisionOrogeny·0.0095 + subduction·0.0035 + rifting·(0.0018+0.0008·bothContinental) + shearing·0.0015 + hotSpot·0.0035 + (1−o)·0.0006`
10. **沉降速率**：`subsidence = rifting·(0.0022+0.0032·bothContinental) + shearing·0.0007 + o·(1−proximity)·0.0011`（洋壳远离边界处缓慢沉降）。
11. **火山活动**：`volcanic = max(subduction·0.95, rifting·0.55, hotSpot·0.9, collision·bothContinental·0.18)`，截断到 `[0,1]`。
12. **地震活动**：`seismic = clamp(proximity·(0.35 + 0.65·clamp((|convergence|+shear)/ReferenceSpeed,0,1)))`。
13. **边界类型**：`proximity ≤ 0.02` → `Interior`；否则 `|convergence| > 1.05·shear` 时按符号取 `Convergent`/`Divergent`；否则 `Transform`。
14. **地壳厚度**：洋壳 `7000 + 2500·hash6 + 2500·collisionOrogeny`；陆壳 `27000 + 14000·hash6 + 11000·collisionOrogeny`；再叠加 `6000·hotSpot`。

**输出**：`TectonicSample(PlateId, BoundaryKind, BoundaryDistanceMeters, ConvergenceRate, ShearRate, OceanicCrustFraction, CrustalThicknessMeters, UpliftRate, SubsidenceRate, VolcanicActivity, SeismicActivity)`，附加 `OceanicCrustAgeYears`、`ThermalSubsidenceMeters`。

**`Execute`**：解析式模型无预计算，仅注册进世界级过程列表参与指纹与契约报告。

### 2.2 宏观地形 `ContinuousMacroTerrainModel`

**位置**：`EcoNext/Processes/Geology/ContinuousMacroTerrainModel.cs`  
**接口**：`IMacroTerrainModel`；`Id = terrain.macro.continuous`，`Version = 7`（v0.4 新增洋壳热沉降项：`tectonicRelief` 减去 `thermalSubsidence = oceanicCrust·0.45·max(0, plate.ThermalSubsidence − 2500)`，仅演化模式非零）

**输入**：世界坐标 `(x, y)`、`WorldDefinition`、可选 `ITectonicModel`。

**L0 粗层水文（`WorldTileSolver`）**：在 L0 瓦片（默认 16 km / 128 m）节点上采样解析宏观高程、气候与岩性，依次执行产流（降水 − 实际蒸发，海洋不产流）、优先队列填洼（边界节点为开放出口）、封闭洼地湖泊过滤（4 连通 ≥ 4 粗格）与按连通湖统一水位/收支、D-∞ 连续流向汇流、临界起动剪应力—Manning 河槽刻蚀；随后在距瓦片边界 1024 m 带内把河槽刻蚀与流量细节平滑收敛到解析基线（边界节点刻蚀为 0、流量为局地产流、湖格不触及边界），使相邻瓦片共享边界值严格一致。输出高程、水面、水深、流量与湖泊掩码按粗格双线性插值。

**解析梯度**：`SampleGradient` 用前向自动微分 `Dual2`（值 + 对世界 X/Y 的一阶偏导）重算同一公式：`Noise.Simplex2WithGradient/Fbm2WithGradient/Ridged2WithGradient` 给出各倍频旋转/缩放链式传播后的解析导数；`SmoothStep`、`Pow`、`Abs`、`Clamp` 均带精确导数；板块构造场按局部常量处理（其变化尺度远大于宏观细节）。高程值与 `Sample` 逐位一致，与中心差分最大相对误差约 `1.27e-3`（折点附近）。

**算法**：

1. **域扭曲**：`warpX/Y = Fbm2(x/120km, y/120km, seed+11/17, 4)·22 km + Fbm2(x/26km, y/26km, seed+13/19, 3)·2.6 km`，并带固定原点平移（默认 `(112 km, -144 km)`）使默认视野包含海岸、山地与河流；得到 `(wx, wy)`。
2. **大陆场**：`continental = Fbm2(wx/130km, wy/130km, seed+23, 4)`（130/65/32/16 km）。`continentalCrust = SmoothStep(−0.30, 0.22, continental)`，`oceanicCrust = 1 − continentalCrust`。
3. **构造噪声**：
   - `upliftNoise = SmoothStep(−0.12, 0.52, Fbm2(wx/52km, wy/24km, seed+37, 5))`（各向异性拉伸）；
   - `subsidenceNoise = SmoothStep(0.08, 0.62, −Fbm2(wx/31km, wy/31km, seed+41, 4))`；
   - `ridge = Ridged2(wx/22km, wy/13km, seed+43, 6)`。
4. **板块指导（不决定陆洋）**：若存在板块模型，采样 `plate = tectonics.Sample(position)`；`stressNoise = 0.5 + 0.5·Fbm2(wx/26km, wy/16km, seed+53, 4)`，`smoothing = 0.45 + 0.55·stressNoise`；
   `plateUplift = SmoothStep(0.05, 0.9, clamp(plate.UpliftRate/0.0095,0,1)) · smoothing`；
   `plateSubsidence = SmoothStep(0.05, 0.9, clamp(plate.SubsidenceRate/0.005,0,1)) · smoothing`。
5. **抬升/沉降/起伏潜力**：
   - `uplift = clamp(upliftNoise·(0.30+0.70·continentalCrust)·(0.85+0.55·plateUplift) + plateUplift·0.28·continentalCrust)`；
   - `subsidence = clamp(subsidenceNoise·0.75 + plateSubsidence·0.35)`；
   - `relief = clamp(0.14 + uplift·0.72 + |continental|·0.30 − subsidence·0.14)`。
6. **陆海骨架**：`landness = SmoothStep(0.02, 0.26, continental)`（造山只发生在陆块内部）；`shelf = SmoothStep(−0.32, 0.06, continental)`；`baseElevation = seaLevel − 460 + continental·3050 + shelf·140`；`ridgePower = ridge^2.05`；`orogeny = uplift·landness·ridgePower·4300`；`plateau = uplift·landness·260`；`tectonicRelief = orogeny + plateau − subsidence·(240 + 280·continentalCrust)`；`skeleton = baseElevation + tectonicRelief`。
7. **细节抑制与多尺度起伏**：`quiet = SmoothStep(15, 260, |skeleton − seaLevel|)`，`detailAmplitude = (20 + relief·82)·(0.05 + 0.95·quiet)`；`rolling = Fbm2(wx/7km, wy/7km, seed+47, 5)`；`fine = Fbm2(wx/1.6km, wy/1.6km, seed+59, 5, 2.0, 0.55)`；`micro = Fbm2(wx/350, wy/350, seed+61, 3)`；`gully = Ridged2(wx/3.2km, wy/3.2km, seed+67, 4)`；`dissected = Ridged2(wx/850, wy/850, seed+71, 4)`；`elevation = skeleton + rolling·A + fine·0.52A + micro·(1.2+4.2·quiet) + (gully−0.35)·uplift·landness·120·quiet + (dissected−0.45)·(3.5+22·relief·quiet)`。
8. **截断**：`[MinimumElevation + VerticalVoxelSize, MaximumElevation − VerticalVoxelSize]`。
9. **其他输出**：
   - `crustalThickness = 24000 + continentalCrust·19000 + Fbm2(wx/34km, wy/34km, seed+31, 4)·3500 + plateUplift·2500`；
   - `sedimentSupply = clamp(0.28 + subsidence·0.45 + (1−uplift)·0.2 + detail·0.12)`；
   - `upliftRate = uplift·0.008`，`subsidenceRate = subsidence·0.003`；
   - `baseLevel = seaLevel − subsidence·120`；
   - `reliefPotential = relief`。

**输出**：`MacroTerrainSample(CrustalThicknessMeters, OceanicCrustFraction, UpliftRateMetersPerYear, SubsidenceRateMetersPerYear, BaseLevelMeters, ReliefPotential, SedimentSupply, InitialElevationMeters)`。

### 2.3 大气环流 `AnalyticAtmosphereModel`

**位置**：`EcoNext/Processes/Atmosphere/AnalyticAtmosphereModel.cs`  
**接口**：`IAtmosphereModel`；`Id = terrain.atmosphere.analytic`，`Version = 2`；`SupportsOceanCoupling = true`，季节/天气关闭。

**常量**：递减率 `L = 0.0065 K/m`，海平面气压 `101325 Pa`，`M = 0.0289644 kg/mol`，`R = 8.31447`，`Ω = 7.2921e-5 rad/s`，气压带振幅 `900 Pa`，地表摩擦衰减 `0.62`，Ekman 偏角 `25°`。

**算法**：

1. **纬度与海洋性**：`latitude = Y/111320`，`maritime = clamp(OceanicCrustFraction·0.55 + UpwindOceanicFraction·0.45, 0, 1)`。
2. **气温（纬向辐射平衡）**：`T_sl = 30 − 72·(1 − cos(lat)^1.1)`（cos 取非负，极地为 −42 °C）；`T = (T_sl − h_above_sea·L)·(1 − 0.22·maritime) + 4·0.22·maritime`。海洋性减小年较差并使温度向 4 °C 温和化。
3. **气压（标准大气压高公式）**：
   `P = P0·(1 − L·max(−1000, z − seaLevel)/T0_K)^(g·M/(R·L))`，其中 `T0_K = max(180, T_sl + 273.15)`，底数下限 0.2；再叠加三圈环流气压带 `−cos(6·lat)·900·exp(−h_above_sea/9000)`（赤道低压、副热带高压、副极地低压、极地高压，随高度衰减）。
4. **气压梯度**：用中心差分（±50 km）求 `∂P/∂x`、`∂P/∂y`。
5. **地转风**：空气密度 `ρ = P/(287.05·(T+273.15))`；科氏参数 `f = 2Ω·sin(lat)`，低于 3° 纬度时钳制到 `2Ω·sin(3°)` 并保留半球符号；`u_g = −∂P/∂y/(ρf)`，`v_g = ∂P/∂x/(ρf)`。
6. **Ekman 摩擦偏转**：旋转角 `θ = 25°·hemisphere`（北半球顺时针偏），旋转后乘 `0.62` 衰减。
7. **盛行风与噪声**：叠加 `PrevailingWind·2.5` 与 `Fbm2(位置/380km, seed+97/173, 3)·1.5` 的扰动；`windY` 乘 `min(1, |lat|/6)` 使赤道辐合带经向风趋零；风速上限 35 m/s。
8. **相对湿度**：Clausius–Clapeyron 饱和水汽压 `e_s = 611.2·exp(17.67·T/(T+243.5))`（hPa 数值 Pa）；`belt = cos(6·lat)`；地形抬升 `uplift = clamp(UpwindSlope·4, 0, 1)`；`RH = clamp(0.42 + 0.26·belt + 0.18·maritime + 0.16·uplift + 0.15·(e_s/3000 − 0.35), 0, 1)`。

**输出**：`AtmosphereSample(TemperatureCelsius, PressurePascals, RelativeHumidity, WindMetersPerSecond)`。

### 2.4 大洋环流 `AnalyticOceanCirculationModel`

**位置**：`EcoNext/Processes/Ocean/AnalyticOceanCirculationModel.cs`  
**接口**：`IOceanCirculationModel`；`Id = terrain.ocean.analytic`，`Version = 2`

**常量**：空气密度 `1.225`，海水密度 `1025`，拖曳系数 `Cd = 1.3e-3`，Ekman 深度 `50 m`，热膨胀 `α = 2.5e-4 /°C`，盐致收缩 `β = 7.6e-4 /psu`。

**算法**：

1. **纬向风带**：`zonalWind = −7·sin(6·lat)`（赤道至 30° 东风信风、30°–60° 西风、60° 以上极地东风），叠加 `PrevailingWind·3`。
2. **风应力**：`τ = ρ_a·Cd·|U|·U`。
3. **Ekman 表层流**：`f = 2Ω·sin(lat)`（3° 以下钳制）；`u_Ekman = R(∓45°)·τ / (ρ_w·f·D_E)`，北半球右偏 45°、南半球左偏 45°。
4. **风生环流带与漂流**：`zonal = −0.45·sin(lat·π/30)`，`drift = PrevailingWind·0.12`，`current = (zonal + drift.X + ekmanX, drift.Y + ekmanY)`。
5. **盐度**：副热带高盐 `subtropical = exp(−(lat−25)²/180)`，赤道低盐 `equatorial = exp(−lat²/90)`，`S = clamp(34.6 + 1.6·subtropical − 0.9·equatorial, 32, 38)`。
6. **热盐密度流**：纬向温度 `T_z = 30 − min(45, 0.42·|lat|)`；`ρ' = −α·(T_z − 15) + β·(S − 35)`；`currentX += −ρ'·hemisphere·0.35`（密度异常驱动微弱纬向补偿流）。
7. **中尺度涡旋**：`Fbm2(x/600km, y/600km, seed+211/307, 3)·0.22·speedFactor`，`speedFactor = 0.35 + 0.65·cos(lat)`。
8. **赤道钳制**：`currentY *= min(1, |lat|/8)`。
9. **海表温度**：`meridionalHeat = currentY·hemisphere`（向极流为正），`T = clamp(T_z + meridionalHeat·6, −2, 32)`。

**输出**：`OceanCurrentSample(CurrentMetersPerSecond, TemperatureCelsius, Salinity)`。

### 2.5 气候模型 `AnalyticClimateModel`

**位置**：`EcoNext/Processes/Climate/AnalyticClimateModel.cs`  
**接口**：`IClimateModel`；`Id = terrain.climate.analytic`，`Version = 4`；`SupportsOceanCoupling = true`。

**输入上下文**：`ClimateSampleContext(Definition, Position, Time, OceanicCrustFraction, UpwindSlope, UpwindOceanicFraction)`，并可选携带 `Ocean`、`Atmosphere` 采样。

**算法**：

1. **上风坡度**（由 `WorldScaleContext.SampleClimate` 计算）：`upwindDistance = max(2000, HorizontalVoxelSize·96)`（默认约 3 km），`upwind = macro(x − wind.X·d, y − wind.Y·d)`，`UpwindSlope = (elevation − upwind.InitialElevation)/d`。
2. **海洋性**：`maritime = clamp(OceanicCrustFraction·0.55 + UpwindOceanicFraction·0.45, 0, 1)`。
3. **洋流距平**：`zonalMean = 30 − min(45, 0.42·|lat|)`；`SSTA = clamp(ocean.T − zonalMean, −8, 8)`。
4. **温度/气压/湿度/风速**：
   - 有大气采样时：`T = air.T + SSTA·0.75·maritime·0.22`，`P = air.P`，`RH0 = air.RH`，`windSpeed = |air.Wind|`；
   - 无大气时（回退）：`T_sl = 30 − min(75, 0.47·|lat|)`，`T = (T_sl − h·0.0065)(1 − 0.22·maritime) + 4·0.22·maritime`，`P = 101325·exp(−max(−1000, z−sea)/8400)`，`RH0 = clamp(0.2 + 0.45·maritime + 0.35·(latMoisture−0.55))`，`windSpeed = 5.5 + 2.5·maritime + Fbm2(x/45km, y/45km, seed+97, 3)·1.8`。
   - 风向统一取 `PrevailingWind` 归一化（`wind` 输出 = 方向 × 风速）。
5. **饱和比湿**：`e_s = 611.2·exp(17.67·T/(T+243.5))`，`q_s = 0.622·e_s / max(1000, P − 0.378·e_s)`。
6. **水汽供给**：`moistureSupply = clamp(RH0·min(1.4, q_s/0.02) + 0.12·maritime, 0, 1)`。
7. **降水**：
   `P = BasePrecipitation · (0.10 + 1.5·moistureSupply^1.5) · (1 + min(3, 8·max(0, UpwindSlope))) · exp(−min(1.6, 4·max(0, −UpwindSlope)))`
   再乘海洋距平修正 `(1 + 0.14·clamp(SSTA/4, −1, 1)·maritime)`，截断 `[0, 3000] mm/yr`。迎风坡（上风低、本地高）增雨最高 4 倍；背风坡（雨影）指数衰减最低 `exp(−1.6)`。
8. **潜在蒸发（Hargreaves）**：天文辐射 `Ra = max(5, 30·cos(lat) + 10)` MJ/(m²·d)；日较差 `ΔT = clamp(12 − 5·maritime + 5·(1 − moistureSupply), 4, 18)` °C；`PET = 0.0023·(0.408·Ra)·max(0, T+17.8)·√ΔT · 365`，截断 `[0, 2800] mm/yr`。
9. **湿度修正**：`RH = clamp(RH0 + (P − PET)/3500, 0, 1)`。
10. **降雪/融雪**：`snowFraction = SmoothStep(3, −5, T)`（温度低于 −5 °C 全雪、高于 3 °C 无雪）；`snow = P·snowFraction`；度日融雪系数 `2.5 mm/(°C·d)`，`degreeDayMelt = 2.5·365·max(0, T)·(1 − 0.15·maritime)`；`melt = min(degreeDayMelt, snow·4 + 100)`。

**输出**：`ClimateSample(TemperatureCelsius, PressurePascals, RelativeHumidity, WindMetersPerSecond, PrecipitationMillimetersPerYear, EvaporationMillimetersPerYear, SnowAccumulationMillimetersPerYear, SnowMeltMillimetersPerYear)`。

### 2.6 解析地下水模型 `AnalyticGroundwaterModel`

**位置**：`EcoNext/Processes/Hydrology/AnalyticGroundwaterModel.cs`  
**接口**：`IGroundwaterModel`；`Id = terrain.groundwater.analytic`，`Version = 1`

**用途**：世界尺度点查询（外部调试、与区域地下水保持一致的补给—阻尼关系）。

**算法**：

- `permeability = clamp(0.2 + 0.55·RockSolubility, 0, 1)`；
- `humidity = clamp(Precipitation/1100, 0, 1)`；
- 埋深 `d = 4 + 160·(1−humidity)^1.6·(1 − 0.55·permeability)`；
- 水位 `h_wt = surface ≤ seaLevel ? seaLevel : max(seaLevel, surface − d)`；
- 饱和度 `S = surface ≤ seaLevel ? 1 : exp(−max(0, z − h_wt)/max(20, 0.5·d))`；
- 比流量返回 `(0,0)`（实际流向由区域地下水过程写入网格）。

### 2.7 粗尺度排水 `CoarseDrainageModel`

**位置**：`EcoNext/World/CoarseDrainageModel.cs`（internal）

**用途**：为每个模拟区的四条边提供**共享**的有符号水位/水流/沉积通量，保证相邻区边界通量大小相等、方向相反。

**算法**：对一条共享边 `(a, b)`（区域中心世界坐标 `(ax,ay)`、`(bx,by)`）：

1. 分别采样两区域中心的宏观地形 `macroA/macroB` 与气候 `climateA/climateB`。
2. `difference = macroA.InitialElevation − macroB.InitialElevation`；`sign = difference ≥ 0 ? 1 : −1`。
3. 通量大小 `magnitude = 500 + min(60000, |difference|·8 + (precipA + precipB)·0.6)`，`water = sign·magnitude`（正号表示从 a 流向 b）。
4. 沉积通量 `sediment = water·(0.000008 + (sedimentSupplyA + sedimentSupplyB)·0.000006)`。
5. 水面高程 `waterSurface = max(seaLevel, macro(midpoint).InitialElevation)`。

`Compute(coordinate)` 对东/北边直接计算，对西/南边用反向共享结果取负，从而同一条边两侧得到严格相反的 `BoundaryFlux`。结果缓存在 `IWorldStateStore`。

### 2.8 世界气候采样封装 `WorldScaleContext.SampleClimate`

1. 取 `PrevailingWind`，上风距离 `max(2000, HorizontalVoxelSize·96)`；
2. 采样上风点宏观高程，计算上风坡度 `(elevation − upwindElevation)/distance`；
3. 采样洋流（若配置）填入 `Ocean`；
4. 若配置大气模型，先用当前上下文采样 `Atmosphere` 再填入上下文；
5. 调用 `Climate.Sample(context)`。

`SampleAtmosphere(x, y, elevation)` 不计算上风坡度（`UpwindSlope = 0`，`UpwindOceanicFraction = 当前 OceanicCrustFraction`），用于风场/气压/湿度查询与海岸、风成过程。

---

## 3. 区域层演化过程

默认执行顺序（同时满足依赖）：`RegionInitializationProcess` → `VolcanicProcess` → `FluvialErosionProcess` → `MassWastingProcess` → `CoastalErosionProcess` → `GlacialErosionProcess` → `AeolianErosionProcess` → `GroundwaterProcess` → `SurfaceHydrologyProcess`。

### 3.1 区域初始化 `RegionInitializationProcess`

**位置**：`EcoNext/Processes/Geology/RegionInitializationProcess.cs`；`Id = terrain.region.initialize`，`Version = 2`

**算法**：遍历区域网格（含 halo）每个格点：

1. 全局采样坐标 → 世界坐标；
2. `macro = SampleMacro`；
3. `climate = SampleClimate(worldX, worldY, macro.InitialElevation, macro)`；
4. `geology = Geology.Sample(上下文含 Tectonics 与 Climate)`；
5. 写入 `BaseElevation`、`Elevation`（初始高程）、`Hardness`、`Solubility`、`TalusAngleDegrees`、`StratigraphicCoordinate`、`BedrockMaterialId`、`SedimentGrainSize`、`Precipitation`、`Temperature`、`Evaporation`、`Permeability`；`WaterTable` 与 `WaterSurface` 初始化为初始高程。

### 3.2 连续岩性分型 `LayeredGeologyModel`

**位置**：`EcoNext/Processes/Geology/LayeredGeologyModel.cs`  
**接口**：`IGeologyModel`；`Id = terrain.geology.layered`，`Version = 4`

**目标**：由物理条件平滑加权出 14 种岩性的连续占比（`LithologyMix`，和为 1），无离散硬边界；硬度、溶解度、安息角、粒径、渗透性按占比加权。v0.4 在 `DiagenesisEnabled` 开启时叠加成岩—变质演化与蒸发岩/有机质泥岩/冲积物/洪积物，并在 `FractureAnisotropyEnabled` 开启时输出断层节理密度。

**算法**：

1. **上下文量**：
   - `surface = macro.InitialElevationMeters`，`depth = max(0, surface − z)`；
   - `precipitation`（默认 800）、`temperature`（默认 15）、`evaporation`（默认 800）；
   - `moisture = clamp(P/(max(80, E+P)))`；`warm = SmoothStep(0, 24, T)`；
   - `coastal = SmoothStep(350, 0, |surface − seaLevel|)`（近岸 0–350 m 为 1）；
   - `marine = clamp(OceanicCrustFraction + 0.35·coastal)`；
   - `orogenic = SmoothStep(0.0012, 0.0055, macro.UpliftRate)`；
   - `burial = SmoothStep(120, 1500, depth)`，`nearSurface = 1 − burial`，`deep = SmoothStep(400, 2200, depth)`；
   - `grainSupply = clamp(macro.SedimentSupply)`；`volcanic = clamp(tectonic.VolcanicActivity)`；`arc = clamp(tectonic.ConvergenceRate/0.05)`。
2. **地层坐标与层理调制**：
   - `fold = Fbm2(x/24km, y/24km, seed+71, 4)·240`；
   - `shear = Fbm2(x/9km+17, y/16km, seed+73, 3)·65`；
   - `stratigraphic = z + fold + shear + sin((x + 0.7y)/17km)·85`；
   - `layer = 0.5 + 0.5·sin(stratigraphic/125·2π)`（125 m 周期层理）；
   - `heterogeneity = 0.5 + 0.5·Fbm2(x/19km, y/19km, seed+79, 4)`。
3. **碳酸盐潜势**：`arid = SmoothStep(0.75, 0.25, moisture)`；`shallowSea = coastal·(0.35 + 0.65·marine)`；`carbonate = SmoothStep(0.30, 0.72, 0.32·warm + 0.30·shallowSea + 0.22·arid + 0.16·heterogeneity)`。
4. **四大岩类权重**：
   - `metamorphicGrade = clamp(orogenic·SmoothStep(150,1200,depth)·(0.45+0.55·(1−moisture)) + deep·0.35·(1−0.6·OceanicCrustFraction) + volcanic·0.10·nearSurface)`；
   - `metamorphic = 0.12 + 1.25·metamorphicGrade`；
   - `intrusive = (0.18 + 0.70·deep + 0.40·orogenic)·(1 − 0.45·metamorphicGrade)·(1 − 0.30·marine)`；
   - `sedimentary = (0.30 + 0.95·grainSupply + 0.25·nearSurface)·(0.30 + 0.70·nearSurface)·(1 − 0.50·orogenic)·(0.55 + 0.45·(1−marine))`；
   - `extrusive = volcanic·(0.45 + 0.75·nearSurface)·(0.70 + 0.30·(1−deep))`；
   - 四者除以总和归一化。
5. **亚类分配**：
   - 喷出岩：`basaltShare = 0.45 + 0.35·OceanicCrustFraction + 0.20·(1−moisture)·(1−arc)`；`andesiteShare = 0.15 + 0.45·arc + 0.15·(1−OceanicCrustFraction)`；`tuffShare = 0.12 + 0.25·moisture + 0.18·coastal`；三者归一化。
   - 沉积岩：`sandShare = clamp(0.25 + 0.55·grainSupply + 0.25·(1−moisture) + 0.15·(layer−0.5))`；`limestone = sed·carbonate`，`sandstone = sed·(1−carbonate)·sandShare`，`shale = sed·(1−carbonate)·(1−sandShare)`。
   - 变质岩：`marble = meta·carbonate`，`gneiss = meta·(1−carbonate)`。
   - 侵入岩：`granite = intrusive`；喷出岩拆为 `basalt/andesite/tuff = extrusive × 各自 share`。
6. **加权物性**：对 9 种岩性按占比加权 `Hardness`、`Solubility`、`TalusAngleDegrees`、`GrainSizeMeters`、`Permeability`（性质表见 `Lithology.cs` 与 API 文档材料表）。
7. **后处理**：`hardness = clamp(hardness + SmoothStep(0, 1500, depth)·0.04)`（压密增硬）；`grainSize = clamp(grain + grainSupply·0.003 + (1−layer)·0.002, 0.0001, 0.08)`；`dominant = 最大占比岩性`，`Lithology = Classify(dominant)`。

**岩性大类**：花岗岩 → 侵入岩；玄武岩/安山岩/凝灰岩 → 喷出岩；大理岩/片麻岩 → 变质岩；其余（含岩盐、石膏、含有机质泥岩、冲积物、洪积物）→ 沉积岩。

8. **成岩与变质（`DiagenesisPhysics`，`DiagenesisEnabled`）**：
   - 埋藏温度 `T = 地表温度 + depth·地温梯度`（默认梯度 0.025 K/m）；
   - Lopatin 温度—时间指数 `TTI = t·2^((T−20)/10)`，热成熟度 `maturity = clamp(log10(1 + TTI/1e6)/6, 0, 1)`，对温度与时间单调递增；
   - 变质程度 `grade = SmoothStep(0.45, 0.95, maturity)`，并混入 `metamorphicGrade = clamp(0.45·原值 + 0.85·grade)`，驱动变质岩占比与碳酸盐/泥质岩的变质转化；
   - 蒸发岩：`evaporite = sedimentary·0.45·clamp(arid·shallowSea·1.4,0,1)·(1 − 0.85·grade)`，按 `SmoothStep(0.45,0.9,arid)` 分为岩盐/石膏，从沉积总量中等比例扣除；
   - 碎屑内部再分配（从砂岩+页岩中析出，上限为其 85%）：含有机质泥岩（湿润、细粒、缺氧、未成熟）、冲积物（低地近地表、非造山、非海相）、洪积物（造山带近地表粗粒）；热成熟后有机质泥岩减少并转入页岩/片麻岩；
   - 关闭 `DiagenesisEnabled` 时新岩性占比为零且原有计算逐项不变（与 v0.3 输出一致）。
9. **断层与节理各向异性（`FractureAnisotropyEnabled`）**：`fracture = clamp((0.2 + 0.8·strain)·(0.35 + 0.65·orogenic)·brittleness·(1 − 0.5·moisture))`，`strain = clamp((|convergence| + shear)/0.06)`，`brittleness = 1 − 0.5·max(0, hardness − 0.5)`；写入 `GeologySample.FractureDensity`、区域网格并提高河流侵蚀系数（`× (1 + 0.6·fracture)`）与岩溶裂隙密度（`+0.3·fracture`）。

### 3.3 岩浆房—喷发过程 `MagmaEruptionProcess`

**位置**：`EcoNext/Processes/Volcanic/MagmaEruptionProcess.cs`、`MagmaEruptionPhysics.cs`  
**接口**：`IVolcanicProcess`；`Id = terrain.volcanic.eruption`，`Version = 1`

**常量**：岩浆房半径 `1200 m`，最低熔融活动 `0.06`，地幔熔融供给基准 `0.0008 m/yr`，岩浆压缩系数 `β = 1e-10 Pa⁻¹`，破裂超压 `Δp = 10 MPa`，残余压力比例 `0.2`，碎屑流内摩擦角 `32°`，破火山口塌陷阈值（喷出体积/岩浆房体积）`0.05`，火山灰粒径 `0.2 mm`、密度 `2000 kg/m³`。

**物理关系（`MagmaEruptionPhysics`）**：

- 硅含量 `SiO₂ = clamp(0.48 + 0.10·arc + 0.14·continental, 0.45, 0.75)`；挥发分 `= clamp(0.008 + 0.35·(SiO₂−0.48) + 0.018·arc·(0.5 + 0.5·SiO₂/0.72), 0.005, 0.07)`；
- 宾汉屈服强度 `τy = 3000·exp(12·(SiO₂ − 0.5))` Pa；
- 熔岩流平衡厚度 `h = τy/(ρ·g·sinθ)`，体积守恒流动半径 `L = √(V/(π·h))`；
- 爆炸性喷发比例 `explosive = clamp((volatiles − 0.015)/0.045,0,1)·(0.35 + 0.65·(SiO₂−0.45)/0.27)`；
- 火山灰 Stokes 沉降速度 `v = (ρp − ρa)·g·d²/(18μ)`，特征沉降距离 `L = H·v_wind/v_s`。

**算法**：

1. **熔融供给场**：`activity = tectonic.VolcanicActivity·(0.35 + 0.65·Fbm2(x/4200, y/4200, seed+359, 3))`，并采样硅含量与挥发分。
2. **岩浆房**：对活动度场做半径 `600 m` 的箱式平滑，取半径 `1200 m` 内的局部极大（活动度 ≥ 0.06）作为岩浆房；每个岩浆房按最近邻划分汇水区，供给速率 `= 汇水面积·0.0008·汇水区平均活动度` m³/yr，岩浆房体积 `Vc = 4/3·π·R³`，喷发阈值体积 `V_erupt = Vc·β·Δp`。
3. **时间推进**：时间步 `dt = TimeStepYears`（为零时取 `GeologicalTimeYears / clamp(40·√scale,1,200)`）；每步内对每个岩浆房解析求解达到阈值的时间点，记录喷发事件（喷出至残余压力 `0.2·V_erupt`），所有事件按发生时间排序后依次执行，使不同时间步长结果收敛。
4. **喷发产物**：
   - 熔岩流：按当地坡度求 `h` 与 `L`，从火山口沿下坡/近平坦（容差 1 m）做受限广度优先扩展，厚度按 `(1 − r/L)` 权重分配，岩性按硅含量取玄武岩或安山岩；
   - 火山碎屑密度流：沿下坡扩展，仅当累计高程降 `≥ tan(32°)·距离` 时继续（能量不足以克服库仑摩擦即停止），沉积凝灰岩，权重 `exp(−r/800 m)`；
   - 火山灰：按 Stokes 沉降与风漂移（漂移量 `min(1200, 0.25L)`）在 `3L` 范围内按 `exp(−r/L)` 沉降凝灰岩；
   - 破火山口：喷出体积超过 `0.05·Vc` 时顶板失稳，塌陷体积 `0.5·V` 按 `(1 − r/R)` 权重在岩浆房范围内下沉。
5. **质量收支**：`MagmaSupplied = MagmaStored + MagmaErupted`，`MagmaDeposited` 为核心区火山堆积体积，`MagmaExported = Erupted − Deposited`，`CalderaCollapseCubicMeters` 为塌陷体积；全部写入 `RegionGrid` 标量属性。
6. 火山锥、盾状体、火山口与破火山口形态均由上述堆积、塌陷与后续侵蚀自然形成，不含任何类型模板或形状函数。旧版 `VolcanicProcess`（`terrain.volcanic.arcs`，形态模板）标记 `UsesMorphologyTemplate = true`，仅保留于 `TerrainPipeline.CreateLegacyV03()` 旧结构管线。

### 3.4 水力侵蚀与泥沙输运 `FluvialErosionProcess`

**位置**：`EcoNext/Processes/Erosion/FluvialErosionProcess.cs`  
**接口**：`IFluvialErosionProcess`、`ISedimentTransportProcess`；`Id = terrain.erosion.fluvial`，`Version = 7`；`RequiresNonLocalDrainage = true`

**参数**：`m = 0.5`，`n = 1.0`，`K0 = 3.6e-6`，输沙系数 `Kc = 0.25`，悬移比例 `0.12`，Courant 限制 `0.45`，MFD 分流指数 `p = 1.1`；迭代 `GeologicalTime.Iterations(settings, 40, 160)`，单步 `StepYears = GeologicalTimeYears / iterations`。

**每步算法**：

1. **优先队列填洼（Priority-Flood）**：把四边所有格点入队（键为高程），出队后对 4 邻域未访问格设置 `filled[next] = max(elevation[next], filled[current] + 1e-4)` 并入队。这样每个洼地得到一条通往外部的溢流路径，`filled` 是无洼地的汇流面。
2. **D8 流向**：对每格在 8 邻域中选 `filled` 最低且比自身低 `>1e-6` 的邻居作为接收点 `receiver`；无则 `−1`（边界出口）。
3. **汇流顺序**：按 `filled` 降序排序（平局按索引升序），保证上游先处理。
4. **汇流面积（多流向 MFD）**：`accumulation[i]` 初始为 `cellArea = spacing²`；按 `filled` 降序，对每格把来水按 8 邻域中所有更低邻居的 `slope^1.1` 权重比例分配（`slope = drop/(spacing·距离系数)`），避免单流向 D8 的平行河道与方向锁定。
5. **侵蚀/淤积**（按顺序处理每格）：
   - 硬度修正：`erodibility = K0·(1 − 0.78·hardness)·fractureFactor`，`fractureFactor = 1 + 0.6·FractureDensity`（关闭 `FractureAnisotropyEnabled` 时为 1）；`sedimentCapacity = Kc·(1 − 0.7·hardness)·accumulation^m`。
   - 坡度 `slope = max(0, filled[cell] − filled[target]) / spacing`；实际高差 `actualDrop = elevation[cell] − elevation[target]`。
   - 仅当 `target ≥ 0`、`slope > 1e-5` 且 `elevation[cell] > seaLevel`（陆地）时执行：
     - **淤积（Exner）**：若上游来沙 `incoming = flux[cell]` 超过 `capacity = sedimentCapacity·slope^n`，超额 `excess = incoming − capacity`，沉积厚度 `deposit = min(excess·stepYears/cellArea, 0.5·max(0, actualDrop))`；抬高地形并把 `deposit·cellArea/stepYears` 从 `flux[cell]` 中扣除，避免倒坡。
     - **侵蚀（河流功率）**：否则若 `actualDrop > 0.01`，河流功率 `power = erodibility·accumulation^m·slope^n`，下切深度 `depth = min(power·stepYears, 0.45·actualDrop)`（Courant 限制防止切穿接收点）；再用输沙能力缺口限制 `depth = min(depth, max(0, (capacity − incoming)·stepYears/cellArea))`；下切并把 `depth·cellArea/stepYears` 加入 `flux[cell]`。
   - 质量收支累计 `eroded`、`deposited`。
6. **输运**：有接收点时 `outgoing = flux[cell]·(1 − 0.12)` 加到 `flux[target]`，`0.12` 作为悬移质输出计入 `suspended`（`flux·0.12·stepYears`）；无接收点则全部 `exported`。
7. 全部迭代结束后写回 `grid.Elevation`；质量残差 `residual = eroded − deposited − exported − suspended` 写入 `MassBalance`。

### 3.5 重力地貌过程 `MassWastingProcess`

**位置**：`EcoNext/Processes/Erosion/MassWastingProcess.cs`；`Id = terrain.erosion.mass_wasting`，`Version = 4`，依赖 `terrain.erosion.fluvial`

**算法**：迭代 `GeologicalTime.Iterations(settings, 40, 160)`，单步 `stepYears`。

1. **坡面扩散**（线性扩散方程 `∂h/∂t = D∇²h` 的显式格式）：
   - 扩散系数 `D = 0.006·(1 − 0.5·hardness)·(0.5 + permeability)` m²/yr（越硬越小、渗透性越高越大）；
   - Courant 数 `rate = min(0.2, D·stepYears/spacing²)`；
   - 5 点拉普拉斯 `∇²h = h_W + h_E + h_S + h_N − 4h_C`；
   - 累积 `delta += rate·∇²h` 后一次性加到高程（避免同一步内原地更新导致方向偏差）。
2. **临界坡角滑塌**：在扩散后的地形上，对每格与其东、北邻格各做一次 `Transfer`：
   - 取较高格 `high`、较低格 `low`，高差 `Δ`；
   - 稳定高差 `stable = tan(安息角[high])·spacing`；若 `Δ > stable`，超额 `excess = Δ − stable`；
   - 搬运量 `amount = excess·0.16·(1 − 0.35·hardness[high])`，从 `high` 减、给 `low` 加（同样先写 `delta` 再统一应用）。
3. **边界混合** `ApplyBoundaryBlend`：仅对核心区，边缘宽度 `transition = max(2, min(HaloSize, CoreSize/4))`；距核心边缘距离 `d` 的平滑权重 `w = SmoothStep(0, transition, d)`；`elevation = Lerp(BaseElevation, elevation, w)`，使侵蚀位移在模拟区边缘连续归零；调整量之和写入 `MassBalance.BoundaryAdjustment`。

### 3.6 海岸过程 `CoastalErosionProcess`

**位置**：`EcoNext/Processes/Coastal/CoastalErosionProcess.cs`；`Id = terrain.coastal.marine`，`Version = 4`，依赖 `terrain.erosion.mass_wasting`

**参数**：开阔度半径 `2` 格，开阔度阈值 `0.08`，等效风区 `F0 = 50 km`，波能效率 `0.004`，岩石破碎能密度 `5e7 J/m³`，时长 `durationYears = 30·√Scale`。

**算法**（仅核心区，且高程在 `[seaLevel − 2·垂直体素, seaLevel + 1.5·垂直体素]` 的海岸带内）：

1. **开阔度**：5×5 邻域内低于海平面的格数占比 `openness`；`< 0.08` 跳过。
2. **风场与波向**：有大气模型时采样海平面处的风，`windSpeed = max(2, |wind|)`，方向单位化；否则用 `PrevailingWind`、风速 6 m/s。洋流速度仅用于微调有效波能（`0.85 + 0.15·min(1.5, |u|)`）。
3. **SMB 风浪公式**：
   - 有效风区 `F = F0·max(0.15, openness)`，无量纲风区 `X = gF/U²`；
   - 有效波高 `H_s = 0.283·(U²/g)·tanh(0.4·X^0.75)`；
   - 有效周期 `T = 2πU/g·max(0.2, tanh(0.077·X^0.25))`；
   - 深水波功率 `P = ρ_w·g²·H_s²·T/(64π)` W/m。
4. **岸线暴露度**：由高程中心差分得到指向低处的法线 `n = (−(h_E−h_W), −(h_N−h_S))` 归一化；`exposure = 0.45 + 0.55·max(0, n·windDir)`。有效波能 `P_eff = P·exposure·(0.85 + 0.15·min(1.5, currentSpeed))`。
5. **波基面**：`waveBase = g·T²/(4π)`（约 L/2）。
6. **海崖后退**（`cellElevation > seaLevel`）：崖高 `H = max(1, elevation − seaLevel)`；后退速率
   `retreat = P_eff·SecondsPerYear·0.004 / (5e7·max(0.15, hardness)·H) · durationYears`；单步下切 `cut = min(0.75·垂直体素, retreat)`；超过阈值 `0.02·垂直体素` 才应用：降低高程，硬度衰减 `hardness − 0.06·cut/垂直体素`（下限 0.15），粒径按波功率 `>1500` 取 0.03 m 否则 0.006 m。
7. **水下浅水**（`elevation ≤ seaLevel`）：水深 `d = seaLevel − elevation`，超过波基面不扰动；能量按指数衰减 `E = P_eff·exp(−d/waveBase)`：
   - `E > 1200`：冲刷（床面变深），`scour = min(d, min(0.5·垂直体素, ((E−1200)/1200)·0.4·垂直体素·(1−0.75·hardness)))`，粒径 0.024 m；
   - `E ≤ 1200`：沉积，上限 `cap = seaLevel + 0.2·垂直体素 − elevation`，`deposit = min(0.6·垂直体素, ((1200−E)/1200)·0.5·垂直体素)·(1−0.4·hardness)` 再受 `cap` 限制；粒径 `E<400` 为 0.0008 m（细泥）否则 0.004 m（粉砂）。
   - 小于阈值 `0.02·垂直体素` 的改动忽略。

### 3.7 冰川过程 `GlacialErosionProcess`

**位置**：`EcoNext/Processes/Glacial/GlacialErosionProcess.cs`；`Id = terrain.glacial.ice`，`Version = 3`，依赖 `terrain.erosion.mass_wasting`、`terrain.coastal.marine`

**参数**：雪线 `SmoothStep(10, 2, T)`，融化阈值 `5.5 °C`，度日因子 `0.2 m/yr/°C`，冰密度 `900 kg/m³`，Glen 指数 `n=3`，`A = 2.4e-24 Pa⁻³s⁻¹`，伪时间步 `10 yr`，磨蚀系数 `1.2e-5`，单步最大侵蚀 `2.2` 体素，最小冰厚 `3 m`，冰碛阈值 `30 m`。

**算法**：

1. **物质平衡**（每格）：
   - `snowFraction = SmoothStep(10, 2, T)`；`precip = P·0.001`（m/yr）；
   - 积累 `accumulation = precip·snowFraction·0.9`；
   - 消融 `ablation = max(0, T − 5.5)·0.2`；
   - `balance = elevation < seaLevel ? 0 : accumulation − ablation`；记录 `ablationRate` 与 `rainRate = precip·(1−snowFraction)`。
2. **冰流**（Glen 流变，迭代 `GeologicalTime.Iterations(settings, 80, 220)` 次至准稳态）：
   - 每轮先更新冰厚 `H = max(0, H + balance·10)`；海平面以下 `H = 0`。
   - 计算 Glen 系数 `glenFactor = (2A/(n+2))·SecondsPerYear·(ρ_ice·g)^n`；
   - 对每个有冰格（`H > 0.01`）：冰面 `s = elevation + H`；在 8 邻域中找使 `(s − (elevation[next] + H[next]))/dist` 最大的最陡下降方向（对角距离 `√2·spacing`）；
   - 深度平均流速 `u = glenFactor·H^(n+1)·S^n`，上限 `2000 m/yr`；
   - 搬运比例 `min(0.45, u·10/spacing)`（Courant 限制），`moved = H·比例`，从本格减去，若接收点在海平面以上则加上（入海即崩解损失）。
3. **磨蚀与冰碛**（仅核心区，`H > 3 m` 才有效，否则 `GlacierThickness=0`、`GlacierMelt=0`）：
   - 表面坡度 `S = √((h_E−h_W)² + (h_N−h_S)²)·0.5/spacing`；
   - 厚度因子 `thicknessFactor = clamp((H−3)/60, 0, 1)`；坡度因子 `slopeFactor = clamp(4S, 0.2, 1.5)`；
   - 速度取冰流步记录的 `flowSpeed`，没有则用 `glenFactor·H^(n+1)·max(1e-4, S)^n` 估算；
   - 磨蚀量 `erosion = min(2.2·垂直体素, 1.2e-5·speed·durationYears·thicknessFactor·slopeFactor)`，`durationYears = 20000·√Scale`；
   - 冰缘/消融区（`H < 30` 且 `balance < 0`）：沉积冰碛 `deposit = min(0.5·垂直体素, 0.35·erosion + 0.25·垂直体素·thicknessFactor)`，粒径 0.03 m；
   - 更新高程 `elevation − erosion + deposit`，写入 `GlacierThickness`、`GlacierMelt = ablationRate + rainRate`（作为下游融水补给）。

### 3.8 风成过程 `AeolianErosionProcess`

**位置**：`EcoNext/Processes/Aeolian/AeolianErosionProcess.cs`；`Id = terrain.erosion.aeolian`，`Version = 3`，依赖滑塌、海岸、冰川

**参数**：海平面空气密度 `1.225 kg/m³`，大气标高 `8400 m`，颗粒密度 `2650`，拖曳系数 `Cd = 0.003`，Bagnold `A = 0.1`、`C = 1.8`，单步风蚀上限 `0.6 m`；迭代 `Iterations(settings, 24, 120)`，单步 `StepYears`。

**算法**：

1. **风场预采样**：对网格内部每格按当前高程采样一次大气风矢量（风场随地形缓变，迭代内不重采样）。
2. **每轮迭代**（清空 `delta`）：
   - 跳过高程 `≤ seaLevel+1`、有地表水（`WaterDepth>0`）或冰厚 `>0.5` 的格；风速 `<1.5 m/s` 跳过。
   - **空气密度**：`ρ_a = 1.225·exp(−max(0, z−seaLevel)/8400)`。
   - **摩擦速度**：`u* = √Cd·U`。
   - **可搬运粒径**：`d = clamp(SedimentGrainSize, 5e-5, 6e-4)` m（粉砂至细砂）。
   - **临界摩擦速度（Bagnold）**：`u*t = A·√((ρ_s − ρ_a)/ρ_a·g·d)`；若 `u* ≤ u*t` 不侵蚀。
   - **输沙率**：`Q = C·(ρ_a/g)·u*³·(1 − (u*t/u*)²)` kg/(m·s)，体积输沙率 `q = Q/ρ_s` m²/s；等效年侵蚀深度 `depth = q·SecondsPerYear·stepYears/spacing`。
   - **上风遮蔽**：沿风的反方向回溯 1–3 格，`shelter = max((elevation[upwind] − elevation)/ (step·spacing))`；`exposure = 1 − SmoothStep(0.12, 0.7, shelter)`。
   - **可蚀性**：粒径越小越易蚀，`erodibility = 0.25 + 0.75·SmoothStep(0.02, 0.001, d)`；硬度抑制 `(1 − 0.75·hardness)`；干旱度 `dryness = SmoothStep(0.7, 0.2, moisture)`，`moisture = P/max(80, E+P)`；可蚀量上限 `available = 0.25·max(0, elevation − seaLevel − 0.5)`。
   - **风蚀量**：`eroded = min(min(depth, 0.6)·erodibility·(1−0.75·hardness)·exposure·dryness, available)`，`≤0.01 m` 忽略。
   - **顺风输运**：`windiness = SmoothStep(2, 14, speed)`；强风（>0.7）输运 2 格，否则 1 格；目标格 `round(x + dirX·steps)` 钳制在内部；沉积比例 `0.35 + 0.45·dryness`，其余（细粒）吹出模拟区；沉积量写入 `WindDeposit`。
   - **风选粒径**：侵蚀区残留粗粒 `max(原粒径, 0.012)`；沉积区 `windiness>0.75` 为 0.004 m（沙），否则 0.0006 m（粉砂/黄土）。
   - 本轮结束后把所有 `delta` 加到高程并截断到垂直范围。

### 3.9 区域地下水 `GroundwaterProcess`

**位置**：`EcoNext/Processes/Hydrology/GroundwaterProcess.cs`；`Id = terrain.groundwater.recharge`，`Version = 3`，依赖 `terrain.glacial.ice`

**参数**：蒸发对入渗的扣除系数 `0.35`，`K_min = 1e-8 m/s`，`K_max = 1e-2 m/s`，最小饱和厚度 `2 m`；迭代 `GeologicalTime.Iterations(settings, 60, 200)`。

**算法**：

1. **水力传导系数**：`K = K_min·(K_max/K_min)^permeability · SecondsPerYear`（对数映射，单位 m/yr）。
2. **初始水位与导水系数**：
   - 海平面以下格：`waterTable = seaLevel`，`T = K·2`；
   - 其他格：`humidity = clamp(P/1100)`，`d = 4 + 160·(1−humidity)^1.6·(1 − 0.55·permeability)`，`waterTable = max(seaLevel, elevation − d)`，`T = K·max(2, elevation − waterTable)`。
3. **入渗补给**：`potential = max(0, P − 0.35·E)·0.001`（m/yr）；冻结因子 `thaw = 0.2 + 0.8·SmoothStep(−6, 4, T)`；`recharge = potential·(0.08 + 0.35·permeability)·thaw`；若 `GlacierThickness > 1 m` 再乘 0.15；写入 `infiltration`。
4. **稳态 Darcy 方程** `∇·(T∇h) + R = 0` 的有限差分解（逐次迭代，Jacobi 风格：写入 `next` 后整体交换）：
   - 对每个陆地格（`elevation > seaLevel`），四个方向的界面传导率取**调和平均** `T_ij = 2·T_i·T_j/(T_i+T_j)`（串联介质等效传导率，避免高导与低导界面处通量高估）；
   - `h_new = (Σ T_ij·h_j + R·Δx²) / Σ T_ij`（`cellArea = spacing²`）；
   - 约束 `h_new ≤ elevation − 0.5`（不高于地表）且 `h_new ≥ seaLevel`（不与海平面脱节）；
   - 边界格与海洋格保持初值。
5. **输出**：重新计算 `T = K·max(2, elevation − water)`；对陆地格在 8 邻域中取最大水位降深梯度 `max((water − water_neighbor)/dist)`（对角距离 `√2·spacing`）；达西比流量 `q = K·|∇h|`（m/yr）写入 `GroundwaterFlow`；`WaterTable`、`Infiltration` 写回网格。

### 3.10 地表水文 `SurfaceHydrologyProcess`

**位置**：`EcoNext/Processes/Hydrology/SurfaceHydrologyProcess.cs`；`Id = terrain.hydrology.surface`，`Version = 14`，依赖滑塌、海岸、冰川、地下水

**参数**：填洼增量 `5e-4 m`，蒸发损失系数 `0.55`，最小产流 `0.05 m`，河道阈值 `7e5 m³/yr`，湖泊阈值 `24 m`，最小水深与河道水深 `16 m`，基流回归比例 `0.6`，河岸过渡宽度 `48 m`。默认不启用曲流经验偏移（`LegacyMeanderOffsetEnabled = false`）；旧版兼容管线可开启 `9.6 m` 正弦式噪声偏移。宽度/深度经验幂律与 D8 河道提取为已声明的能力缺口，将在 v0.5/v0.6 替换为 Manning/浅水方程与弯道环流。

**算法**：

1. **优先队列填洼（含海平面）**：四边格点入队，初始 `filled = max(elevation, seaLevel)`；出队后对 4 邻域未访问格 `filled[next] = max(elevation[next], seaLevel, filled[current] + 5e-4)`，并记录溢流父指针 `parent[next] = current` 与“通向求解域边界”标记 `openToBoundary`（被填高格继承父格，未填高格自身即内部溢流口）。这样所有洼地与海洋都有一条通往边界的溢流路径。
2. **初始流量**：
   - 地表有效径流 `surfaceWater = max(0, P − 0.55·E)·0.001`（m/yr）；
   - 融水 `melt = max(0, GlacierMelt)`；
   - 入渗 `infiltration = min(surfaceWater + melt, max(0, Infiltration))`；
   - 基流回归 `baseflow = 0.6·infiltration`；
   - 本地产流 `runoff = max(0, surfaceWater + melt − infiltration) + baseflow`（m/yr）；`discharge = runoff·cellArea`（m³/yr）；
   - 不再在区域边界单点注入邻区边界入流（旧做法在边界形成非物理直线河道与流量尖峰，并使相邻区域水文场突变）；跨界水量由 halo 汇流与采样端边界带淡入处理。
3. **汇流累积（D-∞）**：按 `filled` 降序排序；湖泊仅保留 `elevation ≥ seaLevel`、`!openToBoundary`（溢流口在域内）、`filled − elevation > 2 m`、`runoff > 0.05 m` 且 4 连通面积 ≥ 4 格的封闭洼地（剔除碎片化噪声坑）。对每格：
   - 若为**静水**（`elevation < seaLevel` 或属于保留湖泊）且有父指针，则把流量交给 `parent`；
   - 否则在 8 个相邻扇区中按 Tarboton 面法求最陡下降扇区（`s1 = (z0 − z_cardinal)/spacing`，`s2 = (z_cardinal − z_diagonal)/spacing`，`angle = atan2(s2, s1)`，夹在 `[0, π/4]`），坡度 `√(s1²+s2²)`，流量按 `angle/(π/4)` 分配给扇区两侧相邻格；无下降方向则交给 `parent`（或流出区域）。连续流向角使河道不再沿 8 个离散方向呈直线折线。
4. **河网提取与河道刻蚀**：
   - 跳过海洋与湖泊格；`discharge < 7e5 m³/yr` 不形成河道；在整块求解域（含 halo）刻蚀，保证跨区域一致；
   - 河宽 `width = clamp(9.92·(Q/1e5)^0.42, 22.4, 88) m`，再除以模拟网格间距换算为采样半径；
   - 河深 `depth = clamp(0.25 + 0.55·√(Q/7e5), 0.3, 2.4)·16 m`；
   - 河岸过渡宽度 `48 m`；横向权重按物理距离平滑衰减，并记录最高水面（默认无曲流偏移；仅旧版兼容管线启用 `9.6 m`、`304 m` 噪声偏移）。
5. **写回整块求解域（含 halo，供区域边界淡入使用；湖泊收支只统计核心区）**：
   - 静水格：水面 = `filled`；若现有水深不足 `1·垂直体素`，下切到 `filled − 垂直体素` 保证至少一个体素水深（浅海、湖泊）；干洼地（`filled − elevation` 不够或产流不足）保持干地；
   - 有河道刻蚀的格：`carved = newElevation − carve`：
     - 静水中：河槽下切但水面不低于原湖面（`surface = max(surface, riverSurface)`）；
     - 陆地且 `riverSurface − carved ≥ 1·垂直体素`：形成有水面的河槽，`surface = riverSurface`；
     - 否则为河岸过渡带：仅下切成干谷，`surface = carved`；
   - 写 `Elevation`、`WaterSurface = max(surface, newElevation)`、`WaterDepth = max(0, surface − newElevation)`、`Flow = discharge/cellArea`（等效产流深度，m/yr 量纲；查看器乘 1024 显示为 m³/yr 等效值）。

### 3.11 均衡过程 `IsostasyProcess`

**位置**：`EcoNext/Processes/Geology/IsostasyProcess.cs`、`IsostasyPhysics.cs`  
**接口**：`IIsostasyProcess`；`Id = terrain.geology.isostasy`，`Version = 3`，依赖 `terrain.hydrology.surface`

**物理模型**：岩石圈弹性薄板方程 `D∇⁴w + (ρm − ρinfill)·g·w = q`，`D = E·Te³/(12(1 − ν²))`（`E = 70 GPa`、`ν = 0.25`，`Te = IsostasyElasticThicknessMeters` 默认 20 km），`q = ρc·g·(Elevation − BaseElevation)` 为地表载荷变化（剥蚀为负、沉积/火山堆积为正），`ρinfill` 在陆上取 0、海面以下取 1000 kg/m³；向下挠曲为正，调整后 `Elevation −= w`、水面与地下水位同步调整，水深按写入后的水面与高程差重算（无水体格严格为 0）。

**求解**：

1. 局部 Airy 极限 `w = q / ((ρm − ρinfill)·g)`：当 `Te = 0` 或挠曲特征长度 `α = (D/k)^(1/4)` 不小于区域物理尺度时直接采用（区域内响应退化为局部均衡，避免未知边界外载荷干扰）。
2. 一般情形：载荷置于零填充周期网格中心（填充宽度 `≥ 2.5α`，FFT 尺寸为 2 的幂且不超过 2048），用二维 FFT 对双调和算子对角化：`ŵ = q̂/(D·|κ|⁴ + k0)`；随后以 `r = (k0 − k(x))·w` 做最多 3 次残差修正以处理海陆恢复系数差异。
3. 输出 `CrustalRootMeters = CrustalThickness·ρc/(ρm − ρc)` 与 `IsostaticAdjustmentMeters`；关闭 `IsostasyEnabled` 时不做任何调整。

### 3.12 物理化气候、水文与地表过程（v0.5）

**开关**：`PhysicalClimateEnabled`、`PhysicalHydrologyEnabled`、`PhysicalSurfaceProcessesEnabled`、`SoilGenesisEnabled`（默认开启）；`CoupledIterations`（默认 2，1–5）。关闭时各过程走 v0.4 及更早的兼容路径。

#### 3.12.1 地表能量平衡 `EnergyBalancePhysics`（`AnalyticClimateModel` v5、`AnalyticAtmosphereModel` v3）

- 年平均太阳辐射 `S = S0/4·(1 − 0.48·P2(sinφ))`，`P2(x) = (3x² − 1)/2`，`S0 = 1361 W/m²`。
- 反照率：海面 0.06、陆面 0.22，积雪向 0.75、海冰向 0.65 连续过渡；海冰覆盖率 `SmoothStep(−1.8, −5.8, SST)`。
- 云量 `clamp(0.08 + 0.75·SmoothStep(0.45, 0.95, RH) + clamp(2.5·迎风坡, 0, 0.3) + 0.12·海洋性, 0, 1)`。
- 短波净辐射 `(1−α)·S·(1 − 0.55·cloud^1.7)`；大气逆辐射 `εa·σTa⁴ + 0.25·cloud·σTa⁴`。
- 地表温度：二分求解 `(1−α)S + L↓ − εσTs⁴ − ρcpCHU(Ts−Ta) − ρLvCEU·max(0, qs(Ts) − qa) = 0`（风速下限 0.5 m/s），`qa = RH·qs(Ta)`。
- 云—降水微物理：`P *= (0.55 + 0.9·cloud)·(1 + 0.04·max(0, Ts − Ta))`；潜在蒸发由净辐射能量限制 `PET = max(0, Rn)·12.87 mm/yr`；融雪使用地表温度。
- 风场：`u = u10·(1 + 0.8·clamp(迎风坡, 0, 0.35))`；粗糙度 `z0` 由海面 0.0002 m / 裸地 0.03 m / 植被 0.15 m / 冰雪 0.002 m 连续插值；摩擦速度 `u* = κ·U/ln(10/z0)`。

#### 3.12.2 物理化水文 `HydrologyPhysics` / `PhysicalSurfaceHydrology`

- **Green-Ampt**：`F = Ks·t + ψ·Δθ·ln(1 + F/(ψ·Δθ))` 牛顿迭代求解（`F` 为累积入渗，m）；入渗率 `f = Ks·(1 + ψΔθ/F)`。`GroundwaterProcess` v4 以渗透性映射的饱和导水率、由粒径给出的吸力水头（细粒更大）与 `Δθ = 0.25` 计算年入渗容量，实际补给 `min(P − 0.35E, F)·解冻系数`。
- **产流**：`available = P + 融雪`；蓄满（地下水位 ≥ 地表 − 0.5 m）时入渗为 0；`I = min(available, 入渗容量)`；`ET = min(E, available − I)`；快速径流 `= available − I − ET`；基流 `= 0.6I`；深层净补给 `= I − 基流`。
- **汇流**：优先队列填洼（含海平面）→ 湖泊为溢流口在域内且连通面积 ≥ 4 格的封闭洼地（域边界截断的洼地直接流出，不再抬升为贴边巨型湖）；其余按 D-∞ 连续流向分配流量；不在边界单点注入邻区入流。
- **河槽水力几何**：`τc = 5 + 50·hardness`（Pa）；正常水深 `d = τc/(ρgS)`（上限 8 m）；河宽 `w = Q·n/(d^(5/3)·S^(1/2))`（`n = 0.035`，clamp 0.5–6 格）；对河道单元（`Q ≥ 7×10⁵ m³/yr`）按物理宽深并在网格分辨率下取 `d ≥ 1 格`、`w ≥ 1 格` 刻蚀代表河槽（保证粗精度世界河流以淡水体素呈现，v0.7 修复）；低流量可分辨河段按物理宽深刻蚀；核心区按 `w` 平滑刻蚀；水面取汇流面高程，非静水区水深不足一个输出体素时只保留干谷（`WaterDepth = 0`），避免亚体素水膜在体素地表形成碎片化淡水。
- **湖泊**：`Δh = (Q_in − E·A)/A`，蒸发不足时水位下降（不低于湖底）；湖泊蒸发计入实际蒸散发与蓄水变化。
- **区域边界一致**：`TerrainRegionData` 保留含 halo 的高程/水面/水深/流量；`RegionSampler` 在距区域核心边界 `halo` 格内，以本区解与相邻区域自身求解的 halo 值按 `0.5 + 0.5·smoothstep` 权重交叉淡入（边界处各半），消除独立求解的填洼/汇流差异造成的直线接缝；淡入后小于 `min(0.5 m, 0.5·体素)` 的薄膜水深归零。
- **水量收支标量**（`RegionGrid`）：`HydrologyPrecipitation/Melt/BoundaryInflow/Evaporation/Infiltration/Outflow/StorageChange`，恒等 `降水+融雪+边界入流 = 蒸散发+净入渗+出流+蓄水变化`。

#### 3.12.3 分级泥沙输运 `PhysicalFluvialErosion`（`FluvialErosionProcess` v8）

- 填洼 + MFD 汇流面积 + D8 输移，迭代次数按耦合轮次分摊，单步年数保持总地质时间守恒。
- 流量 `Q = A·r/31557600`（`r = max(0, P − 0.55E)·0.001 m/yr`），Manning 正常水深求边界剪应力 `τ = ρw·g·d·S`；Shields 临界剪应力 `τc,i = 0.047·(ρs−ρw)·g·d_i`（细粒 0.5 mm 悬移、粗粒 20 mm 推移质），起动率 `clamp(τ/τc,i, 0, 1)`；床沙组成由 `SedimentGrainSize` 经平滑过渡分为细/粗两类。
- 输沙能力 `Qc,i = Kc·(1 − 0.7·hardness)·A^m·S^n·share_i·mobility_i`；侵蚀按能力缺口比例分配至两类，淤积按各类来沙超能力部分沉积；细粒按 12% 悬移输出，其余输出模拟区；质量残差写入 `MassBalance`。

#### 3.12.4 边坡力学与重力地貌 `SlopeStabilityPhysics` / `PhysicalMassWasting`（`MassWastingProcess` v5）

- 蠕移扩散系数 `D = 0.006·(1 − 0.5h)·(0.5 + 渗透性)·(0.5 + 0.8·exp(−T²/32) + 0.4·土壤水分)`，显式格式 Courant ≤ 0.2。
- 无限边坡安全系数 `FS = [c′ + (γz·cos²β − u)·tanφ]/(γz·sinβ·cosβ)`；`z = 3 + 12(1 − hardness)`、`c′ = 2000 + 15000·hardness` Pa、`γ = 1800 kg/m³`、`φ` 为安息角、`u = ρw·g·max(0, 地下水位 − (地表 − z))`；`FS < 1` 时失稳深度 `z·min(1, 0.5(1−FS)) + 0.2`。
- 失稳体积沿最陡下降路径搬运，直到坡度小于 `tan(0.6φ)`，沿程按 `1/(1 + 距离/(3Δx))` 权重沉积并记录 `LandslideEroded/DepositedCubicMeters`（相等，质量守恒）；边缘仍做边界混合。

#### 3.12.5 海岸、冰川、风成、岩溶与土壤

- **海岸** `CoastalPhysics` / `PhysicalCoastalErosion`（`CoastalErosionProcess` v5）：`H = 0.283U²/g·tanh(0.4(gF/U²)^0.75)`、`T = 2πU/g·max(0.2, tanh(0.077(gF/U²)^0.25))`；CERC `Q = 0.39·(ρw g H²/8)·(gT/4π)·sinαcosα / ((ρs−ρw)g(1−p))`；沿岸方向取风向旋转 90°（按半球），通量梯度 `∂Q/∂s` 驱动 `Δz = −(∂Q/∂s)·Δt/(1−p)`（单步上限 0.75/0.5 个垂直体素），记录侵蚀/沉积/输出体积。
- **冰川** `GlacialPhysics` / `PhysicalGlacier`（`GlacialErosionProcess` v4）：`u = (2A/(n+2))(ρg)^n H^(n+1) S^n·秒/年`（上限 2000 m/yr）；年物质平衡 `= P·0.001·雪比例·0.9 − max(0, T − 5.5)·0.2`；`ELA = (T_sea − 5.5)/0.0065`；逐迭代累计积累/消融并沿最陡表面坡输运，入海即崩解；严格 `积累 − 消融 − 崩解 = 期末冰体积`。
- **风成** `AeolianPhysics`（`AeolianErosionProcess` v4）：`u*t = 0.1√((ρs−ρa)/ρa·g·d)`、`Q = 1.8(ρa/g)u*³(1 − (u*t/u*)²)`、粉尘通量 `F = 1e-4·Q·细粒含量`，记录 `DustEmitted/DepositedKilograms`（50% 近源沉降）。
- **岩溶** `KarstPhysics`（`KarstChemicalWeatheringProcess` v5）：`Pco2 = 4e-4·(1 + 30·SmoothStep(−5,20,T)·湿度)`；`Ceq = cbrt(K1·Kc·KH·Pco2/(4K2))`（`KH` 随温度降低、`K1/K2` 随温度升高，呈逆行溶解度）；溶蚀速率 `= 2e-5·Ceq/Ceq_ref·(1 + 0.5u)·(1 − Ω)`。
- **土壤雏形** `SoilPhysics` / `SoilProcess`：水分桶 `(P − min(E, 0.8P))/(0.08 + 0.22·黏粒比例)`；风化 `湿润度·(0.3 + 0.7·SmoothStep(−5,25,T))·(1 − 0.4h)`；有机质 `0.6·生产力/(0.02·e^{0.07(T−10)}·(1+0.5θ))`；盐分 `(0.2 + 3·干旱度)·(0.25 + 0.75·风化)·(1 + 2·近岸)·(1 − 0.7·min(1,P/1.5))`。

#### 3.12.6 耦合闭环 `TerrainWorld.BuildRegion`

- 轮数 `R = clamp(CoupledIterations, 1, 5)`；若管线无 `ParticipatesInCoupling` 过程则退化为 1 轮。
- 第 0 轮执行全部区域过程；第 r>0 轮仅重执行参与过程（河流侵蚀、重力地貌、地下水、地表水文、均衡、土壤），每轮之间 `RefreshRegionalClimate` 按当前高程以 2 格步长采样气候并双线性插值刷新降水、气温与蒸发（气候↔地形反馈）。
- 参与过程按轮次均分迭代次数与单步时间（`iterations = round(total/R)`，`stepYears = 总时间/(iterations·R)`），总地质时间守恒；均衡与地下水为幂等重算（均衡记录上次调整量并只施加增量）。

---

## 4. 体素层过程

默认顺序：`VoxelDensityProcess` → `VoxelMaterialProcess` → `KarstChemicalWeatheringProcess`。

### 4.1 体素密度 `VoxelDensityProcess`

**位置**：`EcoNext/Voxels/VoxelDensityProcess.cs`；`Id = terrain.voxel.density`，`Version = 4`，依赖 `terrain.hydrology.surface`

**算法**（遍历存储区含 halo 的每列）：

1. 通过 `RegionSampler.Sample(globalX, globalY)` 得到地表高程、坡度、岩性硬度、冰川厚度。
2. **细节振幅**：
   - 安息角对应坡度 `talusSlope = tan(安息角)`；
   - 出露因子 `exposed = SmoothStep(0.12·talusSlope, 0.85·talusSlope, 坡度)`（平坦处细节弱，中等以上坡度即有起伏）；
   - `amplitude = 6.72 m·SurfaceDetailStrength·exposed·(0.5 + 0.5·hardness)`；
   - 冰川覆盖处（`iceThickness > 0`）振幅乘 0.3，冰面更平滑。
3. **顶面高程**：`surface = elevation + iceThickness`。
4. **每个体素 z**：
   - 有符号距离 `baseDensity = surface − worldZ`；
   - 垂直衰减 `attenuation = exp(−|baseDensity|/24 m)`；
   - 三维细节使用固定物理尺度：水平 `43.2 m`、垂直 `56 m`，不随输出精度改变；
   - `density = baseDensity + detail·amplitude·attenuation`；
   - 边界保护：`worldZ > MaximumElevation` 强制 `≤ −1`（空气），`worldZ < MinimumElevation` 强制 `≥ 1`（实体）。
5. 写入 `Densities`（此时材料 ID 尚未赋值）。

### 4.2 体素材料与土壤 `VoxelMaterialProcess`

**位置**：`EcoNext/Voxels/VoxelMaterialProcess.cs`  
**接口**：`ISoilFormationProcess`；`Id = terrain.voxel.material`，`Version = 13`，依赖 `terrain.voxel.density`

**算法**（逐列）：

1. **列级量**：
   - `moisture = clamp(P / max(300, 900 + 55·max(0, T)))`；
   - `deposition = SmoothStep(1.1, 0.04, slope) · SmoothStep(1.0, 8.0, Flow)`（平缓且流量大处沉积强）；
   - **成土速率** `soilProduction = 4e-4·(0.2 + 0.8·moisture)·(0.4 + 0.6·permeability)`（m/yr）；
   - **侵蚀速率** `erosionRate = 1e-5·slope·(1 + 0.5·√(max(0, Flow)/1e5))`；
   - **Heimsath 稳态土壤厚度**：`h = (1/k)·ln(1 + k·P0/(ρ_s·E))`，实现中 `k = 3.3 /m`（特征深度约 0.3 m），`h = min(8, ln(1 + 3.3·soilProduction/max(1e-6, erosionRate))/3.3) + 1.2·deposition + 0.5·WindDeposit`；再乘陡坡折减 `(1 − SmoothStep(0.45, 1.9, slope))`。
2. **逐体素**：
   - **密度 ≤ 0（非实体）**：`worldZ ≤ seaLevel` → `SaltWater`；否则若 `WaterDepth > 0` 且 `worldZ ≤ WaterSurface` → `FreshWater`；否则 `Air`。密度保留 `max(density, −32 m)`：地表附近保留真实负密度幅值供 Marching Cubes 线性插值得到连续高程，远离地表后钳制为常数以维持纯空气区块可压缩。
   - **密度 > 0**：按世界坐标采样 `Geology.Sample` 得 `LithologyMix`；
     - **岩性选择** `SelectFromMix`：取占比 > 0.04 的前 4 种岩性（插入排序维护降序）；对每个候选计算三维连贯噪声分数 `score = fraction·(1 + 0.7·Simplex2(x/160 + mat·19.7, (y + 0.7z)/160 − mat·11.3, seed+613))`，取分数最高者；无候选则用 `DominantMaterialId`。这样同一位置可混合多种岩性，又不会退化为逐体素随机噪点。
     - **覆盖优先规则**：
       1. 冰川：`GlacierThickness > 0` 且 `worldZ > elevation + 0.01` 时，顶部 9.6 m 为 `Snow`，其下为 `Ice`；
       2. 火山：`VolcanicThickness > 0` 且 `worldZ > (elevation − VolcanicThickness) − 0.01` 时用 `BedrockMaterialId`（火山过程写入的岩性）；
       3. 土壤带：`depth = elevation − worldZ ≤ soilDepth` 时用 `SelectSurfaceMaterial`；
       4. 否则为 `bedrock`（岩性选择结果）。
   - 校验材料 ID 在调色板内。
3. **地表覆盖材料** `SelectSurfaceMaterial`（以多尺度噪声 `wobble = Fbm2(x/1.4km, y/1.4km, seed+701, 4)·0.20 + Fbm2(x/260, y/260, seed+709, 3)·0.07` 扰动各阈值，使覆盖边界呈自然斑块）：
   - 积雪：`snow = SmoothStep(2, −7, T)`，`> 0.55` 时 `T < −22 °C` 为 `Ice`，否则 `Snow`；
   - 滨海/干旱沙：`shore = (1 − SmoothStep(1.5, 9, |elevation − seaLevel|))·(1 − SmoothStep(0.15, 0.45, slope))`；`aridity = SmoothStep(550, 120, P)·SmoothStep(8, 28, T)`；`shore > 0.5+0.4·wobble` 或 `aridity > 0.62+wobble` → `Sand`；
   - 风积沙：`WindDeposit > 0.35` 且 `aridity > 0.2` → `Sand`；
   - 冲积区：`deposition = SmoothStep(0.10, 0.02, slope)·SmoothStep(600, 1500, Flow)`；`deposition > 0.62+0.3·wobble` 或 `WaterDepth > 0` 时按粒径分选：`< 0.0006` → `Clay`，否则 `Sand`；
   - 陡坡露岩：`exposed = SmoothStep(0.85, 2.3, slope)`，`> 0.62+0.10·wobble` → 基岩；
   - 地表覆盖：体素表面统一为 `Soil`；植被由 v0.8 生态位模拟独立输出（`GrassSod` 保留在调色板但默认不放置，避免草皮碎片化斑点）。
   - 土层厚度下限 `max(soilDepth·(1−SmoothStep(0.45,1.9,slope)), 18.4 m)`，使用固定米制覆盖厚度。

### 4.3 岩溶化学溶蚀 `KarstChemicalWeatheringProcess`（`Version = 4`）

**位置**：`EcoNext/Voxels/KarstChemicalWeatheringProcess.cs`；`Id = terrain.voxel.karst`，依赖 `terrain.voxel.material`；v0.4 在 `FractureAnisotropyEnabled` 开启时把区域断层节理密度叠加到三维裂隙场：`fracture = clamp(fracture + 0.3·FractureDensity)`。

**位置**：`EcoNext/Voxels/KarstChemicalWeatheringProcess.cs`  
**接口**：`IChemicalWeatheringProcess`；`Id = terrain.voxel.karst`，`Version = 3`，依赖 `terrain.voxel.material`

**参数**：灰岩溶蚀基准速率 `2e-5 m/yr`（约 0.02 mm/yr），岩石密度 `2650 kg/m³`，抗拉强度 `σ_t = 2e6 Pa`，最小裂隙开度 `0.25`，`CaveStrength`（`WorldSettings`，默认 0.65）为全局强度系数。

**算法**（遍历存储区每列，`CaveStrength ≤ 0` 或地质时间为 0 时跳过）：

1. **列级量**：`rechargeFactor = clamp(0.2 + P/1200, 0.1, 1.6)·(0.5 + 0.5·permeability)`；取区域地下水位 `waterTable`。
2. **逐体素**（仅实体，深度范围为 `64..1400 m`）：
   - 采样岩性并跳过溶解度 `< 0.15` 的位置；饱和带与包气带的特征距离分别为固定 `128 m`、`64 m`。
   - **累计溶蚀深度**：`2e-5·solubility·rechargeFactor·zoneFactor·GeologicalTimeYears·CaveStrength`（m）。
   - **三维裂隙网络**：`fracture = Fbm3(x/220, y/220, z/140, seed+151, 3)·0.5 + 0.5`；所需张开宽度为 `16 m·(1−fracture)`。
   - **顶板稳定性**：半跨度 `a = 16 m·(0.5+1.5·fracture)`，`t_crit = ρga²/σ_t`；顶板不足时以基岩角砾回填，否则形成空气或淡水洞穴。所有长度均不随输出精度变化。

因此溶洞随地质时间自然经历“裂隙溶蚀 → 成洞 → 顶板变薄塌陷消失”的演化，不依赖地貌阶段枚举。

### 4.4 整块减采样与逐采样生成

**位置**：`EcoNext/Voxels/ChunkRepresentation.cs`、`VoxelSampleContext.cs`

- 所有区块先在调用方精度下计算完整 `(N+2)³` 核心与 halo 采样。默认过程实现 `IVoxelSampleProcess`，按列复用区域、宏观地形、气候和岩性上下文，可直接向压缩器提供样本；含其他完整存储过程时使用 `VoxelBuildContext`。
- 全部密度和材料相同则输出 `Constant`，仅保存一个样本。否则按 2 的幂从最大倍率开始尝试 `M=N/2、N/4…`，整个区块只选一种 M。
- 候选核心取自确定的原始网格点，正 halo 保留世界坐标中的共享边界样本。上采样密度采用三线性插值，材料采用最近样本。
- 逐原始采样验证 `|density reconstructed−density source| ≤ ε` 且材料完全一致；首个满足条件的最低采样数候选成为 `Downsampled`，否则保持 `Full`。
- `Core`、完整存储和 `GetCell` 按需重建 N 精度视图；缓存只保存压缩表示及其内容指纹。

---

### 3.13 河曲迁移 `MeanderPhysics` / `MeanderMigrationProcess`（v0.6）

- **弯道环流与侧蚀**：外岸剪切应力 `τ_outer = ρ·g·d·S·(1 + 2·W/R)`（`R` 为曲率半径）；侧蚀速率 `= 0.002·max(0, τ_outer − τc)/bankStrength`（`τc = 5 + 50·hardness`，`bankStrength = 0.4 + 1.2·hardness`）。区域网格上对河道单元由上下游流向转向估算曲率，外岸单元侵蚀后退、内岸单元点坝沉积（沉积体积不超过侵蚀体积），边缘按 `SmoothStep` 衰减避免区域接缝；记录 `MeanderEroded/DepositedCubicMeters`。
- **中心线演化**：线性弯曲算子 `∂y/∂t = −A·∂²y/∂s² − B·∂⁴y/∂s⁴`（`A = 0.05·√Q·W/bankStrength`，`B = 1.5·A·W²`），正弦模态精确积分 `σ(k)=A·k²−B·k⁴`，最快增长波长 `λ* = 2π√(2B/A) ≈ 10.9·W`；振幅增长到非相邻河段间距 `< 1.2·W` 时截弯取直并计数牛轭湖（`MeanderPhysics.SimulateCenterline`）。

---

### 4.5 洞穴次生沉积与风蚀磨蚀（v0.6）

#### 4.5.1 `SpeleothemProcess`（`terrain.voxel.speleothem` v2）

- 仅对岩溶空腔体素（空气或淡水，密度 ≤ 0，地表以下）生效；通过列剖面缓存（`ConditionalWeakTable` 按列缓存，按需计算邻列）向上/下搜索洞顶/洞底固体边界。
- 滴率 `Q = P·recharge·aperture·head·1000` L/yr，`aperture = 0.0003 + 0.002·fracture`（与岩溶相同裂隙场），`head = 地表 − 洞顶`；邻列洞顶更低（凹处）时按 `0.5 + (avg−ceiling)/Δz·0.25` 汇聚/竞争。
- 水化学：`Ca_in = Ceq(T, Pco2_soil)·1.15`，`ΔC = Ca_in − Ceq(T, 2·Pco2_atm)`；沉积速率 `R = Q·ΔC·0.1/2700·10`（m/yr）。
- 有效时间 `T_eff = GeologicalTimeYears·CaveStrength·0.02`；石钟乳长度 `L_s = R·T_eff`、石笋高度 `0.8·L_s`；`L_s + 0.8L_s ≥ H` 时形成石柱（`r = √(V/(πH))`），否则洞顶以下 `L_s` 与洞底以上 `0.8L_s` 内充填次生方解石（`VoxelMaterials.Calcite`）。

#### 4.5.2 `AbrasionPhysics` / `AeolianAbrasionProcess`（`terrain.voxel.abrasion` v2）

- 跃移通量 `q(h) = q0·exp(−h/0.35 m)`；磨蚀速率 `= 2e-10·q(h)·(1−hardness)²·(0.5+defect)·秒/年`（m/yr），`defect` 为区域断层节理密度；有效时间 `GeologicalTimeYears·0.01`。
- 体素过程仅作用于干旱区（湿度 < 0.45）近地面（区域地表以上 −1..3 m）实体：上风邻列为空时形成迎风面，沿风向统计暴露深度，磨蚀深度大于距迎风面距离时侵蚀为空气；`SimulateOutcrop` 二维模拟验证高度衰减通量 + 硬帽软基产生悬挑。

---

### 3.14 地表环境场 `EnvironmentProcess` / `EnvironmentPhysics`（v0.7）

- **土壤理化**：质地 `(sand, silt, clay)` 由粒径与风化指数连续分配并归一化；容重 `1250 + 420·clay − 380·SOM/40`（clamp 850–1900 kg/m³）；孔隙度 `1 − bulk/2650`；持水特征 `wp = 0.04 + 0.28·clay + 0.05·silt`、`fc = wp + 0.06 + 0.20·clay + 0.12·silt`（clamp ≤ 孔隙度）；pH `7.2 − 1.8(淋洗−0.5) + 0.8(1−淋洗) + 0.6·碳酸盐缓冲 − 0.25·风化`（4.5–9）；CEC `3 + 45·clay + 0.45·SOM`；全氮 `SOM·0.058/矿化因子`；有效磷/钾随风化、有机质、黏粒与 pH 连续增长；土壤厚度为成土生产与侵蚀的稳态平衡。
- **盐分收支**：海盐沉降 `0.004·marine·(0.4+0.6·wind/12)`、风化盐基 `0.006·weathering`、毛细上升 `0.015·浅水位·干旱度`；淋洗 `= 输入·clamp(1.6·P/(P+E), 0.05, 0.95)`；`蓄量变化 = 输入 − 淋洗`；电导率 `EC = 0.1 + 5·输入/(淋洗水 + 0.05)`（clamp 0–20 dS/m）。氮素收支 `Δ = 沉降 + 固氮 − 淋洗 − 反硝化`。
- **微气候**：近地表温度 `T + (光照 − 0.45)·3`；GDD `= max(0, Tn − 5)·365`；季节振幅 `8 + 16·大陆度`；Tmin `= T − 振幅`；无霜期 `365·clamp(0.5 + T/(2·振幅))`；光照 `= clamp((0.7cosβ + 0.6sinβ·坡向对齐)·地形遮蔽)`（沿太阳水平方向步进 10 次判断遮挡）；风暴露 `= 风速·(0.5 + 0.5·地形暴露)`；稳定性 `clamp(1 − (β/安息角)^1.5 + 0.15·hardness)`。
- **查询**：`TerrainWorld.SampleEnvironment(worldX, worldY)` 双线性插值返回 `EnvironmentSample`；`EcoCellGrid`（默认 4 m）以单元中心采样，与体素精度解耦。

---

### 4.6 生态位模拟与植被（v0.8）

- **物种与适应度**：`PlantSpecies` 仅含通用性状（寿命、最大高度/冠幅、成熟生物量、LAI、比叶面积、根系深度、生长率、繁殖力、扩散距离、耐阴/耐火/耐干扰）与 `SpeciesFitnessProfile` 的 17 条因子响应曲线（温度、GDD、极端低温、降水、土壤水分、地下水埋深、光照、土壤厚度/质地/氮磷钾/pH/盐分、坡度、稳定性、风暴露）；`FitnessCurve` 提供线性/高斯与 `Unconstrained`，可替换自定义 `IFitnessFunction`。
- **静态适应度**：每个单元每个物种对非竞争因子求值；`Accumulate` 以 `min` 记录限制因子值、以 `Σ wᵢ·ln(max(fᵢ, ε))` 记录加权对数适应度；任一因子为 0（超出耐受范围）或生境为水/冰（`WaterDepth > 0.5 m` 或 `Glacier > 0.25 m`）时适应度为 0。综合方式由 `EcologySettings.Aggregation` 选择限制因子最小律或加权几何平均 `exp(logSum / Σw)`。
- **动态竞争**：每步由当前生物量推导覆盖度 `cover = min(1.2, B/B_mature)`、`LAI = MaxLAI·min(1.2, rel)`、株高 `H = MaxHeight·rel^0.33`。冠层遮阴按高于自身的物种 LAI 加权（同层/矮层按 0.15 权重），有效遮阴再乘 `(1 − 0.6·ShadeTolerance)`，光照 `L = SolarIllumination·exp(−k·shade)`；根系竞争按根系深度重叠 `overlap = min(d_s,d_t)/max(d_s,d_t)` 与邻居覆盖度求需求 `demand`，资源可用度 `= 1/(1 + CompetitionStrength·demand)`，作用于土壤水分与氮磷钾。
- **更新**：扩散采用四邻域混合 `seed = localSeed·(1−p) + neighborSeed·p`，`p = clamp(0.15·dt·DispersalDistance/(100·cellSize), 0, 0.25)`，含背景种子雨；生长 `ΔB_g = B·r·potential·max(0, 1−B/B_mature)·dt`；定殖 `B_recruit = seed·B_mature·establishment·potential·max(0,1−cover)`；死亡 `mortality = 1/Lifespan + (1−potential)·0.05 + disturbance·max(0, 1−0.5·FireResistance−0.5·DisturbanceTolerance) + 0.02·max(0, Σcover−1)`，死亡量 `B·(1−exp(−mortality·dt))`；显式欧拉后限幅 `[0, B_mature]`，并记录生产与损失使 `B_after − B_before = production − loss`。干扰基底由坡度、地表稳定性、风暴露、浅地下水与冰川给出，火灾项由干旱、温度与当前生物量（可燃物）给出。
- **输出**：`VegetationGrid` 汇总逐单元总覆盖度、LAI、地上生物量与碳（`× CarbonFraction`）、冠层高度、株数密度（`cover·10000/(π·CrownRadius²)`）、物种丰富度（覆盖度 > 1% 的物种数）、优势种、功能型生物量占比、干扰率；并暴露逐物种生物量/覆盖度/株数密度。群系名不是模拟输入，可由调用方根据组成统计只读派生。
- **查询与缓存**：`VegetationWorld` 以固定物理模拟间距（默认 16 m，与体素精度无关）在模拟区上运行 `NicheSimulator`，按模拟区坐标懒加载缓存；`TerrainWorld.SetVegetation` 更换物种列表/配置时释放旧缓存并生成含模型版本、物种性状与适应度曲线、配置参数的 SHA-256 指纹。

---

## 5. 采样、缓存与渲染算法

### 5.1 区域采样 `RegionSampler`

**位置**：`EcoNext/World/RegionSampler.cs`

- **坐标换算**：`simulation = global · VoxelSizeMeters / SimulationVoxelSizeMeters`，输出精度只决定查询位置，不改变模拟区尺寸。
- **区域定位**：`regionCoord = floorDiv(simulation, RegionSize)`，负坐标使用数学向下取整；区内采样由 `TerrainRegionData` 返回。
- **坡度**：`SampleLocal` 使用中心差分 `√((h_E−h_W)² + (h_N−h_S)²)·0.5`，再除以 `SimulationVoxelSizeMeters` 得到无量纲坡度。
- **插值**：整数与浮点输出坐标都映射到模拟网格；非整数位置对四角做双线性插值，`BedrockMaterialId` 取最近角点。

### 5.2 管线校验与指纹 `TerrainPipelineBuilder`

**位置**：`EcoNext/World/TerrainPipeline.cs`

- 收集全部过程后检查：ID 非空且唯一、`ProvidedFields` 无冲突、依赖均已注册。
- 三色 DFS：`state 1` 表示在栈上，再次访问即检测到环并抛出异常；`state 2` 完成；后序加入列表得到拓扑序。各层过程列表按该顺序稳定排序（`OrderBy`）。
- 指纹：`SHA256(按 Id 排序的 "Id:Version" 列表 + 按 Id 排序的材料定义 "Id:Name:Hardness:Solubility:Talus")`。
- 世界配置指纹：`SHA256(WorldSettings 所有影响输出的字段，R 格式往返字符串)`；`WorldDefinition.ConfigurationFingerprint = 配置指纹 + ":" + 管线指纹`，作为缓存键前缀。

### 5.3 区块并发与缓存 `TerrainWorld`

**位置**：`EcoNext/TerrainWorld.cs`

- `_chunks` / `_regions` 使用 `ConcurrentDictionary<TKey, Lazy<Task<T>>>` 合并同键构建；区块任务完成并写入存储后立即从 `_chunks` 移除，失败也可重试。
- `GenerateChunkAsync` 先查 `IChunkStore`，未命中再共享构建；`WaitAsync` 只取消当前等待者，不取消或移除其他调用仍在使用的任务。
- 默认 `MemoryChunkStore` 以压缩字节数计量，在锁内维护 LRU 链表，超容量时从尾部淘汰；内容指纹包含 N、M、类型、密度与材料。
- `StreamChunksAsync` 去重、校验并通过 Channel 按完成顺序输出；提前退出会取消等待并收尾。
- `ClearVolatileCaches` 清空内存与当前世界的存储条目；压缩前后均验证密度和材料有效性。

### 5.4 查看器渲染

**位置**：`EcoNext.Viewer/TerrainMapControl.cs`、`TerrainTile.cs`、`MapLayer.cs`

1. **视口变换（米制）**：`屏幕 = (世界米 − 中心)·scale + 视口尺寸/2`；`世界米 = 中心 + (屏幕 − 视口尺寸/2)/scale`，scale 为 px/m，缩放范围 `[0.02, 1024]` px/m，与体素精度无关；滚轮以鼠标为锚点：记录缩放前鼠标下的世界坐标，缩放后修正中心使该坐标仍在鼠标下。左键拖动按 `−Δ屏幕/scale` 平移中心。瓦片/概览均以 64 m 区块为单元，像素边界按 `区块米数·scale` 对齐。
2. **瓦片调度**：视口覆盖的区块列 `(tileX, tileY)` 中未加载且未失败的加入待生成列表，按到视口中心的距离升序、受 `MaxPendingRequests = 12` 与信号量（`CPU/2`）限制异步生成；完成或失败后回到 UI 线程刷新。
3. **地表材料瓦片（4× 超采样）**：
   - 对该列所有 Z 区块自上而下扫描每个采样列（可受截面高度限制），找到最上方非空气体素作为顶部材料；其下连续流体体素计数作为水深；再往下第一个非流体为地表 `groundZ`。
   - 每个体素列渲染为 4×4 子像素（8 m 分辨率）；顶部为流体时对水深做双线性插值后按 `d/10` 在浅/深水色间插值；顶部为固体时对含外圈 2 像素的连续高程场 `shadeHeights` 做双线性采样，以子像素中心差分求真实世界坡度法线 `n = (−(h_R−h_L)/Δx, −(h_U−h_D)/Δx, 1)`，与西北上方光源 `(−0.519, −0.519, 0.679)` 做 Lambert 点积，亮度 `clamp(0.30 + 0.95·lambert, 0.30, 1.35)`，乘到材料基色上。瓦片边界按整数像素精确对齐，外圈 2 像素使跨瓦片法线连续。
4. **标量瓦片**：按图层采样区域结果或解析模型（高程、水深、流量、降水、气温、板块距离/火山活动、蒸发、气压、湿度、风速、洋流流速），经色带插值 `Ramp` 上色；高程图层同样以 4× 超采样与双线性高程法线叠加 Lambert 光照；板块图层按 `PlateId` 取 HSV 色相、陆壳亮洋壳暗，并在距边界 52 km 内按边界类型（会聚红、张裂绿、转换黄）混合。
5. **地下密度瓦片**：统计所选高度区间 `[minZ, maxZ]` 内每列非空气、非流体体素占比，色带映射。
6. **宏观概览（顶部工具栏“概览”按钮手动切换）**：启用时以区块列为单元（每格取区块中心世界坐标）直接调用解析模型取色：板块/火山/风/气压/湿度/降水/气温/蒸发/洋流直接采样，其余图层以宏观初始高程着色；地下密度用宏观高程在区间内的线性占比近似。结果缓存为 `OverviewImage`，视野超出或图层变化时重建（限制 `MaxOverviewCells = 80000`）。
7. **矢量叠加**：风/洋流图层在屏幕网格（间距 56 px）上采样矢量，长度 `min(1, speed/scaleRef)·20 + 5` px（风 `scaleRef = 12`，洋流 `0.8`），绘制线段与箭头。
8. **色带**：`MapLayers` 中每图层定义若干 `(值, 颜色)` 停靠点，`Ramp` 线性插值 RGB。

### 5.5 无窗口截图 `EcoNext.Headless`

**位置**：`EcoNext.Headless/Program.cs`

- 解析命令行参数（图层、种子、中心、缩放、宽高、截面高度、密度区间、地质时间），构造 `TerrainWorld`；
- `scale < 1` 走概览路径：按区块列采样 `OverviewSampler.SampleColor`，用最近邻放大到目标尺寸；
- 否则走瓦片路径：计算视口覆盖区块列，并发调用 `TerrainTileBuilder.BuildAsync`（信号量限制并发），再用最近邻把每块位图绘制到输出位图；
- 保存 PNG 并打印摘要。

---

## 6. 过程参数速查

| 过程 | 关键参数 | 默认值 |
| --- | --- | --- |
| 板块构造 | 板块单元 / 边界半宽 / 热点单元 | 200 km / 52 km / 480 km |
| 宏观地形 | 大陆场倍频 / 细节振幅 / 截断 | 4 倍频(130 km) / 20–102 m + 中尺度切割 / 垂直范围±1体素 |
| 岩性分型 | 层理周期 / 成岩增硬 | 125 m / +0.04（深埋） |
| 火山 | 中心间距 / 最低活动度 | 3 km / 0.12 |
| 大气 | 递减率 / 摩擦 / Ekman 偏角 | 6.5 K/km / 0.62 / 25° |
| 洋流 | Cd / Ekman 深度 / 热膨胀 | 1.3e-3 / 50 m / 2.5e-4 |
| 气候 | 降水上限 / 蒸发上限 / 融雪系数 | 3000 mm/yr / 2800 mm/yr / 2.5 mm/(°C·d) |
| 水力侵蚀 | m, n / K0 / Kc / 悬移比例 / MFD 指数 | 0.5, 1.0 / 3.6e-6 / 0.25 / 0.12 / 1.1 |
| 重力滑塌 | 基准扩散系数 / 滑塌系数 | 0.006 m²/yr / 0.16 |
| 海岸 | 风区 / 波能效率 / 破碎能密度 | 50 km / 0.004 / 5e7 J/m³ |
| 冰川 | 度日因子 / Glen A, n / 伪时间步 | 0.2 m/yr/°C / 2.4e-24, 3 / 10 yr |
| 风成 | A, C / Cd / 单步上限 | 0.1, 1.8 / 0.003 / 0.6 m |
| 地下水 | K 范围 / 最小饱和厚度 / 蒸发扣除 | 1e-8..1e-2 m/s / 2 m / 0.35 |
| 地表水文 | 河道阈值 / 湖泊阈值 / 基流回归 / 河岸宽 / 曲流偏移 | 7e5 m³/yr / 24 m / 0.6 / 48 m / 9.6 m |
| 体素密度 | 细节振幅 / 衰减 / 水平与垂直尺度 | 6.72 m / 24 m / 43.2 m、56 m |
| 体素材料 | 成土 k / 稳态上限 / 最小覆盖 / 覆盖噪声 | 3.3 /m / 8 m / 18.4 m / 1.4 km + 260 m |
| 岩溶 | 溶蚀速率 / 抗拉强度 / 固定参考尺度 | 2e-5 m/yr / 2 MPa / 16 m |
