using System.Numerics;

namespace EcoNext.Processes;

/// <summary>
/// 解析式大洋环流：纬向风生流（信风/西风/极地东风带）+ 盛行风漂流 + 科氏偏转与涡旋扰动，
/// 并给出海表温度与盐度，供气候与海岸过程耦合使用。
/// </summary>
public sealed class AnalyticOceanCirculationModel : IOceanCirculationModel
{
    public string Id => "terrain.ocean.analytic";
    public int Version => 1;
    public IReadOnlyList<string> ProvidedFields { get; } = ["field.ocean_circulation"];
    public TerrainProcessCapabilities Capabilities { get; } = new() { SupportsOceanCoupling = true };

    public OceanCurrentSample Sample(WorldPosition position, double time, WorldDefinition definition)
    {
        var settings = definition.Settings;
        var latitudeDegrees = position.Y / 111320.0;
        var absoluteLatitude = Math.Abs(latitudeDegrees);
        var latitudeRadians = latitudeDegrees * Math.PI / 180.0;
        var hemisphere = latitudeDegrees >= 0 ? 1.0 : -1.0;

        // 纬向急流带：赤道至 30° 向西（信风），30°–60° 向东（西风），60° 以上向西（极地东风）。
        var zonal = -0.45 * Math.Sin(latitudeDegrees * Math.PI / 30.0);
        // 盛行风漂流。
        var wind = Vector2.Normalize(settings.PrevailingWind);
        var driftX = wind.X * 0.12;
        var driftY = wind.Y * 0.12;
        // 科氏偏转：北半球右偏、南半球左偏。
        var deflection = 0.10 * hemisphere * Math.Cos(latitudeRadians);
        var currentX = zonal + driftX - wind.Y * deflection;
        var currentY = driftY + wind.X * deflection;

        // 中尺度涡旋扰动，打破纬向均匀性。
        var scale = 600000.0;
        var eddyX = Noise.Fbm2(position.X / scale, position.Y / scale, settings.Seed + 211, 3);
        var eddyY = Noise.Fbm2(position.X / scale + 17.3, position.Y / scale - 9.1, settings.Seed + 307, 3);
        var speedFactor = 0.35 + 0.65 * Math.Cos(latitudeRadians);
        currentX += eddyX * 0.22 * speedFactor;
        currentY += eddyY * 0.22 * speedFactor;
        // 赤道附近无净经向输送。
        currentY *= Math.Min(1.0, absoluteLatitude / 8.0);
        var current = new Vector2((float)currentX, (float)currentY);

        var zonalTemperature = 30.0 - Math.Min(45.0, absoluteLatitude * 0.42);
        // 向极流动的暖流增温，向赤道流动的寒流降温。
        var meridionalHeat = currentY * hemisphere;
        var temperature = Math.Clamp(zonalTemperature + meridionalHeat * 6.0, -2.0, 32.0);
        // 副热带高盐、赤道多雨偏淡、高纬偏淡。
        var subtropical = Math.Exp(-Math.Pow(absoluteLatitude - 25.0, 2) / 180.0);
        var equatorial = Math.Exp(-Math.Pow(latitudeDegrees, 2) / 90.0);
        var salinity = Math.Clamp(34.6 + 1.6 * subtropical - 0.9 * equatorial, 32.0, 38.0);

        return new OceanCurrentSample(current, temperature, salinity);
    }
}
