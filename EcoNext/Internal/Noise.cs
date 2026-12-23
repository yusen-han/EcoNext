using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace EcoNext;

/// <summary>噪声工具：梯度噪声采用 Simplex 噪声（2D/3D），另含 Fbm、Ridged、Worley 与确定性哈希。</summary>
internal static class Noise
{
    private const double F2 = 0.3660254037844386;      // (√3 − 1) / 2
    private const double G2 = 0.21132486540518713;     // (3 − √3) / 6
    private const double F3 = 0.3333333333333333;
    private const double G3 = 0.16666666666666666;

    private const double OctaveCos2 = 0.8775825618903728;   // cos(0.5 rad)：倍频旋转以消除轴向对齐
    private const double OctaveSin2 = 0.479425538604203;
    private const double OctaveCos3A = 0.8253356149096783;  // cos(0.6 rad)
    private const double OctaveSin3A = 0.5646424733950354;
    private const double OctaveCos3B = 0.9210609940028851;  // cos(0.4 rad)
    private const double OctaveSin3B = 0.3894183423086505;

    // 16 个均匀分布的单位梯度（2D），避免 8 梯度表的对角方向偏置与轴向网格感。
    private static readonly double[] Grad2X = new double[16];
    private static readonly double[] Grad2Y = new double[16];

    // 16 个单位梯度（3D）：12 条棱中点方向 + 4 个互补方向，按 hash 低 4 位均匀选取。
    private static readonly double[] Grad3X = new double[16];
    private static readonly double[] Grad3Y = new double[16];
    private static readonly double[] Grad3Z = new double[16];

    static Noise()
    {
        for (var i = 0; i < 16; i++)
        {
            var angle = i * Math.Tau / 16.0;
            Grad2X[i] = Math.Cos(angle);
            Grad2Y[i] = Math.Sin(angle);
        }

        double[,] raw =
        {
            { 1, 1, 0 }, { -1, 1, 0 }, { 1, -1, 0 }, { -1, -1, 0 },
            { 1, 0, 1 }, { -1, 0, 1 }, { 1, 0, -1 }, { -1, 0, -1 },
            { 0, 1, 1 }, { 0, -1, 1 }, { 0, 1, -1 }, { 0, -1, -1 },
            { 1, 1, 1 }, { -1, 1, 1 }, { 1, -1, 1 }, { -1, -1, 1 }
        };
        for (var i = 0; i < 16; i++)
        {
            var x = raw[i, 0];
            var y = raw[i, 1];
            var z = raw[i, 2];
            var length = Math.Sqrt(x * x + y * y + z * z);
            Grad3X[i] = x / length;
            Grad3Y[i] = y / length;
            Grad3Z[i] = z / length;
        }
    }

    /// <summary>二维 Simplex 噪声，输出约 [-1, 1]。</summary>
    public static double Simplex2(double x, double y, int seed)
    {
        var seedOffset = Mix((ulong)(uint)seed);
        x += (seedOffset & 0xffff) / 65536.0 * 512;
        y += ((seedOffset >> 16) & 0xffff) / 65536.0 * 512;

        var s = (x + y) * F2;
        var i = (long)Math.Floor(x + s);
        var j = (long)Math.Floor(y + s);
        var t = (i + j) * G2;
        var x0 = x - (i - t);
        var y0 = y - (j - t);
        long i1, j1;
        if (x0 > y0) { i1 = 1; j1 = 0; }
        else { i1 = 0; j1 = 1; }

        var x1 = x0 - i1 + G2;
        var y1 = y0 - j1 + G2;
        var x2 = x0 - 1 + 2 * G2;
        var y2 = y0 - 1 + 2 * G2;

        var n0 = Corner2(x0, y0, Hash(i, j, seed));
        var n1 = Corner2(x1, y1, Hash(i + i1, j + j1, seed));
        var n2 = Corner2(x2, y2, Hash(i + 1, j + 1, seed));
        return 70.0 * (n0 + n1 + n2);
    }

    /// <summary>二维 Simplex 噪声及其对 (x, y) 的解析梯度；值部分与 <see cref="Simplex2(double,double,int)"/> 逐位一致。</summary>
    public static double Simplex2WithGradient(double x, double y, int seed, out double gradX, out double gradY)
    {
        var seedOffset = Mix((ulong)(uint)seed);
        x += (seedOffset & 0xffff) / 65536.0 * 512;
        y += ((seedOffset >> 16) & 0xffff) / 65536.0 * 512;

        var s = (x + y) * F2;
        var i = (long)Math.Floor(x + s);
        var j = (long)Math.Floor(y + s);
        var t = (i + j) * G2;
        var x0 = x - (i - t);
        var y0 = y - (j - t);
        long i1, j1;
        if (x0 > y0) { i1 = 1; j1 = 0; }
        else { i1 = 0; j1 = 1; }

        var x1 = x0 - i1 + G2;
        var y1 = y0 - j1 + G2;
        var x2 = x0 - 1 + 2 * G2;
        var y2 = y0 - 1 + 2 * G2;

        var n0 = Corner2WithGradient(x0, y0, Hash(i, j, seed), out var g0x, out var g0y);
        var n1 = Corner2WithGradient(x1, y1, Hash(i + i1, j + j1, seed), out var g1x, out var g1y);
        var n2 = Corner2WithGradient(x2, y2, Hash(i + 1, j + 1, seed), out var g2x, out var g2y);
        gradX = 70.0 * (g0x + g1x + g2x);
        gradY = 70.0 * (g0y + g1y + g2y);
        return 70.0 * (n0 + n1 + n2);
    }

