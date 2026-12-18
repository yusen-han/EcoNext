namespace EcoNext.Processes;

/// <summary>
/// 冰川物理：Glen 流变（n = 3）深度平均冰流速度 u = (2A/(n+2))·(ρg)^n·H^(n+1)·S^n、
/// 度日物质平衡（积累 − 消融）与平衡线高度 ELA = (T_sea − T_melt)/直减率。
/// </summary>
public static class GlacialPhysics
{
    /// <summary>冰密度（kg/m³）。</summary>
    public const double IceDensity = 900;
    /// <summary>重力加速度（m/s²）。</summary>
    public const double Gravity = 9.81;
    /// <summary>Glen 流变指数。</summary>
    public const double GlenExponent = 3;
    /// <summary>Glen 流变系数（Pa⁻³·s⁻¹）。</summary>
    public const double GlenCoefficient = 2.4e-24;
    /// <summary>每年秒数。</summary>
    public const double SecondsPerYear = 31557600;
    /// <summary>度日消融因子（m 冰/yr/°C）。</summary>
    public const double DegreeDayMeltFactor = 0.2;
    /// <summary>消融起始温度（摄氏度）。</summary>
    public const double MeltThresholdCelsius = 5.5;
    /// <summary>大气温度直减率（K/m）。</summary>
    public const double LapseRate = 0.0065;

    /// <summary>Glen 流变深度平均冰流速度（m/yr）。</summary>
    public static double IceVelocityMetersPerYear(double thicknessMeters, double surfaceSlope)
    {
        var h = Math.Max(0, thicknessMeters);
        var s = Math.Max(0, surfaceSlope);
        var factor = 2 * GlenCoefficient / (GlenExponent + 2) * SecondsPerYear *
                     Math.Pow(IceDensity * Gravity, GlenExponent);
        return Math.Min(2000, factor * Math.Pow(h, GlenExponent + 1) * Math.Pow(s, GlenExponent));
    }

    /// <summary>年物质平衡（m 冰/yr）：降雪积累（雪比例由温度连续给出）减去度日消融。</summary>
    public static double SurfaceMassBalanceMetersPerYear(double precipitationMillimetersPerYear, double temperatureCelsius)
    {
        var snowFraction = Noise.SmoothStep(10, 2, temperatureCelsius);
        var accumulation = precipitationMillimetersPerYear * 0.001 * snowFraction * 0.9;
        var ablation = Math.Max(0, temperatureCelsius - MeltThresholdCelsius) * DegreeDayMeltFactor;
        return accumulation - ablation;
    }

    /// <summary>平衡线高度（米，相对海平面）：气温降至消融阈值的高度。</summary>
    public static double EquilibriumLineAltitudeMeters(double seaLevelTemperatureCelsius,
        double thresholdCelsius = MeltThresholdCelsius)
    {
        return (seaLevelTemperatureCelsius - thresholdCelsius) / LapseRate;
    }
}
