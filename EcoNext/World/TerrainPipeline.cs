using System.Security.Cryptography;
using System.Text;
using EcoNext.Processes;

namespace EcoNext;

public sealed class TerrainPipeline
{
    internal TerrainPipeline(
        IMacroTerrainModel macroTerrain,
        IGeologyModel geology,
        IClimateModel climate,
        IAtmosphereModel? atmosphere,
        IOceanCirculationModel? oceanCirculation,
        IGroundwaterModel? groundwater,
        ITectonicModel? tectonics,
        MaterialPalette materialPalette,
        IEnumerable<IWorldScaleProcess> worldProcesses,
        IEnumerable<IRegionScaleProcess> regionProcesses,
        IEnumerable<IVoxelScaleProcess> voxelProcesses)
    {
        MacroTerrain = macroTerrain;
        Geology = geology;
        Climate = climate;
        Atmosphere = atmosphere;
        OceanCirculation = oceanCirculation;
        Groundwater = groundwater;
        Tectonics = tectonics;
        MaterialPalette = materialPalette;
        WorldScaleProcesses = worldProcesses.ToArray();
        RegionScaleProcesses = regionProcesses.ToArray();
        VoxelScaleProcesses = voxelProcesses.ToArray();
        Contracts = BuildContracts();
        Fingerprint = BuildFingerprint();
    }

    public IMacroTerrainModel MacroTerrain { get; }
    public IGeologyModel Geology { get; }
    public IClimateModel Climate { get; }
    public IAtmosphereModel? Atmosphere { get; }
    public IOceanCirculationModel? OceanCirculation { get; }
    public IGroundwaterModel? Groundwater { get; }
    public ITectonicModel? Tectonics { get; }
    public MaterialPalette MaterialPalette { get; }
    public IReadOnlyList<IWorldScaleProcess> WorldScaleProcesses { get; }
    public IReadOnlyList<IRegionScaleProcess> RegionScaleProcesses { get; }
    public IReadOnlyList<IVoxelScaleProcess> VoxelScaleProcesses { get; }
    public IReadOnlyList<TerrainProcessContract> Contracts { get; }
    public string Fingerprint { get; }

    public static TerrainPipeline CreateDefault() => TerrainPipelineBuilder.CreateDefault().Build();

    private IReadOnlyList<TerrainProcessContract> BuildContracts()
    {
        Type[] contractTypes =
        [
            typeof(IMacroTerrainModel), typeof(IGeologyModel), typeof(IClimateModel),
            typeof(IAtmosphereModel), typeof(IOceanCirculationModel), typeof(IGroundwaterModel),
            typeof(ITectonicProcess), typeof(IVolcanicProcess), typeof(IFluvialErosionProcess),
            typeof(IMassWastingProcess), typeof(IGlacialProcess), typeof(ICoastalProcess),
            typeof(IAeolianProcess), typeof(IChemicalWeatheringProcess), typeof(ISurfaceHydrologyModel),
            typeof(ISedimentTransportProcess), typeof(ISoilFormationProcess)
        ];
        var active = AllProcesses().ToArray();
        return contractTypes.Select(type => new TerrainProcessContract(
            type.Name,
            type,
            active.Any(type.IsInstanceOfType))).ToArray();
    }

    private IEnumerable<ITerrainProcess> AllProcesses()
    {
        yield return MacroTerrain;
        yield return Geology;
        yield return Climate;
        if (Atmosphere is not null) yield return Atmosphere;
        if (OceanCirculation is not null) yield return OceanCirculation;
        if (Groundwater is not null) yield return Groundwater;
        if (Tectonics is ITerrainProcess tectonicProcess) yield return tectonicProcess;
        foreach (var process in WorldScaleProcesses) yield return process;
        foreach (var process in RegionScaleProcesses) yield return process;
        foreach (var process in VoxelScaleProcesses) yield return process;
    }

    private string BuildFingerprint()
    {
        var processes = AllProcesses().OrderBy(p => p.Id, StringComparer.Ordinal)
            .Select(p => $"{p.Id}:{p.Version}");
        var materials = MaterialPalette.Materials.OrderBy(m => m.Id)
            .Select(m => FormattableString.Invariant($"{m.Id}:{m.Name}:{m.Hardness:R}:{m.Solubility:R}:{m.TalusAngleDegrees:R}"));
        var text = string.Join('|', processes.Concat(materials));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }
}

