namespace EcoNext.Environment;

/// <summary>盐分年收支（kg/(m²·yr)）：输入 = 海盐沉降 + 岩石风化盐基 + 毛细上升；输出 = 降水淋洗；蓄水变化 = 输入 − 输出。</summary>
/// <param name="MarineSpray">海雾/海盐沉降输入。</param>
/// <param name="WeatheringRelease">岩石风化盐基释放。</param>
/// <param name="CapillaryRise">蒸发驱动的毛细上升输入。</param>
/// <param name="Leaching">降水淋洗输出。</param>
/// <param name="StorageChange">盐分蓄量变化。</param>
public readonly record struct SaltBudget(
    double MarineSpray,
    double WeatheringRelease,
    double CapillaryRise,
    double Leaching,
    double StorageChange)
{
    /// <summary>总输入。</summary>
    public double Input => MarineSpray + WeatheringRelease + CapillaryRise;
}

/// <summary>养分（氮）年收支（kg/(m²·yr)）：输入 = 沉降 + 固持；输出 = 淋洗 + 反硝化；蓄量变化 = 输入 − 输出。</summary>
/// <param name="Deposition">大气氮沉降。</param>
/// <param name="Fixation">生物固氮（由有机质与温湿控制，不依赖具体植被）。</param>
/// <param name="Leaching">硝态氮淋洗损失。</param>
/// <param name="Denitrification">反硝化气态损失。</param>
/// <param name="StorageChange">养分蓄量变化。</param>
public readonly record struct NutrientBudget(
    double Deposition,
    double Fixation,
    double Leaching,
    double Denitrification,
    double StorageChange)
{
    /// <summary>总输入。</summary>
    public double Input => Deposition + Fixation;
}

/// <summary>
/// 地表环境因子物理：土壤质地与持水特征（Saxton–Rawls 连续近似）、容重/孔隙度、pH/CEC/养分、
/// 盐分收支（海盐、风化盐基、毛细上升、淋洗）与土壤水分平衡、微气候（近地表温度、GDD、无霜期、极端低温、
/// 坡向光照、风暴露、坡度稳定性）。全部为连续函数，不含离散分类标签。
/// </summary>
public static class EnvironmentPhysics
{
    /// <summary>土壤颗粒密度（kg/m³）。</summary>
    public const double ParticleDensity = 2650;

    /// <summary>土壤质地（砂/粉/黏比例，和为 1）：粗颗粒母质偏砂，风化与细粒沉积偏黏。</summary>
    public static (double Sand, double Silt, double Clay) SoilTexture(double grainSizeMeters, double weatheringIndex)
    {
        var grain = Math.Clamp(grainSizeMeters, 0.0001, 0.05);
        var weathering = Math.Clamp(weatheringIndex, 0, 1);
        // 粒径越小、风化越强，黏粒越高；砂粒随粒径增大与风化减弱而增加。
        var clayRaw = 0.05 + 0.45 * weathering + 0.30 * (1 - Noise.Clamp01((grain - 0.0004) / 0.006));
        var sandRaw = 0.15 + 0.70 * Noise.Clamp01((grain - 0.0006) / 0.012) * (1 - 0.5 * weathering);
        var siltRaw = 0.15 + 0.55 * (1 - Math.Abs(0.5 - weathering) * 2) + 0.25 * (1 - Noise.Clamp01((grain - 0.0006) / 0.01));
        var total = Math.Max(1e-6, clayRaw + sandRaw + siltRaw);
        return (sandRaw / total, siltRaw / total, clayRaw / total);
    }

    /// <summary>土壤容重（kg/m³）：随黏粒与压实增大、随有机质降低。</summary>
    public static double BulkDensityKgPerCubicMeter(double clayFraction, double organicMatterKgPerSquareMeter)
    {
        var clay = Math.Clamp(clayFraction, 0, 1);
        var organic = Math.Clamp(organicMatterKgPerSquareMeter / 40.0, 0, 1);
        return Math.Clamp(1250 + 420 * clay - 380 * organic, 850, 1900);
    }

    /// <summary>孔隙度（0..1）：1 − 容重/颗粒密度。</summary>
    public static double Porosity(double bulkDensityKgPerCubicMeter) =>
        Math.Clamp(1 - bulkDensityKgPerCubicMeter / ParticleDensity, 0.2, 0.85);

