using System.Numerics;

namespace EcoNext;

/// <summary>
/// 核心库 SIMD 数组内核辅助：以 <see cref="Vector{T}"/> 为跨平台向量原语，逐通道保持与标量实现一致的运算顺序与舍入。
/// </summary>
internal static class SimdMath
{
    /// <summary>double 数组逐元素相加 target[i] += addend[i]（SIMD，余数标量处理）。</summary>
    public static void Add(double[] target, ReadOnlySpan<double> addend)
    {
        var i = 0;
        var count = Vector<double>.Count;
        var limit = Math.Min(target.Length, addend.Length);
        for (; i + count <= limit; i += count)
        {
            var a = new Vector<double>(target.AsSpan(i, count));
            var b = new Vector<double>(addend.Slice(i, count));
            (a + b).CopyTo(target.AsSpan(i, count));
        }

        for (; i < limit; i++) target[i] += addend[i];
    }

    /// <summary>double 数组逐元素除以另一数组 out[i] = numerator[i] / denominator[i]。</summary>
    public static void Divide(ReadOnlySpan<double> numerator, ReadOnlySpan<double> denominator, Span<double> result)
    {
        var length = Math.Min(numerator.Length, Math.Min(denominator.Length, result.Length));
        var i = 0;
        var count = Vector<double>.Count;
        for (; i + count <= length; i += count)
        {
            var a = new Vector<double>(numerator.Slice(i, count));
            var b = new Vector<double>(denominator.Slice(i, count));
            (a / b).CopyTo(result.Slice(i, count));
        }

        for (; i < length; i++) result[i] = numerator[i] / denominator[i];
    }

    /// <summary>double 数组逐元素乘以标量。</summary>
    public static void Multiply(ReadOnlySpan<double> source, double scale, Span<double> target)
    {
        var length = Math.Min(source.Length, target.Length);
        var i = 0;
        var count = Vector<double>.Count;
        var factor = new Vector<double>(scale);
        for (; i + count <= length; i += count)
        {
            var value = new Vector<double>(source.Slice(i, count));
            (value * factor).CopyTo(target.Slice(i, count));
        }

        for (; i < length; i++) target[i] = source[i] * scale;
    }

    /// <summary>两个 double 数组逐元素相乘后写入目标。</summary>
    public static void Multiply(ReadOnlySpan<double> left, ReadOnlySpan<double> right, Span<double> target)
    {
        var length = Math.Min(left.Length, Math.Min(right.Length, target.Length));
        var i = 0;
        var count = Vector<double>.Count;
        for (; i + count <= length; i += count)
        {
            var a = new Vector<double>(left.Slice(i, count));
            var b = new Vector<double>(right.Slice(i, count));
            (a * b).CopyTo(target.Slice(i, count));
        }

        for (; i < length; i++) target[i] = left[i] * right[i];
    }

}
