namespace EcoNext.Processes;

/// <summary>
/// 区域尺度地表水文：优先队列填洼、D8 汇流累积、河网提取与河道刻蚀。
/// 流量以“等效产流单元数”（1 单元 = 1000 mm/yr 降水覆盖一个像元的年产流量）写入 <see cref="RegionGrid.Flow"/>。
/// </summary>
public sealed class SurfaceHydrologyProcess : ISurfaceHydrologyModel
{
    private static readonly int[] DirectionX = [1, 1, 0, -1, -1, -1, 0, 1];
    private static readonly int[] DirectionY = [0, 1, 1, 1, 0, -1, -1, -1];
    private static readonly int[] NeighborX = [1, 0, -1, 0];
    private static readonly int[] NeighborY = [0, 1, 0, -1];

    private const double FillEpsilon = 0.0005;
    private const double EvaporationLossFactor = 0.55;
    private const double MinimumRunoffMeters = 0.05;
    private const double RiverDischargeThreshold = 700000.0;
    private const double LakeVoxels = 1.5;
    private const double MinimumWaterVoxels = 1.0;
    private const double RiverWaterVoxels = 1.0;

    private const double BaseflowReturnFraction = 0.6;

    /// <inheritdoc/>
    public string Id => "terrain.hydrology.surface";
    /// <inheritdoc/>
    public int Version => 13;
    /// <inheritdoc/>
    public IReadOnlyList<string> Dependencies { get; } =
        ["terrain.erosion.mass_wasting", "terrain.coastal.marine", "terrain.glacial.ice", "terrain.groundwater.recharge"];
    /// <inheritdoc/>
    public IReadOnlyList<string> ProvidedFields { get; } =
        ["region.drainage", "region.surface_water", "region.river_network"];
    /// <inheritdoc/>
    public TerrainProcessCapabilities Capabilities { get; } = new()
    {
        RequiresNonLocalDrainage = true,
        ParticipatesInCoupling = true,
        UnimplementedScope = "Physical mode uses Green-Ampt runoff, critical-shear/Manning channel geometry and lake evaporation; " +
                             "full shallow-water overbank flood routing remains simplified to depression storage."
    };

    /// <summary>
    /// 是否启用 v0.3 兼容的曲流正弦偏移（伪模拟）；默认关闭，仅旧版兼容管线使用。
    /// </summary>
    public bool LegacyMeanderOffsetEnabled { get; init; }

