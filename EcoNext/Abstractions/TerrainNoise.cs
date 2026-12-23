namespace EcoNext;

/// <summary>
/// 公开的确定性噪声采样入口（与内部过程使用同一实现）：2D/3D Simplex、旋转倍频 Fbm 与 Ridged 噪声。
/// 倍频之间按固定角度旋转以消除轴向对齐造成的网格伪影。
/// </summary>
public static class TerrainNoise
{
    /// <summary>二维 Simplex 噪声，输出约 [-1, 1]。</summary>
    public static double Simplex2(double x, double y, int seed) => Noise.Simplex2(x, y, seed);

    /// <summary>三维 Simplex 噪声，输出约 [-1, 1]。</summary>
    public static double Simplex3(double x, double y, double z, int seed) => Noise.Simplex3(x, y, z, seed);

    /// <summary>二维分形叠加噪声，输出约 [-1, 1]。</summary>
    public static double Fbm2(double x, double y, int seed, int octaves = 5, double lacunarity = 2, double gain = 0.5) =>
        Noise.Fbm2(x, y, seed, octaves, lacunarity, gain);

    /// <summary>三维分形叠加噪声，输出约 [-1, 1]。</summary>
    public static double Fbm3(double x, double y, double z, int seed, int octaves = 4) =>
        Noise.Fbm3(x, y, z, seed, octaves);

    /// <summary>二维山脊噪声，输出约 [0, 1]。</summary>
    public static double Ridged2(double x, double y, int seed, int octaves = 5) =>
        Noise.Ridged2(x, y, seed, octaves);

    /// <summary>二维 Simplex 噪声及其解析梯度；值部分与 <see cref="Simplex2"/> 逐位一致。</summary>
    public static double Simplex2WithGradient(double x, double y, int seed, out double gradX, out double gradY) =>
        Noise.Simplex2WithGradient(x, y, seed, out gradX, out gradY);

    /// <summary>二维分形噪声及其解析梯度；值部分与 <see cref="Fbm2"/> 逐位一致。</summary>
    public static double Fbm2WithGradient(double x, double y, int seed, out double gradX, out double gradY,
        int octaves = 5, double lacunarity = 2, double gain = 0.5) =>
        Noise.Fbm2WithGradient(x, y, seed, out gradX, out gradY, octaves, lacunarity, gain);

    /// <summary>二维山脊噪声及其解析梯度；值部分与 <see cref="Ridged2"/> 逐位一致。</summary>
    public static double Ridged2WithGradient(double x, double y, int seed, out double gradX, out double gradY,
        int octaves = 5) =>
        Noise.Ridged2WithGradient(x, y, seed, out gradX, out gradY, octaves);

    /// <summary>批量二维 Simplex 噪声：result[i] = Simplex2(x[i], y[i], seed)，SIMD 多采样点并行。</summary>
    public static void Simplex2Batch(ReadOnlySpan<double> x, ReadOnlySpan<double> y, int seed, Span<double> result) =>
        Noise.Simplex2Batch(x, y, seed, result);

    /// <summary>批量三维 Simplex 噪声：result[i] = Simplex3(x[i], y[i], z[i], seed)，SIMD 多采样点并行。</summary>
    public static void Simplex3Batch(ReadOnlySpan<double> x, ReadOnlySpan<double> y, ReadOnlySpan<double> z, int seed,
        Span<double> result) => Noise.Simplex3Batch(x, y, z, seed, result);

    /// <summary>批量二维分形噪声：result[i] = Fbm2(x[i], y[i], seed, octaves, lacunarity, gain)。</summary>
    public static void Fbm2Batch(ReadOnlySpan<double> x, ReadOnlySpan<double> y, int seed, int octaves,
        double lacunarity, double gain, Span<double> result) =>
        Noise.Fbm2Batch(x, y, seed, octaves, lacunarity, gain, result);

    /// <summary>批量三维分形噪声：result[i] = Fbm3(x[i], y[i], z[i], seed, octaves)。</summary>
    public static void Fbm3Batch(ReadOnlySpan<double> x, ReadOnlySpan<double> y, ReadOnlySpan<double> z, int seed,
        int octaves, Span<double> result) => Noise.Fbm3Batch(x, y, z, seed, octaves, result);

    /// <summary>批量二维山脊噪声：result[i] = Ridged2(x[i], y[i], seed, octaves)。</summary>
    public static void Ridged2Batch(ReadOnlySpan<double> x, ReadOnlySpan<double> y, int seed, int octaves,
        Span<double> result) => Noise.Ridged2Batch(x, y, seed, octaves, result);
}
