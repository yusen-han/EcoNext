using System.Numerics;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace EcoNext.Processes;

/// <summary>
/// 物理化地表水文：Green-Ampt 入渗与超渗/蓄满产流、D-∞ 连续流向汇流、基于临界起动剪应力与 Manning 公式的河槽宽深、
/// 湖泊蒸发—入流平衡与水位演化，并给出可闭合的陆面水量收支（降水+融雪+边界入流 = 蒸散发+净入渗+出流+蓄水变化）。
/// </summary>
internal static class PhysicalSurfaceHydrology
{
    // 8 个邻格方向，从正东开始逆时针每 45° 一个；偶数索引为正交邻格，奇数索引为对角邻格。
    private static readonly int[] DirectionX = [1, 1, 0, -1, -1, -1, 0, 1];
    private static readonly int[] DirectionY = [0, 1, 1, 1, 0, -1, -1, -1];
    private static readonly int[] NeighborX = [1, 0, -1, 0];
    private static readonly int[] NeighborY = [0, 1, 0, -1];

    private const double FillEpsilon = 0.0005;
    private const double MinimumSeaDepthMeters = 1.0;
    private const double BaseflowReturnFraction = 0.6;
    private const double DiagonalLength = 1.4142135623730951;
    private const double QuarterTurn = Math.PI / 4;
    // 小于该连通格数的洼地水体视为地形噪声坑，不形成地表湖（避免湖泊碎片化）。
    private const int MinimumLakeCells = 4;

    public static void Execute(RegionScaleContext context, CancellationToken cancellationToken)
    {
        var grid = context.Grid;
        var settings = context.World.Definition.Settings;
        var definition = context.World.Definition;
        var size = grid.Size;
        var length = checked(size * size);
        var seaLevel = (double)settings.SeaLevelMeters;
        var spacing = (double)definition.SimulationVoxelSizeMeters;
        var minimumRiverDepth = settings.VoxelSizeMeters;
        // 成湖最小水深取一个输出体素：更浅的洼地积水在体素化后会变成断续的蓝色斑点，按干地/土壤处理。
        var lakeThreshold = Math.Max(2.0, settings.VoxelSizeMeters);
        var cellArea = spacing * spacing;
        var rounds = Math.Max(1, context.CouplingRounds);
        var carveScale = 1.0;

        var elevation = new double[length];
        Array.Copy(grid.Elevation, elevation, length);
        var filled = new double[length];
        var parent = new int[length];
        var openToBoundary = new bool[length];
        // L0 边界条件：区域求解域外圈以 L0 粗层高程为开放出口（不取 L0 湖面，避免粗格湖面抬高整个区域形成伪湖泊）。
        var boundaryLevel = new double[length];
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            if (x != 0 && y != 0 && x != size - 1 && y != size - 1) continue;
            var worldX = grid.GlobalSampleX(x) * spacing;
            var worldY = grid.GlobalSampleY(y) * spacing;
            var coarse = context.World.SampleCoarseHydrology(worldX, worldY);
            boundaryLevel[x + y * size] = Math.Max(seaLevel, coarse.ElevationMeters);
        }
        FillDepressions(elevation, filled, parent, openToBoundary, boundaryLevel, size, seaLevel, cancellationToken);

        var runoff = new double[length];
        var discharge = new double[length];
        var deepRecharge = new double[length];
        var evapLand = new double[length];
        var meltVolume = 0.0;
        var precipVolume = 0.0;

        var vectorStart = 0;
        if (Avx2.IsSupported && Vector<double>.Count == 8)
        {
            var zero = Vector256<double>.Zero;
            var seaVector = Vector256.Create(seaLevel);
            var half = Vector256.Create(0.5);
            var milli = Vector256.Create(0.001);
            var baseflowFactor = Vector256.Create(BaseflowReturnFraction);
            for (var i = 0; i + 8 <= length; i += 8)
            {
                var precipMeters = Vector256.LoadUnsafe(ref grid.Precipitation[i]) * milli;
                var evapMeters = Vector256.LoadUnsafe(ref grid.Evaporation[i]) * milli;
                var melt = Vector256.Max(Vector256.LoadUnsafe(ref grid.GlacierMelt[i]), zero);
                var available = precipMeters + melt;
                var infiltrationCapacity = Vector256.Max(Vector256.LoadUnsafe(ref grid.Infiltration[i]), zero);
                var elevationVector = Vector256.LoadUnsafe(ref elevation[i]);
                var waterTable = Vector256.LoadUnsafe(ref grid.WaterTable[i]);
                // 蓄满产流：地下水位接近地表时不再入渗，超出的水分直接产流。
                var saturated = Vector256.ConditionalSelect(
                    Vector256.GreaterThan(elevationVector, seaVector),
                    Vector256.GreaterThanOrEqual(waterTable, elevationVector - half), zero);
                var infiltration = Vector256.ConditionalSelect(saturated, zero,
                    Vector256.Min(available, infiltrationCapacity));
                var evap = Vector256.Min(evapMeters, Vector256.Max(zero, available - infiltration));
                var quick = Vector256.Max(zero, available - infiltration - evap);
                var baseflow = baseflowFactor * infiltration;
                var runoffVector = quick + baseflow;
                runoffVector.CopyTo(runoff.AsSpan(i, 8));
                (infiltration - baseflow).CopyTo(deepRecharge.AsSpan(i, 8));
                evap.CopyTo(evapLand.AsSpan(i, 8));
            }

            vectorStart = length - length % 8;
        }

