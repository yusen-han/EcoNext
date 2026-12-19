namespace EcoNext.Processes;

/// <summary>河曲演化统计量（用于验收与过程诊断）。</summary>
/// <param name="DominantWavelengthMeters">主导曲率波长（米）。</param>
/// <param name="AmplitudeMeters">曲流振幅（米）。</param>
/// <param name="MeanMigrationMeters">平均侧向迁移距离（米）。</param>
/// <param name="CutoffCount">截弯取直次数（每次形成一处牛轭湖）。</param>
public sealed record MeanderStatistics(
    double DominantWavelengthMeters,
    double AmplitudeMeters,
    double MeanMigrationMeters,
    int CutoffCount);

/// <summary>
/// 河曲动力学物理：弯道横向环流使外岸剪切应力增强、内岸沉积；外岸侧蚀速率由剪切应力超过河岸临界剪应力部分
/// 除以河岸抗冲性给出；河曲波长由横向迁移（∂y/∂t = −A·∂²y/∂s²）与河宽尺度上的弯道平滑（−B·∂⁴y/∂s⁴）
/// 的竞争自然选择（最快增长波长 λ* ≈ 10.9·W）；振幅增长到颈部间距小于河宽时发生截弯取直并留下牛轭湖。
/// </summary>
public static class MeanderPhysics
{
    /// <summary>水密度（kg/m³）。</summary>
    public const double WaterDensity = 1000;
    /// <summary>重力加速度（m/s²）。</summary>
    public const double Gravity = 9.81;
    /// <summary>迁移系数（m²/yr 量级标定）。</summary>
    public const double MigrationCoefficient = 0.05;
    /// <summary>每年秒数。</summary>
    public const double SecondsPerYear = 31557600;

    /// <summary>弯道外岸剪切应力（Pa）：平均剪切乘以环流强化因子 (1 + 2·W/R)。</summary>
    public static double OuterBankShearStressPascals(double dischargeCubicMetersPerSecond, double widthMeters,
        double depthMeters, double slope, double curvatureRadiusMeters)
    {
        var meanShear = WaterDensity * Gravity * Math.Max(0, depthMeters) * Math.Max(0, slope);
        var radius = Math.Max(0.5, Math.Abs(curvatureRadiusMeters));
        var amplification = 1 + 2 * Math.Max(0, widthMeters) / radius;
        return meanShear * amplification;
    }

    /// <summary>外岸侧蚀速率（m/yr）：超过临界剪应力部分与河岸抗冲性（越大越抗冲）决定。</summary>
    public static double BankErosionRateMetersPerYear(double outerBankShearPascals, double criticalShearPascals,
        double bankStrength)
    {
        var excess = Math.Max(0, outerBankShearPascals - criticalShearPascals);
        return 0.002 * excess / Math.Max(0.05, bankStrength);
    }

    /// <summary>侧向迁移速率（m/yr）：由流量、河宽、曲率半径、坡度与河岸抗冲性给出。</summary>
    public static double MigrationRateMetersPerYear(double dischargeCubicMetersPerSecond, double widthMeters,
        double depthMeters, double slope, double curvatureRadiusMeters, double bankStrength, double hardness)
    {
        var shear = OuterBankShearStressPascals(dischargeCubicMetersPerSecond, widthMeters, depthMeters, slope,
            curvatureRadiusMeters);
        var critical = HydrologyPhysics.CriticalShearStressPascals(hardness);
        return BankErosionRateMetersPerYear(shear, critical, bankStrength);
    }

