namespace EcoNext.Processes;

/// <summary>
/// 风成物理：Bagnold 临界摩擦速度 u*t = A·√((ρs − ρa)/ρa·g·d)、跃移输沙率
/// Q = C·(ρa/g)·u*³·(1 − (u*t/u*)²) 与 Gillette 粉尘释放通量 F = α·Q·(细粒含量)。
/// </summary>
public static class AeolianPhysics
{
    /// <summary>海平面空气密度（kg/m³）。</summary>
    public const double AirDensitySeaLevel = 1.225;
    /// <summary>颗粒密度（kg/m³）。</summary>
    public const double ParticleDensity = 2650;
    /// <summary>重力加速度（m/s²）。</summary>
    public const double Gravity = 9.81;
    /// <summary>Bagnold 临界摩擦速度系数。</summary>
    public const double BagnoldA = 0.1;
    /// <summary>Bagnold 跃移输沙系数。</summary>
    public const double BagnoldC = 1.8;
    /// <summary>Gillette 粉尘释放效率。</summary>
    public const double DustEmissionEfficiency = 1e-4;

    /// <summary>临界摩擦速度（m/s）。</summary>
    public static double ThresholdFrictionVelocity(double particleDiameterMeters, double airDensity,
        double particleDensity = ParticleDensity)
    {
        var d = Math.Max(1e-7, particleDiameterMeters);
        var rhoA = Math.Max(1e-4, airDensity);
        return BagnoldA * Math.Sqrt((particleDensity - rhoA) / rhoA * Gravity * d);
    }

    /// <summary>Bagnold 跃移质量输沙率 Q（kg/(m·s)）；u* ≤ u*t 时为零。</summary>
    public static double SaltationFluxKgPerMeterSecond(double frictionVelocity, double thresholdVelocity, double airDensity)
    {
        if (frictionVelocity <= thresholdVelocity || thresholdVelocity <= 0) return 0;
        var ratio = thresholdVelocity / frictionVelocity;
        return BagnoldC * (airDensity / Gravity) * frictionVelocity * frictionVelocity * frictionVelocity *
               (1 - ratio * ratio);
    }

    /// <summary>Gillette 粉尘释放通量（kg/(m²·s)）：随跃移输沙率与细粒（粉砂/黏土）含量线性增长。</summary>
    public static double DustEmissionFluxKgPerSquareMeterSecond(double saltationFluxKgPerMeterSecond,
        double fineFraction)
    {
        return DustEmissionEfficiency * Math.Max(0, saltationFluxKgPerMeterSecond) * Math.Clamp(fineFraction, 0, 1);
    }
}
