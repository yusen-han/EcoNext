namespace EcoNext.Ecology;

/// <summary>适应度曲线形状。</summary>
public enum FitnessCurveShape
{
    /// <summary>分段线性：耐受下限到最适值线性上升，最适值到耐受上限线性下降。</summary>
    Linear,
    /// <summary>高斯型：以最适值为中心向两侧衰减，超出耐受范围为零。</summary>
    Gaussian
}

/// <summary>环境因子适应度响应函数（输入环境因子值，输出 0..1 的适应度）。</summary>
public interface IFitnessFunction
{
    /// <summary>计算指定环境因子值处的适应度（0..1）。</summary>
    double Evaluate(double value);
}

/// <summary>
/// 单因子适应度曲线：耐受下限 <c>Minimum</c>、最适值 <c>Optimum</c>、耐受上限 <c>Maximum</c>。
/// <see cref="Unconstrained"/> 表示该因子不限制物种（适应度恒为 1）。
/// </summary>
public sealed class FitnessCurve : IFitnessFunction
{
    private readonly bool _unconstrained;

    private FitnessCurve(double minimum, double optimum, double maximum, FitnessCurveShape shape, bool unconstrained)
    {
        Minimum = minimum;
        Optimum = optimum;
        Maximum = maximum;
        Shape = shape;
        _unconstrained = unconstrained;
    }

    /// <summary>不受该因子限制的响应（恒为 1）。</summary>
    public static FitnessCurve Unconstrained { get; } =
        new(0, 0, 0, FitnessCurveShape.Linear, true);

    /// <summary>分段线性适应度曲线。</summary>
    public static FitnessCurve Linear(double minimum, double optimum, double maximum) =>
        Create(minimum, optimum, maximum, FitnessCurveShape.Linear);

    /// <summary>高斯型适应度曲线（σ 取对应半区间宽度的 1/3，超出耐受范围为零）。</summary>
    public static FitnessCurve Gaussian(double minimum, double optimum, double maximum) =>
        Create(minimum, optimum, maximum, FitnessCurveShape.Gaussian);

    /// <summary>耐受下限（适应度为 0）。</summary>
    public double Minimum { get; }
    /// <summary>最适值（适应度为 1）。</summary>
    public double Optimum { get; }
    /// <summary>耐受上限（适应度为 0）。</summary>
    public double Maximum { get; }
    /// <summary>曲线形状。</summary>
    public FitnessCurveShape Shape { get; }

    private static FitnessCurve Create(double minimum, double optimum, double maximum, FitnessCurveShape shape)
    {
        if (!double.IsFinite(minimum) || !double.IsFinite(optimum) || !double.IsFinite(maximum) ||
            !(minimum < optimum && optimum < maximum))
            throw new ArgumentException("Fitness curve requires finite Minimum < Optimum < Maximum.");
        return new FitnessCurve(minimum, optimum, maximum, shape, false);
    }

    /// <inheritdoc/>
    public double Evaluate(double value)
    {
        if (_unconstrained) return 1;
        if (!double.IsFinite(value)) return 0;
        if (value <= Minimum || value >= Maximum) return 0;
        if (value == Optimum) return 1;
        if (Shape == FitnessCurveShape.Linear)
            return value < Optimum
                ? (value - Minimum) / (Optimum - Minimum)
                : (Maximum - value) / (Maximum - Optimum);
        var span = value < Optimum ? Optimum - Minimum : Maximum - Optimum;
        var t = (value - Optimum) / (span / 3.0);
        return Math.Exp(-0.5 * t * t);
    }
}
