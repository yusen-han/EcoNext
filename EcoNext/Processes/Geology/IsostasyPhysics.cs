using System.Numerics;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace EcoNext.Processes;

/// <summary>
/// 均衡物理：Airy 局部地壳均衡与岩石圈弹性薄板挠曲。
/// 薄板方程 D∇⁴w + (ρm − ρinfill)·g·w = q，其中 D = E·Te³ / (12(1 − ν²)) 为挠曲刚度，
/// q 为地表载荷变化（沉积加载为正、剥蚀卸载为负），w 为向下的挠曲量。
/// 局部极限（D→0）退化为 Airy 均衡 w = q / ((ρm − ρinfill)·g)，剥蚀卸载回弹与沉积加载沉降由此给出。
/// 数值解在零填充的周期网格上用二维 FFT 对角化双调和算子，并对随海陆变化的恢复系数做残差修正。
/// </summary>
public static class IsostasyPhysics
{
    /// <summary>地球重力加速度（m/s²）。</summary>
    public const double Gravity = 9.81;
    /// <summary>海水密度（kg/m³）。</summary>
    public const double WaterDensity = 1000;
    /// <summary>岩石圈杨氏模量（Pa）。</summary>
    public const double YoungsModulusPascals = 70e9;
    /// <summary>泊松比。</summary>
    public const double PoissonRatio = 0.25;

    /// <summary>Airy 局部均衡挠曲量（米，向下为正）：w = q / ((ρm − ρinfill)·g)。</summary>
    public static double AiryDeflectionMeters(double surfaceLoadPascals, double mantleDensity,
        double infillDensity) =>
        surfaceLoadPascals / ((mantleDensity - infillDensity) * Gravity);

    /// <summary>岩石圈挠曲刚度 D = E·Te³ / (12(1 − ν²))，单位 N·m。</summary>
    public static double FlexuralRigidity(double youngsModulusPascals, double poissonRatio, double elasticThicknessMeters)
    {
        var te = Math.Max(0, elasticThicknessMeters);
        return youngsModulusPascals * te * te * te / (12 * (1 - poissonRatio * poissonRatio));
    }

    /// <summary>挠曲特征长度 α = (D/k)^(1/4)，单位米；k 为恢复系数（Pa/m）。</summary>
    public static double FlexuralLengthMeters(double rigidity, double restoringCoefficient) =>
        rigidity <= 0 || restoringCoefficient <= 0 ? 0 : Math.Pow(rigidity / restoringCoefficient, 0.25);

