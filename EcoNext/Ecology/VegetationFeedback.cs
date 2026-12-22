namespace EcoNext.Ecology;

/// <summary>
/// 单个生态单元由植被组成聚合得到的气候与地表过程反馈量。
/// 反照率、蒸腾、截留、粗糙度与根系黏聚力按覆盖度/LAI 加权；凋落物、可燃物与成土输入来自模拟状态。
/// </summary>
/// <param name="Coverage">总覆盖度（0..1）。</param>
/// <param name="LeafAreaIndex">叶面积指数（m²/m²）。</param>
/// <param name="Albedo">冠层反照率（0..1）。</param>
/// <param name="TranspirationMillimetersPerYear">当前冠层潜在蒸腾（mm/yr）。</param>
/// <param name="InterceptionFraction">降水截留比例（0..1）。</param>
/// <param name="SurfaceRoughnessMeters">地表空气动力学粗糙度（m）。</param>
/// <param name="RootCohesionKilopascals">根系附加黏聚力（kPa）。</param>
/// <param name="LitterKgPerSquareMeter">地表凋落物存量（kg/m²）。</param>
/// <param name="FuelLoadKgPerSquareMeter">可燃物载量（地上生物量 + 凋落物，kg/m²）。</param>
/// <param name="LitterfallKgPerSquareMeterPerYear">凋落物年输入（kg/m²/yr）。</param>
/// <param name="OrganicMatterInputKgPerSquareMeterPerYear">凋落物分解形成的有机质年输入（kg/m²/yr）。</param>
public readonly record struct VegetationFeedback(
    double Coverage,
    double LeafAreaIndex,
    double Albedo,
    double TranspirationMillimetersPerYear,
    double InterceptionFraction,
    double SurfaceRoughnessMeters,
    double RootCohesionKilopascals,
    double LitterKgPerSquareMeter,
    double FuelLoadKgPerSquareMeter,
    double LitterfallKgPerSquareMeterPerYear,
    double OrganicMatterInputKgPerSquareMeterPerYear)
{
    /// <summary>无植被（裸地）反馈量，全部为零。</summary>
    public static VegetationFeedback Empty { get; } = new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
}