public sealed class TerrainPipelineBuilder
{
    private IMacroTerrainModel? _macroTerrain;
    private IGeologyModel _geology = new LayeredGeologyModel();
    private IClimateModel _climate = new AnalyticClimateModel();
    private IAtmosphereModel? _atmosphere;
    private IOceanCirculationModel? _oceanCirculation;
    private IGroundwaterModel? _groundwater;
    private ITectonicModel? _tectonics;
    private MaterialPalette _materialPalette = MaterialPalette.Default;
    private readonly List<IWorldScaleProcess> _worldProcesses = [];
    private readonly List<IRegionScaleProcess> _regionProcesses = [];
    private readonly List<IVoxelScaleProcess> _voxelProcesses = [];

    public static TerrainPipelineBuilder CreateDefault()
    {
        var builder = new TerrainPipelineBuilder();
        builder.UseTectonicModel(new PlateTectonicsModel());
        builder.UseAtmosphereModel(new AnalyticAtmosphereModel());
        builder.UseOceanCirculationModel(new AnalyticOceanCirculationModel());
        builder.UseGroundwaterModel(new AnalyticGroundwaterModel());
        builder.AddRegionScaleProcess(new RegionInitializationProcess());
        builder.AddRegionScaleProcess(new VolcanicProcess());
        builder.AddRegionScaleProcess(new FluvialErosionProcess());
        builder.AddRegionScaleProcess(new MassWastingProcess());
        builder.AddRegionScaleProcess(new CoastalErosionProcess());
        builder.AddRegionScaleProcess(new GlacialErosionProcess());
        builder.AddRegionScaleProcess(new AeolianErosionProcess());
        builder.AddRegionScaleProcess(new GroundwaterProcess());
        builder.AddRegionScaleProcess(new SurfaceHydrologyProcess());
        builder.AddVoxelScaleProcess(new VoxelDensityProcess());
        builder.AddVoxelScaleProcess(new VoxelMaterialProcess());
        builder.AddVoxelScaleProcess(new KarstChemicalWeatheringProcess());
        return builder;
    }

    public TerrainPipelineBuilder UseMacroTerrainModel(IMacroTerrainModel model) { _macroTerrain = model ?? throw new ArgumentNullException(nameof(model)); return this; }
    public TerrainPipelineBuilder UseTectonicModel(ITectonicModel? model) { _tectonics = model; return this; }
    public TerrainPipelineBuilder UseGeologyModel(IGeologyModel model) { _geology = model ?? throw new ArgumentNullException(nameof(model)); return this; }
    public TerrainPipelineBuilder UseClimateModel(IClimateModel model) { _climate = model ?? throw new ArgumentNullException(nameof(model)); return this; }
    public TerrainPipelineBuilder UseAtmosphereModel(IAtmosphereModel? model) { _atmosphere = model; return this; }
    public TerrainPipelineBuilder UseOceanCirculationModel(IOceanCirculationModel? model) { _oceanCirculation = model; return this; }
    public TerrainPipelineBuilder UseGroundwaterModel(IGroundwaterModel? model) { _groundwater = model; return this; }
    public TerrainPipelineBuilder UseMaterialPalette(MaterialPalette palette) { _materialPalette = palette ?? throw new ArgumentNullException(nameof(palette)); return this; }

    public TerrainPipelineBuilder AddWorldScaleProcess(IWorldScaleProcess process) { _worldProcesses.Add(process ?? throw new ArgumentNullException(nameof(process))); return this; }
    public TerrainPipelineBuilder AddRegionScaleProcess(IRegionScaleProcess process) { _regionProcesses.Add(process ?? throw new ArgumentNullException(nameof(process))); return this; }
    public TerrainPipelineBuilder AddVoxelScaleProcess(IVoxelScaleProcess process) { _voxelProcesses.Add(process ?? throw new ArgumentNullException(nameof(process))); return this; }

