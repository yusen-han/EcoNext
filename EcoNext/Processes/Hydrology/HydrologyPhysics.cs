namespace EcoNext.Processes;

/// <summary>
/// 水文物理：Green-Ampt 入渗（累积入渗量隐式方程与入渗率）、Manning 明渠流（流速、流量、正常水深）、
/// 临界起动剪应力决定的河槽宽深关系与湖泊蒸发—入流平衡。全部为解析关系，供区域水文过程与解析基准测试使用。
/// </summary>
public static class HydrologyPhysics
{
    /// <summary>重力加速度（m/s²）。</summary>
    public const double Gravity = 9.81;
    /// <summary>水密度（kg/m³）。</summary>
    public const double WaterDensity = 1000;
    /// <summary>每年秒数。</summary>
    public const double SecondsPerYear = 31557600;
    /// <summary>Manning 糙率（天然河道量级）。</summary>
    public const double DefaultManningRoughness = 0.035;

    /// <summary>
    /// Green-Ampt 累积入渗量 F（米）：F = Ks·t + ψ·Δθ·ln(1 + F/(ψ·Δθ))，用牛顿迭代求解。
    /// </summary>
    public static double GreenAmptCumulativeInfiltration(double ksMetersPerSecond, double suctionHeadMeters,
        double moistureDeficit, double timeSeconds)
    {
        var ks = Math.Max(0, ksMetersPerSecond);
        var time = Math.Max(0, timeSeconds);
        var a = Math.Max(0, suctionHeadMeters) * Math.Max(0, moistureDeficit);
        if (a <= 1e-12) return ks * time;
        var gravityTerm = ks * time;
        var f = gravityTerm + Math.Sqrt(2 * a * gravityTerm) + a * 0.01;
        if (f <= 0) f = a * 0.01;
        for (var iteration = 0; iteration < 40; iteration++)
        {
            var residual = f - gravityTerm - a * Math.Log(1 + f / a);
            var derivative = f / (a + f);
            if (derivative <= 1e-15) break;
            var step = residual / derivative;
            f -= step;
            if (f <= 0) f = 1e-12;
            if (Math.Abs(step) <= 1e-12 * Math.Max(1, f)) break;
        }

        return f;
    }

    /// <summary>Green-Ampt 入渗率 f = Ks·(1 + ψ·Δθ/F)（m/s）。</summary>
    public static double GreenAmptRate(double ksMetersPerSecond, double suctionHeadMeters, double moistureDeficit,
        double cumulativeInfiltrationMeters)
    {
        var ks = Math.Max(0, ksMetersPerSecond);
        var a = Math.Max(0, suctionHeadMeters) * Math.Max(0, moistureDeficit);
        return ks * (1 + a / Math.Max(1e-9, cumulativeInfiltrationMeters));
    }

    /// <summary>Manning 流速 u = (1/n)·R^(2/3)·S^(1/2)（m/s）。</summary>
    public static double ManningVelocity(double roughness, double hydraulicRadiusMeters, double slope)
    {
        var n = Math.Max(1e-4, roughness);
        var radius = Math.Max(0, hydraulicRadiusMeters);
        var s = Math.Max(0, slope);
        return Math.Pow(radius, 2.0 / 3.0) * Math.Sqrt(s) / n;
    }

    /// <summary>矩形断面 Manning 流量 Q = (1/n)·A·R^(2/3)·S^(1/2)（m³/s）。</summary>
    public static double ManningDischarge(double widthMeters, double depthMeters, double roughness, double slope)
    {
        var width = Math.Max(0, widthMeters);
        var depth = Math.Max(0, depthMeters);
        var area = width * depth;
        if (area <= 0) return 0;
        var perimeter = width + 2 * depth;
        var radius = area / perimeter;
        return area * ManningVelocity(roughness, radius, slope);
    }

    /// <summary>矩形断面给定流量求正常水深（米），二分法求解。</summary>
    public static double NormalDepthMeters(double discharge, double widthMeters, double roughness, double slope,
        double maximumDepthMeters = 500)
    {
        if (discharge <= 0 || widthMeters <= 0 || slope <= 0) return 0;
        var low = 0.0;
        var high = Math.Max(0.01, Math.Min(maximumDepthMeters, Math.Pow(discharge * roughness / widthMeters, 0.6) * 4 + 1));
        while (ManningDischarge(widthMeters, high, roughness, slope) < discharge && high < maximumDepthMeters * 4)
            high *= 2;
        for (var iteration = 0; iteration < 60; iteration++)
        {
            var middle = (low + high) * 0.5;
            if (ManningDischarge(widthMeters, middle, roughness, slope) < discharge) low = middle;
            else high = middle;
        }

        return (low + high) * 0.5;
    }

    /// <summary>河岸临界起动剪应力（Pa）：由岩土硬度（黏聚力）连续给出。</summary>
    public static double CriticalShearStressPascals(double hardness) =>
        5 + 50 * Math.Clamp(hardness, 0, 1);

    /// <summary>满槽（临界剪切）水深 d = τc / (ρ·g·S)（米）。</summary>
    public static double BankfullDepthMeters(double criticalShearStressPascals, double slope)
    {
        var s = Math.Max(1e-6, slope);
        return criticalShearStressPascals / (WaterDensity * Gravity * s);
    }

    /// <summary>由 Manning 宽断面关系求满槽河宽 w = Q·n / (d^(5/3)·S^(1/2))（米）。</summary>
    public static double BankfullWidthMeters(double discharge, double depthMeters, double roughness, double slope)
    {
        if (discharge <= 0 || depthMeters <= 0 || slope <= 0) return 0;
        var n = Math.Max(1e-4, roughness);
        return discharge * n / (Math.Pow(depthMeters, 5.0 / 3.0) * Math.Sqrt(slope));
    }

    /// <summary>
    /// 湖泊年水位变化（米）：净入流体积与湖面蒸发体积之差除以湖面面积，受当前水深约束。
    /// 返回值 &gt; 0 表示水位上升，&lt; 0 表示下降；蒸发超过入流时湖泊趋于干涸。
    /// </summary>
    public static double LakeLevelChangeMeters(double inflowCubicMetersPerYear, double evaporationMillimetersPerYear,
        double lakeAreaSquareMeters, double currentDepthMeters)
    {
        if (lakeAreaSquareMeters <= 0) return 0;
        var evaporationVolume = Math.Max(0, evaporationMillimetersPerYear) * 0.001 * lakeAreaSquareMeters;
        var change = (inflowCubicMetersPerYear - evaporationVolume) / lakeAreaSquareMeters;
        if (change < 0) change = Math.Max(change, -Math.Max(0, currentDepthMeters));
        return change;
    }
}
