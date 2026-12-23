namespace EcoNext.Processes
{
    /// <summary>
    /// 连续岩性分型：由降水/蒸发、海陆位置、火山活动、构造抬升、埋深与沉积供给等物理条件平滑加权出各岩性的占比，
    /// 不产生离散硬边界；同一位置可同时存在多种岩性，体素按占比确定性地抽样。
    /// 启用成岩变质时，岩性占比随埋藏温度—时间成熟度连续演化，并补充蒸发岩、含有机质泥岩、冲积物与洪积物。
    /// </summary>
    public sealed class LayeredGeologyModel : IGeologyModel
    {
        private static readonly ushort[] MixMaterials =
        [
            VoxelMaterials.Granite, VoxelMaterials.Basalt, VoxelMaterials.Andesite, VoxelMaterials.Tuff,
            VoxelMaterials.Sandstone, VoxelMaterials.Limestone, VoxelMaterials.Shale,
            VoxelMaterials.Marble, VoxelMaterials.Gneiss,
            VoxelMaterials.RockSalt, VoxelMaterials.Gypsum, VoxelMaterials.OrganicMudstone,
            VoxelMaterials.Alluvium, VoxelMaterials.Proluvium
        ];

        /// <inheritdoc/>
        public string Id => "terrain.geology.layered";
        /// <inheritdoc/>
        public int Version => 6;
        /// <inheritdoc/>
        public IReadOnlyList<string> ProvidedFields { get; } = ["field.lithology", "field.resistance"];

        /// <inheritdoc/>
        public GeologySample Sample(GeologySampleContext context) =>
            Sample(context, CreateColumnCache(context.Definition, context.Position.X, context.Position.Y));

        internal readonly record struct ColumnCache(double Fold, double Shear, double Heterogeneity);

        internal static ColumnCache CreateColumnCache(WorldDefinition definition, double x, double y)
        {
            var seed = definition.Settings.Seed;
            return new ColumnCache(
                Noise.Fbm2(x / 24000, y / 24000, seed + 71, 4) * 240,
                Noise.Fbm2(x / 9000 + 17, y / 16000, seed + 73, 3) * 65,
                0.5 + 0.5 * Noise.Fbm2(x / 19000, y / 19000, seed + 79, 4));
        }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
        internal GeologySample Sample(GeologySampleContext context, in ColumnCache columnCache)
        {
            var definition = context.Definition;
            var settings = definition.Settings;
            var seed = settings.Seed;
            var p = context.Position;
            var macro = context.MacroTerrain;
            var tectonic = context.Tectonics ?? default;
            var climate = context.Climate;
            var seaLevel = settings.SeaLevelMeters;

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

            var fold = columnCache.Fold;
            var shear = columnCache.Shear;
            var stratigraphic = p.Z + fold + shear + Math.Sin((p.X + p.Y * 0.7) / 17000) * 85;
            var layer = 0.5 + 0.5 * Math.Sin(stratigraphic / 125 * Math.Tau);
            // 地层非均质只作为调制项，用于在连续驱动场中产生自然的局部变化。
            var heterogeneity = columnCache.Heterogeneity;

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

            var burialTemperature = 0.0;
            var maturity = 0.0;
            var grade = 0.0;
            if (settings.DiagenesisEnabled)
            {
                burialTemperature = DiagenesisPhysics.BurialTemperature(temperature, depth,
                    settings.GeothermalGradientKelvinPerMeter);
                maturity = DiagenesisPhysics.ThermalMaturity(burialTemperature, settings.GeologicalTimeYears);
                grade = DiagenesisPhysics.MetamorphicGrade(maturity);
                metamorphicGrade = Noise.Clamp01(metamorphicGrade * 0.45 + grade * 0.85);
            }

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

            double rockSalt = 0, gypsum = 0, organicMudstone = 0, alluvium = 0, proluvium = 0;
            if (settings.DiagenesisEnabled)
            {
                // 蒸发岩：干旱受限浅海沉淀，从沉积总量中析出（岩盐/石膏按干旱度分配），高温变质后脱水消失。
                var evaporitePotential = DiagenesisPhysics.EvaporitePotential(arid, shallowSea, grade);
                var evaporite = sedimentary * 0.45 * evaporitePotential;
                var saltShare = Noise.SmoothStep(0.45, 0.9, arid);
                rockSalt = evaporite * saltShare;
                gypsum = evaporite * (1 - saltShare);
                var afterEvaporite = sedimentary > 1e-9 ? (sedimentary - evaporite) / sedimentary : 1;
                sandstone *= afterEvaporite;
                shale *= afterEvaporite;
                limestone *= afterEvaporite;
                sedimentary -= evaporite;

                // 碎屑沉积内部再分配：含有机质泥岩（细粒缺氧）、冲积物（低地近地表）、洪积物（造山带陡坡）。
                var clastic = sandstone + shale;
                var anoxia = Noise.Clamp01(Noise.SmoothStep(0.15, 0.55, moisture) *
                                           (1 - Noise.SmoothStep(0.2, 0.6, layer)) * (0.4 + 0.6 * shallowSea));
                organicMudstone = clastic * 0.55 * (1 - sandShare) * anoxia *
                                  (1 - Noise.SmoothStep(0.25, 0.6, maturity));
                var lowland = Noise.Clamp01(Noise.SmoothStep(1400, 150, elevationAboveSea) * (1 - orogenic) *
                                            (1 - marine) * nearSurface * (0.4 + 0.6 * grainSupply));
                alluvium = clastic * 0.35 * lowland;
                var piedmont = Noise.Clamp01(orogenic * nearSurface * (0.3 + 0.7 * grainSupply) * (1 - 0.7 * lowland));
                proluvium = clastic * 0.25 * piedmont;

                var carving = organicMudstone + alluvium + proluvium;
                var maximumCarve = clastic * 0.85;
                if (carving > maximumCarve)
                {
                    var scale = maximumCarve / carving;
                    organicMudstone *= scale;
                    alluvium *= scale;
                    proluvium *= scale;
                    carving = maximumCarve;
                }

                var retained = clastic > 1e-9 ? (clastic - carving) / clastic : 1;
                sandstone *= retained;
                shale *= retained;
                sedimentary -= carving;
            }

            var mix = new LithologyMix(granite, basalt, andesite, tuff, sandstone, limestone, shale, marble, gneiss)
            {
                RockSalt = rockSalt,
                Gypsum = gypsum,
                OrganicMudstone = organicMudstone,
                Alluvium = alluvium,
                Proluvium = proluvium
            };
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

            var fractureDensity = 0.0;
            if (settings.FractureAnisotropyEnabled)
            {
                var strain = Noise.Clamp01((Math.Abs(tectonic.ConvergenceRate) + tectonic.ShearRate) / 0.06);
                var brittleness = 1 - 0.5 * Math.Max(0, hardness - 0.5);
                fractureDensity = Noise.Clamp01((0.2 + 0.8 * strain) * (0.35 + 0.65 * orogenic) * brittleness *
                                                 (1 - 0.5 * moisture));
            }

            return new GeologySample(hardness, solubility, talus, stratigraphic, dominant, grainSize)
            {
                Lithology = Lithology.Classify(dominant),
                LithologyMix = mix,
                Permeability = Noise.Clamp01(permeability),
                BurialTemperatureCelsius = burialTemperature,
                ThermalMaturity = maturity,
                MetamorphicGrade = grade,
                FractureDensity = fractureDensity
            };
        }
    }
}