    /// <inheritdoc/>
    public void Execute(RegionScaleContext context, CancellationToken cancellationToken)
    {
        var grid = context.Grid;
        var settings = context.World.Definition.Settings;
        if (settings.PhysicalHydrologyEnabled)
        {
            PhysicalSurfaceHydrology.Execute(context, cancellationToken);
            return;
        }

        var size = grid.Size;
        var length = checked(size * size);
        var seaLevel = (double)settings.SeaLevelMeters;
        var horizontal = context.World.Definition.SimulationVoxelSizeMeters;
        var vertical = 16.0;
        var cellArea = (double)(horizontal * horizontal);
        var minimumWaterDepth = MinimumWaterVoxels * vertical;
        var riverWaterDepth = RiverWaterVoxels * vertical;
        var lakeThreshold = LakeVoxels * vertical;

        var elevation = new double[length];
        for (var i = 0; i < length; i++) elevation[i] = grid.Elevation[i];

        // 1. 优先队列填洼（含海平面），得到无洼地的汇流面与溢流父指针。
        var filled = new double[length];
        var parent = new int[length];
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

        // 2. 初始流量：地表有效径流扣除地下水入渗后形成快速径流，入渗部分按基流比例缓慢回归河道，
        //    并叠加冰川融水与邻区边界入流。干旱区降水不足以抵消蒸发，径流为零，不产生常流河与湖泊。
        var runoff = new double[length];
        var discharge = new double[length];
        for (var i = 0; i < length; i++)
        {
            var surfaceWater = Math.Max(0.0, grid.Precipitation[i] - EvaporationLossFactor * grid.Evaporation[i]) * 0.001;
            var melt = Math.Max(0.0, grid.GlacierMelt[i]);
            var infiltration = Math.Min(surfaceWater + melt, Math.Max(0.0, grid.Infiltration[i]));
            var baseflow = infiltration * BaseflowReturnFraction;
            var runoffMeters = Math.Max(0.0, surfaceWater + melt - infiltration) + baseflow;
            runoff[i] = runoffMeters;
            discharge[i] = runoffMeters * cellArea;
        }
        AddIncoming(discharge, filled, size, context.Boundaries.West, 0);
        AddIncoming(discharge, filled, size, context.Boundaries.East, 1);
        AddIncoming(discharge, filled, size, context.Boundaries.South, 2);
        AddIncoming(discharge, filled, size, context.Boundaries.North, 3);

        // 3. 按汇流面从高到低累积：洼地/海洋沿溢流父指针，其余沿 D8 最陡下降。
        var order = new int[length];
        for (var i = 0; i < length; i++) order[i] = i;
        Array.Sort(order, (a, b) =>
        {
            var comparison = filled[b].CompareTo(filled[a]);
            return comparison != 0 ? comparison : a.CompareTo(b);
        });

        for (var i = 0; i < length; i++)
        {
            if ((i & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            var cell = order[i];
            var x = cell % size;
            var y = cell / size;
            if (IsStandingWater(elevation[cell], filled[cell], seaLevel, lakeThreshold, runoff[cell]) && parent[cell] >= 0)
            {
                discharge[parent[cell]] += discharge[cell];
                continue;
            }

            var receiver = -1;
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
                    receiver = next;
                }
            }

            if (receiver >= 0) discharge[receiver] += discharge[cell];
            else if (parent[cell] >= 0) discharge[parent[cell]] += discharge[cell];
        }

        // 4. 河网提取：等效产流单元数超过阈值即形成河道，按流量确定河宽与河深并刻蚀河谷。
        var carve = new double[length];
        var riverSurface = new double[length];
        Array.Fill(riverSurface, double.NegativeInfinity);
        for (var cell = 0; cell < length; cell++)
        {
            if ((cell & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            if (IsStandingWater(elevation[cell], filled[cell], seaLevel, lakeThreshold, runoff[cell])) continue;
            var flowDischarge = discharge[cell];
            if (flowDischarge < RiverDischargeThreshold) continue;

            var x = cell % size;
            var y = cell / size;
            // 仅核心区的河道参与刻蚀，避免邻区 halo 河段单侧切割核心边界造成接缝。
            if (!grid.IsCore(x, y)) continue;
            var widthMeters = Math.Clamp(0.62 * Math.Pow(flowDischarge / 100000.0, 0.42) * 16.0, 22.4, 88.0);
            // 河深随流量渐进增大：源头处浅于一个体素只刻出干谷，流量增大后才出现水面，避免河道平头截断。
            var depth = Math.Clamp(0.25 + 0.55 * Math.Sqrt(flowDischarge / 700000.0), 0.3, 2.4) * vertical;
            var radius = widthMeters / (2 * horizontal);
            var bank = 48.0 / horizontal;
            var reach = (int)Math.Ceiling((double)(radius + bank)) + 1;
            var surface = filled[cell];
            // 河道平面摆动（曲流）：沿程平滑噪声偏移河槽中心，打破 D8 路径的网格折线感。
            // 这是经验形态偏移而非水动力学，默认关闭（v0.6 由弯道环流与岸体侵蚀涌现）；仅旧版兼容管线启用。
            var seed = settings.Seed;
            var worldX = x * horizontal;
            var worldY = y * horizontal;
            var meanderX = LegacyMeanderOffsetEnabled
                ? 9.6 * Noise.Fbm2(worldX / 304.0, worldY / 304.0, seed + 811, 3) / horizontal
                : 0;
            var meanderY = LegacyMeanderOffsetEnabled
                ? 9.6 * Noise.Fbm2(worldX / 304.0 + 13.7, worldY / 304.0 - 5.3, seed + 823, 3) / horizontal
                : 0;
            for (var dy = -reach; dy <= reach; dy++)
            for (var dx = -reach; dx <= reach; dx++)
            {
                var nx = x + dx;
                var ny = y + dy;
                if (!grid.IsCore(nx, ny)) continue;
                var ex = dx - meanderX;
                var ey = dy - meanderY;
                var distance = Math.Sqrt((double)(ex * ex + ey * ey));
                // 平滑横断面：河槽中心满深度，河岸向外平滑衰减，避免 1 像素深坑与陡壁。
                var weight = (double)Noise.SmoothStep(radius + bank, radius - 0.4, distance);
                if (weight <= 0.001) continue;

                var target = nx + ny * size;
                var amount = depth * weight;
                if (amount > carve[target]) carve[target] = amount;
                if (surface > riverSurface[target]) riverSurface[target] = surface;
            }
        }

        // 5. 写回核心区：湖泊/浅海保证至少一个体素的水深，河道形成有水面的下切河槽。
        var halo = grid.HaloSize;
        for (var y = halo; y < halo + grid.CoreSize; y++)
        for (var x = halo; x < halo + grid.CoreSize; x++)
        {
            var index = grid.Index(x, y);
            var local = x + y * size;
            var original = elevation[local];
            var standing = IsStandingWater(original, filled[local], seaLevel, lakeThreshold, runoff[local]);
            var standingDepth = filled[local] - original;
            var newElevation = original;
            var surface = original;

            if (standing)
            {
                surface = filled[local];
                if (standingDepth < minimumWaterDepth) newElevation = surface - minimumWaterDepth;
            }

            if (carve[local] > 0)
            {
                var carved = newElevation - carve[local];
                if (standing)
                {
                    // 湖/海中的河槽：水面不低于原湖面。
                    newElevation = carved;
                    surface = Math.Max(surface, riverSurface[local]);
                }
                else if (riverSurface[local] - carved >= riverWaterDepth)
                {
                    newElevation = carved;
                    surface = riverSurface[local];
                }
                else
                {
                    // 河岸过渡带：仅下切形成干谷，不产生水面。
                    newElevation = carved;
                    surface = carved;
                }
            }

            grid.Elevation[index] = newElevation;
            grid.WaterSurface[index] = Math.Max(surface, newElevation);
            grid.WaterDepth[index] = Math.Max(0, grid.WaterSurface[index] - newElevation);
            grid.Flow[index] = discharge[local] / cellArea;
        }
    }

    private static bool IsStandingWater(double elevation, double filled, double seaLevel, double lakeThreshold,
        double runoffMeters) =>
        elevation < seaLevel ||
        (filled - elevation > lakeThreshold && runoffMeters > MinimumRunoffMeters);

    /// <summary>
    /// 把邻区入流注入到该边的最低洼格点（真实河道出口），而不是整条边均匀摊开，
    /// 避免在区域边界上凭空出现一条等宽的直河与流量接缝。
    /// </summary>
    private static void AddIncoming(double[] discharge, double[] filled, int size, BoundaryFlux flux, int edge)
    {
        var incoming = Math.Max(0, -flux.WaterFlow);
        if (incoming <= 0) return;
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

        discharge[outlet] += (double)incoming;
    }
}
