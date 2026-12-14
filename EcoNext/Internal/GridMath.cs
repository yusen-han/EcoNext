namespace EcoNext;

internal static class GridMath
{
    public static long FloorDiv(long value, int divisor)
    {
        var quotient = value / divisor;
        var remainder = value % divisor;
        return remainder < 0 ? quotient - 1 : quotient;
    }

    public static int FloorMod(long value, int divisor)
    {
        var remainder = value % divisor;
        return (int)(remainder < 0 ? remainder + divisor : remainder);
    }

    public static RegionCoordinate GetRegionCoordinate(long globalX, long globalY, int regionSize) =>
        new(checked((int)FloorDiv(globalX, regionSize)), checked((int)FloorDiv(globalY, regionSize)));
}
