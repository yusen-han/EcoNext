using System.Globalization;
using System.Text;

namespace EcoNext.Ecology;

/// <summary>
/// 物种对气候与地表过程的反馈性状：冠层反照率、潜在蒸腾、降水截留、地表粗糙度与根系固土强度。
/// 这些性状不参与植被自身的适应度与生长，只用于把植被组成聚合为对气候、土壤与侵蚀过程的反馈量。
/// </summary>
public sealed class SpeciesFeedbackTraits
{
    /// <summary>冠层/叶面反照率（0..1）。</summary>
    public double Albedo { get; init; } = 0.15;
    /// <summary>满冠层潜在蒸腾（mm/yr）。</summary>
    public double TranspirationMillimetersPerYear { get; init; } = 250;
    /// <summary>冠层对降水的截留比例（0..1）。</summary>
    public double InterceptionFraction { get; init; } = 0.12;
    /// <summary>地表空气动力学粗糙度长度（m）。</summary>
    public double SurfaceRoughnessMeters { get; init; } = 0.5;
    /// <summary>根系附加黏聚力（kPa），提高抗蚀阈值。</summary>
    public double RootCohesionKilopascals { get; init; } = 5;

    internal void Validate()
    {
        if (!double.IsFinite(Albedo) || Albedo < 0 || Albedo > 1)
            throw new ArgumentOutOfRangeException(nameof(Albedo));
        if (!double.IsFinite(TranspirationMillimetersPerYear) || TranspirationMillimetersPerYear < 0)
            throw new ArgumentOutOfRangeException(nameof(TranspirationMillimetersPerYear));
        if (!double.IsFinite(InterceptionFraction) || InterceptionFraction < 0 || InterceptionFraction > 1)
            throw new ArgumentOutOfRangeException(nameof(InterceptionFraction));
        if (!double.IsFinite(SurfaceRoughnessMeters) || SurfaceRoughnessMeters < 0 || SurfaceRoughnessMeters > 100)
            throw new ArgumentOutOfRangeException(nameof(SurfaceRoughnessMeters));
        if (!double.IsFinite(RootCohesionKilopascals) || RootCohesionKilopascals < 0)
            throw new ArgumentOutOfRangeException(nameof(RootCohesionKilopascals));
    }

    internal void AppendFingerprint(StringBuilder builder)
    {
        builder.Append(',').Append(Albedo.ToString("R", CultureInfo.InvariantCulture))
            .Append(',').Append(TranspirationMillimetersPerYear.ToString("R", CultureInfo.InvariantCulture))
            .Append(',').Append(InterceptionFraction.ToString("R", CultureInfo.InvariantCulture))
            .Append(',').Append(SurfaceRoughnessMeters.ToString("R", CultureInfo.InvariantCulture))
            .Append(',').Append(RootCohesionKilopascals.ToString("R", CultureInfo.InvariantCulture));
    }
}
