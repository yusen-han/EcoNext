namespace EcoNext.Processes;

/// <summary>
/// 海岸物理：SMB 风浪公式（有效波高与周期）、深水波功率、CERC 沿岸输沙率
/// Q = K·P_ls / ((ρs − ρw)·g·(1 − p))，其中沿岸波能通量 P_ls = E·Cg·sinα·cosα（在 45° 入射角达到最大）。
/// </summary>
public static class CoastalPhysics
{
    /// <summary>重力加速度（m/s²）。</summary>
    public const double Gravity = 9.81;
    /// <summary>海水密度（kg/m³）。</summary>
    public const double WaterDensity = 1025;
    /// <summary>泥沙密度（kg/m³）。</summary>
    public const double SedimentDensity = 2650;
    /// <summary>沉积物孔隙度。</summary>
    public const double Porosity = 0.4;
    /// <summary>CERC 沿岸输沙系数。</summary>
    public const double CercCoefficient = 0.39;

    /// <summary>SMB 风浪公式求有效波高：gH/U² = 0.283·tanh(0.4·(gF/U²)^0.75)。</summary>
    public static double SignificantWaveHeight(double windSpeedMetersPerSecond, double fetchMeters)
    {
        var u = Math.Max(0.1, windSpeedMetersPerSecond);
        var dimensionlessFetch = Gravity * Math.Max(0, fetchMeters) / (u * u);
        return 0.283 * u * u / Gravity * Math.Tanh(0.4 * Math.Pow(dimensionlessFetch, 0.75));
    }

    /// <summary>SMB 风浪公式求有效波周期：gT/(2πU) = 1.2·tanh(0.077·(gF/U²)^0.25)。</summary>
    public static double WavePeriod(double windSpeedMetersPerSecond, double fetchMeters)
    {
        var u = Math.Max(0.1, windSpeedMetersPerSecond);
        var dimensionlessFetch = Gravity * Math.Max(0, fetchMeters) / (u * u);
        return 2 * Math.PI * u / Gravity * Math.Max(0.2, Math.Tanh(0.077 * Math.Pow(dimensionlessFetch, 0.25)));
    }

    /// <summary>深水波功率 P = ρ·g²·H²·T/(64π)（W/m）。</summary>
    public static double WavePower(double waveHeightMeters, double wavePeriodSeconds) =>
        WaterDensity * Gravity * Gravity * waveHeightMeters * waveHeightMeters * wavePeriodSeconds / (64 * Math.PI);

    /// <summary>入射角因子 sinα·cosα，45° 时最大。</summary>
    public static double AngleFactor(double angleRadians) => Math.Sin(2 * angleRadians) * 0.5;

    /// <summary>CERC 沿岸输沙率（m³/s，单位岸线长度）。</summary>
    public static double LongshoreTransportRate(double waveHeightMeters, double wavePeriodSeconds, double waveAngleRadians)
    {
        var energy = WaterDensity * Gravity * waveHeightMeters * waveHeightMeters / 8.0;
        var groupVelocity = Gravity * wavePeriodSeconds / (4 * Math.PI);
        var longshoreEnergyFlux = energy * groupVelocity * Math.Max(0, AngleFactor(waveAngleRadians));
        var immersedWeight = CercCoefficient * longshoreEnergyFlux;
        return immersedWeight / ((SedimentDensity - WaterDensity) * Gravity * (1 - Porosity));
    }
}
