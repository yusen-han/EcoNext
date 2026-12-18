namespace EcoNext.Processes;

/// <summary>
/// 边坡稳定性力学：无限边坡模型，安全系数
/// FS = [c′ + (γ·z·cos²β − u)·tanφ] / (γ·z·sinβ·cosβ)，
/// 其中 c′ 为有效黏聚力（由岩土硬度给出）、φ 为内摩擦角（安息角）、u 为滑面处孔隙水压力（由地下水位高出滑面的水头给出）。
/// FS &lt; 1 时边坡失稳发生滑坡/泥石流；临界坡角由 FS = 1 数值求解，随黏聚力与内摩擦角单调增大、随孔隙水压增大而减小。
/// </summary>
public static class SlopeStabilityPhysics
{
    /// <summary>水密度（kg/m³）。</summary>
    public const double WaterDensity = 1000;
    /// <summary>重力加速度（m/s²）。</summary>
    public const double Gravity = 9.81;
    /// <summary>风化层湿密度（kg/m³）。</summary>
    public const double RegolithDensity = 1800;

    /// <summary>由地下水位高出滑面的水头（米）计算孔隙水压力（Pa）。</summary>
    public static double PorePressurePascals(double waterHeadAboveSlipMeters) =>
        WaterDensity * Gravity * Math.Max(0, waterHeadAboveSlipMeters);

    /// <summary>无限边坡安全系数；无驱动剪应力时返回 1e6。</summary>
    public static double FactorOfSafety(double slopeRadians, double cohesionPascals, double frictionAngleRadians,
        double soilThicknessMeters, double soilDensityKgPerCubicMeter, double porePressurePascals)
    {
        var beta = Math.Clamp(slopeRadians, 0, Math.PI * 0.5 - 1e-4);
        var z = Math.Max(0.01, soilThicknessMeters);
        var sin = Math.Sin(beta);
        var cos = Math.Cos(beta);
        var driving = soilDensityKgPerCubicMeter * Gravity * z * sin * cos;
        if (driving <= 1e-9) return 1e6;
        var normal = soilDensityKgPerCubicMeter * Gravity * z * cos * cos - Math.Max(0, porePressurePascals);
        var resisting = Math.Max(0, cohesionPascals) + Math.Max(0, normal) * Math.Tan(Math.Clamp(frictionAngleRadians, 0, Math.PI * 0.5 - 1e-4));
        return resisting / driving;
    }

    /// <summary>临界坡角（弧度）：FS 降至 1 的最低坡角；全坡段稳定时返回接近 90°。</summary>
    public static double CriticalSlopeAngleRadians(double cohesionPascals, double frictionAngleRadians,
        double soilThicknessMeters, double soilDensityKgPerCubicMeter, double porePressurePascals)
    {
        const double maximum = Math.PI * 0.5 - 1e-4;
        const int samples = 720;
        var previousAngle = 0.0;
        var previousFactor = FactorOfSafety(0.0005, cohesionPascals, frictionAngleRadians, soilThicknessMeters,
            soilDensityKgPerCubicMeter, porePressurePascals);
        for (var i = 1; i <= samples; i++)
        {
            var angle = maximum * i / samples;
            var factor = FactorOfSafety(angle, cohesionPascals, frictionAngleRadians, soilThicknessMeters,
                soilDensityKgPerCubicMeter, porePressurePascals);
            if (factor <= 1)
            {
                // 在 [previousAngle, angle] 内 FS 由 >1 降至 ≤1，二分求根。
                var low = previousAngle;
                var high = angle;
                for (var iteration = 0; iteration < 48; iteration++)
                {
                    var middle = (low + high) * 0.5;
                    if (FactorOfSafety(middle, cohesionPascals, frictionAngleRadians, soilThicknessMeters,
                            soilDensityKgPerCubicMeter, porePressurePascals) > 1) low = middle;
                    else high = middle;
                }

                return (low + high) * 0.5;
            }

            previousAngle = angle;
            previousFactor = factor;
        }

        _ = previousFactor;
        return maximum;
    }

    /// <summary>蠕移扩散系数（m²/yr）：随岩性硬度降低、随渗透性、土壤含水率与冻融循环增强。</summary>
    public static double CreepDiffusivity(double hardness, double permeability, double soilMoisture,
        double temperatureCelsius)
    {
        var frost = Math.Exp(-temperatureCelsius * temperatureCelsius / 32.0);
        var baseDiffusivity = 0.006 * (1 - 0.5 * Math.Clamp(hardness, 0, 1)) * (0.5 + Math.Clamp(permeability, 0, 1));
        return baseDiffusivity * (0.5 + 0.8 * frost + 0.4 * Math.Clamp(soilMoisture, 0, 1));
    }
}
