using System.Numerics;

namespace EcoNext.Processes;

/// <summary>
/// 解析式大洋环流：风应力 τ = ρa·Cd·|U|·U 驱动 Ekman 表层流（u = τ/(ρw·f·D)，北半球右偏 45°、南半球左偏），
/// 叠加纬向风生环流带、中尺度涡旋与热盐密度流；并给出海表温度与盐度供气候与海岸耦合。
/// </summary>
public sealed class AnalyticOceanCirculationModel : IOceanCirculationModel
{
    private const double AirDensity = 1.225;
    private const double WaterDensity = 1025;
    private const double DragCoefficient = 1.3e-3;
    private const double EkmanDepthMeters = 50;
    private const double Omega = 7.2921e-5;
    private const double ThermalExpansion = 2.5e-4;   // 1/°C
    private const double HalineContraction = 7.6e-4;  // 1/psu

    /// <inheritdoc/>
    public string Id => "terrain.ocean.analytic";
    /// <inheritdoc/>
    public int Version => 3;
    /// <inheritdoc/>
    public IReadOnlyList<string> ProvidedFields { get; } = ["field.ocean_circulation"];
    /// <inheritdoc/>
    public TerrainProcessCapabilities Capabilities { get; } = new() { SupportsOceanCoupling = true };

    /// <inheritdoc/>
    public OceanCurrentSample Sample(WorldPosition position, double time, WorldDefinition definition)
    {
        var settings = definition.Settings;
        var latitudeDegrees = position.Y / 111320.0;
        var absoluteLatitude = Math.Abs(latitudeDegrees);
        var latitudeRadians = latitudeDegrees * Math.PI / 180.0;
        var hemisphere = latitudeDegrees >= 0 ? 1.0 : -1.0;

        // 纬向风带：赤道至 30° 东风（信风），30°–60° 西风，60° 以上极地东风；叠加盛行风。
        var zonalWind = -7.0 * Math.Sin(6 * latitudeRadians);
        var prevailing = Vector2.Normalize(settings.PrevailingWind);
        var wind = new Vector2((float)(zonalWind + prevailing.X * 3.0), (float)(prevailing.Y * 3.0));
        var windSpeed = wind.Length();

        // 风应力与 Ekman 表层流。
        var stress = (float)(AirDensity * DragCoefficient * windSpeed) * wind;
        var coriolis = 2 * Omega * Math.Sin(latitudeRadians);
        var minimumCoriolis = 2 * Omega * Math.Sin(3 * Math.PI / 180);
        if (Math.Abs(coriolis) < minimumCoriolis) coriolis = (coriolis >= 0 ? 1 : -1) * minimumCoriolis;
        var ekmanScale = 1.0 / (WaterDensity * coriolis * EkmanDepthMeters);
        // 北半球表层流右偏 45°（顺时针），南半球左偏 45°。
        var angle = -45 * Math.PI / 180 * hemisphere;
        var cos = Math.Cos(angle);
        var sin = Math.Sin(angle);
        var ekmanX = (stress.X * cos - stress.Y * sin) * ekmanScale;
        var ekmanY = (stress.X * sin + stress.Y * cos) * ekmanScale;

        // 大尺度风生环流带（信风/西风/极地东风驱动）+ 盛行风漂流。
        var zonal = -0.45 * Math.Sin(latitudeDegrees * Math.PI / 30.0);
        var driftX = prevailing.X * 0.12;
        var driftY = prevailing.Y * 0.12;
        var currentX = zonal + driftX + ekmanX;
        var currentY = driftY + ekmanY;

        // 热盐密度流：密度 ρ' = ρ0·(-α·T' + β·S')，由副热带高盐/赤道低盐与温度梯度驱动微弱经向分量。
        var subtropical = Math.Exp(-Math.Pow(absoluteLatitude - 25.0, 2) / 180.0);
        var equatorial = Math.Exp(-Math.Pow(latitudeDegrees, 2) / 90.0);
        var salinity = Math.Clamp(34.6 + 1.6 * subtropical - 0.9 * equatorial, 32.0, 38.0);
        var zonalTemperature = 30.0 - Math.Min(45.0, absoluteLatitude * 0.42);
        var densityAnomaly = -ThermalExpansion * (zonalTemperature - 15.0) + HalineContraction * (salinity - 35.0);
        currentX += -densityAnomaly * hemisphere * 0.35;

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

        // 向极流动的暖流增温，向赤道流动的寒流降温。
        var meridionalHeat = currentY * hemisphere;
        var temperature = Math.Clamp(zonalTemperature + meridionalHeat * 6.0, -2.0, 32.0);
        return new OceanCurrentSample(current, temperature, salinity);
    }
}
