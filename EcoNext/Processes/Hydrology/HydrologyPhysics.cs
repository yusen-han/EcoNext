using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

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

    /// <summary>
    /// 批量矩形断面正常水深：SIMD（AVX2）一次并行求解多个（流量, 坡度）组合的二分法。
    /// 模型与 <see cref="NormalDepthMeters"/> 相同；水力学半径的 2/3 次幂由向量立方根牛顿迭代给出
    /// （相对误差约 1e-13，跨平台逐位确定）。不支持 AVX2 时回退逐项标量求解。
    /// </summary>
    public static void NormalDepthMetersBatch(ReadOnlySpan<double> discharges, double widthMeters, double roughness,
        ReadOnlySpan<double> slopes, double maximumDepthMeters, Span<double> results)
    {
        if (discharges.Length != slopes.Length || discharges.Length != results.Length)
            throw new ArgumentException("Discharges, slopes and results must have the same length.");
        var count = discharges.Length;
        if (widthMeters <= 0)
        {
            results.Clear();
            return;
        }

        if (!Avx2.IsSupported || Vector<double>.Count != 4)
        {
            for (var index = 0; index < count; index++)
                results[index] = NormalDepthMeters(discharges[index], widthMeters, roughness, slopes[index],
                    maximumDepthMeters);
            return;
        }

        var width = Math.Max(0, widthMeters);
        var n = Math.Max(1e-4, roughness);
        var zero = Vector256<double>.Zero;
        var zeroLong = Vector256<long>.Zero;
        var allOnes = Vector256.Create(-1L);
        var half = Vector256.Create(0.5);
        var two = Vector256.Create(2.0);
        var widthVector = Vector256.Create(width);
        var inverseRoughness = Vector256.Create(1.0 / n);
        var highLimit = maximumDepthMeters * 4;
        var highLimitVector = Vector256.Create(highLimit);
        var maxDoublings = highLimit > 0.01
            ? Math.Max(1, (int)Math.Ceiling(Math.Log2(highLimit / 0.01))) + 2
            : 2;
        var i = 0;
        for (; i + 4 <= count; i += 4)
        {
            var discharge = Vector256.Create(discharges[i], discharges[i + 1], discharges[i + 2], discharges[i + 3]);
            var slope = Vector256.Create(slopes[i], slopes[i + 1], slopes[i + 2], slopes[i + 3]);
            var active = Vector256.AsInt64(Vector256.GreaterThan(discharge, zero));
            active &= Vector256.AsInt64(Vector256.GreaterThan(slope, zero));
            if (Vector256.EqualsAll(active, zeroLong))
            {
                results[i] = 0;
                results[i + 1] = 0;
                results[i + 2] = 0;
                results[i + 3] = 0;
                continue;
            }

            var sqrtSlope = Avx.Sqrt(slope);
            double h0 = 0.01, h1 = 0.01, h2 = 0.01, h3 = 0.01;
            if (discharges[i] > 0 && slopes[i] > 0)
                h0 = Math.Max(0.01, Math.Min(maximumDepthMeters,
                    Math.Pow(discharges[i] * roughness / widthMeters, 0.6) * 4 + 1));
            if (discharges[i + 1] > 0 && slopes[i + 1] > 0)
                h1 = Math.Max(0.01, Math.Min(maximumDepthMeters,
                    Math.Pow(discharges[i + 1] * roughness / widthMeters, 0.6) * 4 + 1));
            if (discharges[i + 2] > 0 && slopes[i + 2] > 0)
                h2 = Math.Max(0.01, Math.Min(maximumDepthMeters,
                    Math.Pow(discharges[i + 2] * roughness / widthMeters, 0.6) * 4 + 1));
            if (discharges[i + 3] > 0 && slopes[i + 3] > 0)
                h3 = Math.Max(0.01, Math.Min(maximumDepthMeters,
                    Math.Pow(discharges[i + 3] * roughness / widthMeters, 0.6) * 4 + 1));
            var high = Vector256.Create(h0, h1, h2, h3);
            var low = zero;
            for (var guard = 0; guard < maxDoublings; guard++)
            {
                var qHigh = ManningDischargeVector256(widthVector, high, inverseRoughness, sqrtSlope);
                var grow = active & Vector256.AsInt64(Vector256.LessThan(qHigh, discharge)) &
                           Vector256.AsInt64(Vector256.LessThan(high, highLimitVector));
                high = Vector256.ConditionalSelect(Vector256.AsDouble(grow), high * two, high);
            }

            var result = zero;
            var converged = false;
            for (var iteration = 0; iteration < 60; iteration++)
            {
                var middle = (low + high) * half;
                // 一旦中点与端点重合，结果由该中点唯一确定，后续二分不再改变结果。
                var done = ~active |
                           Vector256.AsInt64(Vector256.Equals(middle, low)) |
                           Vector256.AsInt64(Vector256.Equals(middle, high));
                if (Vector256.EqualsAll(done, allOnes))
                {
                    result = Vector256.ConditionalSelect(Vector256.AsDouble(active), middle, zero);
                    converged = true;
                    break;
                }

                var qMiddle = ManningDischargeVector256(widthVector, middle, inverseRoughness, sqrtSlope);
                var below = Vector256.AsInt64(Vector256.LessThan(qMiddle, discharge));
                low = Vector256.ConditionalSelect(Vector256.AsDouble(below), middle, low);
                high = Vector256.ConditionalSelect(Vector256.AsDouble(below), high, middle);
            }

            if (!converged)
                result = Vector256.ConditionalSelect(Vector256.AsDouble(active), (low + high) * half, zero);
            results[i] = result.GetElement(0);
            results[i + 1] = result.GetElement(1);
            results[i + 2] = result.GetElement(2);
            results[i + 3] = result.GetElement(3);
        }

        for (; i < count; i++)
            results[i] = NormalDepthMeters(discharges[i], widthMeters, roughness, slopes[i], maximumDepthMeters);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<double> ManningDischargeVector256(Vector256<double> width, Vector256<double> depth,
        Vector256<double> inverseRoughness, Vector256<double> sqrtSlope)
    {
        var area = width * depth;
        var perimeter = width + Vector256.Create(2.0) * depth;
        var radius = area / perimeter;
        var root = CubeRootVector256(radius);
        var velocity = root * root * sqrtSlope * inverseRoughness;
        return area * velocity;
    }

    /// <summary>向量立方根：位运算给出初值后做 5 次牛顿迭代（y ← (2y + x/y²)/3）。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<double> CubeRootVector256(Vector256<double> value)
    {
        var bits = Vector256.AsInt64(value);
        var high = Vector256.ShiftRightLogical(bits, 32);
        var highDiv = Vector256.ShiftRightLogical(
            MultiplyLow64(Vector256.AsUInt64(high), Vector256.Create(0x55555556UL)), 32);
        var guessBits = (highDiv << 32) + Vector256.Create(0x2aa0000000000000UL);
        var y = Vector256.AsDouble(guessBits);
        var three = Vector256.Create(3.0);
        for (var iteration = 0; iteration < 5; iteration++)
            y = (y + y + value / (y * y)) / three;
        return y;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<ulong> MultiplyLow64(Vector256<ulong> a, Vector256<ulong> b)
    {
        var a32 = Vector256.AsUInt32(a);
        var b32 = Vector256.AsUInt32(b);
        var low = Avx2.Multiply(a32, b32);
        var aHigh = Vector256.AsUInt32(Vector256.ShiftRightLogical(a, 32));
        var bHigh = Vector256.AsUInt32(Vector256.ShiftRightLogical(b, 32));
        var cross = Avx2.Multiply(aHigh, b32) + Avx2.Multiply(a32, bHigh);
        return low + (cross << 32);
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
    /// 颗粒在水中（20°C 清水，μ≈1.002×10⁻³ Pa·s）的沉降速度（m/s）：
    /// 细颗粒用 Stokes 定律 w = (ρs−ρw)g·d²/(18μ)，粗颗粒按雷诺数修正湍流阻力 w = √(4gd(ρs−ρw)/(3C_dρ))，
    /// 使粒径与沉降速度保持单调物理关系，用于三角洲/湖相泥沙分选。
    /// </summary>
    public static double SettlingVelocityMetersPerSecond(double grainDiameterMeters)
    {
        var d = Math.Max(1e-7, grainDiameterMeters);
        const double rhoS = 2650.0;
        const double rhoW = 1000.0;
        const double viscosity = 1.002e-3;
        var stokes = (rhoS - rhoW) * Gravity * d * d / (18.0 * viscosity);
        // Schiller-Naumann 阻力系数关联式：C_d = 24/Re·(1 + 0.15·Re^0.687)，先由 Stokes 估算 Re 并迭代修正。
        var reynolds = rhoW * stokes * d / viscosity;
        for (var iteration = 0; iteration < 6; iteration++)
        {
            var r = Math.Max(1e-6, reynolds);
            var cd = 24.0 / r * (1 + 0.15 * Math.Pow(r, 0.687));
            var velocity = Math.Sqrt(4.0 * Gravity * d * (rhoS - rhoW) / (3.0 * cd * rhoW));
            reynolds = rhoW * velocity * d / viscosity;
        }
        var rFinal = Math.Max(1e-6, reynolds);
        var cdFinal = 24.0 / rFinal * (1 + 0.15 * Math.Pow(rFinal, 0.687));
        return Math.Sqrt(4.0 * Gravity * d * (rhoS - rhoW) / (3.0 * cdFinal * rhoW));
    }

    /// <summary>河曲最快增长波长 λ* = 2π√(2B/A) ≈ 10.88·W（B = 1.5·A·W²，见 MeanderPhysics）。</summary>
    public static double MeanderDominantWavelengthMeters(double channelWidthMeters) =>
        2.0 * Math.PI * Math.Sqrt(3.0) * Math.Max(0.0, channelWidthMeters);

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
