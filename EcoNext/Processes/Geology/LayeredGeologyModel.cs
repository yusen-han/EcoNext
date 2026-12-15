namespace EcoNext.Processes
{
    public sealed class LayeredGeologyModel : IGeologyModel
    {
        public string Id => "terrain.geology.layered";
        public int Version => 2;
        public IReadOnlyList<string> ProvidedFields { get; } = ["field.lithology", "field.resistance"];

        public GeologySample Sample(GeologySampleContext context)
        {
            var definition = context.Definition;
            var seed = definition.Settings.Seed;
            var p = context.Position;
            var macro = context.MacroTerrain;
            var tectonic = context.Tectonics ?? default;
            var depth = Math.Max(0, macro.InitialElevationMeters - p.Z);

            var fold = Noise.Fbm2(p.X / 24000, p.Y / 24000, seed + 71, 4) * 240;
            var shear = Noise.Fbm2(p.X / 9000 + 17, p.Y / 16000, seed + 73, 3) * 65;
            var stratigraphic = p.Z + fold + shear + Math.Sin((p.X + p.Y * 0.7) / 17000) * 85;
            var layer = 0.5 + 0.5 * Math.Sin(stratigraphic / 125 * Math.Tau);
            var carbonateField = Noise.Fbm2(p.X / 26000, p.Y / 26000, seed + 79, 4) * 0.7 + layer * 0.3;
            var carbonate = Noise.SmoothStep(0.48, 0.76, carbonateField);

            var oceanic = macro.OceanicCrustFraction;
            // 造山带（会聚边界/强抬升）深部发生区域变质，洋壳以玄武岩为主。
            var orogenic = Noise.SmoothStep(0.0012, 0.0055, macro.UpliftRateMetersPerYear);
            var crystallineDepth = Noise.SmoothStep(-700, -2300, p.Z);
            var deep = Math.Max(crystallineDepth, Noise.SmoothStep(400, 1800, depth) * Math.Max(orogenic, 0.35));
            var metamorphic = Noise.Clamp01(
                orogenic * Noise.SmoothStep(150, 1200, depth) * (1 - oceanic * 0.6) + deep * 0.25);
            var volcanic = Noise.Clamp01(tectonic.VolcanicActivity);

            ushort material;
            if (oceanic > 0.72)
            {
                // 洋壳：玄武岩为主，浅表夹深海沉积（石灰岩/页岩）。
                material = depth < 120 && layer > 0.72
                    ? VoxelMaterials.Limestone
                    : depth < 200 && layer < 0.3
                        ? VoxelMaterials.Shale
                        : VoxelMaterials.Basalt;
            }
            else if (metamorphic > 0.58)
            {
                material = carbonate > 0.5 ? VoxelMaterials.Marble : VoxelMaterials.Gneiss;
            }
            else if (volcanic > 0.45 && depth < 420)
            {
                // 火山岩省：熔岩（玄武岩/安山岩）与凝灰岩互层。
                material = layer > 0.78
                    ? VoxelMaterials.Tuff
                    : volcanic > 0.7 && layer > 0.45
                        ? VoxelMaterials.Andesite
                        : VoxelMaterials.Basalt;
            }
            else if (deep > 0.78)
            {
                material = VoxelMaterials.Granite;
            }
            else if (carbonate > 0.58)
            {
                material = VoxelMaterials.Limestone;
            }
            else if (layer > 0.66)
            {
                material = VoxelMaterials.Sandstone;
            }
            else if (layer < 0.28)
            {
                material = VoxelMaterials.Shale;
            }
            else
            {
                material = VoxelMaterials.Granite;
            }

            var properties = Lithology.Of(material);
            var hardness = Noise.Clamp01(properties.Hardness + Noise.SmoothStep(0, 1500, depth) * 0.04);
            var grainSize = Math.Clamp(0.0004 + (1 - layer) * 0.018 + macro.SedimentSupply * 0.006, 0.0001, 0.08);
            var lithology = Lithology.Classify(material);
            if (lithology is LithologyClass.IgneousExtrusive or LithologyClass.IgneousIntrusive)
                grainSize = Math.Max(grainSize, properties.GrainSizeMeters);
            else if (lithology == LithologyClass.Metamorphic)
                grainSize = Math.Max(grainSize, properties.GrainSizeMeters * 0.5);

            return new GeologySample(hardness, properties.Solubility, properties.TalusAngleDegrees,
                stratigraphic, material, grainSize)
            {
                Lithology = lithology
            };
        }
    }
}
