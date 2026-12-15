using System.Numerics;

namespace EcoNext.Processes;

/// <summary>
/// 解析式大气环流：三圈环流（哈得来/费雷尔/极地环流）决定的气压带、近地面风带与湿度带，
/// 叠加盛行风、海拔递减与涡旋扰动；为气候模型提供气温、气压、相对湿度与风场。
/// </summary>
public sealed class AnalyticAtmosphereModel : IAtmosphereModel
{
    public string Id => "terrain.atmosphere.analytic";
    public int Version => 1;
    public IReadOnlyList<string> ProvidedFields { get; } = ["field.atmosphere"];
    public TerrainProcessCapabilities Capabilities { get; } = new()
    {
        SupportsSeasons = false,
        SupportsWeather = false,
        SupportsOceanCoupling = true
    };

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

        var seaLevelTemperature = 30 - Math.Min(75, absoluteLatitude * 0.47);
        var elevationAboveSea = Math.Max(0, position.Z - settings.SeaLevelMeters);
        var temperature = (seaLevelTemperature - elevationAboveSea * 0.0065) * (1 - maritime * 0.22) +
                          4 * maritime * 0.22;

        // 气压带：赤道低压（上升）、副热带高压（下沉）、副极地低压（上升）、极地高压（下沉）。
        var belt = Math.Cos(6 * latitudeRadians);
        var pressure = 101325 * Math.Exp(-Math.Max(-1000, position.Z - settings.SeaLevelMeters) / 8400) -
                       belt * 1100 * Math.Exp(-elevationAboveSea / 9000);

        // 近地面风带：信风（东风）、西风带（西风）、极地东风；经向分量随环流圈交替并按半球翻转。
        var band = -Math.Sin(6 * latitudeRadians);
        var zonal = 7.0 * band * (0.55 + 0.45 * Math.Cos(latitudeRadians * 0.9));
        var meridional = 2.2 * band * hemisphere * Math.Cos(latitudeRadians);
        var prevailing = Vector2.Normalize(settings.PrevailingWind);
        var windX = zonal + prevailing.X * 3.0 +
                    Noise.Fbm2(position.X / 380000, position.Y / 380000, settings.Seed + 97, 3) * 1.6;
        var windY = meridional + prevailing.Y * 3.0 +
                    Noise.Fbm2(position.X / 380000 + 11.7, position.Y / 380000 - 5.3, settings.Seed + 173, 3) * 1.6;
        // 赤道辐合带附近经向风趋近于零。
        windY *= Math.Min(1.0, absoluteLatitude / 6.0);
        var wind = new Vector2((float)windX, (float)windY);

        // 湿度带：上升带（赤道、60°）湿润，下沉带（30°、极地）干燥；海洋性与迎风坡抬升增湿。
        var uplift = Noise.Clamp01((float)(context.UpwindSlope * 4.0));
        var humidity = Noise.Clamp01(0.42 + 0.26 * belt + maritime * 0.18 + uplift * 0.16);
        return new AtmosphereSample(temperature, pressure, humidity, wind);
    }
}
