namespace EcoNext.Processes
{
    public sealed class LayeredGeologyModel : IGeologyModel
    {
        public string Id => "terrain.geology.layered";
        public int Version => 1;
        public IReadOnlyList<string> ProvidedFields { get; } = ["field.lithology", "field.resistance"];

        public GeologySample Sample(GeologySampleContext context)
        {
            var definition = context.Definition;
            var seed = definition.Settings.Seed;
            var p = context.Position;
            var fold = Noise.Fbm2(p.X / 24000, p.Y / 24000, seed + 71, 4) * 240;
            var shear = Noise.Fbm2(p.X / 9000 + 17, p.Y / 16000, seed + 73, 3) * 65;
            var stratigraphic = p.Z + fold + shear + Math.Sin((p.X + p.Y * 0.7) / 17000) * 85;
            var layer = 0.5 + 0.5 * Math.Sin(stratigraphic / 125 * Math.Tau);
            var carbonateField = Noise.Fbm2(p.X / 26000, p.Y / 26000, seed + 79, 4) * 0.7 + layer * 0.3;
            var carbonate = Noise.SmoothStep(0.48, 0.76, carbonateField);
            var crystallineDepth = Noise.SmoothStep(-700, -2300, p.Z);
            var hardness = Noise.Clamp01(0.3 + layer * 0.25 + crystallineDepth * 0.35 - carbonate * 0.15);
            var solubility = Noise.Clamp01(carbonate * (1 - crystallineDepth) * 0.95);
            var talus = 27 + hardness * 17;
            var grainSize = Math.Clamp(0.0004 + (1 - layer) * 0.018 + context.MacroTerrain.SedimentSupply * 0.006,
                0.0001, 0.08);
            ushort material;
            if (context.MacroTerrain.OceanicCrustFraction > 0.72 || crystallineDepth > 0.78)
                material = context.MacroTerrain.OceanicCrustFraction > 0.72 ? VoxelMaterials.Basalt : VoxelMaterials.Granite;
            else if (carbonate > 0.58)
                material = VoxelMaterials.Limestone;
            else if (layer > 0.66)
                material = VoxelMaterials.Sandstone;
            else if (layer < 0.28)
                material = VoxelMaterials.Shale;
            else
                material = VoxelMaterials.Granite;
            return new GeologySample(hardness, solubility, talus, stratigraphic, material, grainSize);
        }
    }
}
