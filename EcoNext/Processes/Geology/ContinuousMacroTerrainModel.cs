namespace EcoNext.Processes
{
    public sealed class ContinuousMacroTerrainModel : IMacroTerrainModel
    {
        public string Id => "terrain.macro.continuous";
        public int Version => 1;
        public IReadOnlyList<string> ProvidedFields { get; } = ["field.crust", "field.uplift", "field.base_level"];

        public MacroTerrainSample Sample(WorldPosition position, WorldDefinition definition)
        {
            var seed = definition.Settings.Seed;
            var x = position.X;
            var y = position.Y;
            var warpX = Noise.Fbm2(x / 90000, y / 90000, seed + 11, 4) * 18000;
            var warpY = Noise.Fbm2(x / 90000 + 31.7, y / 90000 - 18.2, seed + 17, 4) * 18000;
            var wx = x + warpX;
            var wy = y + warpY;
            var continental = Noise.Fbm2(wx / 72000, wy / 72000, seed + 23, 6) * 0.85 +
                              Noise.Fbm2(wx / 23000, wy / 23000, seed + 29, 4) * 0.15;
            var continentalCrust = Noise.SmoothStep(-0.38, 0.32, continental);
            var oceanicCrust = 1 - continentalCrust;
            var crustalThickness = 24000 + continentalCrust * 19000 +
                                   Noise.Fbm2(wx / 34000, wy / 34000, seed + 31, 4) * 3500;
            var tectonic = Noise.Fbm2(wx / 39000, wy / 17000, seed + 37, 5);
            var uplift = Noise.SmoothStep(-0.05, 0.58, tectonic) * (0.35 + continentalCrust * 0.65);
            var subsidence = Noise.SmoothStep(0.08, 0.62, -Noise.Fbm2(wx / 31000, wy / 31000, seed + 41, 4));
            var ridge = Noise.Ridged2(wx / 11500, wy / 7600, seed + 43, 5);
            var relief = Noise.Clamp01(0.16 + uplift * 0.68 + Math.Abs(continental) * 0.35 - subsidence * 0.16);
            var detail = Noise.Fbm2(wx / 5300, wy / 5300, seed + 47, 5);
            var baseElevation = definition.Settings.SeaLevelMeters - 480 + continental * 3300;
            var elevation = baseElevation + uplift * (Math.Pow(ridge, 2.3) * 3400 + detail * 480) -
                            subsidence * (500 + 350 * continentalCrust) + detail * (90 + relief * 230);
            var minimum = definition.Settings.MinimumElevationMeters + definition.Settings.VerticalVoxelSizeMeters;
            var maximum = definition.Settings.MaximumElevationMeters - definition.Settings.VerticalVoxelSizeMeters;
            elevation = Math.Clamp(elevation, minimum, maximum);
            var sedimentSupply = Noise.Clamp01(0.28 + subsidence * 0.45 + (1 - uplift) * 0.2 + detail * 0.12);
            return new MacroTerrainSample(
                crustalThickness,
                oceanicCrust,
                uplift * 0.008,
                subsidence * 0.003,
                definition.Settings.SeaLevelMeters - subsidence * 120,
                relief,
                sedimentSupply,
                elevation);
        }
    }
}
