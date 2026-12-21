using System.Numerics;

namespace EcoNext.Processes;

/// <summary>
/// 解析式大气环流：由太阳高度决定的纬向温度分布与标准大气压高公式给出温压场，
/// 叠加三圈环流气压带；近地面风由气压梯度力—科氏力地转平衡求得，并经 Ekman 摩擦衰减与偏转；
/// 湿度用 Clausius-Clapeyron 饱和水汽压与上升/下沉带、海洋性、地形抬升共同确定。
/// </summary>
public sealed class AnalyticAtmosphereModel : IAtmosphereModel
{
    private const double LapseRate = 0.0065;          // K/m
    private const double SeaLevelPressure = 101325;   // Pa
    private const double Gravity = 9.81;
    private const double MolarMassAir = 0.0289644;    // kg/mol
    private const double GasConstant = 8.31447;       // J/(mol·K)
    private const double Omega = 7.2921e-5;           // rad/s
    private const double BeltPressureAmplitude = 900; // Pa
    private const double SurfaceFriction = 0.62;      // 地表风速衰减系数
    private const double EkmanRotationDegrees = 25;   // 地表风偏向低压角度

    /// <inheritdoc/>
    public string Id => "terrain.atmosphere.analytic";
    /// <inheritdoc/>
    public int Version => 5;
    /// <inheritdoc/>
    public IReadOnlyList<string> ProvidedFields { get; } = ["field.atmosphere"];
    /// <inheritdoc/>
    public TerrainProcessCapabilities Capabilities { get; } = new()
    {
        SupportsSeasons = false,
        SupportsWeather = false,
        SupportsOceanCoupling = true
    };

