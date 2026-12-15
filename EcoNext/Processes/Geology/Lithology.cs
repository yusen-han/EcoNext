namespace EcoNext.Processes;

internal readonly record struct LithologyProperties(
    double Hardness,
    double Solubility,
    double TalusAngleDegrees,
    double GrainSizeMeters);

/// <summary>岩性分型：材料对应的岩石力学/溶蚀性质与岩性大类。</summary>
internal static class Lithology
{
    public static LithologyProperties Of(ushort materialId) => materialId switch
    {
        VoxelMaterials.Granite => new(0.92, 0.01, 42, 0.03),
        VoxelMaterials.Basalt => new(0.86, 0.02, 40, 0.025),
        VoxelMaterials.Andesite => new(0.80, 0.03, 39, 0.02),
        VoxelMaterials.Tuff => new(0.30, 0.05, 32, 0.006),
        VoxelMaterials.Marble => new(0.62, 0.82, 39, 0.02),
        VoxelMaterials.Gneiss => new(0.88, 0.01, 41, 0.025),
        VoxelMaterials.Sandstone => new(0.48, 0.08, 34, 0.008),
        VoxelMaterials.Limestone => new(0.58, 0.90, 38, 0.004),
        VoxelMaterials.Shale => new(0.35, 0.04, 29, 0.0008),
        _ => new(0.5, 0.05, 35, 0.005)
    };

    public static LithologyClass Classify(ushort materialId) => materialId switch
    {
        VoxelMaterials.Granite => LithologyClass.IgneousIntrusive,
        VoxelMaterials.Basalt or VoxelMaterials.Andesite or VoxelMaterials.Tuff => LithologyClass.IgneousExtrusive,
        VoxelMaterials.Marble or VoxelMaterials.Gneiss => LithologyClass.Metamorphic,
        _ => LithologyClass.Sedimentary
    };
}