    private static double Corner2WithGradient(double x, double y, uint hash, out double gradX, out double gradY)
    {
        var t = 0.5 - x * x - y * y;
        if (t <= 0)
        {
            gradX = 0;
            gradY = 0;
            return 0;
        }
        var index = (int)(hash & 15u);
        var gx = Grad2X[index];
        var gy = Grad2Y[index];
        var dot = gx * x + gy * y;
        var t2 = t * t;
        var t4 = t2 * t2;
        var cube = 4 * t2 * t;
        gradX = cube * (-2 * x) * dot + t4 * gx;
        gradY = cube * (-2 * y) * dot + t4 * gy;
        return t4 * dot;
    }

    /// <summary>三维 Simplex 噪声，输出约 [-1, 1]。</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    public static double Simplex3(double x, double y, double z, int seed)
    {
        var seedOffset = Mix((ulong)(uint)seed);
        x += (seedOffset & 0x3ff) / 1024.0 * 256;
        y += ((seedOffset >> 10) & 0x3ff) / 1024.0 * 256;
        z += ((seedOffset >> 20) & 0x3ff) / 1024.0 * 256;

        var s = (x + y + z) * F3;
        var i = (long)Math.Floor(x + s);
        var j = (long)Math.Floor(y + s);
        var k = (long)Math.Floor(z + s);
        var t = (i + j + k) * G3;
        var x0 = x - (i - t);
        var y0 = y - (j - t);
        var z0 = z - (k - t);

        long i1, j1, k1, i2, j2, k2;
        if (x0 >= y0)
        {
            if (y0 >= z0) { i1 = 1; j1 = 0; k1 = 0; i2 = 1; j2 = 1; k2 = 0; }
            else if (x0 >= z0) { i1 = 1; j1 = 0; k1 = 0; i2 = 1; j2 = 0; k2 = 1; }
            else { i1 = 0; j1 = 0; k1 = 1; i2 = 1; j2 = 0; k2 = 1; }
        }
        else
        {
            if (y0 < z0) { i1 = 0; j1 = 0; k1 = 1; i2 = 0; j2 = 1; k2 = 1; }
            else if (x0 < z0) { i1 = 0; j1 = 1; k1 = 0; i2 = 0; j2 = 1; k2 = 1; }
            else { i1 = 0; j1 = 1; k1 = 0; i2 = 1; j2 = 1; k2 = 0; }
        }

        var x1 = x0 - i1 + G3;
        var y1 = y0 - j1 + G3;
        var z1 = z0 - k1 + G3;
        var x2 = x0 - i2 + 2 * G3;
        var y2 = y0 - j2 + 2 * G3;
        var z2 = z0 - k2 + 2 * G3;
        var x3 = x0 - 1 + 3 * G3;
        var y3 = y0 - 1 + 3 * G3;
        var z3 = z0 - 1 + 3 * G3;

        var n0 = Corner3(x0, y0, z0, Hash(i, j, k, seed));
        var n1 = Corner3(x1, y1, z1, Hash(i + i1, j + j1, k + k1, seed));
        var n2 = Corner3(x2, y2, z2, Hash(i + i2, j + j2, k + k2, seed));
        var n3 = Corner3(x3, y3, z3, Hash(i + 1, j + 1, k + 1, seed));
        return 32.0 * (n0 + n1 + n2 + n3);
    }

