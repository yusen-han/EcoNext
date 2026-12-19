using System.Numerics;

namespace EcoNext.Processes;

/// <summary>
/// 基于 Worley 细胞的板块构造系统：划分岩石圈板块，判定会聚/张裂/转换边界，
/// 并输出地壳性质、抬升、沉降、火山与地震活动。按项目约定，Worley 噪声仅在本板块系统内使用。
/// 启用演化时，板块随地质时间按欧拉极旋转平移，边界类型随时间改变；洋壳年龄由距扩张脊距离与
/// 半扩张速率估算，并按半空间冷却模型产生热沉降。
/// </summary>
public sealed class PlateTectonicsModel : ITectonicModel, ITectonicProcess
{
    /// <inheritdoc/>
    public string Id => "terrain.tectonic.plates";
    /// <inheritdoc/>
    public int Version => 3;
    /// <inheritdoc/>
    public IReadOnlyList<string> ProvidedFields { get; } = ["field.tectonics"];

    private const double PlateCellMeters = 200000;
    private const double WarpScaleMeters = 420000;
    private const double WarpAmplitudeMeters = 56000;
    private const double BoundaryWidthMeters = 52000;
    private const double HotSpotCellMeters = 480000;
    private const double HotSpotRadiusCells = 0.075;
    private const double ReferenceSpeed = 0.06;
    private const double OceanicPlateProbability = 0.78;
    private const double MaximumPlateDisplacementMeters = 180000;
    private const double MaximumOceanicAgeYears = 180_000_000;
    private const double RidgeCrestDepthMeters = 2500;
    private const double ThermalSubsidenceCoefficient = 350;
    private const double EulerAngularSpeedRadiansPerYear = Math.Tau / 50_000_000;

    /// <inheritdoc/>
    public void Execute(WorldScaleContext context, CancellationToken cancellationToken)
    {
        // 解析式模型无需预计算；作为世界级过程注册以便契约报告与指纹包含板块系统。
    }

