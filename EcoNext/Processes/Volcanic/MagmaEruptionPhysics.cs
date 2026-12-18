namespace EcoNext.Processes;

/// <summary>
/// 岩浆与喷发物理关系：岩浆成分（硅含量）决定宾汉屈服强度与爆炸性，挥发分决定碎裂程度；
/// 熔岩流厚度由屈服应力与坡度平衡 h = τy / (ρ·g·sinθ) 给出，流动半径由体积守恒得到；
/// 火山灰沉降速度由 Stokes 定律给出。所有关系均为连续单调函数，不含形态模板。
/// </summary>
public static class MagmaEruptionPhysics
{
    /// <summary>岩浆密度（kg/m³）。</summary>
    public const double MagmaDensity = 2600;
    /// <summary>火山碎屑沉积密度（kg/m³）。</summary>
    public const double TuffDensity = 2300;
    /// <summary>重力加速度（m/s²）。</summary>
    public const double Gravity = 9.81;
    /// <summary>岩浆压缩系数（Pa⁻¹）。</summary>
    public const double MagmaCompressibility = 1e-10;
    /// <summary>岩浆房超压达到抗拉强度时围岩破裂（Pa）。</summary>
    public const double TensileFailureOverpressure = 1e7;
    /// <summary>喷发结束时岩浆房残余压力占破裂超压的比例。</summary>
    public const double ResidualPressureFraction = 0.2;
    /// <summary>火山碎屑密度流内摩擦角（度）。</summary>
    public const double PyroclasticFrictionAngleDegrees = 32;
    /// <summary>破火山口顶板失稳的喷出体积占岩浆房体积比例。</summary>
    public const double CalderaCollapseFraction = 0.05;
    /// <summary>火山灰颗粒直径（米）。</summary>
    public const double AshParticleDiameterMeters = 0.0002;
    /// <summary>火山灰颗粒密度（kg/m³）。</summary>
    public const double AshParticleDensity = 2000;
    /// <summary>空气动力粘度（Pa·s）。</summary>
    public const double AirViscosity = 1.8e-5;
    /// <summary>空气密度（kg/m³）。</summary>
    public const double AirDensity = 1.2;
    /// <summary>地幔熔融供给基准速率（m/yr，单位面积岩浆体积当量）。</summary>
    public const double MantleMeltRateMetersPerYear = 0.0008;

    /// <summary>由弧火山作用与陆壳占比估算岩浆硅含量（质量分数，0.48–0.72）。</summary>
    public static double SilicaFraction(double arcFraction, double continentalFraction) =>
        Math.Clamp(0.48 + 0.10 * Math.Clamp(arcFraction, 0, 1) + 0.14 * Math.Clamp(continentalFraction, 0, 1), 0.45, 0.75);

    /// <summary>由硅含量与弧环境估算岩浆挥发分质量分数（0.01–0.06）。</summary>
    public static double VolatileMassFraction(double silicaFraction, double arcFraction) =>
        Math.Clamp(0.008 + 0.35 * Math.Max(0, silicaFraction - 0.48) +
                   0.018 * Math.Clamp(arcFraction, 0, 1) * (0.5 + 0.5 * silicaFraction / 0.72), 0.005, 0.07);

    /// <summary>宾汉屈服强度随硅含量指数增长：τy = 3000·exp(12·(SiO₂ − 0.5)) Pa。</summary>
    public static double YieldStrengthPascals(double silicaFraction) =>
        3000 * Math.Exp(12 * (silicaFraction - 0.5));

    /// <summary>熔岩流平衡厚度 h = τy / (ρ·g·sinθ)，单位米。</summary>
    public static double LavaFlowThicknessMeters(double yieldStrengthPascals, double density,
        double slopeRadians) =>
        yieldStrengthPascals / (density * Gravity * Math.Max(0.02, Math.Sin(slopeRadians)));

    /// <summary>体积守恒下的熔岩流半径：L = √(V / (π·h))，单位米。</summary>
    public static double LavaRunoutMeters(double volumeCubicMeters, double yieldStrengthPascals, double density,
        double slopeRadians)
    {
        var thickness = LavaFlowThicknessMeters(yieldStrengthPascals, density, slopeRadians);
        return Math.Sqrt(Math.Max(0, volumeCubicMeters) / (Math.PI * thickness));
    }

    /// <summary>爆炸性喷发比例（0..1）：挥发分越高、硅含量越高越易碎裂。</summary>
    public static double ExplosiveFraction(double volatileFraction, double silicaFraction)
    {
        var gasDrive = Math.Clamp((volatileFraction - 0.015) / 0.045, 0, 1);
        var viscosityDrive = 0.35 + 0.65 * Math.Clamp((silicaFraction - 0.45) / 0.27, 0, 1);
        return Math.Clamp(gasDrive * viscosityDrive, 0, 1);
    }

    /// <summary>Stokes 沉降速度 v = (ρp − ρa)·g·d² / (18·μ)，单位 m/s。</summary>
    public static double AshSettlingVelocity(double diameterMeters, double particleDensity)
    {
        var d = Math.Max(1e-6, diameterMeters);
        return (particleDensity - AirDensity) * Gravity * d * d / (18 * AirViscosity);
    }

    /// <summary>火山灰在大气中的特征沉降距离 L = H·v_wind / v_s，单位米。</summary>
    public static double AshFallLengthMeters(double columnHeightMeters, double windSpeedMetersPerSecond,
        double settlingVelocityMetersPerSecond) =>
        settlingVelocityMetersPerSecond <= 1e-9 ? 0 : columnHeightMeters * Math.Max(0, windSpeedMetersPerSecond) / settlingVelocityMetersPerSecond;
}
