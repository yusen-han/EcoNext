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

    /// <summary>同一位置的区域气候采样（气温、降水、蒸发等）；未提供时为 null。</summary>
    public ClimateSample? Climate { get; init; }
}

/// <summary>岩性大类。</summary>
public enum LithologyClass
{
    IgneousIntrusive,
    IgneousExtrusive,
    Sedimentary,
    Metamorphic
}

/// <summary>同一位置多种岩性的占比（各分量之和为 1）。</summary>
public readonly record struct LithologyMix(
    double Granite,
    double Basalt,
    double Andesite,
    double Tuff,
    double Sandstone,
    double Limestone,
    double Shale,
    double Marble,
    double Gneiss)
{
    public double Get(ushort materialId) => materialId switch
    {
        VoxelMaterials.Granite => Granite,
        VoxelMaterials.Basalt => Basalt,
        VoxelMaterials.Andesite => Andesite,
        VoxelMaterials.Tuff => Tuff,
        VoxelMaterials.Sandstone => Sandstone,
        VoxelMaterials.Limestone => Limestone,
        VoxelMaterials.Shale => Shale,
        VoxelMaterials.Marble => Marble,
        VoxelMaterials.Gneiss => Gneiss,
        _ => 0
    };

    public double Total => Granite + Basalt + Andesite + Tuff + Sandstone + Limestone + Shale + Marble + Gneiss;

    public ushort DominantMaterialId()
    {
        var best = VoxelMaterials.Granite;
        var bestValue = Granite;
        if (Basalt > bestValue) { best = VoxelMaterials.Basalt; bestValue = Basalt; }
        if (Andesite > bestValue) { best = VoxelMaterials.Andesite; bestValue = Andesite; }
        if (Tuff > bestValue) { best = VoxelMaterials.Tuff; bestValue = Tuff; }
        if (Sandstone > bestValue) { best = VoxelMaterials.Sandstone; bestValue = Sandstone; }
        if (Limestone > bestValue) { best = VoxelMaterials.Limestone; bestValue = Limestone; }
        if (Shale > bestValue) { best = VoxelMaterials.Shale; bestValue = Shale; }
        if (Marble > bestValue) { best = VoxelMaterials.Marble; bestValue = Marble; }
        if (Gneiss > bestValue) { best = VoxelMaterials.Gneiss; }
        return best;
    }
}

public readonly record struct GeologySample(
    double Hardness,
    double Solubility,
    double TalusAngleDegrees,
    double StratigraphicCoordinate,
    ushort BedrockMaterialId,
    double SedimentGrainSizeMeters)
{
    /// <summary>岩性大类（侵入岩、喷出岩、沉积岩、变质岩），取占比最大的岩性。</summary>
    public LithologyClass Lithology { get; init; }

    /// <summary>该位置各岩性的连续占比；未提供时仅以 <see cref="BedrockMaterialId"/> 表达。</summary>
    public LithologyMix LithologyMix { get; init; }

    /// <summary>渗透性（0..1），用于地下水入渗与流动。</summary>
    public double Permeability { get; init; }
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
