using System.Globalization;
using EcoNext.Environment;

namespace EcoNext.Ecology;

/// <summary>
/// 植被反馈耦合配置：裸地基准反照率、反照率与蒸腾的温度效应、土壤水消耗、冠层粗糙度对风的衰减、
/// 凋落物成土与根系固土对地表稳定性的增益。所有系数为可标定的连续量，不做群系判断。
/// </summary>
public sealed class VegetationFeedbackSettings
{
    /// <summary>裸地基准反照率（0..1）。</summary>
    public double BareGroundAlbedo { get; init; } = 0.22;
    /// <summary>反照率每偏离裸地基准 1.0 引起的近地表温度变化（°C）。</summary>
    public double AlbedoTemperatureSensitivityCelsius { get; init; } = 10;
    /// <summary>每毫米年蒸腾引起的近地表降温（°C）。</summary>
    public double TranspirationCoolingCelsiusPerMillimeter { get; init; } = 0.0006;
    /// <summary>蒸腾与截留耗水换算为土壤体积含水量的比例系数。</summary>
    public double SoilWaterConsumptionScale { get; init; } = 0.5;
    /// <summary>冠层粗糙度对风速的最大衰减比例（0..1）。</summary>
    public double CanopyWindAttenuation { get; init; } = 0.35;
    /// <summary>粗糙度达到该值时风衰减为最大值的一半（m）。</summary>
    public double RoughnessHalfAttenuationMeters { get; init; } = 1;
    /// <summary>凋落物存量中腐殖化为土壤有机质的比例（0..1）。</summary>
    public double LitterHumificationFraction { get; init; } = 0.05;
    /// <summary>每千帕根系黏聚力提高的地表稳定性（0..1）。</summary>
    public double RootCohesionStabilityPerKilopascal { get; init; } = 0.004;
    /// <summary>有机质年输入换算为土层增厚的比例系数。</summary>
    public double OrganicSoilDepthGain { get; init; } = 0.1;

    internal void Validate()
    {
        if (!double.IsFinite(BareGroundAlbedo) || BareGroundAlbedo < 0 || BareGroundAlbedo > 1)
            throw new ArgumentOutOfRangeException(nameof(BareGroundAlbedo));
        if (!double.IsFinite(AlbedoTemperatureSensitivityCelsius) || AlbedoTemperatureSensitivityCelsius < 0)
            throw new ArgumentOutOfRangeException(nameof(AlbedoTemperatureSensitivityCelsius));
        if (!double.IsFinite(TranspirationCoolingCelsiusPerMillimeter) || TranspirationCoolingCelsiusPerMillimeter < 0)
            throw new ArgumentOutOfRangeException(nameof(TranspirationCoolingCelsiusPerMillimeter));
        if (!double.IsFinite(SoilWaterConsumptionScale) || SoilWaterConsumptionScale < 0)
            throw new ArgumentOutOfRangeException(nameof(SoilWaterConsumptionScale));
        if (!double.IsFinite(CanopyWindAttenuation) || CanopyWindAttenuation < 0 || CanopyWindAttenuation > 1)
            throw new ArgumentOutOfRangeException(nameof(CanopyWindAttenuation));
        if (!double.IsFinite(RoughnessHalfAttenuationMeters) || RoughnessHalfAttenuationMeters <= 0)
            throw new ArgumentOutOfRangeException(nameof(RoughnessHalfAttenuationMeters));
        if (!double.IsFinite(LitterHumificationFraction) || LitterHumificationFraction < 0 || LitterHumificationFraction > 1)
            throw new ArgumentOutOfRangeException(nameof(LitterHumificationFraction));
        if (!double.IsFinite(RootCohesionStabilityPerKilopascal) || RootCohesionStabilityPerKilopascal < 0)
            throw new ArgumentOutOfRangeException(nameof(RootCohesionStabilityPerKilopascal));
        if (!double.IsFinite(OrganicSoilDepthGain) || OrganicSoilDepthGain < 0)
            throw new ArgumentOutOfRangeException(nameof(OrganicSoilDepthGain));
    }

