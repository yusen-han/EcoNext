namespace EcoNext.Processes;

/// <summary>
/// 水力侵蚀与泥沙输运：优先队列填洼后按 D8 最陡下降汇流，采用河流功率模型 E = K·A^m·S^n 侵蚀，
/// 并以输沙能力 Qc = Kc·A^m·S^n 控制淤积（Exner 质量守恒）：上游来沙超过能力时淤积、不足时侵蚀，
/// 细沙按悬浮比例输出区外。侵蚀系数 K 随岩性硬度降低，时间步长由地质时间与迭代次数决定。
/// </summary>
public sealed class FluvialErosionProcess : IFluvialErosionProcess, ISedimentTransportProcess
{
    private const string InitializationId = "terrain.region.initialize";
    private const double ExponentM = 0.5;
    private const double ExponentN = 1.0;
    private const double BaseErodibility = 3.6e-6;      // m^(0.5)/yr，河流功率侵蚀系数
    private const double TransportCoefficient = 0.25;    // 输沙能力系数
    private const double SuspendedFraction = 0.12;       // 悬移输出比例
    private const double CourantLimit = 0.45;            // 单步侵蚀不超过到接收点高差的 45%

    private static readonly int[] DirectionX = [1, 1, 0, -1, -1, -1, 0, 1];
    private static readonly int[] DirectionY = [0, 1, 1, 1, 0, -1, -1, -1];
    private static readonly double[] DirectionLength = [1, Math.Sqrt(2), 1, Math.Sqrt(2), 1, Math.Sqrt(2), 1, Math.Sqrt(2)];
    private static readonly int[] NeighborX = [1, 0, -1, 0];
    private static readonly int[] NeighborY = [0, 1, 0, -1];
    private const double MultipleFlowExponent = 1.1;   // MFD 分流指数 p：坡度越陡分得越多

    /// <inheritdoc/>
    public string Id => "terrain.erosion.fluvial";
    /// <inheritdoc/>
    public int Version => 10;
    /// <inheritdoc/>
    public IReadOnlyList<string> Dependencies { get; } = [InitializationId];
    /// <inheritdoc/>
    public IReadOnlyList<string> ProvidedFields { get; } = ["region.fluvial_erosion", "region.sediment_transport"];
    /// <inheritdoc/>
    public TerrainProcessCapabilities Capabilities { get; } = new()
    {
        RequiresNonLocalDrainage = true,
        ParticipatesInCoupling = true,
        UnimplementedScope = "Physical mode resolves two grain classes (suspended/bedload) with Shields mobility; " +
                             "multi-fraction bed sorting and hillslope soil erosion remain simplified."
    };

