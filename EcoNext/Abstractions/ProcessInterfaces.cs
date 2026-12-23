namespace EcoNext;

/// <summary>提供连续宏观地形与地壳场采样的模型。</summary>
public interface IMacroTerrainModel : ITerrainProcess
{
    /// <summary>采样指定世界位置的宏观地形。</summary>
    MacroTerrainSample Sample(WorldPosition position, WorldDefinition definition);

    /// <summary>采样指定世界位置的宏观地形高程及其解析梯度。</summary>
    MacroGradient SampleGradient(WorldPosition position, WorldDefinition definition) =>
        throw new NotSupportedException($"{GetType().Name} does not provide an analytic macro gradient.");
}

/// <summary>提供岩性及其物理属性的地质模型。</summary>
public interface IGeologyModel : ITerrainProcess
{
    /// <summary>按给定地质上下文采样岩性。</summary>
    GeologySample Sample(GeologySampleContext context);
}

/// <summary>提供稳态气候采样的模型。</summary>
public interface IClimateModel : ITerrainProcess
{
    /// <summary>按给定位置与耦合场采样气候。</summary>
    ClimateSample Sample(ClimateSampleContext context);
}

/// <summary>提供大气温度、气压、湿度和近地面风的模型。</summary>
public interface IAtmosphereModel : ITerrainProcess
{
    /// <summary>按给定位置与耦合场采样大气。</summary>
    AtmosphereSample Sample(ClimateSampleContext context);
}

/// <summary>提供洋流、海表温度与盐度采样的模型。</summary>
public interface IOceanCirculationModel : ITerrainProcess
{
    /// <summary>采样指定位置和时间的大洋环流。</summary>
    OceanCurrentSample Sample(WorldPosition position, double time, WorldDefinition definition);
}

/// <summary>提供地下水位、饱和度和达西流速采样的模型。</summary>
public interface IGroundwaterModel : ITerrainProcess
{
    /// <summary>按给定地表与岩性条件采样地下水。</summary>
    GroundwaterSample Sample(GroundwaterSampleContext context);
}

/// <summary>提供板块构造场采样的模型。</summary>
public interface ITectonicModel
{
    /// <summary>采样指定世界位置的板块构造状态。</summary>
    TectonicSample Sample(WorldPosition position, WorldDefinition definition);
}

/// <summary>板块构造世界级过程的标记契约。</summary>
public interface ITectonicProcess : IWorldScaleProcess;

/// <summary>火山区域过程的标记契约。</summary>
public interface IVolcanicProcess : IRegionScaleProcess;

/// <summary>水力侵蚀区域过程的标记契约。</summary>
public interface IFluvialErosionProcess : IRegionScaleProcess;

/// <summary>重力滑塌区域过程的标记契约。</summary>
public interface IMassWastingProcess : IRegionScaleProcess;

/// <summary>冰川区域过程的标记契约。</summary>
public interface IGlacialProcess : IRegionScaleProcess;

/// <summary>海岸区域过程的标记契约。</summary>
public interface ICoastalProcess : IRegionScaleProcess;

/// <summary>风成区域过程的标记契约。</summary>
public interface IAeolianProcess : IRegionScaleProcess;

/// <summary>化学风化体素过程的标记契约。</summary>
public interface IChemicalWeatheringProcess : IVoxelScaleProcess;

/// <summary>地表水文区域过程的标记契约。</summary>
public interface ISurfaceHydrologyModel : IRegionScaleProcess;

/// <summary>泥沙输运区域过程的标记契约。</summary>
public interface ISedimentTransportProcess : IRegionScaleProcess;

/// <summary>均衡区域过程的标记契约。</summary>
public interface IIsostasyProcess : IRegionScaleProcess;

/// <summary>土壤形成体素过程的标记契约。</summary>
public interface ISoilFormationProcess : IVoxelScaleProcess;