    internal string Fingerprint() => string.Join("|",
        BareGroundAlbedo.ToString("R", CultureInfo.InvariantCulture),
        AlbedoTemperatureSensitivityCelsius.ToString("R", CultureInfo.InvariantCulture),
        TranspirationCoolingCelsiusPerMillimeter.ToString("R", CultureInfo.InvariantCulture),
        SoilWaterConsumptionScale.ToString("R", CultureInfo.InvariantCulture),
        CanopyWindAttenuation.ToString("R", CultureInfo.InvariantCulture),
        RoughnessHalfAttenuationMeters.ToString("R", CultureInfo.InvariantCulture),
        LitterHumificationFraction.ToString("R", CultureInfo.InvariantCulture),
        RootCohesionStabilityPerKilopascal.ToString("R", CultureInfo.InvariantCulture),
        OrganicSoilDepthGain.ToString("R", CultureInfo.InvariantCulture));
}

/// <summary>
/// 把 <see cref="VegetationFeedback"/> 应用到环境采样：反照率与蒸腾改变近地表温度与生长度日，
/// 蒸腾/截留消耗土壤水，冠层粗糙度衰减风速与风暴露，凋落物与分解输入增加有机质、养分与土层厚度，
/// 根系黏聚力提高地表稳定性。所有调整连续且有界，不引入群系判断。
/// </summary>
public static class VegetationFeedbackCoupler
{
    /// <summary>按反馈配置调整环境采样并返回新采样；输入采样不被修改。</summary>
    public static EnvironmentSample Apply(in EnvironmentSample environment, in VegetationFeedback feedback,
        VegetationFeedbackSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (feedback.Coverage <= 0 && feedback.LitterKgPerSquareMeter <= 0) return environment;

        var cover = Math.Clamp(feedback.Coverage, 0, 1);
        var albedo = settings.BareGroundAlbedo + (feedback.Albedo - settings.BareGroundAlbedo) * cover;
        var temperature = environment.NearSurfaceTemperatureCelsius
                          - (albedo - settings.BareGroundAlbedo) * settings.AlbedoTemperatureSensitivityCelsius
                          - feedback.TranspirationMillimetersPerYear * settings.TranspirationCoolingCelsiusPerMillimeter;

        var organic = environment.OrganicMatterKgPerSquareMeter +
                      feedback.LitterKgPerSquareMeter * settings.LitterHumificationFraction;
        var bulkDensity = EnvironmentPhysics.BulkDensityKgPerCubicMeter(environment.ClayFraction, organic);
        var porosity = EnvironmentPhysics.Porosity(bulkDensity);
        var (wilting, field, saturation) = EnvironmentPhysics.WaterRetention(
            environment.ClayFraction, environment.SiltFraction, porosity);

        var interceptionLoss = feedback.InterceptionFraction * Math.Max(0, environment.PrecipitationMillimetersPerYear);
        var waterLoss = (feedback.TranspirationMillimetersPerYear + interceptionLoss) * 0.001;
        var rootZone = Math.Max(0.05, environment.SoilDepthMeters);
        var moisture = environment.SoilMoisture - waterLoss / rootZone * settings.SoilWaterConsumptionScale;
        moisture = Math.Clamp(moisture, wilting, saturation);

        var roughness = Math.Max(0, feedback.SurfaceRoughnessMeters);
        var windFactor = Math.Clamp(
            1 - settings.CanopyWindAttenuation * roughness / (roughness + settings.RoughnessHalfAttenuationMeters),
            0.05, 1);
        var wind = environment.WindSpeedMetersPerSecond * windFactor;
        var stability = Math.Clamp(
            environment.SurfaceStability + feedback.RootCohesionKilopascals * settings.RootCohesionStabilityPerKilopascal,
            0, 1);
        var soilDepth = environment.SoilDepthMeters +
                        feedback.OrganicMatterInputKgPerSquareMeterPerYear /
                        Math.Max(1, environment.BulkDensityKgPerCubicMeter) * settings.OrganicSoilDepthGain;

        return environment with
        {
            NearSurfaceTemperatureCelsius = temperature,
            GrowingDegreeDays = EnvironmentPhysics.GrowingDegreeDays(temperature),
            SoilMoisture = moisture,
            WiltingPoint = wilting,
            FieldCapacity = field,
            SaturationMoisture = saturation,
            BulkDensityKgPerCubicMeter = bulkDensity,
            OrganicMatterKgPerSquareMeter = organic,
            TotalNitrogenGramsPerKilogram = EnvironmentPhysics.TotalNitrogen(organic, temperature),
            CationExchangeCapacityCmolPerKilogram =
                EnvironmentPhysics.CationExchangeCapacity(environment.ClayFraction, organic),
            SoilDepthMeters = soilDepth,
            WindSpeedMetersPerSecond = wind,
            WindExposure = EnvironmentPhysics.WindExposure(wind, 0.5),
            SurfaceStability = stability
        };
    }
}
