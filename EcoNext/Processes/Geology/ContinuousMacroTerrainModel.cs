namespace EcoNext.Processes
{
    public sealed class ContinuousMacroTerrainModel : IMacroTerrainModel
    {
        private readonly ITectonicModel? _tectonics;

        public ContinuousMacroTerrainModel(ITectonicModel? tectonics = null) => _tectonics = tectonics;

        public string Id => "terrain.macro.continuous";
        public int Version => 3;
        public IReadOnlyList<string> ProvidedFields { get; } = ["field.crust", "field.uplift", "field.base_level"];

        public MacroTerrainSample Sample(WorldPosition position, WorldDefinition definition)
        {
            var seed = definition.Settings.Seed;
            var seaLevel = definition.Settings.SeaLevelMeters;
            var x = position.X;
            var y = position.Y;
            var warpX = Noise.Fbm2(x / 90000, y / 90000, seed + 11, 4) * 18000;
            var warpY = Noise.Fbm2(x / 90000 + 31.7, y / 90000 - 18.2, seed + 17, 4) * 18000;
            var wx = x + warpX;
            var wy = y + warpY;
            // 大陆场只用 2 个倍频（78/39 km），避免细碎起伏把海岸线打散成零散岛屿。
            var continentalNoise = Noise.Fbm2(wx / 78000, wy / 78000, seed + 23, 2);
            var plate = _tectonics?.Sample(position, definition) ?? default;

            // 板块属性控制大尺度陆洋格局：陆壳板块成陆、洋壳板块成洋；大陆噪声提供海岸线曲折与过渡。
            var continental = _tectonics is null
                ? continentalNoise
                : continentalNoise * 0.8 + (0.5 - plate.OceanicCrustFraction) * 0.92;
            var continentalCrust = Noise.SmoothStep(-0.34, 0.30, continental);
            var oceanicCrust = 1 - continentalCrust;
            var crustalThickness = 24000 + continentalCrust * 19000 +
                                   Noise.Fbm2(wx / 34000, wy / 34000, seed + 31, 4) * 3500;

            var tectonicNoise = Noise.Fbm2(wx / 39000, wy / 17000, seed + 37, 5);
            var ridge = Noise.Ridged2(wx / 18000, wy / 12000, seed + 43, 5);
            var noiseUplift = Noise.SmoothStep(-0.05, 0.58, tectonicNoise);
            var noiseSubsidence = Noise.SmoothStep(0.08, 0.62, -Noise.Fbm2(wx / 31000, wy / 31000, seed + 41, 4));
            double uplift;
            double subsidence;
            double plateUplift;
            if (_tectonics is null)
            {
                uplift = noiseUplift * (0.35 + continentalCrust * 0.65);
                subsidence = noiseSubsidence;
                plateUplift = 0;
            }
            else
            {
                // 会聚边界驱动造山，张裂边界驱动沉降；噪声只保留次要起伏，避免与板块格局冲突。
                plateUplift = Noise.Clamp01(plate.UpliftRateMetersPerYear / 0.0095);
                var plateSubsidence = Noise.Clamp01(plate.SubsidenceRateMetersPerYear / 0.005);
                uplift = Noise.Clamp01(noiseUplift * 0.32 * (0.35 + continentalCrust * 0.65) +
                                       plateUplift * (0.30 + 0.70 * continentalCrust));
                subsidence = Noise.Clamp01(noiseSubsidence * 0.5 + plateSubsidence * 0.75);
            }

            var relief = Noise.Clamp01(0.16 + uplift * 0.68 + Math.Abs(continental) * 0.35 - subsidence * 0.16);
            var detail = Noise.Fbm2(wx / 5300, wy / 5300, seed + 47, 5);

            // 陆海骨架：大陆基底叠加造山带/沉降，不含高频细节，保证大陆与海洋是连续块体。
            // 造山只发生在陆块内部（landness），避免浅海带被山脊噪声打散成零散岛屿；
            // 洋壳会聚带则形成岛弧隆起（arcOrogeny）。
            var landness = Noise.SmoothStep(0.04, 0.28, continental);
            var baseElevation = seaLevel - 740 + continental * 3300;
            var ridgePower = Math.Pow(ridge, 1.9);
            var orogeny = uplift * landness * ridgePower * 3000;
            var arcOrogeny = _tectonics is null
                ? 0
                : plateUplift * (1 - continentalCrust) * Math.Pow(ridge, 2.2) * 3200;
            var tectonicRelief = orogeny + arcOrogeny - subsidence * (240 + 260 * continentalCrust);
            var skeleton = baseElevation + tectonicRelief;

            // 近海平面处抑制高频细节，避免海岸线破碎成零散岛屿与内陆水洼；内陆与深海保留完整细节起伏。
            var quiet = Noise.SmoothStep(80, 900, Math.Abs(skeleton - seaLevel));
            var detailAmplitude = (30 + relief * 85) * (0.04 + 0.96 * quiet);
            var elevation = skeleton + detail * detailAmplitude + uplift * detail * 150 * quiet;

            var minimum = definition.Settings.MinimumElevationMeters + definition.Settings.VerticalVoxelSizeMeters;
            var maximum = definition.Settings.MaximumElevationMeters - definition.Settings.VerticalVoxelSizeMeters;
            elevation = Math.Clamp(elevation, minimum, maximum);
            var sedimentSupply = Noise.Clamp01(0.28 + subsidence * 0.45 + (1 - uplift) * 0.2 + detail * 0.12);
            return new MacroTerrainSample(
                crustalThickness,
                oceanicCrust,
                uplift * 0.008,
                subsidence * 0.003,
                seaLevel - subsidence * 120,
                relief,
                sedimentSupply,
                elevation);
        }
    }
}
