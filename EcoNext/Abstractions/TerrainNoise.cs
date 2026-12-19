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
}
