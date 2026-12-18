namespace EcoNext.Processes;

/// <summary>
/// 地表能量平衡与气候物理：太阳短波辐射按纬度分布，经反照率（海面、陆面、积雪、海冰）与云透射修正；
/// 地表温度由能量平衡方程 (1−α)S + L↓ − εσTs⁴ − H − LE = 0 求解（显热与潜热采用整体空气动力学公式，
/// 饱和比湿由 Clausius-Clapeyron 给出）；云量由相对湿度与地形抬升连续确定；海冰覆盖由海表温度连续给出。
/// </summary>
public static class EnergyBalancePhysics
{
    /// <summary>太阳常数（W/m²）。</summary>
    public const double SolarConstant = 1361;
    /// <summary>Stefan-Boltzmann 常数（W/(m²·K⁴)）。</summary>
    public const double StefanBoltzmann = 5.670374419e-8;
    /// <summary>地表发射率。</summary>
    public const double SurfaceEmissivity = 0.97;
    /// <summary>空气密度（kg/m³）。</summary>
    public const double AirDensity = 1.225;
    /// <summary>定压比热（J/(kg·K)）。</summary>
    public const double SpecificHeatAir = 1005;
    /// <summary>水汽化潜热（J/kg）。</summary>
    public const double LatentHeatVaporization = 2.45e6;
    /// <summary>显热交换系数。</summary>
    public const double SensibleTransferCoefficient = 1.3e-3;
    /// <summary>潜热交换系数。</summary>
    public const double LatentTransferCoefficient = 1.3e-3;
    /// <summary>海冰形成温度（摄氏度）。</summary>
    public const double SeaIceTemperatureCelsius = -1.8;
    /// <summary>冯卡门常数。</summary>
    public const double VonKarman = 0.4;

    /// <summary>年平均大气顶太阳短波辐射（W/m²），由纬度的二阶勒让德多项式给出极地—赤道分布。</summary>
    public static double AnnualMeanInsolation(double latitudeRadians, double solarConstant = SolarConstant)
    {
        var sin = Math.Sin(latitudeRadians);
        var p2 = (3 * sin * sin - 1) * 0.5;
        return solarConstant * 0.25 * (1 - 0.48 * p2);
    }

    /// <summary>地表反照率：海面 0.06、陆面 0.22，积雪与海冰按覆盖率向高反照率连续过渡。</summary>
    public static double SurfaceAlbedo(bool isOcean, double snowCover, double seaIceFraction)
    {
        var baseAlbedo = isOcean ? 0.06 : 0.22;
        var snow = Math.Clamp(snowCover, 0, 1);
        var ice = Math.Clamp(seaIceFraction, 0, 1);
        var albedo = baseAlbedo + (0.75 - baseAlbedo) * snow;
        return albedo + (0.65 - albedo) * ice;
    }

    /// <summary>云量（0..1）：相对湿度超过约 0.45 后连续增大，地形抬升与海洋性增云。</summary>
    public static double CloudFraction(double relativeHumidity, double upwindSlope, double maritimeFraction)
    {
        var saturation = Noise.SmoothStep(0.45, 0.95, Math.Clamp(relativeHumidity, 0, 1));
        var orographic = Math.Clamp(upwindSlope * 2.5, 0, 0.3);
        return Math.Clamp(0.08 + 0.75 * saturation + orographic + 0.12 * Math.Clamp(maritimeFraction, 0, 1), 0, 1);
    }

    /// <summary>海冰覆盖率（0..1）：海表温度低于冰点后随过冷度连续增加。</summary>
    public static double SeaIceFraction(double seaSurfaceTemperatureCelsius)
    {
        return Noise.SmoothStep(SeaIceTemperatureCelsius, SeaIceTemperatureCelsius - 4, seaSurfaceTemperatureCelsius);
    }

    /// <summary>饱和水汽压（Pa），Clausius-Clapeyron 关系。</summary>
    public static double SaturationVaporPressure(double temperatureCelsius) =>
        611.2 * Math.Exp(17.67 * temperatureCelsius / (temperatureCelsius + 243.5));

    /// <summary>比湿（kg/kg）。</summary>
    public static double SpecificHumidity(double vaporPressurePascals, double pressurePascals) =>
        0.622 * vaporPressurePascals / Math.Max(1000, pressurePascals - 0.378 * vaporPressurePascals);

    /// <summary>云透射后的到达地表短波辐射（W/m²）。</summary>
    public static double NetShortwave(double insolation, double albedo, double cloudFraction)
    {
        var transmittance = 1 - 0.55 * Math.Pow(Math.Clamp(cloudFraction, 0, 1), 1.7);
        return insolation * (1 - Math.Clamp(albedo, 0, 1)) * transmittance;
    }

