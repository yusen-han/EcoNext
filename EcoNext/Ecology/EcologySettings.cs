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
    /// <summary>逐年起火概率（1/yr，按干旱与可燃物载量缩放；0 表示关闭火灾）。</summary>
    public double FireIgnitionProbabilityPerYear { get; init; }
    /// <summary>火线向相邻单元蔓延的基础概率（0..1）。</summary>
    public double FireSpreadProbability { get; init; } = 0.3;
    /// <summary>火灾强度（0..1）：被烧单元中不耐火生物量的最大损失比例。</summary>
    public double FireSeverity { get; init; } = 0.85;
    /// <summary>可燃物载量达到该值时起火与蔓延概率饱和（kg/m²）。</summary>
    public double FireFuelThresholdKgPerSquareMeter { get; init; } = 1.5;
    /// <summary>死亡生物量进入凋落物的比例（0..1）。</summary>
    public double LitterFallFraction { get; init; } = 0.5;
    /// <summary>凋落物年分解速率（1/yr，按温度与湿度缩放）。</summary>
    public double LitterDecompositionRatePerYear { get; init; } = 0.08;
    /// <summary>火灾蔓延的主导风向（气象学角度：风的来向，度）。</summary>
    public double WindDirectionDegrees { get; init; } = 270;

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
        if (!double.IsFinite(FireIgnitionProbabilityPerYear) || FireIgnitionProbabilityPerYear < 0 ||
            FireIgnitionProbabilityPerYear > 1)
            throw new ArgumentOutOfRangeException(nameof(FireIgnitionProbabilityPerYear));
        if (!double.IsFinite(FireSpreadProbability) || FireSpreadProbability < 0 || FireSpreadProbability > 1)
            throw new ArgumentOutOfRangeException(nameof(FireSpreadProbability));
        if (!double.IsFinite(FireSeverity) || FireSeverity < 0 || FireSeverity > 1)
            throw new ArgumentOutOfRangeException(nameof(FireSeverity));
        if (!double.IsFinite(FireFuelThresholdKgPerSquareMeter) || FireFuelThresholdKgPerSquareMeter <= 0)
            throw new ArgumentOutOfRangeException(nameof(FireFuelThresholdKgPerSquareMeter));
        if (!double.IsFinite(LitterFallFraction) || LitterFallFraction < 0 || LitterFallFraction > 1)
            throw new ArgumentOutOfRangeException(nameof(LitterFallFraction));
        if (!double.IsFinite(LitterDecompositionRatePerYear) || LitterDecompositionRatePerYear < 0)
            throw new ArgumentOutOfRangeException(nameof(LitterDecompositionRatePerYear));
        if (!double.IsFinite(WindDirectionDegrees))
            throw new ArgumentOutOfRangeException(nameof(WindDirectionDegrees));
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
            CarbonFraction.ToString("R", CultureInfo.InvariantCulture),
            FireIgnitionProbabilityPerYear.ToString("R", CultureInfo.InvariantCulture),
            FireSpreadProbability.ToString("R", CultureInfo.InvariantCulture),
            FireSeverity.ToString("R", CultureInfo.InvariantCulture),
            FireFuelThresholdKgPerSquareMeter.ToString("R", CultureInfo.InvariantCulture),
            LitterFallFraction.ToString("R", CultureInfo.InvariantCulture),
            LitterDecompositionRatePerYear.ToString("R", CultureInfo.InvariantCulture),
            WindDirectionDegrees.ToString("R", CultureInfo.InvariantCulture)
        };
        if (FactorWeights is not null)
        {
            foreach (var factor in Enum.GetValues<EcologyFactor>())
                parts.Add($"{factor}:{Weight(factor).ToString("R", CultureInfo.InvariantCulture)}");
        }

        return string.Join("|", parts);
    }
}
