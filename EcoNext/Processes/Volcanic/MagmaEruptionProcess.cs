namespace EcoNext.Processes;

/// <summary>
/// 岩浆房供给—喷发物理过程：地幔熔融供给随构造背景（俯冲弧、张裂、地幔柱）连续变化，
/// 岩浆在由熔融供给局部极大确定的岩浆房中积聚并压缩升压；当超压达到围岩抗拉强度时破裂喷发，
/// 喷出量由压缩系数与岩浆房体积决定。喷发产物按挥发分与硅含量连续分配为熔岩流、火山碎屑密度流与
/// 火山灰沉降：熔岩流沿坡向下铺展，厚度由宾汉屈服应力决定；密度流按库仑摩擦角停止；火山灰按
/// Stokes 沉降与风漂移扩散；喷出体积超过岩浆房体积一定比例时顶板失稳塌陷形成破火山口。
/// 火山锥、盾状体、火山口与破火山口均由上述堆积、塌陷与后续侵蚀自然形成，不使用任何形态模板。
/// </summary>
public sealed class MagmaEruptionProcess : IVolcanicProcess
{
    /// <inheritdoc/>
    public string Id => "terrain.volcanic.eruption";
    /// <inheritdoc/>
    public int Version => 3;
    /// <inheritdoc/>
    public IReadOnlyList<string> Dependencies { get; } = ["terrain.region.initialize"];
    /// <inheritdoc/>
    public IReadOnlyList<string> ProvidedFields { get; } = ["region.volcanism"];

    private const double ChamberRadiusMeters = 1200;
    private const double MinimumMeltActivity = 0.06;
    private const double MaximumSteps = 200;

    private static readonly int[] DirectionX = [1, 1, 0, -1, -1, -1, 0, 1];
    private static readonly int[] DirectionY = [0, 1, 1, 1, 0, -1, -1, -1];

    private sealed class Chamber
    {
        public int X;
        public int Y;
        public double Activity;
        public double Silica;
        public double Volatile;
        public double YieldStrength;
        public double CatchmentArea;
        public double SupplyCubicMetersPerYear;
        public double StoredCubicMeters;
        public double ChamberVolumeCubicMeters;
        public double EruptionThresholdCubicMeters;
    }

