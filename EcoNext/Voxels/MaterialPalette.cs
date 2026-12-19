namespace EcoNext;

/// <summary>一种体素材料及其物理属性。</summary>
/// <param name="Id">稳定材料 ID。</param>
/// <param name="Name">材料名称。</param>
/// <param name="Hardness">硬度。</param>
/// <param name="Solubility">溶解度。</param>
/// <param name="TalusAngleDegrees">安息角，单位度。</param>
/// <param name="IsFluid">是否为流体。</param>
/// <param name="IsAir">是否为空气。</param>
public sealed record VoxelMaterialDefinition(
    ushort Id,
    string Name,
    double Hardness,
    double Solubility,
    double TalusAngleDegrees,
    bool IsFluid = false,
    bool IsAir = false);

/// <summary>内置材料调色板使用的稳定材料 ID。</summary>
public static class VoxelMaterials
{
    /// <summary>空气。</summary>
    public const ushort Air = 0;
    /// <summary>花岗岩。</summary>
    public const ushort Granite = 1;
    /// <summary>玄武岩。</summary>
    public const ushort Basalt = 2;
    /// <summary>砂岩。</summary>
    public const ushort Sandstone = 3;
    /// <summary>石灰岩。</summary>
    public const ushort Limestone = 4;
    /// <summary>页岩。</summary>
    public const ushort Shale = 5;
    /// <summary>土壤。</summary>
    public const ushort Soil = 6;
    /// <summary>沙。</summary>
    public const ushort Sand = 7;
    /// <summary>砾石。</summary>
    public const ushort Gravel = 8;
    /// <summary>雪。</summary>
    public const ushort Snow = 9;
    /// <summary>冰。</summary>
    public const ushort Ice = 10;
    /// <summary>淡水。</summary>
    public const ushort FreshWater = 11;
    /// <summary>咸水。</summary>
    public const ushort SaltWater = 12;
    /// <summary>黏土。</summary>
    public const ushort Clay = 13;
    /// <summary>草皮。</summary>
    public const ushort GrassSod = 14;
    /// <summary>安山岩。</summary>
    public const ushort Andesite = 15;
    /// <summary>凝灰岩。</summary>
    public const ushort Tuff = 16;
    /// <summary>大理岩。</summary>
    public const ushort Marble = 17;
    /// <summary>片麻岩。</summary>
    public const ushort Gneiss = 18;
    /// <summary>岩盐（石盐）。</summary>
    public const ushort RockSalt = 19;
    /// <summary>石膏。</summary>
    public const ushort Gypsum = 20;
    /// <summary>含有机质泥岩。</summary>
    public const ushort OrganicMudstone = 21;
    /// <summary>冲积物。</summary>
    public const ushort Alluvium = 22;
    /// <summary>洪积物。</summary>
    public const ushort Proluvium = 23;
    /// <summary>次生方解石（洞穴沉积：石钟乳/石笋/石柱）。</summary>
    public const ushort Calcite = 24;
}

/// <summary>按稳定 ID 索引的体素材料集合。</summary>
public sealed class MaterialPalette
{
    private readonly Dictionary<ushort, VoxelMaterialDefinition> _byId;

    /// <summary>创建调色板并验证空气、唯一 ID 和材料名称。</summary>
    public MaterialPalette(IEnumerable<VoxelMaterialDefinition> materials)
    {
        ArgumentNullException.ThrowIfNull(materials);
        Materials = materials.ToArray();
        if (Materials.Count == 0) throw new ArgumentException("At least one material is required.", nameof(materials));
        _byId = new Dictionary<ushort, VoxelMaterialDefinition>();
        foreach (var material in Materials)
        {
            if (string.IsNullOrWhiteSpace(material.Name)) throw new ArgumentException("Material names cannot be empty.");
            if (!_byId.TryAdd(material.Id, material)) throw new ArgumentException($"Duplicate material ID {material.Id}.");
        }
        if (!_byId.ContainsKey(VoxelMaterials.Air)) throw new ArgumentException("The palette must define air with ID 0.");
    }

    /// <summary>获取调色板中的全部材料。</summary>
    public IReadOnlyList<VoxelMaterialDefinition> Materials { get; }
    /// <summary>按 ID 取得材料；未知 ID 抛出异常。</summary>
    public VoxelMaterialDefinition Get(ushort id) => _byId.TryGetValue(id, out var value)
        ? value
        : throw new ArgumentOutOfRangeException(nameof(id), $"Unknown material ID {id}.");
    /// <summary>判断调色板是否包含指定材料 ID。</summary>
    public bool Contains(ushort id) => _byId.ContainsKey(id);

    /// <summary>获取包含全部内置材料的默认调色板。</summary>
    public static MaterialPalette Default { get; } = new(
    [
        new(VoxelMaterials.Air, "Air", 0, 0, 0, IsAir: true),
        new(VoxelMaterials.Granite, "Granite", 0.92, 0.01, 42),
        new(VoxelMaterials.Basalt, "Basalt", 0.86, 0.02, 40),
        new(VoxelMaterials.Sandstone, "Sandstone", 0.48, 0.08, 34),
        new(VoxelMaterials.Limestone, "Limestone", 0.58, 0.9, 38),
        new(VoxelMaterials.Shale, "Shale", 0.35, 0.04, 29),
        new(VoxelMaterials.Soil, "Soil", 0.12, 0.03, 30),
        new(VoxelMaterials.Sand, "Sand", 0.08, 0, 32),
        new(VoxelMaterials.Gravel, "Gravel", 0.2, 0.02, 36),
        new(VoxelMaterials.Snow, "Snow", 0.04, 0, 28),
        new(VoxelMaterials.Ice, "Ice", 0.3, 0, 36),
        new(VoxelMaterials.FreshWater, "Fresh water", 0, 0, 0, IsFluid: true),
        new(VoxelMaterials.SaltWater, "Salt water", 0, 0, 0, IsFluid: true),
        new(VoxelMaterials.Clay, "Clay", 0.1, 0.02, 24),
        new(VoxelMaterials.GrassSod, "Grass sod", 0.14, 0.03, 31),
        new(VoxelMaterials.Andesite, "Andesite", 0.8, 0.03, 39),
        new(VoxelMaterials.Tuff, "Tuff", 0.3, 0.05, 32),
        new(VoxelMaterials.Marble, "Marble", 0.62, 0.82, 39),
        new(VoxelMaterials.Gneiss, "Gneiss", 0.88, 0.01, 41),
        new(VoxelMaterials.RockSalt, "Rock salt", 0.25, 0.95, 38),
        new(VoxelMaterials.Gypsum, "Gypsum", 0.3, 0.75, 36),
        new(VoxelMaterials.OrganicMudstone, "Organic mudstone", 0.3, 0.05, 30),
        new(VoxelMaterials.Alluvium, "Alluvium", 0.12, 0.02, 28),
        new(VoxelMaterials.Proluvium, "Proluvium", 0.22, 0.03, 36),
        new(VoxelMaterials.Calcite, "Calcite", 0.55, 0.85, 35)
    ]);
}
