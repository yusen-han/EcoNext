namespace EcoNext.Processes;

/// <summary>
/// 物理化海岸过程：在 SMB 风浪与波能崖蚀基础上，加入 CERC 沿岸输沙通量与岸线泥沙收支：
/// 沿岸输沙率 Q_ls 的沿岸梯度决定侵蚀（通量发散）与沉积（通量收敛），沉积物按孔隙度换算体积，
/// 记录侵蚀/沉积/输出体积收支。
/// </summary>
internal static class PhysicalCoastalErosion
{
    public static void Execute(RegionScaleContext context, CancellationToken cancellationToken)
    {
        var grid = context.Grid;
        var world = context.World;
        var definition = world.Definition;
        var settings = definition.Settings;
        var seaLevel = settings.SeaLevelMeters;
        var vertical = 16.0f;
        var spacing = definition.SimulationVoxelSizeMeters;
        var size = grid.Size;
        var halo = grid.HaloSize;
        var cellArea = spacing * spacing;
        var durationYears = 30.0 * Math.Sqrt(GeologicalTime.Scale(settings));
        var seconds = durationYears * HydrologyPhysics.SecondsPerYear;

        var elevation = new float[size * size];
        Array.Copy(grid.Elevation, elevation, elevation.Length);
        var transport = new float[size * size];
        var shoreMask = new bool[size * size];
        var upper = seaLevel + 1.5 * vertical;
        var lower = seaLevel - 2.0 * vertical;

        for (var y = 0; y < size; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var worldY = definition.GetWorldY(grid.GlobalSampleY(y));
            for (var x = 0; x < size; x++)
            {
                var index = x + y * size;
                var cellElevation = elevation[index];
                if (cellElevation > upper || cellElevation < lower) continue;
                var water = 0;
                var total = 0;
                for (var dy = -2; dy <= 2; dy++)
                for (var dx = -2; dx <= 2; dx++)
                {
                    var nx = x + dx;
                    var ny = y + dy;
                    if ((uint)nx >= (uint)size || (uint)ny >= (uint)size) continue;
                    total++;
                    if (elevation[nx + ny * size] < seaLevel) water++;
                }

                var openness = total > 0 ? water / (float)total : 0f;
                if (openness < 0.08f) continue;
                shoreMask[index] = true;

                var worldX = definition.GetWorldX(grid.GlobalSampleX(x));
                var wind = definition.Settings.PrevailingWind;
                var windSpeed = 6.0;
                if (world.Atmosphere is not null)
                {
                    var air = world.SampleAtmosphere(worldX, worldY, seaLevel);
                    if (air is { } atmosphere)
                    {
                        wind = atmosphere.WindMetersPerSecond;
                        windSpeed = Math.Max(2.0, wind.Length());
                        if (windSpeed > 0.01f) wind /= (float)windSpeed;
                    }
                }

                var fetch = 50_000 * Math.Max(0.15f, openness);
                var waveHeight = CoastalPhysics.SignificantWaveHeight(windSpeed, fetch);
                var wavePeriod = CoastalPhysics.WavePeriod(windSpeed, fetch);
                var waveAngle = 0.6; // 代表性斜向入射角（弧度）
                transport[index] = (float)CoastalPhysics.LongshoreTransportRate(waveHeight, wavePeriod, waveAngle);
            }
        }

        var windDir = definition.Settings.PrevailingWind;
        var windLength = Math.Max(1e-6f, windDir.Length());
        var wx = windDir.X / windLength;
        var wy = windDir.Y / windLength;
        // 北半球沿岸流方向为风向右侧 90°。
        var hemisphere = (definition.GetWorldY(grid.GlobalSampleY(halo)) / 111320.0) >= 0 ? 1.0 : -1.0;
        var tx = -wy * (float)hemisphere;
        var ty = wx * (float)hemisphere;
        var stepX = tx;
        var stepY = ty;

        double eroded = 0, deposited = 0;
        for (var y = halo; y < halo + grid.CoreSize; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var x = halo; x < halo + grid.CoreSize; x++)
            {
                var index = x + y * size;
                if (!shoreMask[index]) continue;
                var plusX = Math.Clamp((int)Math.Round(x + stepX), 0, size - 1);
                var plusY = Math.Clamp((int)Math.Round(y + stepY), 0, size - 1);
                var minusX = Math.Clamp((int)Math.Round(x - stepX), 0, size - 1);
                var minusY = Math.Clamp((int)Math.Round(y - stepY), 0, size - 1);
                var plus = transport[plusX + plusY * size];
                var minus = transport[minusX + minusY * size];
                var gradient = (plus - minus) / (2.0 * spacing);
                var thickness = (float)(-gradient * seconds / (1 - CoastalPhysics.Porosity));
                if (!float.IsFinite(thickness)) continue;
                var gridIndex = grid.Index(x, y);
                var cellElevation = elevation[index];
                if (thickness < 0)
                {
                    // 通量发散：侵蚀，受可用高度与单步上限约束。
                    var cut = Math.Min(-thickness, Math.Min(0.75f * vertical, Math.Max(0, cellElevation - (float)lower)));
                    if (cut <= 0.02f) continue;
                    grid.Elevation[gridIndex] = cellElevation - cut;
                    grid.SedimentGrainSize[gridIndex] = 0.024f;
                    eroded += cut * cellArea;
                }
                else if (thickness > 0)
                {
                    var add = Math.Min(thickness, 0.5f * vertical);
                    if (add <= 0.02f) continue;
                    grid.Elevation[gridIndex] = cellElevation + add;
                    grid.SedimentGrainSize[gridIndex] = 0.004f;
                    deposited += add * cellArea;
                }
            }
        }

        context.Grid.CoastalErodedCubicMeters += eroded;
        context.Grid.CoastalDepositedCubicMeters += deposited;
        context.Grid.CoastalExportedCubicMeters += eroded - deposited;
    }
}
