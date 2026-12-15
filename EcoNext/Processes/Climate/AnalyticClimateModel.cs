using System.Numerics;

namespace EcoNext.Processes
{
    public sealed class AnalyticClimateModel : IClimateModel
    {
        public string Id => "terrain.climate.analytic";
        public int Version => 3;
        public IReadOnlyList<string> ProvidedFields { get; } = ["field.climate"];
        public TerrainProcessCapabilities Capabilities { get; } = new()
        {
            SupportsSeasons = false,
            SupportsWeather = false,
            SupportsOceanCoupling = true
        };

        public ClimateSample Sample(ClimateSampleContext context)
        {
            var definition = context.Definition;
            var settings = definition.Settings;
            var p = context.Position;
            var latitude = p.Y / 111320;
            var absoluteLatitude = Math.Abs(latitude);
            var seaLevelTemperature = 30 - Math.Min(75, absoluteLatitude * 0.47);
            var maritime = Noise.Clamp01(context.OceanicCrustFraction * 0.55 + context.UpwindOceanicFraction * 0.45);
            var elevationAboveSea = Math.Max(0, p.Z - settings.SeaLevelMeters);
            var continentalTemperature = seaLevelTemperature - elevationAboveSea * 0.0065;

            // 洋流耦合：海表温度相对纬向平均的距平调节海洋性气候的沿岸温度与降水。
            var seaSurfaceAnomaly = 0.0;
            if (context.Ocean is { } ocean)
            {
                var zonalMean = 30 - Math.Min(45, absoluteLatitude * 0.42);
                seaSurfaceAnomaly = Math.Clamp(ocean.TemperatureCelsius - zonalMean, -8, 8);
            }

            double temperature;
            double pressure;
            double humidityBase;
            double windSpeed;
            if (context.Atmosphere is { } air)
            {
                // 大气环流模型提供气温、气压、湿度与近地面风；洋流距平叠加在海洋性气候上。
                temperature = air.TemperatureCelsius + seaSurfaceAnomaly * 0.75 * maritime * 0.22;
                pressure = air.PressurePascals;
                humidityBase = air.RelativeHumidity;
                windSpeed = air.WindMetersPerSecond.Length();
            }
            else
            {
                temperature = continentalTemperature * (1 - maritime * 0.22) + 4 * maritime * 0.22;
                pressure = 101325 * Math.Exp(-Math.Max(-1000, p.Z - settings.SeaLevelMeters) / 8400);
                var latitudeMoisture = Math.Clamp(0.55 + 0.45 * Math.Cos(latitude * Math.PI / 32), 0.15, 1.2);
                humidityBase = Noise.Clamp01(0.2 + maritime * 0.45 + 0.35 * (latitudeMoisture - 0.55));
                windSpeed = 5.5 + 2.5 * maritime + Noise.Fbm2(p.X / 45000, p.Y / 45000, settings.Seed + 97, 3) * 1.8;
            }

            var wind = Vector2.Normalize(settings.PrevailingWind);
            var upwindUplift = Math.Max(0, context.UpwindSlope);
            var rainShadow = Math.Max(0, -context.UpwindSlope);
            var moistureSupply = Noise.Clamp01(humidityBase + maritime * 0.12);
            // 非线性水汽供给 + 迎风抬升与雨影，使湿润山地与背风干旱区形成显著降水差异（抬升与雨影强度设上限）。
            var precipitation = settings.BasePrecipitationMillimeters *
                                (0.10 + 1.5 * Math.Pow(moistureSupply, 1.5)) *
                                (1 + Math.Min(3.0, upwindUplift * 8.0)) *
                                Math.Exp(-Math.Min(1.6, rainShadow * 4.0));
            precipitation *= 1 + 0.14 * Math.Clamp(seaSurfaceAnomaly / 4, -1, 1) * maritime;
            precipitation = Math.Clamp(precipitation, 0, 3000);
            var evaporation = Math.Clamp((temperature + 12) * 34 * (0.65 + maritime * 0.45), 0, 2800);
            var humidity = Noise.Clamp01(humidityBase + (precipitation - evaporation) / 3500);
            var snowFraction = Noise.SmoothStep(3, -5, temperature);
            var snow = precipitation * snowFraction;
            var melt = Math.Max(0, temperature) * 38 * (1 - maritime * 0.15);
            return new ClimateSample(temperature, pressure, humidity, wind * (float)windSpeed,
                precipitation, evaporation, snow, melt);
        }
    }
}
