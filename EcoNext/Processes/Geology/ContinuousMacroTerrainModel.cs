namespace EcoNext.Processes
{
    public sealed class ContinuousMacroTerrainModel : IMacroTerrainModel
    {
        private readonly ITectonicModel? _tectonics;

        public ContinuousMacroTerrainModel(ITectonicModel? tectonics = null) => _tectonics = tectonics;

        public string Id => "terrain.macro.continuous";
        public int Version => 4;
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
            // 大陆场只用 3 个倍频（72/36/18 km），避免 2–4 km 尺度的细碎起伏把海岸线打散成零散岛屿。
            var continental = Noise.Fbm2(wx / 72000, wy / 72000, seed + 23, 3);
            var continentalCrust = Noise.SmoothStep(-0.34, 0.30, continental);
            var oceanicCrust = 1 - continentalCrust;

            var tectonicNoise = Noise.Fbm2(wx / 39000, wy / 17000, seed + 37, 5);
            var upliftNoise = Noise.SmoothStep(-0.05, 0.58, tectonicNoise);
            var subsidenceNoise = Noise.SmoothStep(0.08, 0.62, -Noise.Fbm2(wx / 31000, wy / 31000, seed + 41, 4));
            var ridge = Noise.Ridged2(wx / 18000, wy / 12000, seed + 43, 5);
            var detail = Noise.Fbm2(wx / 5300, wy / 5300, seed + 47, 5);

            // 板块构造只提供地下应力、造山与火山活动的数据指导：
            // 其抬升/沉降权重经噪声平滑混合后放大或抑制既有的噪声地形，不直接决定陆洋格局或高度边界。
            double plateUplift = 0;
            double plateSubsidence = 0;
            if (_tectonics is not null)
            {
                var plate = _tectonics.Sample(position, definition);
                var stressNoise = 0.5 + 0.5 * Noise.Fbm2(wx / 26000, wy / 16000, seed + 53, 4);
                var smoothing = 0.45 + 0.55 * stressNoise;
                plateUplift = Noise.SmoothStep(0.05, 0.9, Noise.Clamp01(plate.UpliftRateMetersPerYear / 0.0095)) * smoothing;
                plateSubsidence = Noise.SmoothStep(0.05, 0.9, Noise.Clamp01(plate.SubsidenceRateMetersPerYear / 0.005)) * smoothing;
            }

            var uplift = Noise.Clamp01(
                upliftNoise * (0.35 + continentalCrust * 0.65) * (1.0 + 0.35 * plateUplift) +
                plateUplift * 0.15 * continentalCrust);
            var subsidence = Noise.Clamp01(subsidenceNoise * 0.8 + plateSubsidence * 0.35);
            var relief = Noise.Clamp01(0.16 + uplift * 0.68 + Math.Abs(continental) * 0.35 - subsidence * 0.16);

            // 陆海骨架：大陆基底叠加造山带/沉降，不含高频细节，保证大陆与海洋是连续块体。
            // 造山只发生在陆块内部（landness），避免浅海带被山脊噪声打散成零散岛屿。
            var landness = Noise.SmoothStep(0.04, 0.28, continental);
            var baseElevation = seaLevel - 380 + continental * 3200;
            var ridgePower = Math.Pow(ridge, 1.9);
            var orogeny = uplift * landness * ridgePower * 3700;
            var tectonicRelief = orogeny - subsidence * (240 + 260 * continentalCrust);
            var skeleton = baseElevation + tectonicRelief;

            // 近海平面处抑制高频细节，避免海岸线破碎成零散岛屿与内陆水洼；内陆与深海保留完整细节起伏。
            var quiet = Noise.SmoothStep(80, 900, Math.Abs(skeleton - seaLevel));
            var detailAmplitude = (30 + relief * 85) * (0.04 + 0.96 * quiet);
            var elevation = skeleton + detail * detailAmplitude + uplift * detail * 150 * quiet;

            var minimum = definition.Settings.MinimumElevationMeters + definition.Settings.VerticalVoxelSizeMeters;
            var maximum = definition.Settings.MaximumElevationMeters - definition.Settings.VerticalVoxelSizeMeters;
            elevation = Math.Clamp(elevation, minimum, maximum);
            var crustalThickness = 24000 + continentalCrust * 19000 +
                                   Noise.Fbm2(wx / 34000, wy / 34000, seed + 31, 4) * 3500 + plateUplift * 2500;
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