    /// <inheritdoc/>
    public void Execute(RegionScaleContext context, CancellationToken cancellationToken)
    {
        var settings = context.World.Definition.Settings;
        if (settings.PhysicalHydrologyEnabled)
        {
            PhysicalFluvialErosion.Execute(context, cancellationToken);
            return;
        }

        var grid = context.Grid;
        var size = grid.Size;
        var length = checked(size * size);
        var spacing = (double)context.World.Definition.SimulationVoxelSizeMeters;
        var seaLevel = (double)settings.SeaLevelMeters;
        var cellArea = spacing * spacing;
        var iterations = GeologicalTime.Iterations(settings, 40, 160);
        var stepYears = (double)GeologicalTime.StepYears(settings, iterations);

        var elevation = new double[length];
        Array.Copy(grid.Elevation, elevation, length);
        var filled = new double[length];
        var receiver = new int[length];
        var order = new int[length];
        var accumulation = new double[length];
        var flux = new double[length];

        double eroded = 0, deposited = 0, exported = 0, suspended = 0;

        for (var iteration = 0; iteration < iterations; iteration++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            FillDepressions(elevation, filled, size, cancellationToken);
            ComputeReceivers(filled, receiver, size);
            BuildOrder(filled, order, size);
            ComputeAccumulation(accumulation, filled, order, size, spacing);
            Array.Clear(flux);

            for (var i = 0; i < length; i++)
            {
                var cell = order[i];
                var target = receiver[cell];
                var hardness = grid.Hardness[cell];
                // 断层与节理密集带抗蚀性降低（各向异性影响），关闭该能力时系数为 1。
                var fractureFactor = settings.FractureAnisotropyEnabled
                    ? 1.0 + 0.6 * grid.FractureDensity[cell]
                    : 1.0;
                var erodibility = BaseErodibility * (1 - 0.78 * hardness) * fractureFactor;
                var sedimentCapacity = TransportCoefficient * (1 - 0.7 * hardness) *
                                       Math.Pow(accumulation[cell], ExponentM);
                var drop = target >= 0 ? filled[cell] - filled[target] : 0;
                var slope = target >= 0 ? Math.Max(0, drop) / spacing : 0;
                var actualDrop = target >= 0 ? elevation[cell] - elevation[target] : 0;
                // 河流侵蚀与淤积只发生在陆地表面，水下地形由海岸/海洋过程控制。
                if (target >= 0 && slope > 1e-5 && elevation[cell] > seaLevel)
                {
                    var capacity = sedimentCapacity * Math.Pow(slope, ExponentN);
                    var incoming = flux[cell];
                    if (incoming > capacity)
                    {
                        // 来沙超过输沙能力：淤积（Exner），受实际地形高差限制避免倒坡。
                        var excess = incoming - capacity;
                        var deposit = Math.Min(excess * stepYears / cellArea, Math.Max(0, actualDrop) * 0.5);
                        if (deposit > 0)
                        {
                            elevation[cell] += (double)deposit;
                            deposited += deposit * cellArea;
                            flux[cell] -= deposit * cellArea / Math.Max(1e-6, stepYears);
                        }
                    }
                    else if (actualDrop > 0.01)
                    {
                        // 水流功率侵蚀：E = K·A^m·S^n，单步受实际下切高差的 Courant 限制，避免切穿接收点形成深坑。
                        var power = erodibility * Math.Pow(accumulation[cell], ExponentM) * Math.Pow(slope, ExponentN);
                        var depth = Math.Min(power * stepYears, CourantLimit * actualDrop);
                        var deficit = (capacity - incoming) * stepYears / cellArea;
                        depth = Math.Min(depth, Math.Max(0, deficit));
                        if (depth > 0)
                        {
                            elevation[cell] -= (double)depth;
                            eroded += depth * cellArea;
                            flux[cell] += depth * cellArea / Math.Max(1e-6, stepYears);
                        }
                    }
                }

                if (target >= 0)
                {
                    var outgoing = flux[cell] * (1 - SuspendedFraction);
                    suspended += flux[cell] * SuspendedFraction * stepYears;
                    flux[target] += outgoing;
                }
                else
                {
                    exported += flux[cell] * stepYears;
                }
            }
        }

        for (var i = 0; i < length; i++) grid.Elevation[i] = elevation[i];
        var residual = eroded - deposited - exported - suspended;
        context.MassBalance = new RegionMassBalance(eroded, deposited, exported, suspended, 0, residual);
    }

    private static void FillDepressions(double[] elevation, double[] filled, int size, CancellationToken cancellationToken)
    {
        var length = filled.Length;
        var seen = new bool[length];
        var queue = new PriorityQueue<int, double>();
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            if (x != 0 && y != 0 && x != size - 1 && y != size - 1) continue;
            var index = x + y * size;
            filled[index] = elevation[index];
            seen[index] = true;
            queue.Enqueue(index, filled[index]);
        }

        while (queue.TryDequeue(out var current, out _))
        {
            if ((current & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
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
                queue.Enqueue(next, filled[next]);
            }
        }
    }

    private static void ComputeReceivers(double[] filled, int[] receiver, int size)
    {
        for (var y = 0; y < size; y++)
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
    }

    private static void BuildOrder(double[] filled, int[] order, int size)
    {
        var length = order.Length;
        for (var i = 0; i < length; i++) order[i] = i;
        Array.Sort(order, (a, b) =>
        {
            var comparison = filled[b].CompareTo(filled[a]);
            return comparison != 0 ? comparison : a.CompareTo(b);
        });
    }

    /// <summary>
    /// 多流向（MFD）汇流累积：把每格来水按各下坡方向坡度^p 的比例分配给所有更低的邻居。
    /// 相比单流向 D8，山坡来水分散进入沟谷、河道不会锁死在固定 8 方向上，河网与谷地形态更自然。
    /// </summary>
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
