namespace EcoNext;

public interface IMacroTerrainModel : ITerrainProcess
{
    MacroTerrainSample Sample(WorldPosition position, WorldDefinition definition);
}

public interface IGeologyModel : ITerrainProcess
{
    GeologySample Sample(GeologySampleContext context);
}

public interface IClimateModel : ITerrainProcess
{
    ClimateSample Sample(ClimateSampleContext context);
}

public interface IAtmosphereModel : ITerrainProcess
{
    AtmosphereSample Sample(ClimateSampleContext context);
}

public interface IOceanCirculationModel : ITerrainProcess
{
    OceanCurrentSample Sample(WorldPosition position, double time, WorldDefinition definition);
}

public interface IGroundwaterModel : ITerrainProcess
{
    GroundwaterSample Sample(GroundwaterSampleContext context);
}

public interface ITectonicModel
{
    TectonicSample Sample(WorldPosition position, WorldDefinition definition);
}

public interface ITectonicProcess : IWorldScaleProcess;
public interface IVolcanicProcess : IRegionScaleProcess;
public interface IFluvialErosionProcess : IRegionScaleProcess;
public interface IMassWastingProcess : IRegionScaleProcess;
public interface IGlacialProcess : IRegionScaleProcess;
public interface ICoastalProcess : IRegionScaleProcess;
public interface IAeolianProcess : IRegionScaleProcess;
public interface IChemicalWeatheringProcess : IVoxelScaleProcess;
public interface ISurfaceHydrologyModel : IRegionScaleProcess;
public interface ISedimentTransportProcess : IRegionScaleProcess;
public interface ISoilFormationProcess : IVoxelScaleProcess;