    /// <inheritdoc/>
    public void Execute(RegionScaleContext context, CancellationToken cancellationToken)
    {
        var settings = context.World.Definition.Settings;
        if (!settings.EruptionPhysicsEnabled || settings.GeologicalTimeYears <= 0) return;
        var definition = context.World.Definition;
        var grid = context.Grid;
        var spacing = definition.SimulationVoxelSizeMeters;
        var size = grid.Size;
        var length = checked(size * size);
        var cellArea = spacing * spacing;
        var seed = settings.Seed;
        var minimum = settings.MinimumElevationMeters + spacing;
        var maximum = settings.MaximumElevationMeters - spacing;
        var seaLevel = settings.SeaLevelMeters;

        // 1. 连续熔融供给场（构造火山活动 × 平滑簇状变化）。
        var activity = new double[length];
        var silica = new double[length];
        var volatileFraction = new double[length];
        Parallel.For(0, size, new ParallelOptions { CancellationToken = cancellationToken }, y =>
        {
            var worldY = grid.GlobalSampleY(y) * spacing;
            for (var x = 0; x < size; x++)
            {
                var index = grid.Index(x, y);
                var worldX = grid.GlobalSampleX(x) * spacing;
                var tectonic = context.World.SampleTectonics(worldX, worldY);
                var cluster = 0.5 + 0.5 * Noise.Fbm2(worldX / 4200, worldY / 4200, seed + 359, 3);
                activity[index] = tectonic.VolcanicActivity * (0.35 + 0.65 * cluster);
                var arc = Noise.Clamp01(tectonic.ConvergenceRate / 0.06);
                var continental = Noise.Clamp01(1 - tectonic.OceanicCrustFraction);
                silica[index] = MagmaEruptionPhysics.SilicaFraction(arc, continental);
                volatileFraction[index] = MagmaEruptionPhysics.VolatileMassFraction(silica[index], arc);
            }
        });

        // 2. 岩浆房：熔融供给平滑场在岩浆房尺度上的局部极大处聚集。
        var smoothed = BoxBlur(activity, size, Math.Max(1, (int)Math.Round(ChamberRadiusMeters * 0.5 / spacing)));
        var chambers = FindChambers(smoothed, activity, silica, volatileFraction, grid, spacing, size);
        if (chambers.Count == 0) return;
        AssignCatchments(chambers, size, spacing, cellArea, activity);

        var chamberVolume = 4.0 / 3.0 * Math.PI * Math.Pow(ChamberRadiusMeters, 3);
        foreach (var chamber in chambers)
        {
            chamber.ChamberVolumeCubicMeters = chamberVolume;
            chamber.EruptionThresholdCubicMeters = chamberVolume * MagmaEruptionPhysics.MagmaCompressibility *
                                                   MagmaEruptionPhysics.TensileFailureOverpressure;
        }

        // 3. 时间推进：每个时间步先补给岩浆房，超过破裂超压则喷发。
        var totalYears = settings.GeologicalTimeYears;
        var stepYears = settings.TimeStepYears > 0
            ? settings.TimeStepYears
            : totalYears / GeologicalTime.Iterations(settings, 40, (int)MaximumSteps);
        if (!double.IsFinite(stepYears) || stepYears <= 0) stepYears = totalYears;
        var elapsed = 0.0;
        var distanceBuffer = new double[length];
        var wind = settings.PrevailingWind;
        var windSpeed = Math.Max(0.5, Math.Sqrt(wind.LengthSquared()));
        var windX = wind.X / windSpeed;
        var windY = wind.Y / windSpeed;

        var events = new List<(double Time, int Order, Chamber Chamber, double Volume)>();
        while (elapsed < totalYears - 1e-9)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var dt = Math.Min(stepYears, totalYears - elapsed);
            events.Clear();
            foreach (var chamber in chambers)
            {
                var rate = chamber.SupplyCubicMetersPerYear;
                var remaining = dt;
                var offset = 0.0;
                var guard = 0;
                var residual = MagmaEruptionPhysics.ResidualPressureFraction * chamber.EruptionThresholdCubicMeters;
                while (remaining > 1e-9 && guard++ < 1000)
                {
                    if (rate <= 0)
                    {
                        break;
                    }

                    var needed = chamber.EruptionThresholdCubicMeters - chamber.StoredCubicMeters;
                    var timeToThreshold = needed / rate;
                    if (timeToThreshold > remaining)
                    {
                        chamber.StoredCubicMeters += rate * remaining;
                        context.Grid.MagmaSuppliedCubicMeters += rate * remaining;
                        remaining = 0;
                        break;
                    }

                    var consumed = Math.Max(0, timeToThreshold);
                    chamber.StoredCubicMeters += rate * consumed;
                    context.Grid.MagmaSuppliedCubicMeters += rate * consumed;
                    offset += consumed;
                    remaining -= consumed;
                    // 压力达到破裂阈值：喷出至残余压力对应的体积。
                    var erupted = chamber.StoredCubicMeters - residual;
                    chamber.StoredCubicMeters = residual;
                    if (erupted > 0)
                        events.Add((elapsed + offset, events.Count, chamber, erupted));
                }
            }

            // 按发生时间顺序执行喷发事件，使不同时间步长下的堆积顺序一致并收敛。
            events.Sort((a, b) =>
            {
                var comparison = a.Time.CompareTo(b.Time);
                return comparison != 0 ? comparison : a.Order.CompareTo(b.Order);
            });
            foreach (var item in events)
            {
                context.Grid.MagmaEruptedCubicMeters += item.Volume;
                Erupt(context, item.Chamber, item.Volume, spacing, size, cellArea, seed, windX, windY, windSpeed,
                    minimum, maximum, seaLevel, distanceBuffer, cancellationToken);
            }

            elapsed += dt;
        }

