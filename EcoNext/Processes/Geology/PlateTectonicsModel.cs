using System.Numerics;

namespace EcoNext.Processes;

/// <summary>
/// 基于 Worley 细胞的板块构造系统：划分岩石圈板块，判定会聚/张裂/转换边界，
/// 并输出地壳性质、抬升、沉降、火山与地震活动。按项目约定，Worley 噪声仅在本板块系统内使用。
/// </summary>
public sealed class PlateTectonicsModel : ITectonicModel, ITectonicProcess
{
    /// <inheritdoc/>
    public string Id => "terrain.tectonic.plates";
    /// <inheritdoc/>
    public int Version => 1;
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

    /// <inheritdoc/>
    public void Execute(WorldScaleContext context, CancellationToken cancellationToken)
    {
        // 解析式模型无需预计算；作为世界级过程注册以便契约报告与指纹包含板块系统。
    }

    /// <inheritdoc/>
    public TectonicSample Sample(WorldPosition position, WorldDefinition definition)
    {
        var seed = definition.Settings.Seed;
        var x = position.X;
        var y = position.Y;
        var warpX = Noise.Fbm2(x / WarpScaleMeters, y / WarpScaleMeters, seed + 211, 3) * WarpAmplitudeMeters;
        var warpY = Noise.Fbm2(x / WarpScaleMeters + 13.1, y / WarpScaleMeters - 7.7, seed + 213, 3) * WarpAmplitudeMeters;
        var w = Noise.Worley2((x + warpX) / PlateCellMeters, (y + warpY) / PlateCellMeters, seed + 223);

        var boundaryDistance = Math.Max(0, (w.F2 - w.F1) * 0.5 * PlateCellMeters);
        var proximity = Noise.SmoothStep(BoundaryWidthMeters, 0, boundaryDistance);

        var oceanic = PlateOceanic(w.CellX, w.CellY, seed);
        var neighborOceanic = PlateOceanic(w.SecondCellX, w.SecondCellY, seed);
        var velocity = PlateVelocity(w.CellX, w.CellY, seed);
        var neighborVelocity = PlateVelocity(w.SecondCellX, w.SecondCellY, seed);
        var relX = (double)velocity.X - neighborVelocity.X;
        var relY = (double)velocity.Y - neighborVelocity.Y;
        // 边界法线：两特征点连线指向当前板块内部。
        var nx = w.NearestX - w.SecondX;
        var ny = w.NearestY - w.SecondY;
        var length = Math.Sqrt(nx * nx + ny * ny);
        if (length > 1e-9)
        {
            nx /= length;
            ny /= length;
        }

        var convergence = -(relX * nx + relY * ny); // >0 会聚，<0 张裂
        var shear = Math.Abs(relX * -ny + relY * nx);
        var collision = proximity * Noise.Clamp01(convergence / ReferenceSpeed);
        var rifting = proximity * Noise.Clamp01(-convergence / ReferenceSpeed);
        var shearing = proximity * Noise.Clamp01(shear / ReferenceSpeed);

        // 地幔柱热点：独立的大尺度细胞中心（仍属板块系统内部的 Worley 采样）。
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

    private static double PlateHash(long cx, long cy, long channel, int seed) =>
        Noise.Hash01(cx, cy, channel, seed + 227);

    private static double PlateOceanic(long cx, long cy, int seed) =>
        PlateHash(cx, cy, 3, seed) < OceanicPlateProbability ? 1 : 0;

    private static Vector2 PlateVelocity(long cx, long cy, int seed)
    {
        var angle = PlateHash(cx, cy, 4, seed) * Math.Tau;
        var speed = 0.02 + PlateHash(cx, cy, 5, seed) * 0.06;
        return new Vector2((float)(Math.Cos(angle) * speed), (float)(Math.Sin(angle) * speed));
    }

    private static int PlateId(long cx, long cy, int seed) =>
        (int)(Noise.Hash(cx, cy, seed + 227) & 0x7fffffffu);
}