    /// <summary>
    /// 土壤水分特征（体积含水率）：凋萎点（−15 bar）、田间持水量（−1/3 bar）与饱和含水率。
    /// 黏粒提高凋萎点与田间持水量，饱和含水率等于孔隙度；恒满足 wp ≤ fc ≤ sat。
    /// </summary>
    public static (double WiltingPoint, double FieldCapacity, double Saturation) WaterRetention(
        double clayFraction, double siltFraction, double porosity)
    {
        var clay = Math.Clamp(clayFraction, 0, 1);
        var silt = Math.Clamp(siltFraction, 0, 1);
        var saturation = Math.Clamp(porosity, 0.2, 0.85);
        var wilting = Math.Clamp(0.04 + 0.28 * clay + 0.05 * silt, 0.02, saturation * 0.6);
        var field = Math.Clamp(wilting + 0.06 + 0.20 * clay + 0.12 * silt, wilting + 0.02, saturation);
        return (wilting, field, saturation);
    }

    /// <summary>土壤 pH（4.5–9）：湿润淋洗致酸、干旱富盐偏碱，碳酸盐岩提高缓冲。</summary>
    public static double SoilPh(double precipitationMetersPerYear, double evaporationMetersPerYear,
        double weatheringIndex, double rockSolubility)
    {
        var p = Math.Max(0, precipitationMetersPerYear);
        var e = Math.Max(0, evaporationMetersPerYear);
        var leaching = p / Math.Max(1e-6, p + e);
        var carbonate = Math.Clamp(rockSolubility, 0, 1);
        var ph = 7.2 - 1.8 * (leaching - 0.5) + 0.8 * (1 - leaching) + 0.6 * carbonate - 0.25 * Math.Clamp(weatheringIndex, 0, 1);
        return Math.Clamp(ph, 4.5, 9.0);
    }

    /// <summary>阳离子交换量（cmol/kg）：随黏粒与有机质增大。</summary>
    public static double CationExchangeCapacity(double clayFraction, double organicMatterKgPerSquareMeter) =>
        Math.Clamp(3 + 45 * Math.Clamp(clayFraction, 0, 1) + 0.45 * Math.Clamp(organicMatterKgPerSquareMeter, 0, 40), 1, 80);

    /// <summary>全氮（g/kg）：按有机质碳氮比约 17（有机质≈1.724×有机碳，C/N≈10）随温度矿化微调。</summary>
    public static double TotalNitrogen(double organicMatterKgPerSquareMeter, double temperatureCelsius)
    {
        var organic = Math.Max(0, organicMatterKgPerSquareMeter);
        var mineralization = 0.8 + 0.2 * Noise.SmoothStep(0, 25, temperatureCelsius);
        return Math.Clamp(organic * 0.058 / mineralization, 0, 20);
    }

    /// <summary>有效磷（mg/kg）：随风化、有机质与偏酸条件增大。</summary>
    public static double AvailablePhosphorus(double organicMatterKgPerSquareMeter, double weatheringIndex, double soilPh)
    {
        var organic = Math.Clamp(organicMatterKgPerSquareMeter / 40.0, 0, 1);
        var acidity = Noise.Clamp01((7.5 - soilPh) / 3.0);
        return Math.Clamp(2 + 35 * organic + 25 * Math.Clamp(weatheringIndex, 0, 1) + 10 * acidity, 0, 120);
    }

    /// <summary>有效钾（mg/kg）：随黏粒（含钾矿物）与风化释放增大。</summary>
    public static double AvailablePotassium(double clayFraction, double weatheringIndex) =>
        Math.Clamp(20 + 160 * Math.Clamp(clayFraction, 0, 1) + 120 * Math.Clamp(weatheringIndex, 0, 1), 0, 400);

