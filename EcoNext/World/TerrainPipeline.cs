using System.Security.Cryptography;
using System.Text;
using EcoNext.Processes;

namespace EcoNext;

/// <summary>经过依赖与字段冲突校验的不可变地形过程管线。</summary>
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

    /// <summary>获取宏观地形模型。</summary>
    public IMacroTerrainModel MacroTerrain { get; }
    /// <summary>获取地质模型。</summary>
    public IGeologyModel Geology { get; }
    /// <summary>获取气候模型。</summary>
    public IClimateModel Climate { get; }
    /// <summary>获取可选大气模型。</summary>
    public IAtmosphereModel? Atmosphere { get; }
    /// <summary>获取可选洋流模型。</summary>
    public IOceanCirculationModel? OceanCirculation { get; }
    /// <summary>获取可选地下水解析模型。</summary>
    public IGroundwaterModel? Groundwater { get; }
    /// <summary>获取可选板块构造模型。</summary>
    public ITectonicModel? Tectonics { get; }
    /// <summary>获取区块材料调色板。</summary>
    public MaterialPalette MaterialPalette { get; }
    /// <summary>获取按依赖拓扑排序的世界级过程。</summary>
    public IReadOnlyList<IWorldScaleProcess> WorldScaleProcesses { get; }
    /// <summary>获取按依赖拓扑排序的区域级过程。</summary>
    public IReadOnlyList<IRegionScaleProcess> RegionScaleProcesses { get; }
    /// <summary>获取按依赖拓扑排序的体素级过程。</summary>
    public IReadOnlyList<IVoxelScaleProcess> VoxelScaleProcesses { get; }
    /// <summary>获取各扩展契约的实现状态。</summary>
    public IReadOnlyList<TerrainProcessContract> Contracts { get; }
    /// <summary>获取由过程 ID、版本和材料属性计算的管线指纹。</summary>
    public string Fingerprint { get; }

    /// <summary>创建包含全部默认地貌过程的管线。</summary>
    public static TerrainPipeline CreateDefault() => TerrainPipelineBuilder.CreateDefault().Build();

    /// <summary>
    /// 创建旧版结构管线：包含旧版形态模板火山过程与曲流经验偏移，不得用于新世界；
    /// v0.6 噪声优化后输出基线已更新，不再保证与 v0.3 逐字节一致。
    /// </summary>
    public static TerrainPipeline CreateLegacyV03() => TerrainPipelineBuilder.CreateLegacyV03().Build();

    private IReadOnlyList<TerrainProcessContract> BuildContracts()
    {
        Type[] contractTypes =
        [
            typeof(IMacroTerrainModel), typeof(IGeologyModel), typeof(IClimateModel),
            typeof(IAtmosphereModel), typeof(IOceanCirculationModel), typeof(IGroundwaterModel),
            typeof(ITectonicProcess), typeof(IVolcanicProcess), typeof(IFluvialErosionProcess),
            typeof(IMassWastingProcess), typeof(IGlacialProcess), typeof(ICoastalProcess),
            typeof(IAeolianProcess), typeof(IChemicalWeatheringProcess), typeof(ISurfaceHydrologyModel),
            typeof(ISedimentTransportProcess), typeof(ISoilFormationProcess), typeof(IIsostasyProcess)
        ];
        var active = AllProcesses().ToArray();
        return contractTypes.Select(type => new TerrainProcessContract(
            type.Name,
            type,
            active.Any(process => type.IsInstanceOfType(process) && process.Capabilities.IsImplemented))).ToArray();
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

/// <summary>配置、替换并校验地形模型与分层过程的可变构建器。</summary>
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

    /// <summary>创建注册全部默认模型与过程的构建器。</summary>
    public static TerrainPipelineBuilder CreateDefault()
    {
        var builder = new TerrainPipelineBuilder();
        builder.UseTectonicModel(new PlateTectonicsModel());
        builder.UseAtmosphereModel(new AnalyticAtmosphereModel());
        builder.UseOceanCirculationModel(new AnalyticOceanCirculationModel());
        builder.UseGroundwaterModel(new AnalyticGroundwaterModel());
        builder.AddRegionScaleProcess(new RegionInitializationProcess());
        builder.AddRegionScaleProcess(new MagmaEruptionProcess());
        builder.AddRegionScaleProcess(new FluvialErosionProcess());
        builder.AddRegionScaleProcess(new MassWastingProcess());
        builder.AddRegionScaleProcess(new CoastalErosionProcess());
        builder.AddRegionScaleProcess(new GlacialErosionProcess());
        builder.AddRegionScaleProcess(new AeolianErosionProcess());
        builder.AddRegionScaleProcess(new GroundwaterProcess());
        builder.AddRegionScaleProcess(new SurfaceHydrologyProcess());
        builder.AddRegionScaleProcess(new MeanderMigrationProcess());
        builder.AddRegionScaleProcess(new IsostasyProcess());
        builder.AddRegionScaleProcess(new SoilProcess());
        builder.AddRegionScaleProcess(new EnvironmentProcess());
        builder.AddVoxelScaleProcess(new VoxelDensityProcess());
        builder.AddVoxelScaleProcess(new VoxelMaterialProcess());
        builder.AddVoxelScaleProcess(new KarstChemicalWeatheringProcess());
        builder.AddVoxelScaleProcess(new SpeleothemProcess());
        builder.AddVoxelScaleProcess(new AeolianAbrasionProcess());
        return builder;
    }

    /// <summary>
    /// 创建旧版结构构建器（旧版形态模板火山、曲流经验偏移、无均衡/成岩/土壤过程）。
    /// </summary>
    public static TerrainPipelineBuilder CreateLegacyV03()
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
        builder.AddRegionScaleProcess(new SurfaceHydrologyProcess { LegacyMeanderOffsetEnabled = true });
        builder.AddVoxelScaleProcess(new VoxelDensityProcess());
        builder.AddVoxelScaleProcess(new VoxelMaterialProcess());
        builder.AddVoxelScaleProcess(new KarstChemicalWeatheringProcess());
        return builder;
    }

    /// <summary>设置宏观地形模型。</summary>
    public TerrainPipelineBuilder UseMacroTerrainModel(IMacroTerrainModel model) { _macroTerrain = model ?? throw new ArgumentNullException(nameof(model)); return this; }
    /// <summary>设置板块构造模型；传入 null 可移除。</summary>
    public TerrainPipelineBuilder UseTectonicModel(ITectonicModel? model) { _tectonics = model; return this; }
    /// <summary>设置地质模型。</summary>
    public TerrainPipelineBuilder UseGeologyModel(IGeologyModel model) { _geology = model ?? throw new ArgumentNullException(nameof(model)); return this; }
    /// <summary>设置气候模型。</summary>
    public TerrainPipelineBuilder UseClimateModel(IClimateModel model) { _climate = model ?? throw new ArgumentNullException(nameof(model)); return this; }
    /// <summary>设置大气模型；传入 null 可移除。</summary>
    public TerrainPipelineBuilder UseAtmosphereModel(IAtmosphereModel? model) { _atmosphere = model; return this; }
    /// <summary>设置洋流模型；传入 null 可移除。</summary>
    public TerrainPipelineBuilder UseOceanCirculationModel(IOceanCirculationModel? model) { _oceanCirculation = model; return this; }
    /// <summary>设置地下水解析模型；传入 null 可移除。</summary>
    public TerrainPipelineBuilder UseGroundwaterModel(IGroundwaterModel? model) { _groundwater = model; return this; }
    /// <summary>设置材料调色板。</summary>
    public TerrainPipelineBuilder UseMaterialPalette(MaterialPalette palette) { _materialPalette = palette ?? throw new ArgumentNullException(nameof(palette)); return this; }

    /// <summary>追加世界级过程。</summary>
    public TerrainPipelineBuilder AddWorldScaleProcess(IWorldScaleProcess process) { _worldProcesses.Add(process ?? throw new ArgumentNullException(nameof(process))); return this; }
    /// <summary>追加区域级过程。</summary>
    public TerrainPipelineBuilder AddRegionScaleProcess(IRegionScaleProcess process) { _regionProcesses.Add(process ?? throw new ArgumentNullException(nameof(process))); return this; }
    /// <summary>追加体素级过程。</summary>
    public TerrainPipelineBuilder AddVoxelScaleProcess(IVoxelScaleProcess process) { _voxelProcesses.Add(process ?? throw new ArgumentNullException(nameof(process))); return this; }

    /// <summary>按稳定 ID 替换已注册的区域级过程。</summary>
    public TerrainPipelineBuilder ReplaceRegionProcess(string id, IRegionScaleProcess process)
    {
        var index = _regionProcesses.FindIndex(p => p.Id == id);
        if (index < 0) throw new ArgumentException($"No region process with ID '{id}' is registered.", nameof(id));
        _regionProcesses[index] = process ?? throw new ArgumentNullException(nameof(process));
        return this;
    }

    /// <summary>按稳定 ID 替换已注册的体素级过程。</summary>
    public TerrainPipelineBuilder ReplaceVoxelProcess(string id, IVoxelScaleProcess process)
    {
        var index = _voxelProcesses.FindIndex(p => p.Id == id);
        if (index < 0) throw new ArgumentException($"No voxel process with ID '{id}' is registered.", nameof(id));
        _voxelProcesses[index] = process ?? throw new ArgumentNullException(nameof(process));
        return this;
    }

    /// <summary>按稳定 ID 移除已注册的过程；Build 会验证由此产生的缺失依赖。</summary>
    public TerrainPipelineBuilder RemoveProcess(string id)
    {
        var removed = _worldProcesses.RemoveAll(p => p.Id == id) + _regionProcesses.RemoveAll(p => p.Id == id) +
                      _voxelProcesses.RemoveAll(p => p.Id == id);
        if (removed == 0) throw new ArgumentException($"No process with ID '{id}' is registered.", nameof(id));
        return this;
    }

    /// <summary>验证 ID、字段、缺失依赖和循环依赖，并生成不可变管线。</summary>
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