    /// <summary>大气逆辐射（W/m²）。</summary>
    public static double DownwardLongwave(double airTemperatureCelsius, double relativeHumidity, double cloudFraction)
    {
        var ta = airTemperatureCelsius + 273.15;
        var emissivity = 0.62 + 0.037 * Math.Sqrt(Math.Max(0, SaturationVaporPressure(airTemperatureCelsius) / 100)) *
            Math.Clamp(relativeHumidity, 0, 1);
        return (emissivity + 0.25 * Math.Clamp(cloudFraction, 0, 1)) * StefanBoltzmann * ta * ta * ta * ta;
    }

    /// <summary>
    /// 求解能量平衡地表温度（摄氏度）。残差
    /// R(Ts) = (1−α)S + L↓ − εσTs⁴ − H(Ts) − LE(Ts) 对 Ts 单调递减，用二分法求解。
    /// 风速下限 0.5 m/s 避免静风时湍流交换消失。
    /// </summary>
    public static double SolveSurfaceTemperatureCelsius(double insolationWattsPerSquareMeter, double albedo,
        double airTemperatureCelsius, double relativeHumidity, double windSpeedMetersPerSecond, double cloudFraction)
    {
        var shortwave = NetShortwave(insolationWattsPerSquareMeter, albedo, cloudFraction);
        var longwaveDown = DownwardLongwave(airTemperatureCelsius, relativeHumidity, cloudFraction);
        var wind = Math.Max(0.5, windSpeedMetersPerSecond);
        var humidity = Math.Clamp(relativeHumidity, 0.05, 1.0);
        var pressure = 101325;
        var airSpecificHumidity = SpecificHumidity(
            humidity * SaturationVaporPressure(airTemperatureCelsius), pressure);
        var sensibleCoefficient = AirDensity * SpecificHeatAir * SensibleTransferCoefficient * wind;
        var latentCoefficient = AirDensity * LatentHeatVaporization * LatentTransferCoefficient * wind;

        double Residual(double surfaceCelsius)
        {
            var surfaceKelvin = surfaceCelsius + 273.15;
            var longwaveUp = SurfaceEmissivity * StefanBoltzmann * Math.Pow(surfaceKelvin, 4);
            var sensible = sensibleCoefficient * (surfaceCelsius - airTemperatureCelsius);
            var surfaceSpecificHumidity = SpecificHumidity(
                SaturationVaporPressure(surfaceCelsius), pressure);
            var latent = latentCoefficient * Math.Max(0, surfaceSpecificHumidity - airSpecificHumidity);
            return shortwave + longwaveDown - longwaveUp - sensible - latent;
        }

        var low = -90.0;
        var high = 80.0;
        if (Residual(low) <= 0) return low;
        if (Residual(high) >= 0) return high;
        for (var iteration = 0; iteration < 48; iteration++)
        {
            var middle = (low + high) * 0.5;
            if (Residual(middle) > 0) low = middle;
            else high = middle;
        }

        return (low + high) * 0.5;
    }

    /// <summary>地表净辐射（W/m²）：短波净辐射 + 大气逆辐射 − 地表长波辐射。</summary>
    public static double NetRadiation(double insolation, double albedo, double cloudFraction,
        double airTemperatureCelsius, double relativeHumidity, double surfaceTemperatureCelsius)
    {
        var shortwave = NetShortwave(insolation, albedo, cloudFraction);
        var longwaveDown = DownwardLongwave(airTemperatureCelsius, relativeHumidity, cloudFraction);
        var ts = surfaceTemperatureCelsius + 273.15;
        var longwaveUp = SurfaceEmissivity * StefanBoltzmann * ts * ts * ts * ts;
        return shortwave + longwaveDown - longwaveUp;
    }

    /// <summary>地表空气动力学粗糙度长度（米）：海面、冰雪、裸地与植被连续过渡。</summary>
    public static double RoughnessLengthMeters(bool isOcean, double snowOrIceCover, double vegetationCover)
    {
        var baseLength = isOcean ? 0.0002 : 0.03;
        var withVegetation = baseLength + (0.15 - baseLength) * Math.Clamp(vegetationCover, 0, 1);
        return withVegetation + (0.002 - withVegetation) * Math.Clamp(snowOrIceCover, 0, 1);
    }

    /// <summary>地形对近地面风的加速因子：迎风坡抬升加速，背风与平坦区为 1。</summary>
    public static double TopographicWindFactor(double upwindSlope)
    {
        return 1 + 0.8 * Math.Clamp(upwindSlope, 0, 0.35);
    }

    /// <summary>由 10 m 风速与粗糙度长度求摩擦速度 u* = κ·U / ln(10/z0)。</summary>
    public static double FrictionVelocity(double windSpeedAt10m, double roughnessLengthMeters)
    {
        var z0 = Math.Clamp(roughnessLengthMeters, 1e-5, 1);
        return VonKarman * windSpeedAt10m / Math.Log(10.0 / z0);
    }
}
