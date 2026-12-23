namespace EcoNext.Processes;

/// <summary>
/// 物理化河流侵蚀与分级泥沙输运：优先队列填洼 + MFD 汇流 + D8 输移；按当地产流与汇流面积估算流量，
/// 由 Manning 正常水深求边界剪应力 τ = ρ·g·d·S，与 Shields 临界剪应力 τc = 0.047·(ρs−ρw)·g·d_i 比较得到
/// 细粒（悬移）与粗粒（推移质）两类泥沙的起动/输沙能力；侵蚀按床沙组成分配，淤积按各类来沙超出能力计算（Exner 守恒）。
/// 支持按耦合轮次分摊迭代次数，使总地质时间守恒。
/// </summary>
internal static class PhysicalFluvialErosion
{
    private const double ExponentM = 0.5;
    private const double ExponentN = 1.0;
    private const double BaseErodibility = 3.6e-6;
    private const double TransportCoefficient = 0.25;
    private const double SuspendedFraction = 0.12;
    private const double CourantLimit = 0.45;
    private const double MultipleFlowExponent = 1.1;
    private const double ShieldsParameter = 0.047;
    private const double SedimentDensity = 2650;
    private const double WaterDensity = 1000;
    private const double FineGrainMeters = 0.0005;
    private const double CoarseGrainMeters = 0.02;
    private const double SecondsPerYear = 31557600;
    private static readonly double FineCriticalShearStress = ShieldsParameter * (SedimentDensity - WaterDensity) *
                                                            HydrologyPhysics.Gravity * FineGrainMeters;
    private static readonly double CoarseCriticalShearStress = ShieldsParameter * (SedimentDensity - WaterDensity) *
                                                              HydrologyPhysics.Gravity * CoarseGrainMeters;