    /// <summary>盐分收支：海盐沉降随近海程度与风速增大；风化释放盐基；浅地下水位在蒸发强于降水时产生毛细上升；淋洗按有效降水比例。</summary>
    public static SaltBudget SaltBudget(double precipitationMetersPerYear, double evaporationMetersPerYear,
        double marineInfluence, double windSpeedMetersPerSecond, double weatheringIndex,
        double waterTableDepthMeters)
    {
        var p = Math.Max(0, precipitationMetersPerYear);
        var e = Math.Max(0, evaporationMetersPerYear);
        var moisture = p / Math.Max(1e-6, p + e);
        var aridity = 1 - moisture;
        var spray = 0.004 * Math.Clamp(marineInfluence, 0, 1) * (0.4 + 0.6 * Math.Clamp(windSpeedMetersPerSecond / 12.0, 0, 1));
        var weathering = 0.006 * Math.Clamp(weatheringIndex, 0, 1);
        var shallow = Noise.Clamp01(1 - Math.Max(0, waterTableDepthMeters) / 2.0);
        var capillary = 0.015 * shallow * aridity;
        var input = spray + weathering + capillary;
        var leachingFraction = Math.Clamp(moisture * 1.6, 0.05, 0.95);
        var leaching = input * leachingFraction;
        var storageChange = input - leaching;
        return new SaltBudget(spray, weathering, capillary, leaching, storageChange);
    }

    /// <summary>由盐分收支与土壤含水率估算电导率（dS/m）：输入越高、淋洗水越少则盐分越高。</summary>
    public static double SalinityFromBudget(SaltBudget budget, double precipitationMetersPerYear,
        double evaporationMetersPerYear, double soilMoisture)
    {
        var p = Math.Max(0, precipitationMetersPerYear);
        var e = Math.Max(0, evaporationMetersPerYear);
        var moisture = p / Math.Max(1e-6, p + e);
        var leachingWater = p * Math.Clamp(moisture * 1.6, 0.05, 0.95);
        var ratio = budget.Input / Math.Max(0.05, leachingWater + 0.05);
        return Math.Clamp(0.1 + 5.0 * ratio + 2.0 * Noise.Clamp01(1 - Math.Clamp(soilMoisture, 0, 1)) * 0.2, 0, 20);
    }

    /// <summary>氮素收支：沉降、固氮输入；淋洗与反硝化输出；蓄量变化严格等于输入减输出。</summary>
    public static NutrientBudget NitrogenBudget(double precipitationMetersPerYear, double temperatureCelsius,
        double organicMatterKgPerSquareMeter, double soilMoisture)
    {
        var p = Math.Max(0, precipitationMetersPerYear);
        var organic = Math.Clamp(organicMatterKgPerSquareMeter / 40.0, 0, 1);
        var deposition = 0.0004 + 0.0006 * Noise.Clamp01(p / 1.5);
        var fixation = 0.0015 * organic * Noise.SmoothStep(-5, 20, temperatureCelsius);
        var leaching = (deposition + fixation) * Math.Clamp(p * 0.35, 0.05, 0.85);
        var denitrification = (deposition + fixation - leaching) * 0.1 *
                              (0.5 + 0.5 * Noise.Clamp01(soilMoisture)) * Noise.SmoothStep(0, 25, temperatureCelsius);
        var storageChange = deposition + fixation - leaching - denitrification;
        return new NutrientBudget(deposition, fixation, leaching, denitrification, storageChange);
    }

    /// <summary>土壤厚度（米）：成土生产与侵蚀的稳态平衡（与体素列成土模型一致）。</summary>
    public static double SoilDepthMeters(double precipitationMetersPerYear, double evaporationMetersPerYear,
        double permeability, double slope, double hardness, double windDepositMeters = 0)
    {
        var p = Math.Max(0, precipitationMetersPerYear);
        var e = Math.Max(0, evaporationMetersPerYear);
        var moisture = Noise.Clamp01(p / Math.Max(1, p + 0.5 * e));
        var production = 4e-4 * (0.2 + 0.8 * moisture) * (0.4 + 0.6 * Math.Clamp(permeability, 0, 1)) * (1 - 0.4 * Math.Clamp(hardness, 0, 1));
        var erosion = 1e-5 * Math.Max(0, slope) * (1 + 0.5 * Math.Sqrt(Math.Max(0, moisture) * 1e5 / 1e5)) + 1e-6;
        var depth = Math.Log(1 + 3.3 * production / erosion) / 3.3 + Math.Max(0, windDepositMeters) * 0.5;
        return Math.Clamp(depth * (1 - Noise.SmoothStep(0.45, 1.9, slope)), 0, 8);
    }