    /// <inheritdoc/>
    public TectonicSample Sample(WorldPosition position, WorldDefinition definition)
    {
        var settings = definition.Settings;
        if (!settings.TectonicEvolutionEnabled)
            return SampleStatic(position, definition.Settings.Seed);

        var seed = settings.Seed;
        var time = settings.GeologicalTimeYears;
        // 回溯到物质点：板块以各自速度平移，固定世界坐标处看到的板块与边界随时间迁移。
        var sx = position.X;
        var sy = position.Y;
        if (time > 0)
        {
            for (var iteration = 0; iteration < 2; iteration++)
            {
                var probe = PlateCellAt(sx, sy, seed);
                var probeVelocity = PlateVelocity(probe.CellX, probe.CellY, seed, time);
                sx = position.X - probeVelocity.X * time;
                sy = position.Y - probeVelocity.Y * time;
            }
        }

        var x = position.X;
        var y = position.Y;
        var warpX = Noise.Fbm2(x / WarpScaleMeters, y / WarpScaleMeters, seed + 211, 3) * WarpAmplitudeMeters +
                    Noise.Fbm2(x / 130000 + 5.3, y / 130000 - 2.1, seed + 215, 3) * 11000;
        var warpY = Noise.Fbm2(x / WarpScaleMeters + 13.1, y / WarpScaleMeters - 7.7, seed + 213, 3) * WarpAmplitudeMeters +
                    Noise.Fbm2(x / 130000 - 8.7, y / 130000 + 4.9, seed + 219, 3) * 11000;
        var w = Noise.Worley2((sx + warpX) / PlateCellMeters, (sy + warpY) / PlateCellMeters, seed + 223);

        // 边界距离叠加平滑扰动，使细胞边界弯曲而非直线平分线。
        var boundaryRoughness = Noise.Fbm2(x / 62000 + 3.7, y / 62000 - 9.1, seed + 217, 3) * 9000;
        var boundaryDistance = Math.Max(0, (w.F2 - w.F1) * 0.5 * PlateCellMeters + boundaryRoughness);
        var proximity = Noise.SmoothStep(BoundaryWidthMeters, 0, boundaryDistance);

        var oceanic = PlateOceanic(w.CellX, w.CellY, seed);
        var neighborOceanic = PlateOceanic(w.SecondCellX, w.SecondCellY, seed);
        var velocity = PlateVelocity(w.CellX, w.CellY, seed, time);
        var neighborVelocity = PlateVelocity(w.SecondCellX, w.SecondCellY, seed, time);
        var relX = (double)velocity.X - neighborVelocity.X;
        var relY = (double)velocity.Y - neighborVelocity.Y;
        var nx = w.NearestX - w.SecondX;
        var ny = w.NearestY - w.SecondY;
        var length = Math.Sqrt(nx * nx + ny * ny);
        if (length > 1e-9)
        {
            nx /= length;
            ny /= length;
        }

        var convergence = -(relX * nx + relY * ny);
        var shear = Math.Abs(relX * -ny + relY * nx);
        var collision = proximity * Noise.Clamp01(convergence / ReferenceSpeed);
        var rifting = proximity * Noise.Clamp01(-convergence / ReferenceSpeed);
        var shearing = proximity * Noise.Clamp01(shear / ReferenceSpeed);

        var plume = Noise.Worley2((x + warpX * 0.5) / HotSpotCellMeters, (y + warpY * 0.5) / HotSpotCellMeters, seed + 229);
        var hotSpot = Noise.SmoothStep(HotSpotRadiusCells, HotSpotRadiusCells * 0.2, plume.F1);

        var bothOceanic = oceanic * neighborOceanic;
        var bothContinental = (1 - oceanic) * (1 - neighborOceanic);
        var subduction = collision * (1 - bothContinental);
        var collisionOrogeny = collision * (0.35 + 0.65 * bothContinental);

        var uplift = collisionOrogeny * 0.0095 + subduction * 0.0035 +
                     rifting * (0.0018 + 0.0008 * bothContinental) + shearing * 0.0015 +
                     hotSpot * 0.0035 + (1 - oceanic) * 0.0006;
        var subsidence = rifting * (0.0022 + 0.0032 * bothContinental) + shearing * 0.0007 +
                         oceanic * (1 - proximity) * 0.0011;

        // 洋壳年龄：距最近扩张边界的距离除以半扩张速率，并叠加板块基底年龄。
        var plateAgeYears = 0.0;
        var thermalSubsidence = 0.0;
        if (oceanic > 0.5)
        {
            var speed = Math.Max(0.015, velocity.Length());
            var halfSpreadingRate = Math.Max(0.0125, speed * 0.5);
            var distanceFromRidge = proximity > 0 ? boundaryDistance : PlateCellMeters * 0.5;
            var age = PlateHash(w.CellX, w.CellY, 7, seed) * 40_000_000 + distanceFromRidge / halfSpreadingRate;
            age = Math.Clamp(age, 0, MaximumOceanicAgeYears);
            plateAgeYears = age;
            thermalSubsidence = RidgeCrestDepthMeters +
                                ThermalSubsidenceCoefficient * Math.Sqrt(age / 1_000_000.0);
        }

        var volcanic = Math.Max(subduction * 0.95, Math.Max(rifting * 0.55, hotSpot * 0.9));
        volcanic = Math.Max(volcanic, collision * bothContinental * 0.18);

        var seismic = Noise.Clamp01(proximity * (0.35 + 0.65 * Noise.Clamp01((Math.Abs(convergence) + shear) / ReferenceSpeed)));

        var kind = proximity <= 0.02
            ? PlateBoundaryKind.Interior
            : Math.Abs(convergence) > shear * 1.05
                ? convergence > 0 ? PlateBoundaryKind.Convergent : PlateBoundaryKind.Divergent
                : PlateBoundaryKind.Transform;

        var crustalThickness = oceanic > 0.5
            ? 7000 + PlateHash(w.CellX, w.CellY, 6, seed) * 2500 + collisionOrogeny * 2500
            : 27000 + PlateHash(w.CellX, w.CellY, 6, seed) * 14000 + collisionOrogeny * 11000;
        crustalThickness += hotSpot * 6000;

        return new TectonicSample(
            PlateId(w.CellX, w.CellY, seed),
            kind,
            boundaryDistance,
            convergence,
            shear,
            oceanic,
            crustalThickness,
            uplift,
            subsidence,
            Noise.Clamp01(volcanic),
            seismic)
        {
            OceanicCrustAgeYears = plateAgeYears,
            ThermalSubsidenceMeters = thermalSubsidence
        };
    }

