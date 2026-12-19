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

    /// <summary>三维 Simplex 噪声，输出约 [-1, 1]。</summary>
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

    private static double Corner3(double x, double y, double z, uint hash)
    {
        var t = 0.6 - x * x - y * y - z * z;
        if (t <= 0) return 0;
        var index = (int)(hash & 15u);
        t *= t;
        return t * t * (Grad3X[index] * x + Grad3Y[index] * y + Grad3Z[index] * z);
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
