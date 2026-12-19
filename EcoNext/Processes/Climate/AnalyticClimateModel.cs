using System.Numerics;

namespace EcoNext.Processes
{
    /// <summary>耦合大气与洋流、包含地形抬升和雨影效应的解析式稳态气候模型。</summary>
    public sealed class AnalyticClimateModel : IClimateModel
    {
        /// <inheritdoc/>
        public string Id => "terrain.climate.analytic";
        /// <inheritdoc/>
        public int Version => 6;
        /// <inheritdoc/>
        public IReadOnlyList<string> ProvidedFields { get; } = ["field.climate"];
        /// <inheritdoc/>
        public TerrainProcessCapabilities Capabilities { get; } = new()
        {
            SupportsSeasons = false,
            SupportsWeather = false,
            SupportsOceanCoupling = true
        };

        /// <inheritdoc/>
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
            // Clausius-Clapeyron 饱和水汽压 → 比湿，水汽通量 ∝ 风速 × 比湿 × 相对湿度。
            var saturationVaporPressure = 611.2 * Math.Exp(17.67 * temperature / (temperature + 243.5));
            var saturationSpecificHumidity = 0.622 * saturationVaporPressure /
                                             Math.Max(1000, pressure - 0.378 * saturationVaporPressure);
            var moistureSupply = Noise.Clamp01(humidityBase * Math.Min(1.4, saturationSpecificHumidity / 0.02) +
                                                maritime * 0.12);
            // 非线性水汽供给 + 迎风抬升与雨影，使湿润山地与背风干旱区形成显著降水差异（抬升与雨影强度设上限）。
            var precipitation = settings.BasePrecipitationMillimeters *
                                (0.10 + 1.5 * Math.Pow(moistureSupply, 1.5)) *
                                (1 + Math.Min(3.0, upwindUplift * 8.0)) *
                                Math.Exp(-Math.Min(1.6, rainShadow * 4.0));
            precipitation *= 1 + 0.14 * Math.Clamp(seaSurfaceAnomaly / 4, -1, 1) * maritime;
            precipitation = Math.Clamp(precipitation, 0, 3000);

            // Hargreaves 潜在蒸发：PET = 0.0023·Ra_mm·(T+17.8)·√(Tmax-Tmin)，Ra 由纬度天文辐射估算。
            var latitudeRadians = latitude * Math.PI / 180;
            var extraterrestrialRadiation = Math.Max(5, 30 * Math.Cos(latitudeRadians) + 10); // MJ/(m²·day)
            var diurnalRange = Math.Clamp(12 - 5 * maritime + 5 * (1 - moistureSupply), 4, 18);
            var evaporation = 0.0023 * (0.408 * extraterrestrialRadiation) * Math.Max(0, temperature + 17.8) *
                              Math.Sqrt(diurnalRange) * 365;
            evaporation = Math.Clamp(evaporation, 0, 2800);
            var humidity = Noise.Clamp01(humidityBase + (precipitation - evaporation) / 3500);
            var snowFraction = Noise.SmoothStep(3, -5, temperature);
            var snow = precipitation * snowFraction;
            // 度日融雪模型：融雪系数 2.5 mm/(°C·day)，受积雪量约束。
            var degreeDayMelt = 2.5 * 365 * Math.Max(0, temperature) * (1 - maritime * 0.15);
            var melt = Math.Min(degreeDayMelt, snow * 4 + 100);

            if (settings.PhysicalClimateEnabled)
            {
                var insolation = EnergyBalancePhysics.AnnualMeanInsolation(latitudeRadians);
                var isOcean = p.Z <= settings.SeaLevelMeters;
                var seaIce = 0.0;
                var oceanTemperature = temperature;
                if (isOcean && context.Ocean is { } oceanSample)
                {
                    oceanTemperature = oceanSample.TemperatureCelsius;
                    seaIce = EnergyBalancePhysics.SeaIceFraction(oceanTemperature);
                }

                var cloud = EnergyBalancePhysics.CloudFraction(
                    humidityBase + Math.Clamp(upwindUplift * 3.0, 0, 0.25), upwindUplift, maritime);
                var snowCover = isOcean ? 0 : snowFraction;
                var albedo = EnergyBalancePhysics.SurfaceAlbedo(isOcean, snowCover, seaIce);
                var surfaceTemperature = EnergyBalancePhysics.SolveSurfaceTemperatureCelsius(
                    insolation, albedo, temperature, humidityBase, windSpeed, cloud);
                var netRadiation = EnergyBalancePhysics.NetRadiation(insolation, albedo, cloud,
                    temperature, humidityBase, surfaceTemperature);

                // 云—降水微物理：云量提高降水效率，地表增温增强对流降水；能量平衡净辐射限制潜在蒸发。
                var precipitationEfficiency = 0.55 + 0.9 * cloud;
                var convectiveBoost = 1 + 0.04 * Math.Max(0, surfaceTemperature - temperature);
                precipitation = Math.Clamp(precipitation * precipitationEfficiency * convectiveBoost, 0, 3000);
                var energyPet = Math.Max(0, netRadiation) * 12.87; // W/m² → mm/yr（潜热 2.45 MJ/kg）
                evaporation = Math.Clamp(energyPet, 0, 2800);
                humidity = Noise.Clamp01(humidityBase + (precipitation - evaporation) / 3500);
                snowFraction = Noise.SmoothStep(3, -5, surfaceTemperature);
                snow = precipitation * snowFraction;
                degreeDayMelt = 2.5 * 365 * Math.Max(0, surfaceTemperature) * (1 - maritime * 0.15);
                melt = Math.Min(degreeDayMelt, snow * 4 + 100);
                return new ClimateSample(temperature, pressure, humidity, wind * (float)windSpeed,
                    precipitation, evaporation, snow, melt)
                {
                    SurfaceAlbedo = albedo,
                    SurfaceTemperatureCelsius = surfaceTemperature,
                    CloudFraction = cloud,
                    SeaIceFraction = seaIce,
                    NetRadiationWattsPerSquareMeter = netRadiation
                };
            }

            return new ClimateSample(temperature, pressure, humidity, wind * (float)windSpeed,
                precipitation, evaporation, snow, melt);
        }
    }
}
