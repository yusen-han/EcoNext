namespace EcoNext;

/// <summary>描述地形过程已实现的功能及耦合能力。</summary>
public sealed record TerrainProcessCapabilities
{
    /// <summary>获取默认能力集：过程已实现，不支持季节、天气或额外耦合。</summary>
    public static TerrainProcessCapabilities Implemented { get; } = new();

    /// <summary>指示过程是否具有真实实现；占位过程应返回 false。</summary>
    public bool IsImplemented { get; init; } = true;

    /// <summary>指示过程是否支持季节变化。</summary>
    public bool SupportsSeasons { get; init; }

    /// <summary>指示过程是否支持短期天气变化。</summary>
    public bool SupportsWeather { get; init; }

    /// <summary>指示过程是否支持海洋耦合。</summary>
    public bool SupportsOceanCoupling { get; init; }

    /// <summary>指示过程是否依赖非本地排水边界状态。</summary>
    public bool RequiresNonLocalDrainage { get; init; }

    /// <summary>指示过程是否使用按地貌类型套用的形态模板；默认管线中的过程必须为 false。</summary>
    public bool UsesMorphologyTemplate { get; init; }

    /// <summary>声明尚未物理化的能力缺口（例如留待后续版本替换的经验关系）；完全物理化时为 null。</summary>
    public string? UnimplementedScope { get; init; }

    /// <summary>指示过程是否参与气候↔地形、水文↔侵蚀耦合闭环的重复执行（需保证跨轮次幂等或按轮次分摊时间）。</summary>
    public bool ParticipatesInCoupling { get; init; }
}

/// <summary>所有可注册地形模型与过程的公共元数据契约。</summary>
public interface ITerrainProcess
{
    /// <summary>获取稳定且在当前管线中唯一的过程标识。</summary>
    string Id { get; }

    /// <summary>获取过程版本；输出行为变化时应递增。</summary>
    int Version { get; }

    /// <summary>获取必须先执行的过程标识列表。</summary>
    IReadOnlyList<string> Dependencies => Array.Empty<string>();

    /// <summary>获取由本过程提供且不得与其他过程冲突的字段名。</summary>
    IReadOnlyList<string> ProvidedFields => Array.Empty<string>();

    /// <summary>获取过程能力标记。</summary>
    TerrainProcessCapabilities Capabilities => TerrainProcessCapabilities.Implemented;
}

/// <summary>在世界会话创建时执行的世界级过程。</summary>
public interface IWorldScaleProcess : ITerrainProcess
{
    /// <summary>对指定世界上下文执行过程。</summary>
    void Execute(WorldScaleContext context, CancellationToken cancellationToken);
}

/// <summary>在固定模拟区网格上执行的区域级过程。</summary>
public interface IRegionScaleProcess : ITerrainProcess
{
    /// <summary>对指定模拟区上下文执行过程。</summary>
    void Execute(RegionScaleContext context, CancellationToken cancellationToken);
}

/// <summary>在单个区块的完整体素存储上执行的体素级过程。</summary>
public interface IVoxelScaleProcess : ITerrainProcess
{
    /// <summary>对指定区块构建上下文执行过程。</summary>
    void Execute(VoxelBuildContext context, CancellationToken cancellationToken);
}

/// <summary>报告一个扩展契约及其当前实现状态。</summary>
/// <param name="Name">契约名称。</param>
/// <param name="ContractType">契约接口类型。</param>
/// <param name="IsImplemented">是否存在标记为已实现的注册过程。</param>
public sealed record TerrainProcessContract(string Name, Type ContractType, bool IsImplemented);