    public TerrainPipelineBuilder ReplaceRegionProcess(string id, IRegionScaleProcess process)
    {
        var index = _regionProcesses.FindIndex(p => p.Id == id);
        if (index < 0) throw new ArgumentException($"No region process with ID '{id}' is registered.", nameof(id));
        _regionProcesses[index] = process ?? throw new ArgumentNullException(nameof(process));
        return this;
    }

    public TerrainPipelineBuilder ReplaceVoxelProcess(string id, IVoxelScaleProcess process)
    {
        var index = _voxelProcesses.FindIndex(p => p.Id == id);
        if (index < 0) throw new ArgumentException($"No voxel process with ID '{id}' is registered.", nameof(id));
        _voxelProcesses[index] = process ?? throw new ArgumentNullException(nameof(process));
        return this;
    }

    public TerrainPipelineBuilder RemoveProcess(string id)
    {
        var removed = _worldProcesses.RemoveAll(p => p.Id == id) + _regionProcesses.RemoveAll(p => p.Id == id) +
                      _voxelProcesses.RemoveAll(p => p.Id == id);
        if (removed == 0) throw new ArgumentException($"No process with ID '{id}' is registered.", nameof(id));
        return this;
    }

    public TerrainPipeline Build()
    {
        var macroTerrain = _macroTerrain ?? new ContinuousMacroTerrainModel(_tectonics);
        var all = new List<ITerrainProcess> { macroTerrain, _geology, _climate };
        if (_atmosphere is not null) all.Add(_atmosphere);
        if (_oceanCirculation is not null) all.Add(_oceanCirculation);
        if (_groundwater is not null) all.Add(_groundwater);
        if (_tectonics is ITerrainProcess tectonicProcess) all.Add(tectonicProcess);
        all.AddRange(_worldProcesses);
        all.AddRange(_regionProcesses);
        all.AddRange(_voxelProcesses);
        ValidateAndSort(all, out var order);
        return new TerrainPipeline(
            macroTerrain, _geology, _climate, _atmosphere, _oceanCirculation, _groundwater, _tectonics, _materialPalette,
            _worldProcesses.OrderBy(p => order[p.Id]),
            _regionProcesses.OrderBy(p => order[p.Id]),
            _voxelProcesses.OrderBy(p => order[p.Id]));
    }

    private static void ValidateAndSort(List<ITerrainProcess> processes, out Dictionary<string, int> order)
    {
        var byId = new Dictionary<string, ITerrainProcess>(StringComparer.Ordinal);
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var process in processes)
        {
            ArgumentNullException.ThrowIfNull(process);
            if (string.IsNullOrWhiteSpace(process.Id)) throw new InvalidOperationException("Process IDs cannot be empty.");
            if (!byId.TryAdd(process.Id, process)) throw new InvalidOperationException($"Duplicate process ID '{process.Id}'.");
            foreach (var field in process.ProvidedFields)
            {
                if (fields.TryGetValue(field, out var owner))
                    throw new InvalidOperationException($"Field '{field}' is provided by both '{owner}' and '{process.Id}'.");
                fields.Add(field, process.Id);
            }
        }

        foreach (var process in processes)
        foreach (var dependency in process.Dependencies)
            if (!byId.ContainsKey(dependency))
                throw new InvalidOperationException($"Process '{process.Id}' requires missing process '{dependency}'.");

        var state = new Dictionary<string, int>(StringComparer.Ordinal);
        var sorted = new List<ITerrainProcess>(processes.Count);
        foreach (var process in processes) Visit(process.Id, byId, state, sorted);
        order = sorted.Select((process, index) => (process.Id, index))
            .ToDictionary(item => item.Id, item => item.index, StringComparer.Ordinal);
    }

    private static void Visit(string id, Dictionary<string, ITerrainProcess> processes,
        Dictionary<string, int> state, List<ITerrainProcess> sorted)
    {
        if (state.TryGetValue(id, out var value))
        {
            if (value == 1) throw new InvalidOperationException($"A process dependency cycle includes '{id}'.");
            if (value == 2) return;
        }
        state[id] = 1;
        foreach (var dependency in processes[id].Dependencies) Visit(dependency, processes, state, sorted);
        state[id] = 2;
        sorted.Add(processes[id]);
    }
}
