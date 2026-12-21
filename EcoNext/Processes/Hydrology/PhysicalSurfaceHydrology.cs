using System.Numerics;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace EcoNext.Processes;

/// <summary>
/// 物理化地表水文：Green-Ampt 入渗与超渗/蓄满产流、D8 汇流、基于临界起动剪应力与 Manning 公式的河槽宽深、
/// 湖泊蒸发—入流平衡与水位演化，并给出可闭合的陆面水量收支（降水+融雪+边界入流 = 蒸散发+净入渗+出流+蓄水变化）。
/// </summary>
internal static class PhysicalSurfaceHydrology
{
    private static readonly int[] DirectionX = [1, 1, 0, -1, -1, -1, 0, 1];
    private static readonly int[] DirectionY = [0, 1, 1, 1, 0, -1, -1, -1];
    private static readonly int[] NeighborX = [1, 0, -1, 0];
    private static readonly int[] NeighborY = [0, 1, 0, -1];

    private const double FillEpsilon = 0.0005;
    private const double LakeThresholdMeters = 2.0;
    private const double MinimumSeaDepthMeters = 1.0;
    private const double BaseflowReturnFraction = 0.6;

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
        var cellArea = spacing * spacing;
        var rounds = Math.Max(1, context.CouplingRounds);
        var carveScale = 1.0;

