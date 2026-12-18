namespace EcoNext.Processes
{
    /// <summary>
    /// 连续岩性分型：由降水/蒸发、海陆位置、火山活动、构造抬升、埋深与沉积供给等物理条件平滑加权出各岩性的占比，
    /// 不产生离散硬边界；同一位置可同时存在多种岩性，体素按占比确定性地抽样。
    /// </summary>
    public sealed class LayeredGeologyModel : IGeologyModel
    {
        private static readonly ushort[] MixMaterials =
        [
            VoxelMaterials.Granite, VoxelMaterials.Basalt, VoxelMaterials.Andesite, VoxelMaterials.Tuff,
            VoxelMaterials.Sandstone, VoxelMaterials.Limestone, VoxelMaterials.Shale,
            VoxelMaterials.Marble, VoxelMaterials.Gneiss
        ];

        /// <inheritdoc/>
        public string Id => "terrain.geology.layered";
        /// <inheritdoc/>
        public int Version => 3;
        /// <inheritdoc/>
        public IReadOnlyList<string> ProvidedFields { get; } = ["field.lithology", "field.resistance"];

        /// <inheritdoc/>
        public GeologySample Sample(GeologySampleContext context)
        {
            var definition = context.Definition;
            var seed = definition.Settings.Seed;
            var p = context.Position;
            var macro = context.MacroTerrain;
            var tectonic = context.Tectonics ?? default;
            var climate = context.Climate;
            var seaLevel = definition.Settings.SeaLevelMeters;

            var surface = macro.InitialElevationMeters;
            var depth = Math.Max(0, surface - p.Z);
            var precipitation = climate?.PrecipitationMillimetersPerYear ?? 800;
            var temperature = climate?.TemperatureCelsius ?? 15;
            var evaporation = climate?.EvaporationMillimetersPerYear ?? 800;
            var moisture = Noise.Clamp01(precipitation / Math.Max(80, evaporation + precipitation));
            var warm = Noise.SmoothStep(0, 24, temperature);
            var elevationAboveSea = surface - seaLevel;
            var coastal = Noise.SmoothStep(350, 0, Math.Abs(elevationAboveSea));
            var marine = Noise.Clamp01(macro.OceanicCrustFraction + coastal * 0.35);
            var orogenic = Noise.SmoothStep(0.0012, 0.0055, macro.UpliftRateMetersPerYear);
            var burial = Noise.SmoothStep(120, 1500, depth);
            var nearSurface = 1 - burial;
            var deep = Noise.SmoothStep(400, 2200, depth);
            var grainSupply = Noise.Clamp01(macro.SedimentSupply);
            var volcanic = Noise.Clamp01(tectonic.VolcanicActivity);
            var arc = Noise.Clamp01(tectonic.ConvergenceRate / 0.05);

            var fold = Noise.Fbm2(p.X / 24000, p.Y / 24000, seed + 71, 4) * 240;
            var shear = Noise.Fbm2(p.X / 9000 + 17, p.Y / 16000, seed + 73, 3) * 65;
            var stratigraphic = p.Z + fold + shear + Math.Sin((p.X + p.Y * 0.7) / 17000) * 85;
            var layer = 0.5 + 0.5 * Math.Sin(stratigraphic / 125 * Math.Tau);
            // 地层非均质只作为调制项，用于在连续驱动场中产生自然的局部变化。
            var heterogeneity = 0.5 + 0.5 * Noise.Fbm2(p.X / 19000, p.Y / 19000, seed + 79, 4);

            // 碳酸盐潜势：温暖、浅海/近岸、干旱蒸发环境有利碳酸盐沉积。
            var arid = Noise.SmoothStep(0.75, 0.25, moisture);
            var shallowSea = coastal * (0.35 + 0.65 * marine);
            var carbonate = Noise.SmoothStep(0.30, 0.72,
                0.32 * warm + 0.30 * shallowSea + 0.22 * arid + 0.16 * heterogeneity);

            // 四大岩类权重：随降水/海陆位置/火山/构造/埋深连续变化。
            var metamorphicGrade = Noise.Clamp01(
                orogenic * Noise.SmoothStep(150, 1200, depth) * (0.45 + 0.55 * (1 - moisture)) +
                deep * 0.35 * (1 - macro.OceanicCrustFraction * 0.6) +
                volcanic * 0.10 * nearSurface);
            var metamorphic = 0.12 + 1.25 * metamorphicGrade;
            var intrusive = (0.18 + 0.70 * deep + 0.40 * orogenic) * (1 - 0.45 * metamorphicGrade) * (1 - 0.30 * marine);
            var sedimentary = (0.30 + 0.95 * grainSupply + 0.25 * nearSurface) * (0.30 + 0.70 * nearSurface) *
                              (1 - 0.50 * orogenic) * (0.55 + 0.45 * (1 - marine));
            var extrusive = volcanic * (0.45 + 0.75 * nearSurface) * (0.70 + 0.30 * (1 - deep));

            var total = Math.Max(1e-6, metamorphic + intrusive + sedimentary + extrusive);
            metamorphic /= total;
            intrusive /= total;
            sedimentary /= total;
            extrusive /= total;

            // 亚类分配：喷出岩按洋壳/弧/湿度分配，沉积岩按碳酸盐与粒度分配，变质岩按原岩分配。
            var basaltShare = 0.45 + 0.35 * macro.OceanicCrustFraction + 0.20 * (1 - moisture) * (1 - arc);
            var andesiteShare = 0.15 + 0.45 * arc + 0.15 * (1 - macro.OceanicCrustFraction);
            var tuffShare = 0.12 + 0.25 * moisture + 0.18 * coastal;
            var extrusiveTotal = Math.Max(1e-6, basaltShare + andesiteShare + tuffShare);
            basaltShare /= extrusiveTotal;
            andesiteShare /= extrusiveTotal;
            tuffShare /= extrusiveTotal;

            var sandShare = Noise.Clamp01(0.25 + 0.55 * grainSupply + 0.25 * (1 - moisture) + 0.15 * (layer - 0.5));

            var granite = intrusive;
            var basalt = extrusive * basaltShare;
            var andesite = extrusive * andesiteShare;
            var tuff = extrusive * tuffShare;
            var limestone = sedimentary * carbonate;
            var sandstone = sedimentary * (1 - carbonate) * sandShare;
            var shale = sedimentary * (1 - carbonate) * (1 - sandShare);
            var marble = metamorphic * carbonate;
            var gneiss = metamorphic * (1 - carbonate);

            var mix = new LithologyMix(granite, basalt, andesite, tuff, sandstone, limestone, shale, marble, gneiss);
            var dominant = mix.DominantMaterialId();
            double hardness = 0, solubility = 0, talus = 0, grain = 0, permeability = 0;
            foreach (var material in MixMaterials)
            {
                var fraction = mix.Get(material);
                if (fraction <= 0) continue;
                var properties = Lithology.Of(material);
                hardness += properties.Hardness * fraction;
                solubility += properties.Solubility * fraction;
                talus += properties.TalusAngleDegrees * fraction;
                grain += properties.GrainSizeMeters * fraction;
                permeability += properties.Permeability * fraction;
            }

            hardness = Noise.Clamp01(hardness + Noise.SmoothStep(0, 1500, depth) * 0.04);
            var grainSize = Math.Clamp(grain + grainSupply * 0.003 + (1 - layer) * 0.002, 0.0001, 0.08);
            return new GeologySample(hardness, solubility, talus, stratigraphic, dominant, grainSize)
            {
                Lithology = Lithology.Classify(dominant),
                LithologyMix = mix,
                Permeability = Noise.Clamp01(permeability)
            };
        }
    }
}
