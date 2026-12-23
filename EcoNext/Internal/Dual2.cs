namespace EcoNext;

/// <summary>
/// 二阶前向自动微分数值：同时携带值与其对 (x, y) 的一阶偏导，用于宏观地形解析梯度。
/// 所有运算的值部分与对应 double 运算保持相同表达式顺序，确保与标量采样逐位一致。
/// </summary>
internal readonly struct Dual2
{
    public readonly double Value;
    public readonly double GradX;
    public readonly double GradY;

    public Dual2(double value, double gradX = 0, double gradY = 0)
    {
        Value = value;
        GradX = gradX;
        GradY = gradY;
    }

    public static implicit operator Dual2(double value) => new(value);

    public static Dual2 operator +(Dual2 a, Dual2 b) =>
        new(a.Value + b.Value, a.GradX + b.GradX, a.GradY + b.GradY);

    public static Dual2 operator -(Dual2 a, Dual2 b) =>
        new(a.Value - b.Value, a.GradX - b.GradX, a.GradY - b.GradY);

    public static Dual2 operator -(Dual2 a) => new(-a.Value, -a.GradX, -a.GradY);

    public static Dual2 operator *(Dual2 a, Dual2 b) => new(
        a.Value * b.Value,
        a.GradX * b.Value + a.Value * b.GradX,
        a.GradY * b.Value + a.Value * b.GradY);

    public static Dual2 operator /(Dual2 a, Dual2 b)
    {
        var inverse = 1.0 / b.Value;
        var value = a.Value / b.Value;
        var gradX = (a.GradX - value * b.GradX) * inverse;
        var gradY = (a.GradY - value * b.GradY) * inverse;
        return new(value, gradX, gradY);
    }

    public static Dual2 Abs(Dual2 a)
    {
        if (a.Value > 0) return a;
        if (a.Value < 0) return new(-a.Value, -a.GradX, -a.GradY);
        return new(0, 0, 0);
    }

    /// <summary>常指数幂（指数不参与求导）。</summary>
    public static Dual2 Pow(Dual2 a, double exponent)
    {
        var value = Math.Pow(a.Value, exponent);
        if (a.Value <= 0) return new(value);
        var scale = exponent * Math.Pow(a.Value, exponent - 1);
        return new(value, scale * a.GradX, scale * a.GradY);
    }

    public static Dual2 Max(Dual2 a, double b) =>
        a.Value >= b ? a : new(b);

    public static Dual2 Clamp01(Dual2 a)
    {
        if (a.Value <= 0) return new(0);
        if (a.Value >= 1) return new(1);
        return a;
    }

    public static Dual2 Clamp(Dual2 a, double min, double max)
    {
        if (a.Value < min) return new(min);
        if (a.Value > max) return new(max);
        return a;
    }

    /// <summary>二维分形噪声的值与梯度（对输入坐标链式求导）。</summary>
    public static Dual2 Fbm2(Dual2 x, Dual2 y, int seed, int octaves = 5, double lacunarity = 2, double gain = 0.5)
    {
        var value = Noise.Fbm2WithGradient(x.Value, y.Value, seed, out var gx, out var gy, octaves, lacunarity, gain);
        return new(value, gx * x.GradX + gy * y.GradX, gx * x.GradY + gy * y.GradY);
    }

    /// <summary>二维脊状噪声的值与梯度（对输入坐标链式求导）。</summary>
    public static Dual2 Ridged2(Dual2 x, Dual2 y, int seed, int octaves = 5)
    {
        var value = Noise.Ridged2WithGradient(x.Value, y.Value, seed, out var gx, out var gy, octaves);
        return new(value, gx * x.GradX + gy * y.GradX, gx * x.GradY + gy * y.GradY);
    }

    /// <summary>与 <see cref="Noise.SmoothStep(double,double,double)"/> 值逐位一致并给出导数。</summary>
    public static Dual2 SmoothStep(double min, double max, Dual2 value)
    {
        if (min == max) return new(value.Value < min ? 0 : 1);
        var normalized = (value - min) / (max - min);
        var clamped = Clamp01(normalized);
        var t = clamped.Value;
        var smooth = t * t * (3 - 2 * t);
        if (clamped.Value <= 0 || clamped.Value >= 1) return new(smooth);
        // clamped 已携带 d(normalized)/d(base) = 1/(max-min)，这里只需乘平滑核导数。
        var derivative = 6 * t * (1 - t);
        return new(smooth, derivative * clamped.GradX, derivative * clamped.GradY);
    }
}