        for (var i = vectorStart; i < length; i++)
        {
            var precipMeters = grid.Precipitation[i] * 0.001;
            var evapMeters = grid.Evaporation[i] * 0.001;
            var melt = Math.Max(0.0, grid.GlacierMelt[i]);
            var available = precipMeters + melt;
            var infiltrationCapacity = Math.Max(0.0, grid.Infiltration[i]);
            var saturated = elevation[i] > seaLevel && grid.WaterTable[i] >= elevation[i] - 0.5;
            var infiltration = saturated ? 0.0 : Math.Min(available, infiltrationCapacity);
            var evap = Math.Min(evapMeters, Math.Max(0.0, available - infiltration));
            var quick = Math.Max(0.0, available - infiltration - evap);
            var baseflow = BaseflowReturnFraction * infiltration;
            runoff[i] = quick + baseflow;
            deepRecharge[i] = infiltration - baseflow;
            evapLand[i] = evap;
        }

        // 体积收支按索引顺序标量累加（保持与逐格顺序求和一致的舍入），并写入流量。
        for (var i = 0; i < length; i++)
        {
            discharge[i] = runoff[i] * cellArea;
            if (IsDomainCell(elevation[i], filled[i], seaLevel, runoff[i], lakeThreshold))
            {
                precipVolume += grid.Precipitation[i] * 0.001 * cellArea;
                meltVolume += Math.Max(0.0, grid.GlacierMelt[i]) * cellArea;
            }
        }

        // 湖泊仅保留溢流口位于求解域内部的封闭洼地，并剔除面积过小的噪声坑：
        // 被求解域边界截断的洼地直接沿填洼路径流出，不再被抬升成贴边巨型湖泊，避免区域边界接缝。
        var lakeCandidate = new bool[length];
        for (var i = 0; i < length; i++)
        {
            if (elevation[i] >= seaLevel && !openToBoundary[i] &&
                filled[i] - elevation[i] > lakeThreshold && runoff[i] > 0.05)
                lakeCandidate[i] = true;
        }

        var lake = FilterLakeComponents(lakeCandidate, size);

        var order = new int[length];
        for (var i = 0; i < length; i++) order[i] = i;
        Array.Sort(order, (a, b) =>
        {
            var comparison = filled[b].CompareTo(filled[a]);
            return comparison != 0 ? comparison : a.CompareTo(b);
        });

