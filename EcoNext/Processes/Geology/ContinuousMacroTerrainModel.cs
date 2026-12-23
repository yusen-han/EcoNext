namespace EcoNext.Processes
{
    /// <summary>
    /// 连续宏观地形模型：大尺度大陆场决定海陆骨架与大陆架，构造抬升与板块碰撞驱动的造山带叠加多尺度
    /// 山脊/丘陵/细部起伏，所有分量都是连续场并受“近海平面抑制”约束，避免海岸线碎裂成零散岛屿。
    /// </summary>
    public sealed class ContinuousMacroTerrainModel : IMacroTerrainModel
    {
        private readonly ITectonicModel? _tectonics;

        /// <summary>创建连续宏观地形模型，并可选择耦合板块构造采样。</summary>
        public ContinuousMacroTerrainModel(ITectonicModel? tectonics = null) => _tectonics = tectonics;

        /// <inheritdoc/>
        public string Id => "terrain.macro.continuous";
        /// <inheritdoc/>
        public int Version => 9;
        /// <inheritdoc/>
        public IReadOnlyList<string> ProvidedFields { get; } = ["field.crust", "field.uplift", "field.base_level"];

        /// <inheritdoc/>
        public MacroTerrainSample Sample(WorldPosition position, WorldDefinition definition)
        {
            var seed = definition.Settings.Seed;
            var seaLevel = definition.Settings.SeaLevelMeters;
            // 世界原点落在陆海过渡带附近（经向/纬向固定平移，不改变确定性），使默认视野包含海岸、山地与河流。
            const double originOffsetX = 412000;
            const double originOffsetY = -264000;
            var x = position.X + originOffsetX;
            var y = position.Y + originOffsetY;

            // 多尺度域扭曲：大尺度弯曲大陆轮廓，小尺度扭曲山脉与海岸走向，消除噪声的规则方向感。
            var warpX = Noise.Fbm2(x / 120000, y / 120000, seed + 11, 4) * 22000 +
                        Noise.Fbm2(x / 26000, y / 26000, seed + 13, 3) * 2600;
            var warpY = Noise.Fbm2(x / 120000 + 31.7, y / 120000 - 18.2, seed + 17, 4) * 22000 +
                        Noise.Fbm2(x / 26000 - 11.3, y / 26000 + 7.9, seed + 19, 3) * 2600;
            var wx = x + warpX;
            var wy = y + warpY;

            // 大陆场：4 个倍频（130/65/32/16 km），形成成片大陆、半岛与内海，而非细碎岛屿。
            var continental = Noise.Fbm2(wx / 130000, wy / 130000, seed + 23, 4);
            var continentalCrust = Noise.SmoothStep(-0.30, 0.22, continental);
            var oceanicCrust = 1 - continentalCrust;

            // 构造带：各向异性抬升场（长条形山系）+ 多倍频山脊噪声 + 板块碰撞/俯冲抬升指导。
            var upliftNoise = Noise.SmoothStep(-0.12, 0.52, Noise.Fbm2(wx / 52000, wy / 24000, seed + 37, 5));
            var subsidenceNoise = Noise.SmoothStep(0.08, 0.62, -Noise.Fbm2(wx / 31000, wy / 31000, seed + 41, 4));
            var ridge = Noise.Ridged2(wx / 22000, wy / 13000, seed + 43, 6);

            double plateUplift = 0;
            double plateSubsidence = 0;
            double thermalSubsidence = 0;
            if (_tectonics is not null)
            {
                var plate = _tectonics.Sample(position, definition);
                var stressNoise = 0.5 + 0.5 * Noise.Fbm2(wx / 26000, wy / 16000, seed + 53, 4);
                var smoothing = 0.45 + 0.55 * stressNoise;
                plateUplift = Noise.SmoothStep(0.05, 0.9, Noise.Clamp01(plate.UpliftRateMetersPerYear / 0.0095)) * smoothing;
                plateSubsidence = Noise.SmoothStep(0.05, 0.9, Noise.Clamp01(plate.SubsidenceRateMetersPerYear / 0.005)) * smoothing;
                // 洋壳热沉降：半空间冷却深度超出洋脊顶面部分使洋盆随年龄加深。
                if (definition.Settings.TectonicEvolutionEnabled && plate.ThermalSubsidenceMeters > 0)
                    thermalSubsidence = oceanicCrust * Math.Max(0, plate.ThermalSubsidenceMeters - 2500) * 0.45;
            }

            // 板块构造只提供地下应力、造山与火山活动的数据指导：放大或抑制既有连续地形的造山强度，
            // 不直接决定陆洋格局、海岸线或高度边界。
            var uplift = Noise.Clamp01(
                upliftNoise * (0.30 + continentalCrust * 0.70) * (0.85 + 0.55 * plateUplift) +
                plateUplift * 0.28 * continentalCrust);
            var subsidence = Noise.Clamp01(subsidenceNoise * 0.75 + plateSubsidence * 0.35);
            var relief = Noise.Clamp01(0.14 + uplift * 0.72 + Math.Abs(continental) * 0.30 - subsidence * 0.14);

            // 陆海骨架：大陆架平缓、内陆逐渐抬升，造山只发生在陆块内部（landness），避免浅海被打散成岛。
            var landness = Noise.SmoothStep(0.02, 0.26, continental);
            var shelf = Noise.SmoothStep(-0.32, 0.06, continental);
            var baseElevation = seaLevel - 460 + continental * 3050 + shelf * 140;
            var ridgePower = Math.Pow(ridge, 2.05);
            var orogeny = uplift * landness * ridgePower * 4300;
            var plateau = uplift * landness * 260;
            var tectonicRelief = orogeny + plateau - subsidence * (240 + 280 * continentalCrust) - thermalSubsidence;
            var skeleton = baseElevation + tectonicRelief;

            // 近海平面处抑制起伏，避免海岸线破碎成零散岛屿与内陆水洼；内陆与深海保留完整细节。
            var quiet = Noise.SmoothStep(15, 260, Math.Abs(skeleton - seaLevel));
            var detailAmplitude = (20 + relief * 82) * (0.05 + 0.95 * quiet);
            // 丘陵（~7 km）→ 山间起伏（~1.6 km）→ 细部（~350 m）→ 冲沟脊线（~3 km，仅造山带）。
            var rolling = Noise.Fbm2(wx / 7000, wy / 7000, seed + 47, 5);
            var fine = Noise.Fbm2(wx / 1600, wy / 1600, seed + 59, 5, 2.0, 0.55);
            var micro = Noise.Fbm2(wx / 350, wy / 350, seed + 61, 3);
            var gully = Noise.Ridged2(wx / 3200, wy / 3200, seed + 67, 4);
            // 中尺度切割地形（~850 m 山脊/沟谷），给丘陵与山地增加可见的细部起伏。
            var dissected = Noise.Ridged2(wx / 850, wy / 850, seed + 71, 4);
            var elevation = skeleton +
                            rolling * detailAmplitude +
                            fine * detailAmplitude * 0.52 +
                            micro * (1.2 + 4.2 * quiet) +
                            (gully - 0.35) * uplift * landness * 120 * quiet +
                            (dissected - 0.45) * (3.5 + 22 * relief * quiet);

            var minimum = definition.Settings.MinimumElevationMeters + definition.SimulationVoxelSizeMeters;
            var maximum = definition.Settings.MaximumElevationMeters - definition.SimulationVoxelSizeMeters;
            elevation = Math.Clamp(elevation, minimum, maximum);
            var crustalThickness = 24000 + continentalCrust * 19000 +
                                   Noise.Fbm2(wx / 34000, wy / 34000, seed + 31, 4) * 3500 + plateUplift * 2500;
            var sedimentSupply = Noise.Clamp01(0.28 + subsidence * 0.45 + (1 - uplift) * 0.2 + rolling * 0.12);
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

        /// <inheritdoc/>
        public MacroGradient SampleGradient(WorldPosition position, WorldDefinition definition)
        {
            var seed = definition.Settings.Seed;
            var seaLevel = definition.Settings.SeaLevelMeters;
            const double originOffsetX = 412000;
            const double originOffsetY = -264000;
            var x = new Dual2(position.X + originOffsetX, 1, 0);
            var y = new Dual2(position.Y + originOffsetY, 0, 1);

            // 多尺度域扭曲（前向自动微分同时传播对世界坐标的偏导）。
            var warpX = Dual2.Fbm2(x / 120000, y / 120000, seed + 11, 4) * 22000 +
                        Dual2.Fbm2(x / 26000, y / 26000, seed + 13, 3) * 2600;
            var warpY = Dual2.Fbm2(x / 120000 + 31.7, y / 120000 - 18.2, seed + 17, 4) * 22000 +
                        Dual2.Fbm2(x / 26000 - 11.3, y / 26000 + 7.9, seed + 19, 3) * 2600;
            var wx = x + warpX;
            var wy = y + warpY;

            var continental = Dual2.Fbm2(wx / 130000, wy / 130000, seed + 23, 4);
            var continentalCrust = Dual2.SmoothStep(-0.30, 0.22, continental);
            var oceanicCrust = 1 - continentalCrust;

            var upliftNoise = Dual2.SmoothStep(-0.12, 0.52, Dual2.Fbm2(wx / 52000, wy / 24000, seed + 37, 5));
            var subsidenceNoise = Dual2.SmoothStep(0.08, 0.62, -Dual2.Fbm2(wx / 31000, wy / 31000, seed + 41, 4));
            var ridge = Dual2.Ridged2(wx / 22000, wy / 13000, seed + 43, 6);

            // 板块构造场作为局部常量处理（其变化尺度远大于宏观细节，不影响梯度连续性）。
            Dual2 plateUplift = 0;
            Dual2 plateSubsidence = 0;
            Dual2 thermalSubsidence = 0;
            if (_tectonics is not null)
            {
                var plate = _tectonics.Sample(position, definition);
                var stressNoise = 0.5 + 0.5 * Dual2.Fbm2(wx / 26000, wy / 16000, seed + 53, 4);
                var smoothing = 0.45 + 0.55 * stressNoise;
                plateUplift = Noise.SmoothStep(0.05, 0.9, Noise.Clamp01(plate.UpliftRateMetersPerYear / 0.0095)) * smoothing;
                plateSubsidence = Noise.SmoothStep(0.05, 0.9, Noise.Clamp01(plate.SubsidenceRateMetersPerYear / 0.005)) * smoothing;
                if (definition.Settings.TectonicEvolutionEnabled && plate.ThermalSubsidenceMeters > 0)
                    thermalSubsidence = oceanicCrust * Math.Max(0, plate.ThermalSubsidenceMeters - 2500) * 0.45;
            }

            var uplift = Dual2.Clamp01(
                upliftNoise * (0.30 + continentalCrust * 0.70) * (0.85 + 0.55 * plateUplift) +
                plateUplift * 0.28 * continentalCrust);
            var subsidence = Dual2.Clamp01(subsidenceNoise * 0.75 + plateSubsidence * 0.35);
            var relief = Dual2.Clamp01(0.14 + uplift * 0.72 + Dual2.Abs(continental) * 0.30 - subsidence * 0.14);

            var landness = Dual2.SmoothStep(0.02, 0.26, continental);
            var shelf = Dual2.SmoothStep(-0.32, 0.06, continental);
            var baseElevation = seaLevel - 460 + continental * 3050 + shelf * 140;
            var ridgePower = Dual2.Pow(ridge, 2.05);
            var orogeny = uplift * landness * ridgePower * 4300;
            var plateau = uplift * landness * 260;
            var tectonicRelief = orogeny + plateau - subsidence * (240 + 280 * continentalCrust) - thermalSubsidence;
            var skeleton = baseElevation + tectonicRelief;

            var quiet = Dual2.SmoothStep(15, 260, Dual2.Abs(skeleton - seaLevel));
            var detailAmplitude = (20 + relief * 82) * (0.05 + 0.95 * quiet);
            var rolling = Dual2.Fbm2(wx / 7000, wy / 7000, seed + 47, 5);
            var fine = Dual2.Fbm2(wx / 1600, wy / 1600, seed + 59, 5, 2.0, 0.55);
            var micro = Dual2.Fbm2(wx / 350, wy / 350, seed + 61, 3);
            var gully = Dual2.Ridged2(wx / 3200, wy / 3200, seed + 67, 4);
            var dissected = Dual2.Ridged2(wx / 850, wy / 850, seed + 71, 4);
            var elevation = skeleton +
                            rolling * detailAmplitude +
                            fine * detailAmplitude * 0.52 +
                            micro * (1.2 + 4.2 * quiet) +
                            (gully - 0.35) * uplift * landness * 120 * quiet +
                            (dissected - 0.45) * (3.5 + 22 * relief * quiet);

            var minimum = definition.Settings.MinimumElevationMeters + definition.SimulationVoxelSizeMeters;
            var maximum = definition.Settings.MaximumElevationMeters - definition.SimulationVoxelSizeMeters;
            elevation = Dual2.Clamp(elevation, minimum, maximum);
            return new MacroGradient(elevation.Value, elevation.GradX, elevation.GradY);
        }

    }
}