    private static readonly int[] DirectionX = [1, 1, 0, -1, -1, -1, 0, 1];
    private static readonly int[] DirectionY = [0, 1, 1, 1, 0, -1, -1, -1];
    private static readonly double[] DirectionLength = [1, Math.Sqrt(2), 1, Math.Sqrt(2), 1, Math.Sqrt(2), 1, Math.Sqrt(2)];
    private static readonly int[] NeighborX = [1, 0, -1, 0];
    private static readonly int[] NeighborY = [0, 1, 0, -1];

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    public static void Execute(RegionScaleContext context, CancellationToken cancellationToken)
    {
        var settings = context.World.Definition.Settings;
        var grid = context.Grid;
        var size = grid.Size;
        var length = checked(size * size);
        var spacing = (double)context.World.Definition.SimulationVoxelSizeMeters;
        var seaLevel = (double)settings.SeaLevelMeters;
        var cellArea = spacing * spacing;
        var totalIterations = GeologicalTime.Iterations(settings, 40, 160);
        var rounds = Math.Max(1, context.CouplingRounds);
        var iterations = Math.Max(1, (int)Math.Round(totalIterations / (double)rounds));
        var stepYears = (double)(settings.GeologicalTimeYears / Math.Max(1, iterations * rounds));

        var elevation = new double[length];
        Array.Copy(grid.Elevation, elevation, length);
        var filled = new double[length];
        var receiver = new int[length];
        var order = new int[length];
        var accumulation = new double[length];
        var fluxFine = new double[length];
        var fluxCoarse = new double[length];
        var runoffRate = new double[length];
        var bedFineShare = new double[length];
        var normalDischarge = new double[length];
        var normalSlope = new double[length];
        var normalDepth = new double[length];
        var roughness = HydrologyPhysics.DefaultManningRoughness;

        for (var i = 0; i < length; i++)
        {
            var surfaceRunoff = Math.Max(0.0, grid.Precipitation[i] - 0.55 * grid.Evaporation[i]) * 0.001;
            runoffRate[i] = surfaceRunoff;
            var grain = Math.Clamp(grid.SedimentGrainSize[i], 0.0001, 0.05);
            bedFineShare[i] = (double)Noise.SmoothStep(0.004, 0.0004, grain);
        }

        double eroded = 0, deposited = 0, exported = 0, suspended = 0;
        var seen = new bool[length];
        var queue = new MonotoneRadixHeap(filled);
        var sortScratch = new int[length];
        var workers = Math.Max(1, System.Environment.ProcessorCount);
        var chunkLanes = Math.Max(2048, ((length / (workers * 4) + 3) / 4) * 4);
        var chunkCount = (length + chunkLanes - 1) / chunkLanes;
        for (var iteration = 0; iteration < iterations; iteration++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            FillDepressions(elevation, filled, size, seen, queue, cancellationToken);
            ComputeReceivers(filled, receiver, size);
            BuildOrder(filled, order, sortScratch, size);
            ComputeAccumulation(accumulation, filled, order, size, spacing);
            Array.Clear(fluxFine);
            Array.Clear(fluxCoarse);

            // 正常水深只依赖本步的汇流面积、产流与坡度，与沿程泥沙通量无关：
            // 先按单元批量 SIMD 求解，主循环按拓扑顺序仅处理通量收支。
            if (chunkCount == 1)
            {
                PrepareNormalDischarge(receiver, filled, accumulation, runoffRate, spacing, normalDischarge, normalSlope,
                    0, length);
                HydrologyPhysics.NormalDepthMetersBatch(normalDischarge, spacing, roughness, normalSlope, 20,
                    normalDepth);
            }
            else
            {
                Parallel.For(0, chunkCount, chunk =>
                {
                    var start = chunk * chunkLanes;
                    var count = Math.Min(chunkLanes, length - start);
                    PrepareNormalDischarge(receiver, filled, accumulation, runoffRate, spacing, normalDischarge,
                        normalSlope, start, start + count);
                    HydrologyPhysics.NormalDepthMetersBatch(
                        normalDischarge.AsSpan(start, count), spacing, roughness,
                        normalSlope.AsSpan(start, count), 20,
                        normalDepth.AsSpan(start, count));
                });
            }

            for (var i = 0; i < length; i++)
            {
                var cell = order[i];
                var target = receiver[cell];
                var drop = target >= 0 ? filled[cell] - filled[target] : 0;
                var slope = target >= 0 ? Math.Max(0, drop) / spacing : 0;
                var actualDrop = target >= 0 ? elevation[cell] - elevation[target] : 0;

                // 当地流量（m³/s）与 Manning 正常水深 → 边界剪应力，用于 Shields 起动判别。
                if (target >= 0 && slope > 1e-5 && elevation[cell] > seaLevel)
                {
                    var hardness = grid.Hardness[cell];
                    var fractureFactor = settings.FractureAnisotropyEnabled ? 1.0 + 0.6 * grid.FractureDensity[cell] : 1.0;
                    var erodibility = BaseErodibility * (1 - 0.78 * hardness) * fractureFactor;
                    var sqrtAccumulation = Math.Pow(accumulation[cell], ExponentM);
                    var sedimentCapacity = TransportCoefficient * (1 - 0.7 * hardness) * sqrtAccumulation;
                    var depth = normalDepth[cell];
                    var shearStress = WaterDensity * HydrologyPhysics.Gravity * depth * slope;
                    var fineMobility = shearStress <= 0 ? 0 : Math.Clamp(shearStress / FineCriticalShearStress, 0, 1);
                    var coarseMobility = shearStress <= 0 ? 0 : Math.Clamp(shearStress / CoarseCriticalShearStress, 0, 1);
                    var fineShare = bedFineShare[cell];
                    var coarseShare = 1 - fineShare;

                    var capacityFine = sedimentCapacity * slope * fineShare * fineMobility;
                    var capacityCoarse = sedimentCapacity * slope * coarseShare * coarseMobility;

                    // 淤积（Exner）：各类来沙超过能力部分沉积。
                    var incomingFine = fluxFine[cell];
                    if (incomingFine > capacityFine)
                    {
                        var excess = incomingFine - capacityFine;
                        var deposit = Math.Min(excess * stepYears / cellArea, Math.Max(0, actualDrop) * 0.5);
                        if (deposit > 0)
                        {
                            elevation[cell] += (double)deposit;
                            deposited += deposit * cellArea;
                            fluxFine[cell] -= deposit * cellArea / Math.Max(1e-6, stepYears);
                        }
                    }

                    var incomingCoarse = fluxCoarse[cell];
                    if (incomingCoarse > capacityCoarse)
                    {
                        var excess = incomingCoarse - capacityCoarse;
                        var deposit = Math.Min(excess * stepYears / cellArea, Math.Max(0, actualDrop) * 0.5);
                        if (deposit > 0)
                        {
                            elevation[cell] += (double)deposit;
                            deposited += deposit * cellArea;
                            fluxCoarse[cell] -= deposit * cellArea / Math.Max(1e-6, stepYears);
                        }
                    }

                    // 侵蚀（河流功率）：仅当来沙低于能力且存在实际高差。
                    if (actualDrop > 0.01)
                    {
                        var power = erodibility * sqrtAccumulation * slope;
                        var depthTotal = Math.Min(power * stepYears, CourantLimit * actualDrop);
                        var deficitFine = Math.Max(0, (capacityFine - fluxFine[cell]) * stepYears / cellArea);
                        var deficitCoarse = Math.Max(0, (capacityCoarse - fluxCoarse[cell]) * stepYears / cellArea);
                        var deficit = deficitFine + deficitCoarse;
                        depthTotal = Math.Min(depthTotal, deficit);
                        if (depthTotal > 0)
                        {
                            elevation[cell] -= (double)depthTotal;
                            eroded += depthTotal * cellArea;
                            var finePortion = deficit > 0 ? depthTotal * (deficitFine / deficit) : depthTotal * fineShare;
                            var coarsePortion = depthTotal - finePortion;
                            fluxFine[cell] += finePortion * cellArea / Math.Max(1e-6, stepYears);
                            fluxCoarse[cell] += coarsePortion * cellArea / Math.Max(1e-6, stepYears);
                        }
                    }
                }

                if (target >= 0)
                {
                    var outgoingFine = fluxFine[cell] * (1 - SuspendedFraction);
                    suspended += fluxFine[cell] * SuspendedFraction * stepYears;
                    fluxFine[target] += outgoingFine;
                    fluxCoarse[target] += fluxCoarse[cell];
                }
                else
                {
                    exported += (fluxFine[cell] + fluxCoarse[cell]) * stepYears;
                }
            }
        }

        Array.Copy(elevation, grid.Elevation, length);
        var residual = eroded - deposited - exported - suspended;
        context.MassBalance = new RegionMassBalance(eroded, deposited, exported, suspended, 0, residual);
    }

