namespace EcoNext;

/// <summary>
/// 地质时间参考：把 <see cref="WorldSettings.GeologicalTimeYears"/> 换算为过程迭代次数与单步年数。
/// 时间只影响推演次数与强度，不用于切换地貌类型或阶段。
/// </summary>
internal static class GeologicalTime
{
    public const double ReferenceYears = 1_000_000;

    public static double Scale(WorldSettings settings) =>
        Math.Clamp(settings.GeologicalTimeYears / ReferenceYears, 0.05, 100);

    public static int Iterations(WorldSettings settings, int baseIterations, int maxIterations)
    {
        var iterations = (int)Math.Round(baseIterations * Math.Sqrt(Scale(settings)));
        return Math.Clamp(iterations, 1, Math.Max(1, maxIterations));
    }

    public static double StepYears(WorldSettings settings, int iterations) =>
        settings.GeologicalTimeYears <= 0 ? 0 : settings.GeologicalTimeYears / Math.Max(1, iterations);
}
