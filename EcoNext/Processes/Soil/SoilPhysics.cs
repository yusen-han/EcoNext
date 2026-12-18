namespace EcoNext.Processes;

/// <summary>
/// 土壤理化雏形物理：水分桶模型、化学风化强度、有机质稳态平衡与盐分（风化盐基、蒸发浓缩、降水淋洗、海盐沉降）。
/// 所有关系连续、无土壤类型标签，供 <see cref="SoilProcess"/> 与解析基准测试使用。
/// </summary>
public static class SoilPhysics
{
    /// <summary>土壤体积含水量（0..1）：(降水 − 实际蒸散发) 按持水容量归一化。</summary>
    public static double SoilMoisture(double precipitationMetersPerYear, double evaporationMetersPerYear,
        double grainSizeMeters)
    {
        var grain = Math.Clamp(grainSizeMeters, 0.0002, 0.02);
        var clayFraction = Noise.Clamp01(1 - grain / 0.002);
        var waterHoldingCapacity = 0.08 + 0.22 * clayFraction;
        var precipitation = Math.Max(0, precipitationMetersPerYear);
        var evaporation = Math.Max(0, evaporationMetersPerYear);
        var actualEvapotranspiration = Math.Min(evaporation, precipitation * 0.8);
        return Math.Clamp((precipitation - actualEvapotranspiration) / waterHoldingCapacity, 0, 1);
    }

    /// <summary>化学风化强度指数（0..1）：随湿润度与温度升高、随岩石硬度降低。</summary>
    public static double WeatheringIndex(double precipitationMetersPerYear, double evaporationMetersPerYear,
        double temperatureCelsius, double hardness)
    {
        var p = Math.Max(0, precipitationMetersPerYear);
        var e = Math.Max(0, evaporationMetersPerYear);
        var moistureIndex = p / Math.Max(1e-6, p + e);
        return Noise.Clamp01(moistureIndex * (0.3 + 0.7 * Noise.SmoothStep(-5, 25, temperatureCelsius)) *
                             (1 - 0.4 * Math.Clamp(hardness, 0, 1)));
    }

    /// <summary>有机质稳态面密度（kg/m²）：生产力输入 / 温度依赖分解速率。</summary>
    public static double OrganicMatterKgPerSquareMeter(double precipitationMetersPerYear,
        double evaporationMetersPerYear, double temperatureCelsius, double soilMoisture)
    {
        var p = Math.Max(0, precipitationMetersPerYear);
        var e = Math.Max(0, evaporationMetersPerYear);
        var moistureIndex = p / Math.Max(1e-6, p + e);
        var productivity = Noise.SmoothStep(-5, 20, temperatureCelsius) * moistureIndex;
        var carbonInput = 0.6 * productivity;
        var decompositionRate = 0.02 * Math.Exp(0.07 * (temperatureCelsius - 10)) * (1 + 0.5 * Math.Clamp(soilMoisture, 0, 1));
        return Math.Clamp(carbonInput / Math.Max(0.002, decompositionRate), 0, 40);
    }

    /// <summary>土壤盐分（dS/m）：风化盐基输入受蒸发浓缩增强、受降水淋洗削弱，近岸叠加海盐。</summary>
    public static double SalinityDecisiemensPerMeter(double precipitationMetersPerYear, double evaporationMetersPerYear,
        double weatheringIndex, double marineInfluence)
    {
        var p = Math.Max(0, precipitationMetersPerYear);
        var e = Math.Max(0, evaporationMetersPerYear);
        var aridity = Noise.Clamp01(e / Math.Max(1e-6, p + e));
        return Math.Clamp((0.2 + 3.0 * aridity) * (0.25 + 0.75 * Math.Clamp(weatheringIndex, 0, 1)) *
                          (1 + 2 * Math.Clamp(marineInfluence, 0, 1)) * (1 - 0.7 * Noise.Clamp01(p / 1.5)), 0, 20);
    }
}