    /// <summary>
    /// 求解薄板挠曲方程。返回长度 size×size 的向下挠曲量（米）。
    /// </summary>
    /// <param name="load">每个网格单元的地表载荷（Pa）。</param>
    /// <param name="size">网格每轴单元数（含 halo）。</param>
    /// <param name="spacingMeters">网格间距（米）。</param>
    /// <param name="rigidity">挠曲刚度 D。</param>
    /// <param name="restoring">每个单元的恢复系数 k（Pa/m）。</param>
    /// <param name="refinementIterations">恢复系数空间变化时的残差修正次数。</param>
    public static double[] SolveFlexural(double[] load, int size, double spacingMeters, double rigidity,
        double[] restoring, int refinementIterations = 3)
    {
        ArgumentNullException.ThrowIfNull(load);
        ArgumentNullException.ThrowIfNull(restoring);
        if (size < 1 || load.Length != size * size || restoring.Length != size * size)
            throw new ArgumentException("Load and restoring arrays must match size × size.");
        var deflection = new double[load.Length];
        var k0 = 0.0;
        for (var i = 0; i < restoring.Length; i++) k0 += restoring[i];
        k0 /= restoring.Length;
        if (k0 <= 0) throw new ArgumentOutOfRangeException(nameof(restoring));

        // 挠曲特征长度不小于区域尺度时，区域内薄板响应退化为局部 Airy 均衡（边界外载荷未知，忽略远场耦合）。
        var flexuralLength = FlexuralLengthMeters(rigidity, k0);
        if (rigidity <= 0 || flexuralLength <= 0 || flexuralLength >= size * spacingMeters)
        {
            SimdMath.Divide(load, restoring, deflection);
            return deflection;
        }

        // 载荷置于零填充周期域中心，填充宽度不小于 2.5 倍挠曲特征长度以抑制周期镜像。
        var padding = (int)Math.Ceiling(2.5 * flexuralLength / spacingMeters);
        var padded = 1;
        var target = size + 2 * padding;
        while (padded < target && padded < 2048) padded <<= 1;
        var offset = (padded - size) / 2;

        var re = new double[padded * padded];
        var im = new double[padded * padded];
        for (var y = 0; y < size; y++)
            Array.Copy(load, y * size, re, offset + (y + offset) * padded, size);

        var multiplier = BuildMultiplier(padded, spacingMeters, rigidity, k0);
        Fft2(re, im, padded, false);
        Multiply(re, im, multiplier);
        Fft2(re, im, padded, true);
        var current = new double[load.Length];
        for (var y = 0; y < size; y++)
            Array.Copy(re, offset + (y + offset) * padded, current, y * size, size);

        var iterations = Math.Max(0, refinementIterations);
        var width = Vector<double>.Count;
        for (var iteration = 0; iteration < iterations; iteration++)
        {
            Array.Clear(re);
            Array.Clear(im);
            var residualNorm = 0.0;
            for (var y = 0; y < size; y++)
            {
                var row = y * size;
                var paddedRow = offset + (y + offset) * padded;
                var maxVector = Vector<double>.Zero;
                var x = 0;
                for (; x + width <= size; x += width)
                {
                    // 原方程 (D∇⁴ + k)w = q，已用 k0 求解 w；残差 r = q − (D∇⁴ + k)w = (k0 − k)·w。
                    var w = new Vector<double>(current.AsSpan(row + x, width));
                    var k = new Vector<double>(restoring.AsSpan(row + x, width));
                    var residual = (new Vector<double>(k0) - k) * w;
                    residual.CopyTo(re.AsSpan(paddedRow + x, width));
                    maxVector = Vector.Max(maxVector, Vector.Abs(residual));
                }

                for (; x < size; x++)
                {
                    var residual = (k0 - restoring[row + x]) * current[row + x];
                    re[paddedRow + x] = residual;
                    maxVector = Vector.Max(maxVector, new Vector<double>(Math.Abs(residual)));
                }

                for (var lane = 0; lane < width; lane++)
                    residualNorm = Math.Max(residualNorm, maxVector[lane]);
            }

            if (residualNorm <= 1e-9) break;
            Fft2(re, im, padded, false);
            Multiply(re, im, multiplier);
            Fft2(re, im, padded, true);
            for (var y = 0; y < size; y++)
            {
                var row = y * size;
                var paddedRow = offset + (y + offset) * padded;
                var x = 0;
                for (; x + width <= size; x += width)
                {
                    var w = new Vector<double>(current.AsSpan(row + x, width));
                    var update = new Vector<double>(re.AsSpan(paddedRow + x, width));
                    (w + update).CopyTo(current.AsSpan(row + x, width));
                }

                for (; x < size; x++) current[row + x] += re[paddedRow + x];
            }
        }

        Array.Copy(current, deflection, current.Length);
        for (var i = 0; i < deflection.Length; i++)
            if (!double.IsFinite(deflection[i])) deflection[i] = 0;
        return deflection;
    }

    private static double[] BuildMultiplier(int n, double spacing, double rigidity, double restoring)
    {
        var multiplier = new double[n * n];
        for (var ky = 0; ky < n; ky++)
        {
            var sinY = Math.Sin(Math.PI * ky / n);
            var lambdaY = -4.0 * sinY * sinY / (spacing * spacing);
            for (var kx = 0; kx < n; kx++)
            {
                var sinX = Math.Sin(Math.PI * kx / n);
                var lambdaX = -4.0 * sinX * sinX / (spacing * spacing);
                var laplacian = lambdaX + lambdaY;
                var biharmonic = laplacian * laplacian;
                multiplier[kx + ky * n] = 1.0 / (rigidity * biharmonic + restoring);
            }
        }

        return multiplier;
    }

    private static void Multiply(double[] re, double[] im, double[] multiplier)
    {
        SimdMath.Multiply(re, multiplier, re);
        SimdMath.Multiply(im, multiplier, im);
    }

