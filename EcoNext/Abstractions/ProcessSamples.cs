using System.Numerics;

namespace EcoNext;

public readonly record struct MacroTerrainSample(
    double CrustalThicknessMeters,
    double OceanicCrustFraction,
    double UpliftRateMetersPerYear,
    double SubsidenceRateMetersPerYear,
    double BaseLevelMeters,
    double ReliefPotential,
    double SedimentSupply,
    double InitialElevationMeters);

public readonly record struct GeologySampleContext(
    WorldDefinition Definition,
    WorldPosition Position,
    MacroTerrainSample MacroTerrain)
{
    /// <summary>同一位置的板块构造采样；未配置板块模型时为 null。</summary>
    public TectonicSample? Tectonics { get; init; }
}

/// <summary>岩性大类。</summary>
public enum LithologyClass
{
    IgneousIntrusive,
    IgneousExtrusive,
    Sedimentary,
    Metamorphic
}

public readonly record struct GeologySample(
    double Hardness,
    double Solubility,
    double TalusAngleDegrees,
    double StratigraphicCoordinate,
    ushort BedrockMaterialId,
    double SedimentGrainSizeMeters)
{
    /// <summary>岩性大类（侵入岩、喷出岩、沉积岩、变质岩）。</summary>
    public LithologyClass Lithology { get; init; }
}

/// <summary>板块边界类型。</summary>
public enum PlateBoundaryKind
{
    Interior,
    Divergent,
    Convergent,
    Transform
}

public readonly record struct TectonicSample(
    int PlateId,
    PlateBoundaryKind BoundaryKind,
    double BoundaryDistanceMeters,
    double ConvergenceRate,
    double ShearRate,
    double OceanicCrustFraction,
    double CrustalThicknessMeters,
    double UpliftRateMetersPerYear,
    double SubsidenceRateMetersPerYear,
    double VolcanicActivity,
    double SeismicActivity);

public readonly record struct ClimateSampleContext(
    WorldDefinition Definition,
    WorldPosition Position,
    double Time,
    double OceanicCrustFraction,
    double UpwindSlope,
    double UpwindOceanicFraction)
{
    /// <summary>同一位置的大洋环流采样（海表温度、盐度、流速）；未配置洋流模型时为 null。</summary>
    public OceanCurrentSample? Ocean { get; init; }

    /// <summary>同一位置的大气环流采样（气温、气压、湿度、近地面风）；未配置大气模型时为 null。</summary>
    public AtmosphereSample? Atmosphere { get; init; }
}

public readonly record struct ClimateSample(
    double TemperatureCelsius,
    double PressurePascals,
    double RelativeHumidity,
    Vector2 WindMetersPerSecond,
    double PrecipitationMillimetersPerYear,
    double EvaporationMillimetersPerYear,
    double SnowAccumulationMillimetersPerYear,
    double SnowMeltMillimetersPerYear);

public readonly record struct GroundwaterSampleContext(
    WorldDefinition Definition,
    WorldPosition Position,
    double SurfaceElevationMeters,
    double RockSolubility,
    double PrecipitationMillimetersPerYear);

public readonly record struct GroundwaterSample(
    double WaterTableElevationMeters,
    double Saturation,
    Vector2 FlowMetersPerYear);

public readonly record struct AtmosphereSample(
    double TemperatureCelsius,
    double PressurePascals,
    double RelativeHumidity,
    Vector2 WindMetersPerSecond);

public readonly record struct OceanCurrentSample(
    Vector2 CurrentMetersPerSecond,
    double TemperatureCelsius,
    double Salinity);
