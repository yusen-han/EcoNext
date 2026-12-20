using System.Globalization;

namespace EcoNext.Ecology;

/// <summary>参与生态位模拟的环境因子（用于配置权重）。</summary>
public enum EcologyFactor
{
    /// <summary>近地表年均温。</summary>
    Temperature,
    /// <summary>生长度日。</summary>
    GrowingDegreeDays,
    /// <summary>极端最低温。</summary>
    MinimumTemperature,
    /// <summary>年降水量。</summary>
    Precipitation,
    /// <summary>土壤含水量（动态竞争）。</summary>
    SoilMoisture,
    /// <summary>地下水埋深。</summary>
    WaterTableDepth,
    /// <summary>光照（动态冠层遮阴）。</summary>
    Light,
    /// <summary>土壤厚度。</summary>
    SoilDepth,
    /// <summary>土壤质地（黏粒占比）。</summary>
    SoilTexture,
    /// <summary>全氮（动态竞争）。</summary>
    Nitrogen,
    /// <summary>有效磷（动态竞争）。</summary>
    Phosphorus,
    /// <summary>有效钾（动态竞争）。</summary>
    Potassium,
    /// <summary>土壤 pH。</summary>
    SoilPh,
    /// <summary>土壤盐分。</summary>
    Salinity,
    /// <summary>坡度。</summary>
    Slope,
    /// <summary>地表稳定性。</summary>
    SurfaceStability,
    /// <summary>风暴露度。</summary>
    WindExposure
}

/// <summary>潜在适应度综合方式。</summary>
public enum PotentialFitnessMode
{
    /// <summary>限制因子最小律：取全部因子适应度的最小值。</summary>
    MinimumLaw,
    /// <summary>加权几何平均：exp(Σ wᵢ·ln(fᵢ) / Σ wᵢ)。</summary>
    WeightedGeometricMean
}

/// <summary>生态位模拟配置：生态时间、时间步、冠层光衰减、适应度综合方式、因子权重、竞争与干扰强度。</summary>
public sealed class EcologySettings
{
    /// <summary>模拟的生态时间总长度（年）。</summary>
    public double EcologicalYears { get; init; } = 600;
    /// <summary>演替时间步（年）。</summary>
    public double TimeStepYears { get; init; } = 10;
    /// <summary>冠层消光系数（Beer–Lambert，m²/m²）。</summary>
    public double LightExtinctionCoefficient { get; init; } = 0.45;
    /// <summary>潜在适应度综合方式。</summary>
    public PotentialFitnessMode Aggregation { get; init; } = PotentialFitnessMode.WeightedGeometricMean;
    /// <summary>各环境因子权重（未列出默认 1）。</summary>
    public IReadOnlyDictionary<EcologyFactor, double>? FactorWeights { get; init; }
    /// <summary>根系水分/养分竞争强度。</summary>
    public double CompetitionStrength { get; init; } = 0.35;
    /// <summary>干扰强度倍率（坡面失稳、风倒、洪水、冰川与火灾）。</summary>
    public double DisturbanceIntensity { get; init; } = 1;
    /// <summary>背景种子雨（相对满覆盖繁殖力，1/yr），保证无植被裸地可被定殖。</summary>
    public double BackgroundSeedRainPerYear { get; init; } = 0.002;
    /// <summary>种子萌发定殖系数（相对成熟生物量）。</summary>
    public double SeedEstablishmentRate { get; init; } = 0.05;
    /// <summary>生物量碳占比。</summary>
    public double CarbonFraction { get; init; } = 0.47;

    internal double Weight(EcologyFactor factor) =>
        FactorWeights is not null && FactorWeights.TryGetValue(factor, out var weight) ? weight : 1;

    internal void Validate()
    {
        if (!(EcologicalYears > 0) || !double.IsFinite(EcologicalYears) || EcologicalYears > 1_000_000)
            throw new ArgumentOutOfRangeException(nameof(EcologicalYears));
        if (!(TimeStepYears > 0) || !double.IsFinite(TimeStepYears))
            throw new ArgumentOutOfRangeException(nameof(TimeStepYears));
        if (!double.IsFinite(LightExtinctionCoefficient) || LightExtinctionCoefficient < 0 || LightExtinctionCoefficient > 5)
            throw new ArgumentOutOfRangeException(nameof(LightExtinctionCoefficient));
        if (!double.IsFinite(CompetitionStrength) || CompetitionStrength < 0 || CompetitionStrength > 20)
            throw new ArgumentOutOfRangeException(nameof(CompetitionStrength));
        if (!double.IsFinite(DisturbanceIntensity) || DisturbanceIntensity < 0 || DisturbanceIntensity > 100)
            throw new ArgumentOutOfRangeException(nameof(DisturbanceIntensity));
        if (!double.IsFinite(BackgroundSeedRainPerYear) || BackgroundSeedRainPerYear < 0)
            throw new ArgumentOutOfRangeException(nameof(BackgroundSeedRainPerYear));
        if (!double.IsFinite(SeedEstablishmentRate) || SeedEstablishmentRate < 0)
            throw new ArgumentOutOfRangeException(nameof(SeedEstablishmentRate));
        if (!double.IsFinite(CarbonFraction) || CarbonFraction < 0 || CarbonFraction > 1)
            throw new ArgumentOutOfRangeException(nameof(CarbonFraction));
        if (FactorWeights is not null)
        {
            foreach (var pair in FactorWeights)
                if (!double.IsFinite(pair.Value) || pair.Value < 0)
                    throw new ArgumentOutOfRangeException(nameof(FactorWeights));
        }
    }

    internal string Fingerprint()
    {
        var parts = new List<string>
        {
            EcologicalYears.ToString("R", CultureInfo.InvariantCulture),
            TimeStepYears.ToString("R", CultureInfo.InvariantCulture),
            LightExtinctionCoefficient.ToString("R", CultureInfo.InvariantCulture),
            Aggregation.ToString(),
            CompetitionStrength.ToString("R", CultureInfo.InvariantCulture),
            DisturbanceIntensity.ToString("R", CultureInfo.InvariantCulture),
            BackgroundSeedRainPerYear.ToString("R", CultureInfo.InvariantCulture),
            SeedEstablishmentRate.ToString("R", CultureInfo.InvariantCulture),
            CarbonFraction.ToString("R", CultureInfo.InvariantCulture)
        };
        if (FactorWeights is not null)
        {
            foreach (var factor in Enum.GetValues<EcologyFactor>())
                parts.Add($"{factor}:{Weight(factor).ToString("R", CultureInfo.InvariantCulture)}");
        }

        return string.Join("|", parts);
    }
}