    /// <summary>排水等级指数（0=排水良好，1=排水极差）：地下水位越浅、坡度越缓、渗透性越低越差。</summary>
    public static double DrainageIndex(double waterTableDepthMeters, double slope, double permeability)
    {
        var depth = Math.Max(0, waterTableDepthMeters);
        var shallow = Noise.Clamp01(1 - depth / 2.0);
        var flat = Noise.Clamp01(1 - slope / 0.1);
        var impermeable = 1 - Math.Clamp(permeability, 0, 1);
        return Noise.Clamp01(0.55 * shallow + 0.25 * flat + 0.20 * impermeable);
    }

    /// <summary>近地表气温（摄氏度）：年均气温叠加坡向光照修正（向阳坡增温、背阴坡降温）。</summary>
    public static double NearSurfaceTemperature(double airTemperatureCelsius, double solarIllumination) =>
        airTemperatureCelsius + (Math.Clamp(solarIllumination, 0, 1) - 0.45) * 3.0;

    /// <summary>年生长度日（°C·d，基温 5°C）。</summary>
    public static double GrowingDegreeDays(double nearSurfaceTemperatureCelsius, double baseTemperatureCelsius = 5) =>
        Math.Max(0, nearSurfaceTemperatureCelsius - baseTemperatureCelsius) * 365.0;

    /// <summary>气温年振幅（°C）：大陆度越高（越干旱、无海洋调节）振幅越大。</summary>
    public static double SeasonalAmplitude(double precipitationMetersPerYear, double evaporationMetersPerYear)
    {
        var p = Math.Max(0, precipitationMetersPerYear);
        var e = Math.Max(0, evaporationMetersPerYear);
        var continentality = 1 - Noise.Clamp01(p / Math.Max(1e-6, p + e));
        return 8 + 16 * continentality;
    }

    /// <summary>极端最低气温（摄氏度）。</summary>
    public static double MinimumTemperature(double meanTemperatureCelsius, double seasonalAmplitudeCelsius) =>
        meanTemperatureCelsius - seasonalAmplitudeCelsius;

    /// <summary>无霜期（天）：年均温高于年振幅时全年无霜，低于负振幅时全年有霜，中间连续过渡。</summary>
    public static double FrostFreeDays(double meanTemperatureCelsius, double seasonalAmplitudeCelsius)
    {
        var amplitude = Math.Max(1, seasonalAmplitudeCelsius);
        return 365.0 * Noise.Clamp01(0.5 + meanTemperatureCelsius / (2 * amplitude));
    }

    /// <summary>
    /// 地表光照指数（0..1）：坡面法线与太阳方向点积，乘以地形遮蔽可见度（0..1）。
    /// </summary>
    public static double SolarIllumination(double slopeRadians, double aspectSolarAlignment, double shadingVisibility)
    {
        var slope = Math.Clamp(slopeRadians, 0, Math.PI * 0.5);
        // 水平面光照 0.7；朝向太阳的坡面增益，背阳坡减弱。
        var direct = 0.7 * Math.Cos(slope) + 0.6 * Math.Sin(slope) * Math.Clamp(aspectSolarAlignment, -1, 1);
        return Noise.Clamp01(Math.Max(0, direct) * Math.Clamp(shadingVisibility, 0, 1));
    }

    /// <summary>风暴露度（m/s）：区域风速叠加地形相对凸起度（山脊/山顶暴露，谷地遮蔽）。</summary>
    public static double WindExposure(double windSpeedMetersPerSecond, double topographicExposure) =>
        Math.Max(0, windSpeedMetersPerSecond) * (0.5 + 0.5 * Math.Clamp(topographicExposure, 0, 1));

    /// <summary>地表稳定性指数（0..1）：坡度越接近或超过安息角越不稳定，岩石越硬越稳定。</summary>
    public static double SurfaceStability(double slopeRadians, double talusAngleRadians, double hardness)
    {
        var talus = Math.Max(0.05, talusAngleRadians);
        var slope = Math.Max(0, slopeRadians);
        var stability = 1 - Math.Pow(slope / talus, 1.5);
        return Noise.Clamp01(stability + 0.15 * Math.Clamp(hardness, 0, 1));
    }
}
