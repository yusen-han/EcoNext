namespace EcoNext;

internal static class Noise
{
    public static double Perlin2(double x, double y, int seed)
    {
        var seedOffset = Mix((ulong)(uint)seed);
        x += (seedOffset & 0xffff) / 65536.0 * 512;
        y += ((seedOffset >> 16) & 0xffff) / 65536.0 * 512;
        var x0 = (int)Math.Floor(x);
        var y0 = (int)Math.Floor(y);
        var tx = x - x0;
        var ty = y - y0;
        var u = Fade(tx);
        var v = Fade(ty);
        var n00 = Gradient2(Hash(x0, y0, seed), tx, ty);
        var n10 = Gradient2(Hash(x0 + 1, y0, seed), tx - 1, ty);
        var n01 = Gradient2(Hash(x0, y0 + 1, seed), tx, ty - 1);
        var n11 = Gradient2(Hash(x0 + 1, y0 + 1, seed), tx - 1, ty - 1);
        return Lerp(Lerp(n00, n10, u), Lerp(n01, n11, u), v) * 1.4142135623730951;
    }

    public static double Perlin3(double x, double y, double z, int seed)
    {
        var seedOffset = Mix((ulong)(uint)seed);
        x += (seedOffset & 0x3ff) / 1024.0 * 256;
        y += ((seedOffset >> 10) & 0x3ff) / 1024.0 * 256;
        z += ((seedOffset >> 20) & 0x3ff) / 1024.0 * 256;
        var x0 = (int)Math.Floor(x);
        var y0 = (int)Math.Floor(y);
        var z0 = (int)Math.Floor(z);
        var tx = x - x0;
        var ty = y - y0;
        var tz = z - z0;
        var u = Fade(tx);
        var v = Fade(ty);
        var w = Fade(tz);
        var n000 = Gradient3(Hash(x0, y0, z0, seed), tx, ty, tz);
        var n100 = Gradient3(Hash(x0 + 1, y0, z0, seed), tx - 1, ty, tz);
        var n010 = Gradient3(Hash(x0, y0 + 1, z0, seed), tx, ty - 1, tz);
        var n110 = Gradient3(Hash(x0 + 1, y0 + 1, z0, seed), tx - 1, ty - 1, tz);
        var n001 = Gradient3(Hash(x0, y0, z0 + 1, seed), tx, ty, tz - 1);
        var n101 = Gradient3(Hash(x0 + 1, y0, z0 + 1, seed), tx - 1, ty, tz - 1);
        var n011 = Gradient3(Hash(x0, y0 + 1, z0 + 1, seed), tx, ty - 1, tz - 1);
        var n111 = Gradient3(Hash(x0 + 1, y0 + 1, z0 + 1, seed), tx - 1, ty - 1, tz - 1);
        var x00 = Lerp(n000, n100, u);
        var x10 = Lerp(n010, n110, u);
        var x01 = Lerp(n001, n101, u);
        var x11 = Lerp(n011, n111, u);
        return Lerp(Lerp(x00, x10, v), Lerp(x01, x11, v), w) * 1.1547005383792515;
    }

    public static double Fbm2(double x, double y, int seed, int octaves = 5, double lacunarity = 2, double gain = 0.5)
    {
        var sum = 0.0;
        var amplitude = 1.0;
        var normalization = 0.0;
        for (var i = 0; i < octaves; i++)
        {
            sum += Perlin2(x, y, seed + i * 1013) * amplitude;
            normalization += amplitude;
            x *= lacunarity;
            y *= lacunarity;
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
            sum += Perlin3(x, y, z, seed + i * 1597) * amplitude;
            normalization += amplitude;
            x *= 2.03;
            y *= 2.03;
            z *= 2.03;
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
            var ridge = 1 - Math.Abs(Perlin2(x, y, seed + i * 877));
            sum += ridge * ridge * amplitude;
            normalization += amplitude;
            x *= 2.07;
            y *= 2.07;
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

    private static double Gradient2(uint hash, double x, double y)
    {
        var angle = (hash & 0xffffu) * (Math.Tau / 65536.0);
        return Math.Cos(angle) * x + Math.Sin(angle) * y;
    }

    private static double Gradient3(uint hash, double x, double y, double z)
    {
        var h = hash & 15;
        var u = h < 8 ? x : y;
        var v = h < 4 ? y : h is 12 or 14 ? x : z;
        return ((h & 1) == 0 ? u : -u) + ((h & 2) == 0 ? v : -v);
    }

    private static double Fade(double t) => t * t * t * (t * (t * 6 - 15) + 10);
    public static double Lerp(double a, double b, double t) => a + (b - a) * t;
    public static double Clamp01(double value) => Math.Clamp(value, 0, 1);
    public static double SmoothStep(double min, double max, double value) =>
        min == max ? (value < min ? 0 : 1) : SmoothStep(Clamp01((value - min) / (max - min)));

    private static double SmoothStep(double t) => t * t * (3 - 2 * t);
}