    private static void Fft2(double[] re, double[] im, int n, bool inverse)
    {
        var rowRe = new double[n];
        var rowIm = new double[n];
        var cosTable = new double[n / 2];
        var sinTable = new double[n / 2];
        for (var i = 0; i < n / 2; i++)
        {
            var angle = 2 * Math.PI * i / n * (inverse ? 1 : -1);
            cosTable[i] = Math.Cos(angle);
            sinTable[i] = Math.Sin(angle);
        }

        // 旋转因子按蝶形级顺序预先展开为连续数组（每级偏移 half − 1），供行/列 FFT 复用并支持 SIMD 连续加载。
        var twiddleRe = new double[Math.Max(1, n - 1)];
        var twiddleIm = new double[Math.Max(1, n - 1)];
        for (var length = 2; length <= n; length <<= 1)
        {
            var half = length >> 1;
            var step = n / length;
            var twiddleOffset = half - 1;
            for (var k = 0; k < half; k++)
            {
                twiddleRe[twiddleOffset + k] = cosTable[k * step];
                twiddleIm[twiddleOffset + k] = sinTable[k * step];
            }
        }

        for (var y = 0; y < n; y++)
        {
            Array.Copy(re, y * n, rowRe, 0, n);
            Array.Copy(im, y * n, rowIm, 0, n);
            Fft1(rowRe, rowIm, twiddleRe, twiddleIm);
            Array.Copy(rowRe, 0, re, y * n, n);
            Array.Copy(rowIm, 0, im, y * n, n);
        }

        for (var x = 0; x < n; x++)
        {
            for (var y = 0; y < n; y++)
            {
                rowRe[y] = re[x + y * n];
                rowIm[y] = im[x + y * n];
            }

            Fft1(rowRe, rowIm, twiddleRe, twiddleIm);
            for (var y = 0; y < n; y++)
            {
                re[x + y * n] = rowRe[y];
                im[x + y * n] = rowIm[y];
            }
        }

        if (!inverse) return;
        var scale = 1.0 / (n * n);
        SimdMath.Multiply(re, scale, re);
        SimdMath.Multiply(im, scale, im);
    }

    private static void Fft1(double[] re, double[] im, double[] twiddleRe, double[] twiddleIm)
    {
        var n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i >= j) continue;
            (re[i], re[j]) = (re[j], re[i]);
            (im[i], im[j]) = (im[j], im[i]);
        }

        var useVector = Avx2.IsSupported && Vector<double>.Count == 4;
        for (var length = 2; length <= n; length <<= 1)
        {
            var half = length >> 1;
            var twiddleOffset = half - 1;
            for (var start = 0; start < n; start += length)
            {
                var k = 0;
                if (useVector)
                {
                    for (; k + 4 <= half; k += 4)
                    {
                        var a = start + k;
                        var b = a + half;
                        var aRe = Vector256.Create(re[a], re[a + 1], re[a + 2], re[a + 3]);
                        var aIm = Vector256.Create(im[a], im[a + 1], im[a + 2], im[a + 3]);
                        var bRe = Vector256.Create(re[b], re[b + 1], re[b + 2], re[b + 3]);
                        var bIm = Vector256.Create(im[b], im[b + 1], im[b + 2], im[b + 3]);
                        var wRe = Vector256.Create(twiddleRe[twiddleOffset + k], twiddleRe[twiddleOffset + k + 1],
                            twiddleRe[twiddleOffset + k + 2], twiddleRe[twiddleOffset + k + 3]);
                        var wIm = Vector256.Create(twiddleIm[twiddleOffset + k], twiddleIm[twiddleOffset + k + 1],
                            twiddleIm[twiddleOffset + k + 2], twiddleIm[twiddleOffset + k + 3]);
                        var tr = bRe * wRe - bIm * wIm;
                        var ti = bRe * wIm + bIm * wRe;
                        var newBRe = aRe - tr;
                        var newBIm = aIm - ti;
                        var newARe = aRe + tr;
                        var newAIm = aIm + ti;
                        newBRe.CopyTo(re.AsSpan(b, 4));
                        newBIm.CopyTo(im.AsSpan(b, 4));
                        newARe.CopyTo(re.AsSpan(a, 4));
                        newAIm.CopyTo(im.AsSpan(a, 4));
                    }
                }

                for (; k < half; k++)
                {
                    var wr = twiddleRe[twiddleOffset + k];
                    var wi = twiddleIm[twiddleOffset + k];
                    var a = start + k;
                    var b = a + half;
                    var tr = re[b] * wr - im[b] * wi;
                    var ti = re[b] * wi + im[b] * wr;
                    re[b] = re[a] - tr;
                    im[b] = im[a] - ti;
                    re[a] += tr;
                    im[a] += ti;
                }
            }
        }
    }
}