    private static void PrepareNormalDischarge(int[] receiver, double[] filled, double[] accumulation,
        double[] runoffRate, double spacing, double[] normalDischarge, double[] normalSlope, int start, int end)
    {
        for (var cell = start; cell < end; cell++)
        {
            var target = receiver[cell];
            var drop = target >= 0 ? filled[cell] - filled[target] : 0;
            var slope = target >= 0 ? Math.Max(0, drop) / spacing : 0;
            var discharge = accumulation[cell] * runoffRate[cell] / SecondsPerYear;
            normalDischarge[cell] = discharge > 0 && slope > 1e-5 ? discharge : 0;
            normalSlope[cell] = slope;
        }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    private static void FillDepressions(double[] elevation, double[] filled, int size, bool[] seen,
        MonotoneRadixHeap heap, CancellationToken cancellationToken)
    {
        Array.Clear(seen);
        heap.Clear();
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            if (x != 0 && y != 0 && x != size - 1 && y != size - 1) continue;
            var index = x + y * size;
            filled[index] = elevation[index];
            seen[index] = true;
            heap.Push(index);
        }

        var popped = 0;
        while (heap.Count > 0)
        {
            if ((++popped & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            var current = heap.Pop();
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
                filled[next] = Math.Max(elevation[next], filled[current] + 1e-4);
                heap.Push(next);
            }
        }
    }

    /// <summary>
    /// 单调最小键优先队列（radix heap）：填洼过程中新入队键恒不小于上次出队键，
    /// 按键的二进制前缀分桶，摊还常数时间；出队结果与二叉堆一致（按填充高程升序）。
    /// </summary>
    private sealed class MonotoneRadixHeap
    {
        private readonly List<int>[] _buckets = new List<int>[65];
        private readonly double[] _values;
        private ulong _last;
        private int _count;

        public MonotoneRadixHeap(double[] values)
        {
            _values = values;
            for (var i = 0; i < _buckets.Length; i++) _buckets[i] = new List<int>(64);
        }

        public int Count => _count;

        public void Clear()
        {
            for (var i = 0; i < _buckets.Length; i++) _buckets[i].Clear();
            _last = 0;
            _count = 0;
        }

        public void Push(int cell)
        {
            var key = Key(_values[cell]);
            _buckets[BucketIndex(key)].Add(cell);
            _count++;
        }

        public int Pop()
        {
            if (_buckets[0].Count == 0)
            {
                var bucketIndex = 1;
                while (_buckets[bucketIndex].Count == 0) bucketIndex++;
                var bucket = _buckets[bucketIndex];
                var minimum = ulong.MaxValue;
                for (var i = 0; i < bucket.Count; i++)
                {
                    var key = Key(_values[bucket[i]]);
                    if (key < minimum) minimum = key;
                }
                _last = minimum;
                for (var i = 0; i < bucket.Count; i++)
                {
                    var cell = bucket[i];
                    _buckets[BucketIndex(Key(_values[cell]))].Add(cell);
                }
                bucket.Clear();
            }
            var target = _buckets[0];
            var last = target.Count - 1;
            var result = target[last];
            target.RemoveAt(last);
            _count--;
            return result;
        }

        private int BucketIndex(ulong key)
        {
            if (key == _last) return 0;
            return 64 - System.Numerics.BitOperations.LeadingZeroCount(key ^ _last);
        }

        private static ulong Key(double value)
        {
            var bits = (ulong)BitConverter.DoubleToInt64Bits(value);
            return (bits & 0x8000000000000000UL) != 0 ? ~bits : bits | 0x8000000000000000UL;
        }
    }

    private static void ComputeReceivers(double[] filled, int[] receiver, int size)
    {
        // 每个单元的流向只依赖自身与邻格填充高程，按行并行且逐格结果与串行完全一致。
        Parallel.For(0, size, y =>
        {
            for (var x = 0; x < size; x++)
            {
                var cell = x + y * size;
                var best = -1;
                var lowest = filled[cell] - 1e-6;
                for (var direction = 0; direction < 8; direction++)
                {
                    var nx = x + DirectionX[direction];
                    var ny = y + DirectionY[direction];
                    if ((uint)nx >= (uint)size || (uint)ny >= (uint)size) continue;
                    var next = nx + ny * size;
                    if (filled[next] < lowest)
                    {
                        lowest = filled[next];
                        best = next;
                    }
                }

                receiver[cell] = best;
            }
        });
    }

    private static void BuildOrder(double[] filled, int[] order, int[] scratch, int size)
    {
        var length = order.Length;
        for (var i = 0; i < length; i++) order[i] = i;
        // 等价于按 filled 降序、索引升序的稳定比较排序；LSD 基数排序在初始索引升序时稳定保持并列顺序。
        var source = order;
        var destination = scratch;
        Span<int> counts = stackalloc int[256];
        for (var pass = 0; pass < 8; pass++)
        {
            var shift = pass * 8;
            counts.Clear();
            for (var i = 0; i < length; i++)
                counts[(int)((DescendingSortKey(filled[source[i]]) >> shift) & 255)]++;
            var position = 0;
            for (var bucket = 0; bucket < 256; bucket++)
            {
                var count = counts[bucket];
                counts[bucket] = position;
                position += count;
            }

            for (var i = 0; i < length; i++)
            {
                var cell = source[i];
                destination[counts[(int)((DescendingSortKey(filled[cell]) >> shift) & 255)]++] = cell;
            }

            (source, destination) = (destination, source);
        }

        if (!ReferenceEquals(source, order)) Array.Copy(source, order, length);
    }

    private static ulong DescendingSortKey(double value)
    {
        var bits = (ulong)BitConverter.DoubleToInt64Bits(value);
        if (bits == 0x8000000000000000UL) bits = 0;
        var ascending = (bits & 0x8000000000000000UL) != 0 ? ~bits : bits | 0x8000000000000000UL;
        return ~ascending;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    private static void ComputeAccumulation(double[] accumulation, double[] filled, int[] order, int size, double spacing)
    {
        var length = accumulation.Length;
        for (var i = 0; i < length; i++) accumulation[i] = spacing * spacing;
        Span<double> weights = stackalloc double[8];
        for (var k = 0; k < length; k++)
        {
            var cell = order[k];
            var x = cell % size;
            var y = cell / size;
            var elevation = filled[cell];
            var totalWeight = 0.0;
            for (var direction = 0; direction < 8; direction++)
            {
                var nx = x + DirectionX[direction];
                var ny = y + DirectionY[direction];
                if ((uint)nx >= (uint)size || (uint)ny >= (uint)size)
                {
                    weights[direction] = 0;
                    continue;
                }

                var next = nx + ny * size;
                var drop = elevation - filled[next];
                if (drop <= 1e-6)
                {
                    weights[direction] = 0;
                    continue;
                }

                var slope = drop / (spacing * DirectionLength[direction]);
                var weight = Math.Pow(slope, MultipleFlowExponent);
                weights[direction] = weight;
                totalWeight += weight;
            }

            if (totalWeight <= 0) continue;
            var water = accumulation[cell];
            for (var direction = 0; direction < 8; direction++)
            {
                var weight = weights[direction];
                if (weight <= 0) continue;
                var next = (x + DirectionX[direction]) + (y + DirectionY[direction]) * size;
                accumulation[next] += water * (weight / totalWeight);
            }
        }
    }
}