        // D-∞ 汇流：在 8 个扇区中取最陡下降扇区，按连续流向角把流量分配到该扇区两侧的相邻格。
        // 相比 D8 单向下游，河道不再沿 8 个离散方向呈直线折线，河网更自然且跨区域更连续。
        var steepestSlope = new double[length];
        for (var i = 0; i < length; i++)
        {
            if ((i & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            var cell = order[i];
            var x = cell % size;
            var y = cell / size;
            var standing = elevation[cell] < seaLevel || lake[cell];
            if (standing && parent[cell] >= 0)
            {
                discharge[parent[cell]] += discharge[cell];
                continue;
            }

            var z0 = filled[cell];
            var bestSlope = 0.0;
            var bestA = -1;
            var bestB = -1;
            var bestWeightB = 0.0;
            for (var k = 0; k < 8; k++)
            {
                var aDir = k;
                var bDir = (k + 1) & 7;
                var ax = x + DirectionX[aDir];
                var ay = y + DirectionY[aDir];
                var bx = x + DirectionX[bDir];
                var by = y + DirectionY[bDir];
                if ((uint)ax >= (uint)size || (uint)ay >= (uint)size ||
                    (uint)bx >= (uint)size || (uint)by >= (uint)size)
                    continue;
                var za = filled[ax + ay * size];
                var zb = filled[bx + by * size];
                double slope;
                double weightB;
                if ((k & 1) == 0)
                {
                    // aDir 为正交邻格，bDir 为对角邻格。
                    var s1 = (z0 - za) / spacing;
                    var s2 = (za - zb) / spacing;
                    var angle = Math.Atan2(s2, s1);
                    if (angle < 0)
                    {
                        slope = s1;
                        weightB = 0;
                    }
                    else if (angle > QuarterTurn)
                    {
                        slope = (z0 - zb) / (spacing * DiagonalLength);
                        weightB = 1;
                    }
                    else
                    {
                        slope = Math.Sqrt(s1 * s1 + s2 * s2);
                        weightB = angle / QuarterTurn;
                    }
                }
                else
                {
                    // aDir 为对角邻格，bDir 为正交邻格；流向角从 bDir 起算。
                    var s1 = (z0 - zb) / spacing;
                    var s2 = (zb - za) / spacing;
                    var angle = Math.Atan2(s2, s1);
                    if (angle < 0)
                    {
                        slope = s1;
                        weightB = 1;
                    }
                    else if (angle > QuarterTurn)
                    {
                        slope = (z0 - za) / (spacing * DiagonalLength);
                        weightB = 0;
                    }
                    else
                    {
                        slope = Math.Sqrt(s1 * s1 + s2 * s2);
                        weightB = 1 - angle / QuarterTurn;
                    }
                }

                if (slope > bestSlope)
                {
                    bestSlope = slope;
                    bestA = ax + ay * size;
                    bestB = bx + by * size;
                    bestWeightB = weightB;
                }
            }

            if (bestA >= 0 && bestSlope > 0)
            {
                steepestSlope[cell] = bestSlope;
                var water = discharge[cell];
                discharge[bestA] += water * (1 - bestWeightB);
                discharge[bestB] += water * bestWeightB;
            }
            else if (parent[cell] >= 0)
            {
                discharge[parent[cell]] += discharge[cell];
            }
        }

        // 河槽水力几何：临界起动剪应力决定水深，Manning 公式决定河宽；在整块求解域（含 halo）刻蚀，保证跨区域一致。
        var carve = new double[length];
        var channelDepth = new double[length];
        var roughness = HydrologyPhysics.DefaultManningRoughness;
        for (var cell = 0; cell < length; cell++)
        {
            if ((cell & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            if (elevation[cell] < seaLevel || lake[cell]) continue;
            var q = discharge[cell];
            if (q <= 0) continue;
            var x = cell % size;
            var y = cell / size;
            var slope = steepestSlope[cell];
            if (slope <= 1e-5) continue;

            var criticalShear = HydrologyPhysics.CriticalShearStressPascals(grid.Hardness[cell]);
            var physicalDepth = Math.Min(HydrologyPhysics.BankfullDepthMeters(criticalShear, slope), 8.0);
            var physicalWidth = HydrologyPhysics.BankfullWidthMeters(q, physicalDepth, roughness, slope);
            double depth;
            double width;
            if (q >= 700000.0)
            {
                // 河道（达到河道流量阈值）：按临界剪应力—Manning 物理宽深，并在网格分辨率下
                // 以不小于一个模拟格宽/深的代表河槽刻蚀，使河流在粗精度世界中仍以水体呈现。
                // 河槽至少 2.5 倍体素深，保证体素化后河道水体连续可辨（避免插值后断续成点）。
                depth = Math.Max(physicalDepth, spacing * 2.5);
                width = (double)Math.Max(Math.Clamp(physicalWidth, 0.5, spacing * 6), spacing);
            }
            else if (physicalWidth >= 0.3 * spacing)
            {
                // 低流量但河宽可分辨的河段：按物理宽深刻蚀。
                depth = physicalDepth;
                width = (double)Math.Clamp(physicalWidth, 0.5, spacing * 6);
            }
            else
            {
                // 坡面细沟流量不足，不刻蚀。
                continue;
            }

            var radiusCells = Math.Max(1.0, width * 0.5 / spacing + 0.75);
            var reach = (int)Math.Ceiling(radiusCells) + 1;
            for (var dy = -reach; dy <= reach; dy++)
            for (var dx = -reach; dx <= reach; dx++)
            {
                var nx = x + dx;
                var ny = y + dy;
                if ((uint)nx >= (uint)size || (uint)ny >= (uint)size) continue;
                var distanceCells = Math.Sqrt(dx * dx + dy * dy);
                var weight = (double)Noise.SmoothStep(radiusCells + 0.6, radiusCells - 0.6, distanceCells);
                if (weight <= 0.001) continue;
                var index = nx + ny * size;
                var amount = (double)depth * weight * carveScale;
                if (amount > carve[index]) carve[index] = amount;
            }

            if (depth > channelDepth[cell]) channelDepth[cell] = (double)depth;
        }

        double evapVolume = 0.0;
        double rechargeVolume = 0.0;
        double lakeEvapVolume = 0.0;
        double storageChangeVolume = 0.0;
        double routedOutflow = 0.0;

        for (var cell = 0; cell < length; cell++)
        {
            var sink = steepestSlope[cell] <= 0 && parent[cell] < 0;
            if (sink) routedOutflow += discharge[cell];
            if (IsDomainCell(elevation[cell], filled[cell], seaLevel, runoff[cell], lakeThreshold))
            {
                evapVolume += evapLand[cell] * cellArea;
                rechargeVolume += deepRecharge[cell] * cellArea;
            }
        }

        // 写入整块求解域（含 halo）：区域内保留局地河网细节，并在区域核心边界带内平滑收敛到 L0 基线，
        // 使相邻区域与下游过程看到同一套连续场。
        var halo = grid.HaloSize;
        var core = grid.CoreSize;
        var band = Math.Min(halo, core / 2);
        var minimumDepth = Math.Min(0.5, definition.VoxelSizeMeters * 0.5);
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var index = grid.Index(x, y);
            var local = x + y * size;
            var original = elevation[local];
            var standing = original < seaLevel || lake[local];
            var isLake = lake[local];
            var newElevation = original;
            var surface = original;
            if (standing)
            {
                surface = filled[local];
                if (original < seaLevel && surface - original < MinimumSeaDepthMeters)
                    newElevation = surface - MinimumSeaDepthMeters;
            }

            if (carve[local] > 0)
            {
                var carved = newElevation - carve[local];
                newElevation = carved;
                // 水面取本地汇流面（洼地蓄水/河面），不超过本地溢流位并保持不低于河床；
                // 非静水区不足一个输出体素深的河槽只保留干谷，避免毫米级水面在体素地表渲染成碎片化淡水。
                if (standing)
                {
                    surface = Math.Max(surface, carved);
                }
                else if (filled[local] - carved >= minimumRiverDepth)
                {
                    surface = filled[local];
                }
                else
                {
                    surface = carved;
                }
            }

            if (isLake)
            {
                var inflow = discharge[local];
                var depth = Math.Max(0.0, filled[local] - original);
                var evapVolumeCell = Math.Max(0.0, grid.Evaporation[local]) * 0.001 * cellArea;
                var levelChange = HydrologyPhysics.LakeLevelChangeMeters(inflow, grid.Evaporation[local], cellArea, depth);
                var lakeEt = Math.Min(evapVolumeCell, Math.Max(0.0, inflow + Math.Max(0.0, -levelChange) * cellArea));
                var overflow = Math.Max(0.0, inflow - evapVolumeCell);
                var deltaStorage = inflow - lakeEt - overflow;
                if (grid.IsCore(x, y))
                {
                    lakeEvapVolume += lakeEt;
                    storageChangeVolume += deltaStorage;
                }
                if (levelChange < 0) surface = Math.Max(newElevation, surface + (double)levelChange);
            }

            // 湖泊蒸发后若水深不足一个输出体素，则按干地处理，避免体素化后形成断续的蓝色浅水斑点。
            if (newElevation >= seaLevel && surface - newElevation < minimumRiverDepth)
                surface = newElevation;
            var localX = x - halo;
            var localY = y - halo;
            var weight = 1.0;
            if (band > 0)
            {
                var distance = Math.Min(Math.Min(localX + 0.5, core - 0.5 - localX),
                    Math.Min(localY + 0.5, core - 0.5 - localY));
                var t = Math.Clamp((distance - 0.5) / band, 0, 1);
                weight = t * t * (3 - 2 * t);
            }
            var worldX = grid.GlobalSampleX(x) * spacing;
            var worldY = grid.GlobalSampleY(y) * spacing;
            var coarse = context.World.SampleCoarseHydrology(worldX, worldY);
            var blendedElevation = coarse.ElevationMeters + (newElevation - coarse.ElevationMeters) * weight;
            var localSurface = Math.Max(surface, newElevation);
            var blendedSurface = coarse.WaterSurfaceElevationMeters +
                                 (localSurface - coarse.WaterSurfaceElevationMeters) * weight;
            blendedSurface = Math.Max(blendedSurface, blendedElevation);
            var blendedDepth = Math.Max(0.0, blendedSurface - blendedElevation);
            if (blendedDepth < minimumDepth)
            {
                blendedDepth = 0;
                blendedSurface = blendedElevation;
            }
            var localFlow = discharge[local] / cellArea;
            var blendedFlow = coarse.Flow + (localFlow - coarse.Flow) * weight;
            grid.Elevation[index] = blendedElevation;
            grid.WaterSurface[index] = blendedSurface;
            grid.WaterDepth[index] = blendedDepth;
            grid.Flow[index] = Math.Max(0.0, blendedFlow);
        }

        var retained = lakeEvapVolume + storageChangeVolume;
        context.Grid.HydrologyPrecipitationCubicMetersPerYear = precipVolume;
        context.Grid.HydrologyMeltCubicMetersPerYear = meltVolume;
        // 不再在区域边界单点注入粗排水估计的跨界入流：该做法会在边界形成非物理的直线河道与流量尖峰，
        // 并使相邻区域的水文场产生突变；跨界水量由 halo 汇流与采样端边界带淡入处理。
        context.Grid.HydrologyBoundaryInflowCubicMetersPerYear = 0;
        context.Grid.HydrologyEvaporationCubicMetersPerYear = evapVolume + lakeEvapVolume;
        context.Grid.HydrologyInfiltrationCubicMetersPerYear = rechargeVolume;
        context.Grid.HydrologyStorageChangeCubicMetersPerYear = storageChangeVolume;
        context.Grid.HydrologyOutflowCubicMetersPerYear = Math.Max(0, routedOutflow - retained);
    }

    private static bool IsDomainCell(double elevation, double filled, double seaLevel, double runoffMeters,
        double lakeThreshold) =>
        elevation > seaLevel ||
        (elevation >= seaLevel && filled - elevation > lakeThreshold && runoffMeters > 0.05);

    /// <summary>标记封闭洼地候选并剔除连通面积过小的噪声坑。</summary>
    private static bool[] FilterLakeComponents(bool[] candidate, int size)
    {
        var length = candidate.Length;
        var kept = new bool[length];
        var stack = new int[length];
        var component = new int[length];
        for (var start = 0; start < length; start++)
        {
            if (!candidate[start]) continue;
            var count = 0;
            var top = 0;
            stack[top++] = start;
            candidate[start] = false;
            while (top > 0)
            {
                var cell = stack[--top];
                component[count++] = cell;
                var x = cell % size;
                var y = cell / size;
                for (var d = 0; d < 4; d++)
                {
                    var nx = x + NeighborX[d];
                    var ny = y + NeighborY[d];
                    if ((uint)nx >= (uint)size || (uint)ny >= (uint)size) continue;
                    var next = nx + ny * size;
                    if (!candidate[next]) continue;
                    candidate[next] = false;
                    stack[top++] = next;
                }
            }

            if (count < MinimumLakeCells) continue;
            for (var i = 0; i < count; i++) kept[component[i]] = true;
        }

        return kept;
    }

    private static void FillDepressions(double[] elevation, double[] filled, int[] parent, bool[] openToBoundary,
        double[] boundaryLevel, int size, double seaLevel, CancellationToken cancellationToken)
    {
        var length = filled.Length;
        var seen = new bool[length];
        var queue = new PriorityQueue<int, double>();
        Array.Fill(parent, -1);
        Array.Clear(openToBoundary);
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            if (x != 0 && y != 0 && x != size - 1 && y != size - 1) continue;
            var index = x + y * size;
            var surface = Math.Max(Math.Max(elevation[index], seaLevel), boundaryLevel[index]);
            filled[index] = surface;
            seen[index] = true;
            openToBoundary[index] = true;
            queue.Enqueue(index, surface);
        }

        while (queue.TryDequeue(out var current, out _))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var x = current % size;
            var y = current / size;
            for (var direction = 0; direction < 4; direction++)
            {
                var nx = x + NeighborX[direction];
                var ny = y + NeighborY[direction];
                if ((uint)nx >= (uint)size || (uint)ny >= (uint)size) continue;
                var next = nx + ny * size;
                if (seen[next]) continue;
                seen[next] = true;
                var baseLevel = Math.Max(elevation[next], seaLevel);
                var surface = Math.Max(baseLevel, filled[current] + FillEpsilon);
                filled[next] = surface;
                parent[next] = current;
                // 被填高的格子继承父格的“通向求解域边界”属性；未被填高者自身即溢流口（封闭洼地）。
                openToBoundary[next] = surface > baseLevel && openToBoundary[current];
                queue.Enqueue(next, surface);
            }
        }
    }
}
