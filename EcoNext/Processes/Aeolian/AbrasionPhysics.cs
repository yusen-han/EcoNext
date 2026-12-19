namespace EcoNext.Processes;

/// <summary>风蚀露头统计量（用于验收与过程诊断）。</summary>
/// <param name="UndercutDepthMeters">近地面最大侧向掏蚀深度（米）。</param>
/// <param name="CapOverhangMeters">上覆硬层相对下伏软层的悬挑宽度（米）。</param>
/// <param name="MushroomWidthMeters">风蚀蘑菇状剖面宽度（硬层前缘到软层掏蚀前缘，米）。</param>
/// <param name="ErodedVolumeCubicMeters">单位走向长度被磨蚀体积（m³/m）。</param>
/// <param name="MaxRetreatMeters">最大侧向后退距离（米）。</param>
public sealed record AbrasionOutcropStatistics(
    double UndercutDepthMeters,
    double CapOverhangMeters,
    double MushroomWidthMeters,
    double ErodedVolumeCubicMeters,
    double MaxRetreatMeters);

/// <summary>
/// 风蚀磨蚀物理：跃移输沙通量随高度按指数衰减 q(h) = q0·exp(−h/H)（H 为跃移层厚度，分米量级），
/// 近地面通量最大；磨蚀速率 ∝ q(h)·(1 − hardness)²·(0.5 + defect)，硬度高的上覆硬层抗磨蚀，
/// 下伏软层在强通量带被优先掏蚀，从而自然形成上覆硬层悬挑的风蚀蘑菇与沿风向的雅丹状差异侵蚀，
/// 不使用任何形状模板。
/// </summary>
public static class AbrasionPhysics
{
    /// <summary>跃移层特征衰减高度（米）。</summary>
    public const double DecayHeightMeters = 0.35;
    /// <summary>磨蚀系数（m²/kg 量级）。</summary>
    public const double AbrasionCoefficient = 2e-10;
    /// <summary>每年秒数。</summary>
    public const double SecondsPerYear = 31557600;

    /// <summary>高度 h 处的跃移输沙通量（kg/(m·s)）：地面通量按指数衰减。</summary>
    public static double FluxAtHeight(double groundSaltationFlux, double heightMeters,
        double decayHeightMeters = DecayHeightMeters)
    {
        var h = Math.Max(0, heightMeters);
        var scale = Math.Max(0.01, decayHeightMeters);
        return Math.Max(0, groundSaltationFlux) * Math.Exp(-h / scale);
    }

    /// <summary>磨蚀速率（m/yr）：与高度通量成正比，随岩石硬度平方降低、随缺陷（节理）密度增大。</summary>
    public static double AbrasionRateMetersPerYear(double fluxAtHeight, double hardness, double defectFactor,
        double coefficient = AbrasionCoefficient)
    {
        var h = Math.Clamp(hardness, 0, 1);
        var defect = Math.Clamp(defectFactor, 0, 1);
        return coefficient * Math.Max(0, fluxAtHeight) * (1 - h) * (1 - h) * (0.5 + defect) * SecondsPerYear;
    }

    /// <summary>
    /// 二维露头侧向磨蚀模拟：风沿 +x 吹拂，各高度行按当地通量与岩性硬度独立后退（前缘推进），
    /// 行岩性由 hardnessByRow（自地面向上）给出。返回掏蚀深度、硬层悬挑与蘑菇宽度等统计量。
    /// </summary>
    public static AbrasionOutcropStatistics SimulateOutcrop(int widthCells, int heightCells, double cellSizeMeters,
        IReadOnlyList<double> hardnessByRow, double groundSaltationFlux, double defectFactor, double timeYears)
    {
        if (widthCells < 3 || heightCells < 1 || hardnessByRow.Count < heightCells)
            return new AbrasionOutcropStatistics(0, 0, 0, 0, 0);
        var initialFront = 1;
        var front = new double[heightCells];
        var erodedVolume = 0.0;
        for (var row = 0; row < heightCells; row++)
        {
            var height = (row + 0.5) * cellSizeMeters;
            var flux = FluxAtHeight(groundSaltationFlux, height);
            var rate = AbrasionRateMetersPerYear(flux, hardnessByRow[row], defectFactor);
            var retreat = Math.Min((widthCells - initialFront - 1) * cellSizeMeters, rate * Math.Max(0, timeYears));
            front[row] = initialFront + retreat / cellSizeMeters;
            erodedVolume += retreat * cellSizeMeters;
        }

        // 逐行寻找最软/最硬层：硬层前缘（悬挑端）与软层前缘（掏蚀端）之差即蘑菇悬挑宽度。
        var maxFront = front.Max();
        var minFront = front.Min();
        var overhang = Math.Max(0, maxFront - minFront) * cellSizeMeters;
        var undercut = (maxFront - initialFront) * cellSizeMeters;
        return new AbrasionOutcropStatistics(undercut, overhang, overhang, erodedVolume, undercut);
    }
}
