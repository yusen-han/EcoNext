namespace EcoNext.Processes;

/// <summary>
/// 成岩与变质物理：埋藏温度由地表温度与地温梯度给出；热成熟度采用 Lopatin 温度—时间积分
/// （温度每升高 10 ℃ 反应速率加倍），变质程度随成熟度连续增长；蒸发岩沉淀由干旱度与受限浅海环境控制。
/// 所有输出为连续函数，不使用阶段枚举或离散阈值切换。
/// </summary>
public static class DiagenesisPhysics
{
    /// <summary>按地表温度、埋深与地温梯度计算埋藏温度（摄氏度）。</summary>
    public static double BurialTemperature(double surfaceCelsius, double depthMeters, double gradientKelvinPerMeter) =>
        surfaceCelsius + Math.Max(0, depthMeters) * gradientKelvinPerMeter;

    /// <summary>Lopatin 温度—时间指数（相对参考温度 20 ℃ 的等效反应量）。</summary>
    public static double ThermalTimeIndex(double temperatureCelsius, double timeYears) =>
        Math.Max(0, timeYears) * Math.Pow(2.0, (temperatureCelsius - 20.0) / 10.0);

    /// <summary>
    /// 热成熟度（0..1）：对温度—时间指数取对数并归一化，随温度与时间单调递增。
    /// 1 Myr 下 20 ℃ 约 0.05、100 ℃ 约 0.40、200 ℃ 约 0.91、300 ℃ 达到 1。
    /// </summary>
    public static double ThermalMaturity(double temperatureCelsius, double timeYears)
    {
        var index = ThermalTimeIndex(temperatureCelsius, timeYears);
        if (index <= 0) return 0;
        return Math.Clamp(Math.Log10(1 + index / 1_000_000.0) / 6.0, 0, 1);
    }

    /// <summary>由热成熟度映射的变质程度（0..1）：成岩阶段接近零，成熟度超过约 0.45 后连续进入变质阶段。</summary>
    public static double MetamorphicGrade(double maturity) => SmoothStep(0.45, 0.95, Math.Clamp(maturity, 0, 1));

    /// <summary>蒸发岩沉淀潜势（0..1）：干旱度、受限浅海与盐度浓缩共同控制。</summary>
    public static double EvaporitePotential(double aridity, double shallowSea, double grade) =>
        Math.Clamp(aridity * shallowSea * 1.4, 0, 1) * (1 - 0.85 * Math.Clamp(grade, 0, 1));

    private static double SmoothStep(double min, double max, double value)
    {
        var t = Math.Clamp((value - min) / (max - min), 0, 1);
        return t * t * (3 - 2 * t);
    }
}
