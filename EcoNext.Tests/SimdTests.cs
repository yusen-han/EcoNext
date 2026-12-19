using EcoNext.Processes;

namespace EcoNext.Tests;

[TestClass]
public sealed class SimdTests
{
    [TestMethod]
    public void BatchNoiseMatchesScalarBitwise()
    {
        const int count = 1003;
        var random = new Random(20261219);
        var xs = new double[count];
        var ys = new double[count];
        var zs = new double[count];
        for (var i = 0; i < count; i++)
        {
            xs[i] = (random.NextDouble() - 0.5) * 4000;
            ys[i] = (random.NextDouble() - 0.5) * 4000;
            zs[i] = (random.NextDouble() - 0.5) * 400;
        }

        var actual = new double[count];
        var expected = new double[count];
        TerrainNoise.Simplex2Batch(xs, ys, 17, actual);
        for (var i = 0; i < count; i++) expected[i] = TerrainNoise.Simplex2(xs[i], ys[i], 17);
        AssertBitwiseEqual(expected, actual, "Simplex2");

        TerrainNoise.Simplex3Batch(xs, ys, zs, 17, actual);
        for (var i = 0; i < count; i++) expected[i] = TerrainNoise.Simplex3(xs[i], ys[i], zs[i], 17);
        AssertBitwiseEqual(expected, actual, "Simplex3");

        TerrainNoise.Fbm2Batch(xs, ys, 17, 5, 2.0, 0.5, actual);
        for (var i = 0; i < count; i++) expected[i] = TerrainNoise.Fbm2(xs[i], ys[i], 17, 5, 2.0, 0.5);
        AssertBitwiseEqual(expected, actual, "Fbm2");

        TerrainNoise.Fbm3Batch(xs, ys, zs, 17, 3, actual);
        for (var i = 0; i < count; i++) expected[i] = TerrainNoise.Fbm3(xs[i], ys[i], zs[i], 17, 3);
        AssertBitwiseEqual(expected, actual, "Fbm3");

        TerrainNoise.Ridged2Batch(xs, ys, 17, 5, actual);
        for (var i = 0; i < count; i++) expected[i] = TerrainNoise.Ridged2(xs[i], ys[i], 17, 5);
        AssertBitwiseEqual(expected, actual, "Ridged2");
    }

    [TestMethod]
    public void BatchNoiseMatchesScalarForLargeCoordinatesAndShortTails()
    {
        // 大坐标触发 SIMD 路径的 int32 范围回退；长度 1..7 覆盖向量尾部标量路径。
        for (var length = 1; length <= 9; length++)
        {
            var xs = new double[length];
            var ys = new double[length];
            var zs = new double[length];
            for (var i = 0; i < length; i++)
            {
                xs[i] = 3.0e9 + i * 1.7;
                ys[i] = -3.0e9 - i * 2.3;
                zs[i] = 2.0e9 + i * 0.9;
            }

            var actual = new double[length];
            TerrainNoise.Simplex2Batch(xs, ys, 5, actual);
            for (var i = 0; i < length; i++)
                Assert.AreEqual(BitConverter.DoubleToInt64Bits(TerrainNoise.Simplex2(xs[i], ys[i], 5)),
                    BitConverter.DoubleToInt64Bits(actual[i]), $"Simplex2 length {length} index {i}");

            TerrainNoise.Simplex3Batch(xs, ys, zs, 5, actual);
            for (var i = 0; i < length; i++)
                Assert.AreEqual(BitConverter.DoubleToInt64Bits(TerrainNoise.Simplex3(xs[i], ys[i], zs[i], 5)),
                    BitConverter.DoubleToInt64Bits(actual[i]), $"Simplex3 length {length} index {i}");
        }
    }

    [TestMethod]
    public void BatchNormalDepthMatchesScalarWithinTolerance()
    {
        const int count = 4099;
        var random = new Random(9);
        var discharges = new double[count];
        var slopes = new double[count];
        for (var i = 0; i < count; i++)
        {
            discharges[i] = Math.Pow(10, random.NextDouble() * 8 - 2) * 1e-4;
            slopes[i] = Math.Pow(10, random.NextDouble() * 4 - 4);
        }

        discharges[0] = 0;
        discharges[1] = -3;
        slopes[2] = 0;
        slopes[3] = -1;
        discharges[4] = 1e-12;
        slopes[4] = 1e-8;
        var actual = new double[count];
        HydrologyPhysics.NormalDepthMetersBatch(discharges, 16, 0.035, slopes, 20, actual);
        for (var i = 0; i < count; i++)
        {
            var expected = HydrologyPhysics.NormalDepthMeters(discharges[i], 16, 0.035, slopes[i], 20);
            if (expected == 0)
            {
                Assert.AreEqual(0, actual[i], $"Invalid input {i} must produce zero.");
                continue;
            }

            var relative = Math.Abs(actual[i] - expected) / expected;
            Assert.IsTrue(relative < 1e-9, $"Depth mismatch at {i}: expected {expected}, actual {actual[i]}, relative {relative}.");
        }
    }

    [TestMethod]
    public void BatchNormalDepthHandlesDegenerateInputs()
    {
        var discharges = new[] { 1.0, 2.0, 3.0, 4.0, 5.0 };
        var slopes = new[] { 0.01, 0.02, 0.03, 0.04, 0.05 };
        var results = new double[5];
        HydrologyPhysics.NormalDepthMetersBatch(discharges, 0, 0.035, slopes, 20, results);
        CollectionAssert.AreEqual(new double[5], results);
        Assert.ThrowsExactly<ArgumentException>(() =>
            HydrologyPhysics.NormalDepthMetersBatch(discharges, 16, 0.035, slopes.AsSpan(0, 3), 20, results));
    }

    private static void AssertBitwiseEqual(double[] expected, double[] actual, string label)
    {
        Assert.AreEqual(expected.Length, actual.Length);
        for (var i = 0; i < expected.Length; i++)
            Assert.AreEqual(BitConverter.DoubleToInt64Bits(expected[i]), BitConverter.DoubleToInt64Bits(actual[i]),
                $"{label} mismatch at index {i}: scalar {expected[i]:R}, batch {actual[i]:R}");
    }
}