        double stored = 0, deposited = 0;
        foreach (var chamber in chambers) stored += chamber.StoredCubicMeters;
        for (var y = grid.HaloSize; y < grid.HaloSize + grid.CoreSize; y++)
        for (var x = grid.HaloSize; x < grid.HaloSize + grid.CoreSize; x++)
            deposited += Math.Max(0, grid.VolcanicThickness[grid.Index(x, y)]) * cellArea;
        grid.MagmaStoredCubicMeters = stored;
        grid.MagmaDepositedCubicMeters = deposited;
        grid.MagmaExportedCubicMeters = Math.Max(0, grid.MagmaEruptedCubicMeters - deposited);
    }

    private static double[] BoxBlur(double[] source, int size, int radius)
    {
        var horizontal = new double[source.Length];
        var result = new double[source.Length];
        for (var y = 0; y < size; y++)
        {
            var sum = 0.0;
            var count = 0;
            for (var x = -radius; x <= radius; x++)
            {
                var xx = Math.Clamp(x, 0, size - 1);
                sum += source[xx + y * size];
                count++;
            }

            for (var x = 0; x < size; x++)
            {
                horizontal[x + y * size] = sum / count;
                var remove = Math.Clamp(x - radius, 0, size - 1);
                var add = Math.Clamp(x + radius + 1, 0, size - 1);
                sum += source[add + y * size] - source[remove + y * size];
            }
        }

        for (var x = 0; x < size; x++)
        {
            var sum = 0.0;
            var count = 0;
            for (var y = -radius; y <= radius; y++)
            {
                var yy = Math.Clamp(y, 0, size - 1);
                sum += horizontal[x + yy * size];
                count++;
            }

            for (var y = 0; y < size; y++)
            {
                result[x + y * size] = sum / count;
                var remove = Math.Clamp(y - radius, 0, size - 1);
                var add = Math.Clamp(y + radius + 1, 0, size - 1);
                sum += horizontal[x + add * size] - horizontal[x + remove * size];
            }
        }

        return result;
    }

    private static List<Chamber> FindChambers(double[] smoothed, double[] activity, double[] silica,
        double[] volatileFraction, RegionGrid grid, double spacing, int size)
    {
        var radiusCells = Math.Max(1, (int)Math.Round(ChamberRadiusMeters / spacing));
        var chambers = new List<Chamber>();
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var index = x + y * size;
            if (activity[index] < MinimumMeltActivity) continue;
            var value = smoothed[index];
            var isMaximum = true;
            for (var dy = -radiusCells; dy <= radiusCells && isMaximum; dy++)
            {
                var ny = y + dy;
                if ((uint)ny >= (uint)size) continue;
                for (var dx = -radiusCells; dx <= radiusCells; dx++)
                {
                    var nx = x + dx;
                    if ((uint)nx >= (uint)size) continue;
                    if (dx * dx + dy * dy > radiusCells * radiusCells) continue;
                    var neighbor = nx + ny * size;
                    var other = smoothed[neighbor];
                    if (other > value || (other == value && neighbor < index))
                    {
                        isMaximum = false;
                        break;
                    }
                }
            }

            if (!isMaximum) continue;
            chambers.Add(new Chamber
            {
                X = x,
                Y = y,
                Activity = activity[index],
                Silica = silica[index],
                Volatile = volatileFraction[index],
                YieldStrength = MagmaEruptionPhysics.YieldStrengthPascals(silica[index])
            });
            if (chambers.Count >= 64) return chambers;
        }

        return chambers;
    }

    private static void AssignCatchments(List<Chamber> chambers, int size, double spacing, double cellArea,
        double[] activity)
    {
        var areas = new double[chambers.Count];
        var activitySum = new double[chambers.Count];
        var cells = new long[chambers.Count];
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var best = 0;
            var bestDistance = double.MaxValue;
            for (var c = 0; c < chambers.Count; c++)
            {
                var dx = (x - chambers[c].X) * spacing;
                var dy = (y - chambers[c].Y) * spacing;
                var distance = dx * dx + dy * dy;
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = c;
                }
            }

            areas[best] += cellArea;
            activitySum[best] += activity[x + y * size];
            cells[best]++;
        }

        for (var c = 0; c < chambers.Count; c++)
        {
            var meanActivity = cells[c] > 0 ? activitySum[c] / cells[c] : 0;
            chambers[c].CatchmentArea = areas[c];
            chambers[c].SupplyCubicMetersPerYear =
                areas[c] * MagmaEruptionPhysics.MantleMeltRateMetersPerYear * meanActivity;
        }
    }

    private static void Erupt(RegionScaleContext context, Chamber chamber, double volume, double spacing, int size,
        double cellArea, int seed, double windX, double windY, double windSpeed, double minimum, double maximum,
        double seaLevel, double[] distanceBuffer, CancellationToken cancellationToken)
    {
        var grid = context.Grid;
        var ventX = chamber.X;
        var ventY = chamber.Y;
        var ventIndex = ventX + ventY * size;
        var ventElevation = grid.Elevation[ventIndex];

        var explosive = MagmaEruptionPhysics.ExplosiveFraction(chamber.Volatile, chamber.Silica);
        var lavaVolume = volume * (1 - explosive);
        var pyroclasticVolume = volume * explosive;
        var ashFraction = Math.Clamp(0.35 + 0.12 * Math.Log10(Math.Max(1, volume / 1e6)), 0.25, 0.7);
        var ashVolume = pyroclasticVolume * ashFraction;
        var densityCurrentVolume = pyroclasticVolume - ashVolume;

        // 熔岩流：屈服应力决定厚度与流动半径，沿坡向下铺展。
        if (lavaVolume > 0)
        {
            var slope = LocalDownslope(grid, ventX, ventY, size, spacing);
            var runout = MagmaEruptionPhysics.LavaRunoutMeters(lavaVolume, chamber.YieldStrength,
                MagmaEruptionPhysics.MagmaDensity, Math.Atan(slope));
            var lavaRock = chamber.Silica < 0.55 ? VoxelMaterials.Basalt : VoxelMaterials.Andesite;
            SpreadAndDeposit(grid, ventIndex, size, spacing, cellArea, runout, lavaVolume, lavaRock,
                descending: true, exponentialWeight: false, distanceBuffer, minimum, maximum, cancellationToken);
        }

        // 火山碎屑密度流：沿坡向下，能量不足以克服库仑摩擦时停止。
        if (densityCurrentVolume > 0)
        {
            var friction = Math.Tan(MagmaEruptionPhysics.PyroclasticFrictionAngleDegrees * Math.PI / 180);
            SpreadPyroclasticFlow(grid, ventIndex, size, spacing, cellArea, friction, densityCurrentVolume,
                VoxelMaterials.Tuff, distanceBuffer, minimum, maximum, cancellationToken);
        }

        // 火山灰：伞状云随风漂移，按 Stokes 沉降速度给出特征距离并指数衰减沉降。
        if (ashVolume > 0)
        {
            var settling = MagmaEruptionPhysics.AshSettlingVelocity(
                MagmaEruptionPhysics.AshParticleDiameterMeters, MagmaEruptionPhysics.AshParticleDensity);
            var columnHeight = 3000 + 6000 * explosive;
            var fallLength = Math.Clamp(
                MagmaEruptionPhysics.AshFallLengthMeters(columnHeight, windSpeed, settling), 600, 5000);
            DepositAsh(grid, ventX, ventY, size, spacing, cellArea, ashVolume, fallLength, windX, windY, seed,
                minimum, maximum, cancellationToken);
        }

        // 破火山口：喷出体积超过岩浆房体积的临界比例时顶板失稳塌陷。
        if (volume > MagmaEruptionPhysics.CalderaCollapseFraction * chamber.ChamberVolumeCubicMeters)
        {
            var collapseVolume = volume * 0.5;
            CollapseCaldera(grid, ventX, ventY, size, spacing, cellArea, collapseVolume, minimum, seaLevel,
                cancellationToken);
        }
    }

    private static double LocalDownslope(RegionGrid grid, int x, int y, int size, double spacing)
    {
        var index = x + y * size;
        var center = grid.Elevation[index];
        var best = 0.0;
        for (var direction = 0; direction < 8; direction++)
        {
            var nx = x + DirectionX[direction];
            var ny = y + DirectionY[direction];
            if ((uint)nx >= (uint)size || (uint)ny >= (uint)size) continue;
            var neighbor = nx + ny * size;
            var distance = spacing * (direction % 2 == 0 ? 1 : Math.Sqrt(2));
            var slope = (center - grid.Elevation[neighbor]) / distance;
            if (slope > best) best = slope;
        }

        return Math.Clamp(best, 0.02, 1.2);
    }

    private static void SpreadAndDeposit(RegionGrid grid, int ventIndex, int size, double spacing, double cellArea,
        double runout, double volume, ushort rock, bool descending, bool exponentialWeight, double[] distanceBuffer,
        double minimum, double maximum, CancellationToken cancellationToken)
    {
        if (runout <= 0 || volume <= 0) return;
        var length = size * size;
        Array.Fill(distanceBuffer, -1.0);
        var queue = new Queue<int>();
        var cells = new List<int>();
        distanceBuffer[ventIndex] = 0;
        queue.Enqueue(ventIndex);
        cells.Add(ventIndex);
        var limit = (double)runout;
        while (queue.Count > 0)
        {
            if ((cells.Count & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            var current = queue.Dequeue();
            var cx = current % size;
            var cy = current / size;
            var currentDistance = distanceBuffer[current];
            var currentElevation = grid.Elevation[current];
            for (var direction = 0; direction < 8; direction++)
            {
                var nx = cx + DirectionX[direction];
                var ny = cy + DirectionY[direction];
                if ((uint)nx >= (uint)size || (uint)ny >= (uint)size) continue;
                var next = nx + ny * size;
                if (distanceBuffer[next] >= 0) continue;
                var step = spacing * (direction % 2 == 0 ? 1 : Math.Sqrt(2));
                var nextDistance = currentDistance + (double)step;
                if (nextDistance > limit) continue;
                // 仅沿下坡或近平坦方向流动（允许 1 m 的局部起伏容差）。
                if (descending && grid.Elevation[next] > currentElevation + 1.0) continue;
                distanceBuffer[next] = nextDistance;
                queue.Enqueue(next);
                cells.Add(next);
            }
        }

        double totalWeight = 0;
        foreach (var cell in cells)
        {
            var distance = distanceBuffer[cell];
            var weight = exponentialWeight
                ? Math.Exp(-distance / Math.Max(1.0, runout * 0.5))
                : Math.Max(0.05, 1.0 - distance / Math.Max(1e-6, runout));
            totalWeight += weight;
        }

        if (totalWeight <= 0) return;
        foreach (var cell in cells)
        {
            var distance = distanceBuffer[cell];
            var weight = exponentialWeight
                ? Math.Exp(-distance / Math.Max(1.0, runout * 0.5))
                : Math.Max(0.05, 1.0 - distance / Math.Max(1e-6, runout));
            var thickness = volume * (weight / totalWeight) / cellArea;
            Deposit(grid, cell, thickness, rock, minimum, maximum);
        }
    }

    private static void SpreadPyroclasticFlow(RegionGrid grid, int ventIndex, int size, double spacing,
        double cellArea, double friction, double volume, ushort rock, double[] distanceBuffer, double minimum,
        double maximum, CancellationToken cancellationToken)
    {
        var length = size * size;
        Array.Fill(distanceBuffer, -1.0);
        var ventElevation = grid.Elevation[ventIndex];
        var queue = new Queue<int>();
        var cells = new List<int>();
        distanceBuffer[ventIndex] = 0;
        queue.Enqueue(ventIndex);
        cells.Add(ventIndex);
        while (queue.Count > 0)
        {
            if ((cells.Count & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            var current = queue.Dequeue();
            var cx = current % size;
            var cy = current / size;
            var currentDistance = distanceBuffer[current];
            var currentElevation = grid.Elevation[current];
            for (var direction = 0; direction < 8; direction++)
            {
                var nx = cx + DirectionX[direction];
                var ny = cy + DirectionY[direction];
                if ((uint)nx >= (uint)size || (uint)ny >= (uint)size) continue;
                var next = nx + ny * size;
                if (distanceBuffer[next] >= 0) continue;
                var step = spacing * (direction % 2 == 0 ? 1 : Math.Sqrt(2));
                var nextDistance = currentDistance + (double)step;
                if (grid.Elevation[next] > currentElevation + 1.0) continue;
                // 能量条件：总高程降必须足以克服沿程库仑摩擦。
                if (ventElevation - grid.Elevation[next] < friction * nextDistance) continue;
                if (nextDistance > 20000) continue;
                distanceBuffer[next] = nextDistance;
                queue.Enqueue(next);
                cells.Add(next);
            }
        }

        double totalWeight = 0;
        foreach (var cell in cells)
            totalWeight += Math.Exp(-distanceBuffer[cell] / 800.0);
        if (totalWeight <= 0) return;
        foreach (var cell in cells)
        {
            var weight = Math.Exp(-distanceBuffer[cell] / 800.0);
            var thickness = volume * (weight / totalWeight) / cellArea;
            Deposit(grid, cell, thickness, rock, minimum, maximum);
        }
    }

    private static void DepositAsh(RegionGrid grid, int ventX, int ventY, int size, double spacing, double cellArea,
        double volume, double fallLength, double windX, double windY, int seed, double minimum, double maximum,
        CancellationToken cancellationToken)
    {
        var drift = Math.Min(1200, fallLength * 0.25);
        var centerWorldX = grid.GlobalSampleX(ventX) * spacing + windX * drift;
        var centerWorldY = grid.GlobalSampleY(ventY) * spacing + windY * drift;
        var cutoff = 3.0 * fallLength;
        var weights = new double[grid.Elevation.Length];
        double totalWeight = 0;
        var originX = grid.GlobalSampleX(0) * spacing;
        var originY = grid.GlobalSampleY(0) * spacing;
        for (var y = 0; y < size; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var worldY = originY + y * spacing;
            var dy = worldY - centerWorldY;
            for (var x = 0; x < size; x++)
            {
                var worldX = originX + x * spacing;
                var dx = worldX - centerWorldX;
                var distance = Math.Sqrt(dx * dx + dy * dy);
                if (distance > cutoff) continue;
                var weight = Math.Exp(-distance / fallLength);
                var index = x + y * size;
                weights[index] = weight;
                totalWeight += weight;
            }
        }

        if (totalWeight <= 0) return;
        for (var i = 0; i < weights.Length; i++)
        {
            var weight = weights[i];
            if (weight <= 0) continue;
            var thickness = volume * (weight / totalWeight) / cellArea;
            Deposit(grid, i, thickness, VoxelMaterials.Tuff, minimum, maximum);
        }
    }

    private static void CollapseCaldera(RegionGrid grid, int centerX, int centerY, int size, double spacing,
        double cellArea, double collapseVolume, double minimum, double seaLevel, CancellationToken cancellationToken)
    {
        var weights = new double[grid.Elevation.Length];
        double totalWeight = 0;
        for (var y = 0; y < size; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var x = 0; x < size; x++)
            {
                var dx = (x - centerX) * spacing;
                var dy = (y - centerY) * spacing;
                var distance = Math.Sqrt(dx * dx + dy * dy);
                if (distance >= ChamberRadiusMeters) continue;
                var weight = 1.0 - distance / ChamberRadiusMeters;
                var index = x + y * size;
                weights[index] = weight;
                totalWeight += weight;
            }
        }

        if (totalWeight <= 0) return;
        double removed = 0;
        for (var i = 0; i < weights.Length; i++)
        {
            var weight = weights[i];
            if (weight <= 0) continue;
            var depth = collapseVolume * (weight / totalWeight) / cellArea;
            var before = grid.Elevation[i];
            var after = (double)Math.Max(minimum, before - depth);
            grid.Elevation[i] = after;
            removed += (before - after) * cellArea;
            if (after < seaLevel && grid.WaterSurface[i] < seaLevel) grid.WaterSurface[i] = (double)seaLevel;
        }

        grid.CalderaCollapseCubicMeters += removed;
    }

    private static void Deposit(RegionGrid grid, int index, double thickness, ushort rock, double minimum,
        double maximum)
    {
        if (!(thickness > 0) || !double.IsFinite(thickness)) return;
        var elevation = Math.Clamp(grid.Elevation[index] + thickness, minimum, maximum);
        var added = elevation - grid.Elevation[index];
        if (added <= 0) return;
        grid.Elevation[index] = (double)elevation;
        grid.VolcanicThickness[index] += (double)added;
        grid.BedrockMaterialId[index] = rock;
        var properties = Lithology.Of(rock);
        grid.Hardness[index] = (double)properties.Hardness;
        grid.Solubility[index] = (double)properties.Solubility;
        grid.TalusAngleDegrees[index] = (double)properties.TalusAngleDegrees;
        grid.SedimentGrainSize[index] = (double)Math.Max(grid.SedimentGrainSize[index], properties.GrainSizeMeters);
    }
}