        var elevation = new double[length];
        Array.Copy(grid.Elevation, elevation, length);
        var filled = new double[length];
        var parent = new int[length];
        FillDepressions(elevation, filled, parent, size, seaLevel, cancellationToken);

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
            if (IsDomainCell(elevation[i], filled[i], seaLevel, runoff[i]))
            {
                precipVolume += grid.Precipitation[i] * 0.001 * cellArea;
                meltVolume += Math.Max(0.0, grid.GlacierMelt[i]) * cellArea;
            }
        }

        var boundaryInflow = 0.0;
        boundaryInflow += AddIncoming(discharge, filled, size, context.Boundaries.West, 0);
        boundaryInflow += AddIncoming(discharge, filled, size, context.Boundaries.East, 1);
        boundaryInflow += AddIncoming(discharge, filled, size, context.Boundaries.South, 2);
        boundaryInflow += AddIncoming(discharge, filled, size, context.Boundaries.North, 3);

        var order = new int[length];
        for (var i = 0; i < length; i++) order[i] = i;
        Array.Sort(order, (a, b) =>
        {
            var comparison = filled[b].CompareTo(filled[a]);
            return comparison != 0 ? comparison : a.CompareTo(b);
        });

        var receiver = new int[length];
        Array.Fill(receiver, -1);
        for (var i = 0; i < length; i++)
        {
            if ((i & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            var cell = order[i];
            var x = cell % size;
            var y = cell / size;
            if (IsStandingWater(elevation[cell], filled[cell], seaLevel, runoff[cell]) && parent[cell] >= 0)
            {
                discharge[parent[cell]] += discharge[cell];
                continue;
            }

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
            if (best >= 0) discharge[best] += discharge[cell];
            else if (parent[cell] >= 0) discharge[parent[cell]] += discharge[cell];
        }

        // 河槽水力几何：临界起动剪应力决定水深，Manning 公式决定河宽，仅在核心区刻蚀。
        var carve = new double[length];
        var channelDepth = new double[length];
        var roughness = HydrologyPhysics.DefaultManningRoughness;
        for (var cell = 0; cell < length; cell++)
        {
            if ((cell & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            if (IsStandingWater(elevation[cell], filled[cell], seaLevel, runoff[cell])) continue;
            var q = discharge[cell];
            if (q <= 0) continue;
            var x = cell % size;
            var y = cell / size;
            if (!grid.IsCore(x, y)) continue;
            var target = receiver[cell];
            if (target < 0) continue;
            var tx = target % size;
            var ty = target / size;
            var distance = spacing * (tx != x && ty != y ? 1.41421356 : 1.0);
            var slope = (filled[cell] - filled[target]) / distance;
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
                depth = Math.Max(physicalDepth, spacing);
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
                if (!grid.IsCore(nx, ny)) continue;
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

        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var cell = x + y * size;
            var standing = IsStandingWater(elevation[cell], filled[cell], seaLevel, runoff[cell]);
            var sink = receiver[cell] < 0 && (!standing || parent[cell] < 0);
            if (sink) routedOutflow += discharge[cell];
            if (IsDomainCell(elevation[cell], filled[cell], seaLevel, runoff[cell]))
            {
                evapVolume += evapLand[cell] * cellArea;
                rechargeVolume += deepRecharge[cell] * cellArea;
            }
        }

        var halo = grid.HaloSize;
        for (var y = halo; y < halo + grid.CoreSize; y++)
        for (var x = halo; x < halo + grid.CoreSize; x++)
        {
            var index = grid.Index(x, y);
            var local = x + y * size;
            var original = elevation[local];
            var standing = IsStandingWater(original, filled[local], seaLevel, runoff[local]);
            var isLake = original >= seaLevel && filled[local] - original > LakeThresholdMeters && runoff[local] > 0.05;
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
                lakeEvapVolume += lakeEt;
                storageChangeVolume += deltaStorage;
                if (levelChange < 0) surface = Math.Max(newElevation, surface + (double)levelChange);
            }

            grid.Elevation[index] = newElevation;
            grid.WaterSurface[index] = Math.Max(surface, newElevation);
            grid.WaterDepth[index] = Math.Max(0, grid.WaterSurface[index] - newElevation);
            grid.Flow[index] = (double)(discharge[local] / cellArea);
        }

        var retained = lakeEvapVolume + storageChangeVolume;
        context.Grid.HydrologyPrecipitationCubicMetersPerYear = precipVolume;
        context.Grid.HydrologyMeltCubicMetersPerYear = meltVolume;
        context.Grid.HydrologyBoundaryInflowCubicMetersPerYear = boundaryInflow;
        context.Grid.HydrologyEvaporationCubicMetersPerYear = evapVolume + lakeEvapVolume;
        context.Grid.HydrologyInfiltrationCubicMetersPerYear = rechargeVolume;
        context.Grid.HydrologyStorageChangeCubicMetersPerYear = storageChangeVolume;
        context.Grid.HydrologyOutflowCubicMetersPerYear = Math.Max(0, routedOutflow - retained);
    }

    private static bool IsDomainCell(double elevation, double filled, double seaLevel, double runoffMeters) =>
        elevation > seaLevel ||
        (elevation >= seaLevel && filled - elevation > LakeThresholdMeters && runoffMeters > 0.05);

    private static bool IsStandingWater(double elevation, double filled, double seaLevel, double runoffMeters) =>
        elevation < seaLevel ||
        (filled - elevation > LakeThresholdMeters && runoffMeters > 0.05);

    private static void FillDepressions(double[] elevation, double[] filled, int[] parent, int size, double seaLevel,
        CancellationToken cancellationToken)
    {
        var length = filled.Length;
        var seen = new bool[length];
        var queue = new PriorityQueue<int, double>();
        Array.Fill(parent, -1);
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            if (x != 0 && y != 0 && x != size - 1 && y != size - 1) continue;
            var index = x + y * size;
            var surface = Math.Max(elevation[index], seaLevel);
            filled[index] = surface;
            seen[index] = true;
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
                var surface = Math.Max(Math.Max(elevation[next], seaLevel), filled[current] + FillEpsilon);
                filled[next] = surface;
                parent[next] = current;
                queue.Enqueue(next, surface);
            }
        }
    }

    private static double AddIncoming(double[] discharge, double[] filled, int size, BoundaryFlux flux, int edge)
    {
        var incoming = Math.Max(0, -flux.WaterFlow);
        if (incoming <= 0) return 0;
        var outlet = 0;
        var lowest = double.MaxValue;
        for (var i = 0; i < size; i++)
        {
            var index = edge switch
            {
                0 => i * size,
                1 => size - 1 + i * size,
                2 => i,
                _ => (size - 1) * size + i
            };
            if (filled[index] < lowest)
            {
                lowest = filled[index];
                outlet = index;
            }
        }

        discharge[outlet] += incoming;
        return incoming;
    }
}