    /// <summary>
    /// 中心线河曲演化模拟：以线性弯曲增长算子（精确模态积分）演化横向偏移，
    /// 颈部间距小于阈值时截弯取直（每次形成牛轭湖），返回主导波长、振幅、平均迁移距离与截弯次数。
    /// </summary>
    public static MeanderStatistics SimulateCenterline(int points, double spacingMeters, double widthMeters,
        double dischargeCubicMetersPerSecond, double bankStrength, double slope, double totalYears, int seed)
    {
        _ = slope;
        if (points < 8 || spacingMeters <= 0 || widthMeters <= 0 || totalYears <= 0)
            return new MeanderStatistics(0, 0, 0, 0);
        var length = (points - 1) * spacingMeters;
        var y = new double[points];
        var initial = new double[points];
        // 初始微扰：多种模式叠加（固定端点），由动力学选择最快增长模式。
        for (var mode = 1; mode <= Math.Min(6, points - 2); mode++)
        {
            var amplitude = 0.01 * widthMeters * (0.5 + 0.5 * Noise.Hash01(mode, seed, 1, 17));
            var phase = Noise.Hash01(mode, seed, 2, 19) * 0.4 - 0.2;
            for (var i = 1; i < points - 1; i++)
            {
                var s = i / (double)(points - 1);
                y[i] += amplitude * Math.Sin(Math.PI * mode * s) * Math.Cos(phase);
            }
        }

        Array.Copy(y, initial, points);
        var migrationCoefficient = MigrationCoefficient * Math.Sqrt(Math.Max(0.01, dischargeCubicMetersPerSecond)) *
                                   widthMeters / Math.Max(0.05, bankStrength);
        var widthSmoothing = 1.5 * migrationCoefficient * widthMeters * widthMeters;
        var interior = points - 2;
        var modeCount = interior;
        var sinTable = new double[modeCount, interior];
        for (var k = 1; k <= modeCount; k++)
        for (var i = 0; i < interior; i++)
            sinTable[k - 1, i] = Math.Sin(Math.PI * k * (i + 1) / (points - 1));
        var lambda = new double[modeCount];
        for (var k = 1; k <= modeCount; k++)
            lambda[k - 1] = (2 * Math.Cos(Math.PI * k / (points - 1)) - 2) / (spacingMeters * spacingMeters);

        double[] Decompose()
        {
            var coefficients = new double[modeCount];
            for (var k = 0; k < modeCount; k++)
            {
                var sum = 0.0;
                for (var i = 0; i < interior; i++) sum += y[i + 1] * sinTable[k, i];
                coefficients[k] = 2.0 / (points - 1) * sum;
            }

            return coefficients;
        }

        void Reconstruct(double[] coefficients)
        {
            for (var i = 0; i < interior; i++)
            {
                var sum = 0.0;
                for (var k = 0; k < modeCount; k++) sum += coefficients[k] * sinTable[k, i];
                y[i + 1] = sum;
            }
        }

        // 线性弯曲增长算子（精确模态积分，无条件稳定）：σ(k) = −A·λ − B·λ² = A·k² − B·k⁴，
        // 最快增长波长 λ* = 2π·√(2B/A) ≈ 10.9·W，由横向迁移与河宽尺度平滑的竞争自然选择。
        var coefficients = Decompose();
        var cutoffs = 0;
        var cutoffThreshold = 1.2 * widthMeters;
        const int steps = 120;
        var dt = totalYears / steps;
        var growthFactors = new double[modeCount];
        for (var k = 0; k < modeCount; k++)
            growthFactors[k] = Math.Exp((-migrationCoefficient * lambda[k] - widthSmoothing * lambda[k] * lambda[k]) * dt);
        for (var step = 0; step < steps; step++)
        {
            for (var k = 0; k < modeCount; k++) coefficients[k] *= growthFactors[k];
            Reconstruct(coefficients);
            for (var i = 1; i < points - 1; i++)
            {
                var limit = 0.45 * length;
                if (y[i] > limit) y[i] = limit;
                else if (y[i] < -limit) y[i] = -limit;
            }

            // 颈部截弯：非相邻河段间距小于阈值时截弯取直，被废弃的环成为牛轭湖。
            var cutOccurred = false;
            for (var i = 2; i < points - 4 && !cutOccurred; i++)
            {
                for (var j = i + 4; j < points - 2; j++)
                {
                    var dx = (j - i) * spacingMeters;
                    if (dx > 12 * widthMeters) break;
                    var dy = y[j] - y[i];
                    if (dx * dx + dy * dy > cutoffThreshold * cutoffThreshold) continue;
                    var leftValue = y[i];
                    var rightValue = y[j];
                    for (var k = i + 1; k < j; k++)
                    {
                        var t = (k - i) / (double)(j - i);
                        y[k] = leftValue + (rightValue - leftValue) * t;
                    }

                    cutoffs++;
                    cutOccurred = true;
                    break;
                }
            }

            if (cutOccurred) coefficients = Decompose();
        }

        // 主导波长：取最终形态中能量最大的正弦模态。
        var bestMode = 1;
        var bestPower = 0.0;
        for (var k = 0; k < modeCount; k++)
        {
            var power = coefficients[k] * coefficients[k];
            if (power > bestPower)
            {
                bestPower = power;
                bestMode = k + 1;
            }
        }

        var wavelength = 2 * length / bestMode;
        double max = 0, min = 0, migrationSum = 0;
        for (var i = 0; i < points; i++)
        {
            max = Math.Max(max, y[i]);
            min = Math.Min(min, y[i]);
            migrationSum += Math.Abs(y[i] - initial[i]);
        }

        return new MeanderStatistics(wavelength, (max - min) * 0.5, migrationSum / points, cutoffs);
    }
}
