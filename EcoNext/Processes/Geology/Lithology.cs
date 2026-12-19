namespace EcoNext.Processes;

internal readonly record struct LithologyProperties(
    double Hardness,
    double Solubility,
    double TalusAngleDegrees,
    double GrainSizeMeters,
    double Permeability);

/// <summary>岩性分型：材料对应的岩石力学/溶蚀/渗透性质与岩性大类。</summary>
internal static class Lithology
{
    public static LithologyProperties Of(ushort materialId) => materialId switch
    {
        VoxelMaterials.Granite => new(0.92, 0.01, 42, 0.03, 0.05),
        VoxelMaterials.Basalt => new(0.86, 0.02, 40, 0.025, 0.16),
        VoxelMaterials.Andesite => new(0.80, 0.03, 39, 0.02, 0.12),
        VoxelMaterials.Tuff => new(0.30, 0.05, 32, 0.006, 0.42),
        VoxelMaterials.Marble => new(0.62, 0.82, 39, 0.02, 0.14),
        VoxelMaterials.Gneiss => new(0.88, 0.01, 41, 0.025, 0.04),
        VoxelMaterials.Sandstone => new(0.48, 0.08, 34, 0.008, 0.55),
        VoxelMaterials.Limestone => new(0.58, 0.90, 38, 0.004, 0.50),
        VoxelMaterials.Shale => new(0.35, 0.04, 29, 0.0008, 0.08),
        VoxelMaterials.RockSalt => new(0.25, 0.95, 38, 0.01, 0.02),
        VoxelMaterials.Gypsum => new(0.30, 0.75, 36, 0.008, 0.05),
        VoxelMaterials.OrganicMudstone => new(0.30, 0.05, 30, 0.0006, 0.06),
        VoxelMaterials.Alluvium => new(0.12, 0.02, 28, 0.006, 0.45),
        VoxelMaterials.Proluvium => new(0.22, 0.03, 36, 0.03, 0.35),
        VoxelMaterials.Calcite => new(0.55, 0.85, 35, 0.002, 0.45),
        _ => new(0.5, 0.05, 35, 0.005, 0.25)
    };

    public static LithologyClass Classify(ushort materialId) => materialId switch
    {
        VoxelMaterials.Granite => LithologyClass.IgneousIntrusive,
        VoxelMaterials.Basalt or VoxelMaterials.Andesite or VoxelMaterials.Tuff => LithologyClass.IgneousExtrusive,
        VoxelMaterials.Marble or VoxelMaterials.Gneiss => LithologyClass.Metamorphic,
        _ => LithologyClass.Sedimentary
    };
}
