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
    MacroTerrainSample MacroTerrain);

public readonly record struct GeologySample(
    double Hardness,
    double Solubility,
    double TalusAngleDegrees,
    double StratigraphicCoordinate,
    ushort BedrockMaterialId,
    double SedimentGrainSizeMeters);

public readonly record struct ClimateSampleContext(
    WorldDefinition Definition,
    WorldPosition Position,
    double Time,
    double OceanicCrustFraction,
    double UpwindSlope,
    double UpwindOceanicFraction);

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