    /// <inheritdoc/>
    public AtmosphereSample Sample(ClimateSampleContext context)
    {
        var definition = context.Definition;
        var settings = definition.Settings;
        var position = context.Position;
        var latitude = position.Y / 111320.0;
        var absoluteLatitude = Math.Abs(latitude);
        var latitudeRadians = latitude * Math.PI / 180.0;
        var hemisphere = latitude >= 0 ? 1.0 : -1.0;
        var maritime = Noise.Clamp01(context.OceanicCrustFraction * 0.55 + context.UpwindOceanicFraction * 0.45);

        var elevationAboveSea = Math.Max(0, position.Z - settings.SeaLevelMeters);
        // 纬向辐射平衡：年辐射 ∝ cos(纬度)，海陆热力差异（海洋性）减弱年较差并小幅调温。
        var seaLevelTemperature = 30 - 72 * (1 - Math.Pow(Math.Max(0, Math.Cos(latitudeRadians)), 1.1));
        var temperature = (seaLevelTemperature - elevationAboveSea * LapseRate) * (1 - maritime * 0.22) +
                          4 * maritime * 0.22;

        var pressure = PressureAt(position.X, position.Y, position.Z, definition, settings.SeaLevelMeters);

        // 气压梯度力与科氏力平衡的地转风，再经 Ekman 摩擦衰减并偏向低压。
        const double delta = 50_000;
        var dpdx = (PressureAt(position.X + delta, position.Y, position.Z, definition, settings.SeaLevelMeters) -
                    PressureAt(position.X - delta, position.Y, position.Z, definition, settings.SeaLevelMeters)) / (2 * delta);
        var dpdy = (PressureAt(position.X, position.Y + delta, position.Z, definition, settings.SeaLevelMeters) -
                    PressureAt(position.X, position.Y - delta, position.Z, definition, settings.SeaLevelMeters)) / (2 * delta);
        var density = pressure / (287.05 * (temperature + 273.15));
        var coriolis = 2 * Omega * Math.Sin(latitudeRadians);
        var minimumCoriolis = 2 * Omega * Math.Sin(3 * Math.PI / 180);
        if (Math.Abs(coriolis) < minimumCoriolis) coriolis = (coriolis >= 0 ? 1 : -1) * minimumCoriolis;
        var geostrophicX = -dpdy / (density * coriolis);
        var geostrophicY = dpdx / (density * coriolis);
        var angle = EkmanRotationDegrees * Math.PI / 180 * hemisphere;
        var cos = Math.Cos(angle);
        var sin = Math.Sin(angle);
        var windX = (geostrophicX * cos - geostrophicY * sin) * SurfaceFriction;
        var windY = (geostrophicX * sin + geostrophicY * cos) * SurfaceFriction;

        var prevailing = Vector2.Normalize(settings.PrevailingWind);
        windX += prevailing.X * 2.5 + Noise.Fbm2(position.X / 380000, position.Y / 380000, settings.Seed + 97, 3) * 1.5;
        windY += prevailing.Y * 2.5 + Noise.Fbm2(position.X / 380000 + 11.7, position.Y / 380000 - 5.3, settings.Seed + 173, 3) * 1.5;
        // 赤道辐合带附近经向风趋近于零。
        windY *= Math.Min(1.0, absoluteLatitude / 6.0);
        var wind = new Vector2((float)windX, (float)windY);
        var speed = wind.Length();
        if (speed > 35.0) wind *= (float)(35.0 / speed);

        // 湿度：Clausius-Clapeyron 饱和水汽压与三圈环流上升/下沉带、海洋性、地形抬升。
        var saturationVaporPressure = 611.2 * Math.Exp(17.67 * temperature / (temperature + 243.5));
        var belt = Math.Cos(6 * latitudeRadians);
        var uplift = Noise.Clamp01((double)(context.UpwindSlope * 4.0));
        var humidity = Noise.Clamp01(0.42 + 0.26 * belt + maritime * 0.18 + uplift * 0.16 +
                                     (saturationVaporPressure / 3000.0 - 0.35) * 0.15);
        if (settings.PhysicalClimateEnabled)
        {
            // 地形与粗糙度对风场的影响：迎风坡加速，粗糙度长度由海面/冰雪/植被覆盖连续给出。
            var isOcean = position.Z <= settings.SeaLevelMeters && context.OceanicCrustFraction > 0.5;
            var snowCover = Noise.SmoothStep(2, -6, temperature);
            var vegetation = isOcean ? 0 : Noise.Clamp01(Noise.SmoothStep(-5, 12, temperature) *
                                                         Noise.SmoothStep(0.1, 0.5, humidity));
            var roughness = EnergyBalancePhysics.RoughnessLengthMeters(isOcean, isOcean ? 0 : snowCover, vegetation);
            var terrainFactor = EnergyBalancePhysics.TopographicWindFactor(context.UpwindSlope);
            wind *= (float)terrainFactor;
            var speedAfter = (double)wind.Length();
            if (speedAfter > 35.0)
            {
                wind *= (float)(35.0 / speedAfter);
                speedAfter = 35.0;
            }

            return new AtmosphereSample(temperature, pressure, humidity, wind)
            {
                RoughnessLengthMeters = roughness,
                FrictionVelocityMetersPerSecond = EnergyBalancePhysics.FrictionVelocity(speedAfter, roughness),
                WindSpeedMetersPerSecond = speedAfter
            };
        }

        return new AtmosphereSample(temperature, pressure, humidity, wind);
    }

    private static double PressureAt(double x, double y, double z, WorldDefinition definition, double seaLevel)
    {
        var latitude = y / 111320.0;
        var latitudeRadians = latitude * Math.PI / 180.0;
        var elevationAboveSea = Math.Max(0, z - seaLevel);
        var seaLevelTemperature = 30 - 72 * (1 - Math.Pow(Math.Max(0, Math.Cos(latitudeRadians)), 1.1));
        // 标准大气压高公式 P = P0·(1 - L·h/T0)^(g·M/(R·L))。
        var baseTemperatureKelvin = Math.Max(180, seaLevelTemperature + 273.15);
        var exponent = Gravity * MolarMassAir / (GasConstant * LapseRate);
        var ratio = Math.Max(0.2, 1 - LapseRate * Math.Max(-1000, z - seaLevel) / baseTemperatureKelvin);
        var barometric = SeaLevelPressure * Math.Pow(ratio, exponent);
        // 三圈环流气压带：赤道低压、副热带高压、副极地低压、极地高压。
        var belt = Math.Cos(6 * latitudeRadians);
        return barometric - belt * BeltPressureAmplitude * Math.Exp(-elevationAboveSea / 9000);
    }
}