    private static double Corner2(double x, double y, uint hash)
    {
        var t = 0.5 - x * x - y * y;
        if (t <= 0) return 0;
        var index = (int)(hash & 15u);
        t *= t;
        return t * t * (Grad2X[index] * x + Grad2Y[index] * y);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    private static double Corner3(double x, double y, double z, uint hash)
    {
        var t = 0.6 - x * x - y * y - z * z;
        if (t <= 0) return 0;
        var index = (int)(hash & 15u);
        t *= t;
        return t * t * (Grad3X[index] * x + Grad3Y[index] * y + Grad3Z[index] * z);
    }

    /// <summary>二维 Simplex 噪声（SIMD 多采样点批量版本），逐通道与标量版本逐位一致。</summary>
    public static Vector<double> Simplex2(Vector<double> x, Vector<double> y, int seed)
    {
        if (Avx2.IsSupported && Vector<double>.Count == 4 && Vector<ulong>.Count == 4)
            return Simplex2Avx2(x, y, seed);
        return Simplex2Portable(x, y, seed);
    }

    /// <summary>三维 Simplex 噪声（SIMD 多采样点批量版本），逐通道与标量版本逐位一致。</summary>
    public static Vector<double> Simplex3(Vector<double> x, Vector<double> y, Vector<double> z, int seed) =>
        Simplex3Portable(x, y, z, seed);

    private static Vector<double> Simplex2Portable(Vector<double> x, Vector<double> y, int seed)
    {
        var seedOffset = Mix((ulong)(uint)seed);
        x += new Vector<double>((seedOffset & 0xffff) / 65536.0 * 512);
        y += new Vector<double>(((seedOffset >> 16) & 0xffff) / 65536.0 * 512);

        var s = (x + y) * new Vector<double>(F2);
        var i = Vector.ConvertToInt64(Vector.Floor(x + s));
        var j = Vector.ConvertToInt64(Vector.Floor(y + s));
        var iDouble = Vector.ConvertToDouble(i);
        var jDouble = Vector.ConvertToDouble(j);
        var t = (iDouble + jDouble) * new Vector<double>(G2);
        var x0 = x - (iDouble - t);
        var y0 = y - (jDouble - t);
        var greater = Vector.GreaterThan(x0, y0);
        var one = Vector<long>.One;
        var zero = Vector<long>.Zero;
        var i1 = Vector.ConditionalSelect(greater, one, zero);
        var j1 = Vector.ConditionalSelect(greater, zero, one);

        var x1 = x0 - Vector.ConvertToDouble(i1) + new Vector<double>(G2);
        var y1 = y0 - Vector.ConvertToDouble(j1) + new Vector<double>(G2);
        var x2 = x0 - new Vector<double>(1) + new Vector<double>(2 * G2);
        var y2 = y0 - new Vector<double>(1) + new Vector<double>(2 * G2);

        var n0 = Corner2Vector(x0, y0, HashVector(i, j, zero, seed));
        var n1 = Corner2Vector(x1, y1, HashVector(i + i1, j + j1, zero, seed));
        var n2 = Corner2Vector(x2, y2, HashVector(i + one, j + one, zero, seed));
        return new Vector<double>(70.0) * (n0 + n1 + n2);
    }

    private static Vector<double> Simplex3Portable(Vector<double> x, Vector<double> y, Vector<double> z, int seed)
    {
        var seedOffset = Mix((ulong)(uint)seed);
        x += new Vector<double>((seedOffset & 0x3ff) / 1024.0 * 256);
        y += new Vector<double>(((seedOffset >> 10) & 0x3ff) / 1024.0 * 256);
        z += new Vector<double>(((seedOffset >> 20) & 0x3ff) / 1024.0 * 256);

        var s = (x + y + z) * new Vector<double>(F3);
        var i = Vector.ConvertToInt64(Vector.Floor(x + s));
        var j = Vector.ConvertToInt64(Vector.Floor(y + s));
        var k = Vector.ConvertToInt64(Vector.Floor(z + s));
        var iDouble = Vector.ConvertToDouble(i);
        var jDouble = Vector.ConvertToDouble(j);
        var kDouble = Vector.ConvertToDouble(k);
        var t = (iDouble + jDouble + kDouble) * new Vector<double>(G3);
        var x0 = x - (iDouble - t);
        var y0 = y - (jDouble - t);
        var z0 = z - (kDouble - t);

        var one = Vector<long>.One;
        var zero = Vector<long>.Zero;
        var maskX = Vector.GreaterThanOrEqual(x0, y0);
        var maskYZ = Vector.GreaterThanOrEqual(y0, z0);
        var maskXZ = Vector.GreaterThanOrEqual(x0, z0);
        var notX = Vector.OnesComplement(maskX);
        var notYZ = Vector.OnesComplement(maskYZ);
        var i1 = Vector.ConditionalSelect(Vector.BitwiseAnd(maskX, Vector.BitwiseOr(maskYZ, maskXZ)), one, zero);
        var j1 = Vector.ConditionalSelect(Vector.BitwiseAnd(notX, maskYZ), one, zero);
        var k1 = Vector.ConditionalSelect(
            Vector.BitwiseAnd(notYZ, Vector.OnesComplement(Vector.BitwiseAnd(maskX, maskXZ))), one, zero);
        var i2 = Vector.ConditionalSelect(Vector.BitwiseOr(maskX, Vector.BitwiseAnd(maskYZ, maskXZ)), one, zero);
        var j2 = Vector.ConditionalSelect(Vector.BitwiseOr(notX, maskYZ), one, zero);
        var k2 = Vector.ConditionalSelect(Vector.ConditionalSelect(maskX, maskYZ, Vector.BitwiseAnd(maskYZ, maskXZ)),
            zero, one);

        var x1 = x0 - Vector.ConvertToDouble(i1) + new Vector<double>(G3);
        var y1 = y0 - Vector.ConvertToDouble(j1) + new Vector<double>(G3);
        var z1 = z0 - Vector.ConvertToDouble(k1) + new Vector<double>(G3);
        var x2 = x0 - Vector.ConvertToDouble(i2) + new Vector<double>(2 * G3);
        var y2 = y0 - Vector.ConvertToDouble(j2) + new Vector<double>(2 * G3);
        var z2 = z0 - Vector.ConvertToDouble(k2) + new Vector<double>(2 * G3);
        var x3 = x0 - new Vector<double>(1) + new Vector<double>(3 * G3);
        var y3 = y0 - new Vector<double>(1) + new Vector<double>(3 * G3);
        var z3 = z0 - new Vector<double>(1) + new Vector<double>(3 * G3);

        var n0 = Corner3Vector(x0, y0, z0, HashVector(i, j, k, seed));
        var n1 = Corner3Vector(x1, y1, z1, HashVector(i + i1, j + j1, k + k1, seed));
        var n2 = Corner3Vector(x2, y2, z2, HashVector(i + i2, j + j2, k + k2, seed));
        var n3 = Corner3Vector(x3, y3, z3, HashVector(i + one, j + one, k + one, seed));
        return new Vector<double>(32.0) * (n0 + n1 + n2 + n3);
    }

    private static Vector<double> Simplex2Avx2(Vector<double> xGeneric, Vector<double> yGeneric, int seed)
    {
        var x = Unsafe.As<Vector<double>, Vector256<double>>(ref xGeneric);
        var y = Unsafe.As<Vector<double>, Vector256<double>>(ref yGeneric);
        var seedOffset = Mix((ulong)(uint)seed);
        x += Vector256.Create((seedOffset & 0xffff) / 65536.0 * 512);
        y += Vector256.Create(((seedOffset >> 16) & 0xffff) / 65536.0 * 512);
        var s = (x + y) * Vector256.Create(F2);
        var iDouble = Avx.Floor(x + s);
        var jDouble = Avx.Floor(y + s);
        var maxAbs = Vector256.Max(Vector256.Abs(iDouble), Vector256.Abs(jDouble));
        var overflow = Vector256.GreaterThan(maxAbs, Vector256.Create((double)int.MaxValue));
        if (Avx.MoveMask(overflow) != 0)
            return Simplex2Portable(xGeneric, yGeneric, seed);
        var i = Avx2.ConvertToVector256Int64(Avx.ConvertToVector128Int32(iDouble));
        var j = Avx2.ConvertToVector256Int64(Avx.ConvertToVector128Int32(jDouble));
        var t = (iDouble + jDouble) * Vector256.Create(G2);
        var x0 = x - (iDouble - t);
        var y0 = y - (jDouble - t);
        var greater = Vector256.AsInt64(Vector256.GreaterThan(x0, y0));
        var one = Vector256<long>.One;
        var zero = Vector256<long>.Zero;
        var i1 = Vector256.ConditionalSelect(greater, one, zero);
        var j1 = Vector256.ConditionalSelect(greater, zero, one);
        var oneDouble = Vector256.Create(1.0);
        var zeroDouble = Vector256<double>.Zero;
        var greaterDouble = Vector256.AsDouble(greater);
        var x1 = x0 - Vector256.ConditionalSelect(greaterDouble, oneDouble, zeroDouble) + Vector256.Create(G2);
        var y1 = y0 - Vector256.ConditionalSelect(greaterDouble, zeroDouble, oneDouble) + Vector256.Create(G2);
        var x2 = x0 - Vector256.Create(1.0) + Vector256.Create(2 * G2);
        var y2 = y0 - Vector256.Create(1.0) + Vector256.Create(2 * G2);
        var n0 = Corner2Vector256(x0, y0, HashVector256(i, j, zero, seed));
        var n1 = Corner2Vector256(x1, y1, HashVector256(i + i1, j + j1, zero, seed));
        var n2 = Corner2Vector256(x2, y2, HashVector256(i + one, j + one, zero, seed));
        var result = Vector256.Create(70.0) * (n0 + n1 + n2);
        return Unsafe.As<Vector256<double>, Vector<double>>(ref result);
    }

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

    private static Vector256<ulong> HashVector256(Vector256<long> x, Vector256<long> y, Vector256<long> z, int seed)
    {
        var h = Vector256.Create(((ulong)(uint)seed << 32) | 0x9e3779b9u);
        h = MixVector256(h ^ MultiplyLow64(Vector256.AsUInt64(x), Vector256.Create(0x9e3779b97f4a7c15UL)));
        h = MixVector256(h ^ MultiplyLow64(Vector256.AsUInt64(y), Vector256.Create(0xc2b2ae3d27d4eb4fUL)));
        h = MixVector256(h ^ MultiplyLow64(Vector256.AsUInt64(z), Vector256.Create(0x165667b19e3779f9UL)));
        return h ^ Vector256.ShiftRightLogical(h, 32);
    }

    private static Vector256<ulong> MixVector256(Vector256<ulong> value)
    {
        value ^= Vector256.ShiftRightLogical(value, 30);
        value = MultiplyLow64(value, Vector256.Create(0xbf58476d1ce4e5b9UL));
        value ^= Vector256.ShiftRightLogical(value, 27);
        value = MultiplyLow64(value, Vector256.Create(0x94d049bb133111ebUL));
        return value ^ Vector256.ShiftRightLogical(value, 31);
    }

    private static unsafe Vector256<double> Corner2Vector256(Vector256<double> x, Vector256<double> y,
        Vector256<ulong> hash)
    {
        var t = Vector256.Create(0.5) - x * x - y * y;
        var active = Vector256.GreaterThan(t, Vector256<double>.Zero);
        var index64 = Vector256.AsInt64(hash & Vector256.Create(15UL));
        Vector256<double> gradX;
        Vector256<double> gradY;
        fixed (double* gx = Grad2X, gy = Grad2Y)
        {
            gradX = Avx2.GatherVector256(gx, index64, 8);
            gradY = Avx2.GatherVector256(gy, index64, 8);
        }

        var t2 = t * t;
        var value = t2 * t2 * (gradX * x + gradY * y);
        return Vector256.ConditionalSelect(active, value, Vector256<double>.Zero);
    }

    private static Vector<double> Corner2Vector(Vector<double> x, Vector<double> y, Vector<ulong> hash)
    {
        var t = new Vector<double>(0.5) - x * x - y * y;
        var count = Vector<double>.Count;
        Span<double> xLanes = stackalloc double[count];
        Span<double> yLanes = stackalloc double[count];
        Span<double> tLanes = stackalloc double[count];
        Span<ulong> hashLanes = stackalloc ulong[count];
        x.CopyTo(xLanes);
        y.CopyTo(yLanes);
        t.CopyTo(tLanes);
        hash.CopyTo(hashLanes);
        Span<double> result = stackalloc double[count];
        for (var lane = 0; lane < count; lane++)
        {
            var tv = tLanes[lane];
            if (tv <= 0)
            {
                result[lane] = 0;
                continue;
            }

            var index = (int)(hashLanes[lane] & 15u);
            var t2 = tv * tv;
            result[lane] = t2 * t2 * (Grad2X[index] * xLanes[lane] + Grad2Y[index] * yLanes[lane]);
        }

        return new Vector<double>(result);
    }

    private static Vector<double> Corner3Vector(Vector<double> x, Vector<double> y, Vector<double> z,
        Vector<ulong> hash)
    {
        var t = new Vector<double>(0.6) - x * x - y * y - z * z;
        var count = Vector<double>.Count;
        Span<double> xLanes = stackalloc double[count];
        Span<double> yLanes = stackalloc double[count];
        Span<double> zLanes = stackalloc double[count];
        Span<double> tLanes = stackalloc double[count];
        Span<ulong> hashLanes = stackalloc ulong[count];
        x.CopyTo(xLanes);
        y.CopyTo(yLanes);
        z.CopyTo(zLanes);
        t.CopyTo(tLanes);
        hash.CopyTo(hashLanes);
        Span<double> result = stackalloc double[count];
        for (var lane = 0; lane < count; lane++)
        {
            var tv = tLanes[lane];
            if (tv <= 0)
            {
                result[lane] = 0;
                continue;
            }

            var index = (int)(hashLanes[lane] & 15u);
            var t2 = tv * tv;
            result[lane] = t2 * t2 * (Grad3X[index] * xLanes[lane] + Grad3Y[index] * yLanes[lane] +
                                      Grad3Z[index] * zLanes[lane]);
        }

        return new Vector<double>(result);
    }

    private static Vector<ulong> HashVector(Vector<long> x, Vector<long> y, Vector<long> z, int seed)
    {
        var h = new Vector<ulong>(((ulong)(uint)seed << 32) | 0x9e3779b9u);
        h = MixVector(h ^ (Vector.AsVectorUInt64(x) * new Vector<ulong>(0x9e3779b97f4a7c15UL)));
        h = MixVector(h ^ (Vector.AsVectorUInt64(y) * new Vector<ulong>(0xc2b2ae3d27d4eb4fUL)));
        h = MixVector(h ^ (Vector.AsVectorUInt64(z) * new Vector<ulong>(0x165667b19e3779f9UL)));
        return h ^ Vector.ShiftRightLogical(h, 32);
    }

    private static Vector<ulong> MixVector(Vector<ulong> value)
    {
        value ^= Vector.ShiftRightLogical(value, 30);
        value *= new Vector<ulong>(0xbf58476d1ce4e5b9UL);
        value ^= Vector.ShiftRightLogical(value, 27);
        value *= new Vector<ulong>(0x94d049bb133111ebUL);
        return value ^ Vector.ShiftRightLogical(value, 31);
    }

    /// <summary>二维分形噪声（SIMD 多采样点批量版本）。</summary>
    public static Vector<double> Fbm2(Vector<double> x, Vector<double> y, int seed, int octaves, double lacunarity,
        double gain)
    {
        var sum = Vector<double>.Zero;
        var amplitude = 1.0;
        var normalization = 0.0;
        for (var i = 0; i < octaves; i++)
        {
            sum += Simplex2(x, y, seed + i * 1013) * new Vector<double>(amplitude);
            normalization += amplitude;
            var rx = x * new Vector<double>(OctaveCos2) - y * new Vector<double>(OctaveSin2);
            var ry = x * new Vector<double>(OctaveSin2) + y * new Vector<double>(OctaveCos2);
            x = rx * new Vector<double>(lacunarity);
            y = ry * new Vector<double>(lacunarity);
            amplitude *= gain;
        }

        return sum / new Vector<double>(normalization);
    }

    /// <summary>三维分形噪声（SIMD 多采样点批量版本）。</summary>
    public static Vector<double> Fbm3(Vector<double> x, Vector<double> y, Vector<double> z, int seed, int octaves)
    {
        var sum = Vector<double>.Zero;
        var amplitude = 1.0;
        var normalization = 0.0;
        for (var i = 0; i < octaves; i++)
        {
            sum += Simplex3(x, y, z, seed + i * 1597) * new Vector<double>(amplitude);
            normalization += amplitude;
            var rx = x * new Vector<double>(OctaveCos3A) - y * new Vector<double>(OctaveSin3A);
            var ry = x * new Vector<double>(OctaveSin3A) + y * new Vector<double>(OctaveCos3A);
            var ry2 = ry * new Vector<double>(OctaveCos3B) - z * new Vector<double>(OctaveSin3B);
            var rz2 = ry * new Vector<double>(OctaveSin3B) + z * new Vector<double>(OctaveCos3B);
            x = rx * new Vector<double>(2.03);
            y = ry2 * new Vector<double>(2.03);
            z = rz2 * new Vector<double>(2.03);
            amplitude *= 0.5;
        }

        return sum / new Vector<double>(normalization);
    }

    /// <summary>二维山脊噪声（SIMD 多采样点批量版本）。</summary>
    public static Vector<double> Ridged2(Vector<double> x, Vector<double> y, int seed, int octaves)
    {
        var sum = Vector<double>.Zero;
        var amplitude = 1.0;
        var normalization = 0.0;
        for (var i = 0; i < octaves; i++)
        {
            var ridge = new Vector<double>(1) - Vector.Abs(Simplex2(x, y, seed + i * 877));
            sum += ridge * ridge * new Vector<double>(amplitude);
            normalization += amplitude;
            var rx = x * new Vector<double>(OctaveCos2) - y * new Vector<double>(OctaveSin2);
            var ry = x * new Vector<double>(OctaveSin2) + y * new Vector<double>(OctaveCos2);
            x = rx * new Vector<double>(2.07);
            y = ry * new Vector<double>(2.07);
            amplitude *= 0.52;
        }

        return sum / new Vector<double>(normalization);
    }

    private static void ValidateBatch(ReadOnlySpan<double> x, ReadOnlySpan<double> y, Span<double> result)
    {
        if (x.Length != y.Length || x.Length != result.Length)
            throw new ArgumentException("Batch noise inputs and result must have the same length.");
    }

    /// <summary>批量二维 Simplex 噪声：result[i] = Simplex2(x[i], y[i], seed)。</summary>
    public static void Simplex2Batch(ReadOnlySpan<double> x, ReadOnlySpan<double> y, int seed, Span<double> result)
    {
        ValidateBatch(x, y, result);
        var width = Vector<double>.Count;
        var i = 0;
        for (; i + width <= result.Length; i += width)
            Simplex2(new Vector<double>(x.Slice(i, width)), new Vector<double>(y.Slice(i, width)), seed)
                .CopyTo(result.Slice(i, width));
        for (; i < result.Length; i++) result[i] = Simplex2(x[i], y[i], seed);
    }

    /// <summary>批量三维 Simplex 噪声：result[i] = Simplex3(x[i], y[i], z[i], seed)。</summary>
    public static void Simplex3Batch(ReadOnlySpan<double> x, ReadOnlySpan<double> y, ReadOnlySpan<double> z, int seed,
        Span<double> result)
    {
        if (x.Length != y.Length || x.Length != z.Length || x.Length != result.Length)
            throw new ArgumentException("Batch noise inputs and result must have the same length.");
        var width = Vector<double>.Count;
        var i = 0;
        for (; i + width <= result.Length; i += width)
            Simplex3(new Vector<double>(x.Slice(i, width)), new Vector<double>(y.Slice(i, width)),
                    new Vector<double>(z.Slice(i, width)), seed)
                .CopyTo(result.Slice(i, width));
        for (; i < result.Length; i++) result[i] = Simplex3(x[i], y[i], z[i], seed);
    }

    /// <summary>批量二维分形噪声：result[i] = Fbm2(x[i], y[i], seed, octaves, lacunarity, gain)。</summary>
    public static void Fbm2Batch(ReadOnlySpan<double> x, ReadOnlySpan<double> y, int seed, int octaves,
        double lacunarity, double gain, Span<double> result)
    {
        ValidateBatch(x, y, result);
        var width = Vector<double>.Count;
        var i = 0;
        for (; i + width <= result.Length; i += width)
            Fbm2(new Vector<double>(x.Slice(i, width)), new Vector<double>(y.Slice(i, width)), seed, octaves,
                    lacunarity, gain)
                .CopyTo(result.Slice(i, width));
        for (; i < result.Length; i++) result[i] = Fbm2(x[i], y[i], seed, octaves, lacunarity, gain);
    }

    /// <summary>批量三维分形噪声：result[i] = Fbm3(x[i], y[i], z[i], seed, octaves)。</summary>
    public static void Fbm3Batch(ReadOnlySpan<double> x, ReadOnlySpan<double> y, ReadOnlySpan<double> z, int seed,
        int octaves, Span<double> result)
    {
        if (x.Length != y.Length || x.Length != z.Length || x.Length != result.Length)
            throw new ArgumentException("Batch noise inputs and result must have the same length.");
        var width = Vector<double>.Count;
        var i = 0;
        for (; i + width <= result.Length; i += width)
            Fbm3(new Vector<double>(x.Slice(i, width)), new Vector<double>(y.Slice(i, width)),
                    new Vector<double>(z.Slice(i, width)), seed, octaves)
                .CopyTo(result.Slice(i, width));
        for (; i < result.Length; i++) result[i] = Fbm3(x[i], y[i], z[i], seed, octaves);
    }

    /// <summary>批量二维山脊噪声：result[i] = Ridged2(x[i], y[i], seed, octaves)。</summary>
    public static void Ridged2Batch(ReadOnlySpan<double> x, ReadOnlySpan<double> y, int seed, int octaves,
        Span<double> result)
    {
        ValidateBatch(x, y, result);
        var width = Vector<double>.Count;
        var i = 0;
        for (; i + width <= result.Length; i += width)
            Ridged2(new Vector<double>(x.Slice(i, width)), new Vector<double>(y.Slice(i, width)), seed, octaves)
                .CopyTo(result.Slice(i, width));
        for (; i < result.Length; i++) result[i] = Ridged2(x[i], y[i], seed, octaves);
    }

    public static double Fbm2(double x, double y, int seed, int octaves = 5, double lacunarity = 2, double gain = 0.5)
    {
        var sum = 0.0;
        var amplitude = 1.0;
        var normalization = 0.0;
        for (var i = 0; i < octaves; i++)
        {
            sum += Simplex2(x, y, seed + i * 1013) * amplitude;
            normalization += amplitude;
            // 每个倍频按固定角度旋转，消除各倍频轴向对齐造成的网格/棋盘伪影。
            var rx = x * OctaveCos2 - y * OctaveSin2;
            var ry = x * OctaveSin2 + y * OctaveCos2;
            x = rx * lacunarity;
            y = ry * lacunarity;
            amplitude *= gain;
        }
        return sum / normalization;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    public static double Fbm3(double x, double y, double z, int seed, int octaves = 4)
    {
        var sum = 0.0;
        var amplitude = 1.0;
        var normalization = 0.0;
        for (var i = 0; i < octaves; i++)
        {
            sum += Simplex3(x, y, z, seed + i * 1597) * amplitude;
            normalization += amplitude;
            // 三轴耦合旋转打破 3D 轴向层状对齐。
            var rx = x * OctaveCos3A - y * OctaveSin3A;
            var ry = x * OctaveSin3A + y * OctaveCos3A;
            var ry2 = ry * OctaveCos3B - z * OctaveSin3B;
            var rz2 = ry * OctaveSin3B + z * OctaveCos3B;
            x = rx * 2.03;
            y = ry2 * 2.03;
            z = rz2 * 2.03;
            amplitude *= 0.5;
        }
        return sum / normalization;
    }

    public static double Ridged2(double x, double y, int seed, int octaves = 5)
    {
        var sum = 0.0;
        var amplitude = 1.0;
        var normalization = 0.0;
        for (var i = 0; i < octaves; i++)
        {
            var ridge = 1 - Math.Abs(Simplex2(x, y, seed + i * 877));
            sum += ridge * ridge * amplitude;
            normalization += amplitude;
            var rx = x * OctaveCos2 - y * OctaveSin2;
            var ry = x * OctaveSin2 + y * OctaveCos2;
            x = rx * 2.07;
            y = ry * 2.07;
            amplitude *= 0.52;
        }
        return sum / normalization;
    }

    /// <summary>二维分形噪声及其对 (x, y) 的解析梯度；值部分与标量 <see cref="Fbm2(double,double,int,int,double,double)"/> 逐位一致。</summary>
    public static double Fbm2WithGradient(double x, double y, int seed, out double gradX, out double gradY,
        int octaves = 5, double lacunarity = 2, double gain = 0.5)
    {
        var sum = 0.0;
        var amplitude = 1.0;
        var normalization = 0.0;
        double totalX = 0, totalY = 0;
        // 当前倍频坐标对原始坐标的雅可比矩阵 J = [[ja, jb], [jc, jd]]。
        double ja = 1, jb = 0, jc = 0, jd = 1;
        for (var i = 0; i < octaves; i++)
        {
            var value = Simplex2WithGradient(x, y, seed + i * 1013, out var lx, out var ly);
            sum += value * amplitude;
            normalization += amplitude;
            totalX += amplitude * (ja * lx + jc * ly);
            totalY += amplitude * (jb * lx + jd * ly);
            var rx = x * OctaveCos2 - y * OctaveSin2;
            var ry = x * OctaveSin2 + y * OctaveCos2;
            var na = (OctaveCos2 * ja - OctaveSin2 * jc) * lacunarity;
            var nb = (OctaveCos2 * jb - OctaveSin2 * jd) * lacunarity;
            var nc = (OctaveSin2 * ja + OctaveCos2 * jc) * lacunarity;
            var nd = (OctaveSin2 * jb + OctaveCos2 * jd) * lacunarity;
            ja = na; jb = nb; jc = nc; jd = nd;
            x = rx * lacunarity;
            y = ry * lacunarity;
            amplitude *= gain;
        }
        gradX = totalX / normalization;
        gradY = totalY / normalization;
        return sum / normalization;
    }

    /// <summary>二维脊状噪声及其对 (x, y) 的解析梯度；值部分与标量 <see cref="Ridged2(double,double,int,int)"/> 逐位一致。</summary>
    public static double Ridged2WithGradient(double x, double y, int seed, out double gradX, out double gradY,
        int octaves = 5)
    {
        var sum = 0.0;
        var amplitude = 1.0;
        var normalization = 0.0;
        double totalX = 0, totalY = 0;
        double ja = 1, jb = 0, jc = 0, jd = 1;
        for (var i = 0; i < octaves; i++)
        {
            var value = Simplex2WithGradient(x, y, seed + i * 877, out var lx, out var ly);
            var ridge = 1 - Math.Abs(value);
            sum += ridge * ridge * amplitude;
            normalization += amplitude;
            var slope = value > 0 ? -2 * ridge : value < 0 ? 2 * ridge : 0;
            totalX += amplitude * slope * (ja * lx + jc * ly);
            totalY += amplitude * slope * (jb * lx + jd * ly);
            var rx = x * OctaveCos2 - y * OctaveSin2;
            var ry = x * OctaveSin2 + y * OctaveCos2;
            var na = (OctaveCos2 * ja - OctaveSin2 * jc) * 2.07;
            var nb = (OctaveCos2 * jb - OctaveSin2 * jd) * 2.07;
            var nc = (OctaveSin2 * ja + OctaveCos2 * jc) * 2.07;
            var nd = (OctaveSin2 * jb + OctaveCos2 * jd) * 2.07;
            ja = na; jb = nb; jc = nc; jd = nd;
            x = rx * 2.07;
            y = ry * 2.07;
            amplitude *= 0.52;
        }
        gradX = totalX / normalization;
        gradY = totalY / normalization;
        return sum / normalization;
    }

    public readonly record struct WorleySample(
        double F1,
        double F2,
        long CellX,
        long CellY,
        long SecondCellX,
        long SecondCellY,
        double NearestX,
        double NearestY,
        double SecondX,
        double SecondY);

    /// <summary>
    /// Worley（细胞）噪声，返回最近与次近特征点信息。按项目约定，仅板块构造系统允许调用本方法。
    /// </summary>
    public static WorleySample Worley2(double x, double y, int seed)
    {
        var x0 = (long)Math.Floor(x);
        var y0 = (long)Math.Floor(y);
        var f1 = double.MaxValue;
        var f2 = double.MaxValue;
        long c1x = x0, c1y = y0, c2x = x0, c2y = y0;
        double p1x = 0, p1y = 0, p2x = 0, p2y = 0;
        for (long dy = -1; dy <= 1; dy++)
        for (long dx = -1; dx <= 1; dx++)
        {
            var gx = x0 + dx;
            var gy = y0 + dy;
            // 特征点在单元格内随机抖动（0.08..0.92），避免退化为规则网格。
            var px = gx + 0.08 + Hash01(gx, gy, 1, seed) * 0.84;
            var py = gy + 0.08 + Hash01(gx, gy, 2, seed) * 0.84;
            var ddx = px - x;
            var ddy = py - y;
            var distanceSquared = ddx * ddx + ddy * ddy;
            if (distanceSquared < f1)
            {
                f2 = f1;
                c2x = c1x;
                c2y = c1y;
                p2x = p1x;
                p2y = p1y;
                f1 = distanceSquared;
                c1x = gx;
                c1y = gy;
                p1x = px;
                p1y = py;
            }
            else if (distanceSquared < f2)
            {
                f2 = distanceSquared;
                c2x = gx;
                c2y = gy;
                p2x = px;
                p2y = py;
            }
        }

        return new WorleySample(Math.Sqrt(f1), Math.Sqrt(f2), c1x, c1y, c2x, c2y, p1x, p1y, p2x, p2y);
    }

    public static double Hash01(long x, long y, long z, int seed)
    {
        var hash = Hash(x, y, z, seed);
        return (hash & 0x00ffffff) / 16777216.0;
    }

    public static uint Hash(long x, long y, int seed) => Hash(x, y, 0, seed);

    public static uint Hash(long x, long y, long z, int seed)
    {
        unchecked
        {
            var h = ((ulong)(uint)seed << 32) | 0x9e3779b9u;
            h = Mix(h ^ ((ulong)x * 0x9e3779b97f4a7c15UL));
            h = Mix(h ^ ((ulong)y * 0xc2b2ae3d27d4eb4fUL));
            h = Mix(h ^ ((ulong)z * 0x165667b19e3779f9UL));
            return (uint)(h ^ (h >> 32));
        }
    }

    private static ulong Mix(ulong value)
    {
        unchecked
        {
            value ^= value >> 30;
            value *= 0xbf58476d1ce4e5b9UL;
            value ^= value >> 27;
            value *= 0x94d049bb133111ebUL;
            return value ^ (value >> 31);
        }
    }

    public static double Lerp(double a, double b, double t) => a + (b - a) * t;
    public static double Clamp01(double value) => Math.Clamp(value, 0, 1);
    public static double SmoothStep(double min, double max, double value) =>
        min == max ? (value < min ? 0 : 1) : SmoothStep(Clamp01((value - min) / (max - min)));

    private static double SmoothStep(double t) => t * t * (3 - 2 * t);
}
