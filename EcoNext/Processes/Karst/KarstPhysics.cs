namespace EcoNext.Processes;

/// <summary>
/// 岩溶化学物理：土壤 CO₂ 分压随温度与湿度增大；方解石平衡浓度按 Plummer-Wigley 简化关系
/// Ceq = (K1·Kc·KH·Pco2 / (4·K2))^(1/3) 随 CO₂ 分压的立方根增大、随温度升高（逆行溶解度）降低；
/// 溶蚀速率与 (Ceq(T,Pco2)/Ceq_ref)、流速强化因子 (1 + β·u) 成正比，与饱和度 (1 − Ω) 成反比。
/// </summary>
public static class KarstPhysics
{
    /// <summary>大气 CO₂ 分压（atm）。</summary>
    public const double AtmosphericPco2Atm = 4e-4;
    /// <summary>参考溶蚀速率常数（m/yr）。</summary>
    public const double ReferenceDissolutionRate = 2e-5;
    /// <summary>流速强化系数（s/m 量级按 m/yr 流速归一）。</summary>
    public const double FlowEnhancement = 0.5;

    /// <summary>土壤 CO₂ 分压（atm）：生物呼吸随温度与湿度连续增大。</summary>
    public static double SoilPco2Atm(double temperatureCelsius, double moisture)
    {
        var biological = Noise.SmoothStep(-5, 20, temperatureCelsius) * Math.Clamp(moisture, 0, 1);
        return AtmosphericPco2Atm * (1 + 30 * biological);
    }

    /// <summary>方解石平衡浓度（mol/L，简化为相对值）。</summary>
    public static double CalciteEquilibriumConcentration(double temperatureCelsius, double pco2Atm)
    {
        var delta = temperatureCelsius - 25.0;
        var henry = 0.034 * Math.Exp(-0.025 * delta);
        var k1 = 4.47e-7 * Math.Exp(0.010 * delta);
        var k2 = 4.68e-11 * Math.Exp(0.010 * delta);
        var kc = 3.3e-9 * Math.Exp(-0.010 * delta);
        var p = Math.Max(1e-8, pco2Atm);
        return Math.Cbrt(k1 * kc * henry * p / (4 * k2));
    }

    /// <summary>溶蚀速率（m/yr）：由温度、土壤 CO₂、流速与饱和度共同控制；饱和度 1 时为零。</summary>
    public static double DissolutionRateMetersPerYear(double temperatureCelsius, double pco2Atm,
        double flowVelocityMetersPerYear, double saturationRatio)
    {
        var equilibrium = CalciteEquilibriumConcentration(temperatureCelsius, pco2Atm);
        var reference = CalciteEquilibriumConcentration(25, AtmosphericPco2Atm * 31);
        var temperatureFactor = equilibrium / reference;
        var flowFactor = 1 + FlowEnhancement * Math.Clamp(flowVelocityMetersPerYear, 0, 4);
        var undersaturation = Math.Clamp(1 - saturationRatio, 0, 1);
        return ReferenceDissolutionRate * temperatureFactor * flowFactor * undersaturation;
    }
}