    /// <summary>静态板块场（v0.3 兼容路径）：不随时间演化，边界为原始单一扭曲。</summary>
    private static TectonicSample SampleStatic(WorldPosition position, int seed)
    {
        var x = position.X;
        var y = position.Y;
        var warpX = Noise.Fbm2(x / WarpScaleMeters, y / WarpScaleMeters, seed + 211, 3) * WarpAmplitudeMeters;
        var warpY = Noise.Fbm2(x / WarpScaleMeters + 13.1, y / WarpScaleMeters - 7.7, seed + 213, 3) * WarpAmplitudeMeters;
        var w = Noise.Worley2((x + warpX) / PlateCellMeters, (y + warpY) / PlateCellMeters, seed + 223);

        var boundaryDistance = Math.Max(0, (w.F2 - w.F1) * 0.5 * PlateCellMeters);
        var proximity = Noise.SmoothStep(BoundaryWidthMeters, 0, boundaryDistance);

        var oceanic = PlateOceanic(w.CellX, w.CellY, seed);
        var neighborOceanic = PlateOceanic(w.SecondCellX, w.SecondCellY, seed);
        var velocity = PlateVelocity(w.CellX, w.CellY, seed, 0);
        var neighborVelocity = PlateVelocity(w.SecondCellX, w.SecondCellY, seed, 0);
        var relX = (double)velocity.X - neighborVelocity.X;
        var relY = (double)velocity.Y - neighborVelocity.Y;
        var nx = w.NearestX - w.SecondX;
        var ny = w.NearestY - w.SecondY;
        var length = Math.Sqrt(nx * nx + ny * ny);
        if (length > 1e-9)
        {
            nx /= length;
            ny /= length;
        }

        var convergence = -(relX * nx + relY * ny);
        var shear = Math.Abs(relX * -ny + relY * nx);
        var collision = proximity * Noise.Clamp01(convergence / ReferenceSpeed);
        var rifting = proximity * Noise.Clamp01(-convergence / ReferenceSpeed);
        var shearing = proximity * Noise.Clamp01(shear / ReferenceSpeed);

        var plume = Noise.Worley2((x + warpX * 0.5) / HotSpotCellMeters, (y + warpY * 0.5) / HotSpotCellMeters, seed + 229);
        var hotSpot = Noise.SmoothStep(HotSpotRadiusCells, HotSpotRadiusCells * 0.2, plume.F1);

        var bothOceanic = oceanic * neighborOceanic;
        var bothContinental = (1 - oceanic) * (1 - neighborOceanic);
        var subduction = collision * (1 - bothContinental);
        var collisionOrogeny = collision * (0.35 + 0.65 * bothContinental);

        var uplift = collisionOrogeny * 0.0095 + subduction * 0.0035 +
                     rifting * (0.0018 + 0.0008 * bothContinental) + shearing * 0.0015 +
                     hotSpot * 0.0035 + (1 - oceanic) * 0.0006;
        var subsidence = rifting * (0.0022 + 0.0032 * bothContinental) + shearing * 0.0007 +
                         oceanic * (1 - proximity) * 0.0011;

        var volcanic = Math.Max(subduction * 0.95, Math.Max(rifting * 0.55, hotSpot * 0.9));
        volcanic = Math.Max(volcanic, collision * bothContinental * 0.18);

        var seismic = Noise.Clamp01(proximity * (0.35 + 0.65 * Noise.Clamp01((Math.Abs(convergence) + shear) / ReferenceSpeed)));

        var kind = proximity <= 0.02
            ? PlateBoundaryKind.Interior
            : Math.Abs(convergence) > shear * 1.05
                ? convergence > 0 ? PlateBoundaryKind.Convergent : PlateBoundaryKind.Divergent
                : PlateBoundaryKind.Transform;

        var crustalThickness = oceanic > 0.5
            ? 7000 + PlateHash(w.CellX, w.CellY, 6, seed) * 2500 + collisionOrogeny * 2500
            : 27000 + PlateHash(w.CellX, w.CellY, 6, seed) * 14000 + collisionOrogeny * 11000;
        crustalThickness += hotSpot * 6000;

        return new TectonicSample(
            PlateId(w.CellX, w.CellY, seed),
            kind,
            boundaryDistance,
            convergence,
            shear,
            oceanic,
            crustalThickness,
            uplift,
            subsidence,
            Noise.Clamp01(volcanic),
            seismic);
    }

    private static Noise.WorleySample PlateCellAt(double x, double y, int seed)
    {
        var warpX = Noise.Fbm2(x / WarpScaleMeters, y / WarpScaleMeters, seed + 211, 3) * WarpAmplitudeMeters +
                    Noise.Fbm2(x / 130000 + 5.3, y / 130000 - 2.1, seed + 215, 3) * 11000;
        var warpY = Noise.Fbm2(x / WarpScaleMeters + 13.1, y / WarpScaleMeters - 7.7, seed + 213, 3) * WarpAmplitudeMeters +
                    Noise.Fbm2(x / 130000 - 8.7, y / 130000 + 4.9, seed + 219, 3) * 11000;
        return Noise.Worley2((x + warpX) / PlateCellMeters, (y + warpY) / PlateCellMeters, seed + 223);
    }

    private static double PlateHash(long cx, long cy, long channel, int seed) =>
        Noise.Hash01(cx, cy, channel, seed + 227);

    private static double PlateOceanic(long cx, long cy, int seed) =>
        PlateHash(cx, cy, 3, seed) < OceanicPlateProbability ? 1 : 0;

    private static Vector2 PlateVelocity(long cx, long cy, int seed, double timeYears)
    {
        var angle = PlateHash(cx, cy, 4, seed) * Math.Tau;
        var speed = 0.02 + PlateHash(cx, cy, 5, seed) * 0.06;
        if (timeYears > 0)
        {
            var omega = (PlateHash(cx, cy, 8, seed) - 0.5) * 2 * EulerAngularSpeedRadiansPerYear;
            angle += omega * timeYears;
        }

        return new Vector2((float)(Math.Cos(angle) * speed), (float)(Math.Sin(angle) * speed));
    }

    private static int PlateId(long cx, long cy, int seed) =>
        (int)(Noise.Hash(cx, cy, seed + 227) & 0x7fffffffu);
}
