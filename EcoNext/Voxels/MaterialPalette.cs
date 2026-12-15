namespace EcoNext;

public sealed record VoxelMaterialDefinition(
    ushort Id,
    string Name,
    double Hardness,
    double Solubility,
    double TalusAngleDegrees,
    bool IsFluid = false,
    bool IsAir = false);

public static class VoxelMaterials
{
    public const ushort Air = 0;
    public const ushort Granite = 1;
    public const ushort Basalt = 2;
    public const ushort Sandstone = 3;
    public const ushort Limestone = 4;
    public const ushort Shale = 5;
    public const ushort Soil = 6;
    public const ushort Sand = 7;
    public const ushort Gravel = 8;
    public const ushort Snow = 9;
    public const ushort Ice = 10;
    public const ushort FreshWater = 11;
    public const ushort SaltWater = 12;
    public const ushort Clay = 13;
    public const ushort GrassSod = 14;
    public const ushort Andesite = 15;
    public const ushort Tuff = 16;
    public const ushort Marble = 17;
    public const ushort Gneiss = 18;
}

public sealed class MaterialPalette
{
    private readonly Dictionary<ushort, VoxelMaterialDefinition> _byId;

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

    public IReadOnlyList<VoxelMaterialDefinition> Materials { get; }
    public VoxelMaterialDefinition Get(ushort id) => _byId.TryGetValue(id, out var value)
        ? value
        : throw new ArgumentOutOfRangeException(nameof(id), $"Unknown material ID {id}.");
    public bool Contains(ushort id) => _byId.ContainsKey(id);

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
        new(VoxelMaterials.Gneiss, "Gneiss", 0.88, 0.01, 41)
    ]);
}
