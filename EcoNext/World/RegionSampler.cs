namespace EcoNext;

/// <summary>按全局水平采样坐标读取已求解模拟区的连续场。</summary>
public sealed class RegionSampler
{
    private readonly TerrainWorld _world;

    internal RegionSampler(TerrainWorld world) => _world = world;

    /// <summary>读取整数全局采样坐标处的区域结果。</summary>
    public RegionSample Sample(long globalSampleX, long globalSampleY)
    {
        var definition = _world.Definition;
        var regionCoordinate = GridMath.GetRegionCoordinate(globalSampleX, globalSampleY, definition.RegionSize);
        var region = _world.GetRegion(regionCoordinate);
        var localX = GridMath.FloorMod(globalSampleX, definition.RegionSize);
        var localY = GridMath.FloorMod(globalSampleY, definition.RegionSize);
        var sample = region.SampleLocal(localX, localY);
        return sample with { Slope = sample.Slope / definition.Settings.HorizontalVoxelSizeMeters };
    }

    /// <summary>以双线性插值读取浮点全局采样坐标处的区域结果。</summary>
    public RegionSample Sample(double globalSampleX, double globalSampleY)
    {
        var x0 = (long)Math.Floor(globalSampleX);
        var y0 = (long)Math.Floor(globalSampleY);
        var tx = globalSampleX - x0;
        var ty = globalSampleY - y0;
        var a = Sample(x0, y0);
        var b = Sample(x0 + 1, y0);
        var c = Sample(x0, y0 + 1);
        var d = Sample(x0 + 1, y0 + 1);
        return new RegionSample(
            Bilerp(a.ElevationMeters, b.ElevationMeters, c.ElevationMeters, d.ElevationMeters, tx, ty),
            Bilerp(a.WaterSurfaceElevationMeters, b.WaterSurfaceElevationMeters, c.WaterSurfaceElevationMeters, d.WaterSurfaceElevationMeters, tx, ty),
            Bilerp(a.WaterDepthMeters, b.WaterDepthMeters, c.WaterDepthMeters, d.WaterDepthMeters, tx, ty),
            Bilerp(a.Flow, b.Flow, c.Flow, d.Flow, tx, ty),
            Bilerp(a.Slope, b.Slope, c.Slope, d.Slope, tx, ty),
            Bilerp(a.RockHardness, b.RockHardness, c.RockHardness, d.RockHardness, tx, ty),
            Bilerp(a.RockSolubility, b.RockSolubility, c.RockSolubility, d.RockSolubility, tx, ty),
            Bilerp(a.TalusAngleDegrees, b.TalusAngleDegrees, c.TalusAngleDegrees, d.TalusAngleDegrees, tx, ty),
            Bilerp(a.StratigraphicCoordinate, b.StratigraphicCoordinate, c.StratigraphicCoordinate, d.StratigraphicCoordinate, tx, ty),
            tx < 0.5 ? (ty < 0.5 ? a.BedrockMaterialId : c.BedrockMaterialId) : (ty < 0.5 ? b.BedrockMaterialId : d.BedrockMaterialId),
            Bilerp(a.SedimentGrainSizeMeters, b.SedimentGrainSizeMeters, c.SedimentGrainSizeMeters, d.SedimentGrainSizeMeters, tx, ty),
            Bilerp(a.PrecipitationMillimetersPerYear, b.PrecipitationMillimetersPerYear, c.PrecipitationMillimetersPerYear, d.PrecipitationMillimetersPerYear, tx, ty),
            Bilerp(a.TemperatureCelsius, b.TemperatureCelsius, c.TemperatureCelsius, d.TemperatureCelsius, tx, ty))
        {
            GlacierIceThicknessMeters = Bilerp(a.GlacierIceThicknessMeters, b.GlacierIceThicknessMeters,
                c.GlacierIceThicknessMeters, d.GlacierIceThicknessMeters, tx, ty),
            VolcanicThicknessMeters = Bilerp(a.VolcanicThicknessMeters, b.VolcanicThicknessMeters,
                c.VolcanicThicknessMeters, d.VolcanicThicknessMeters, tx, ty),
            EvaporationMillimetersPerYear = Bilerp(a.EvaporationMillimetersPerYear, b.EvaporationMillimetersPerYear,
                c.EvaporationMillimetersPerYear, d.EvaporationMillimetersPerYear, tx, ty),
            Permeability = Bilerp(a.Permeability, b.Permeability, c.Permeability, d.Permeability, tx, ty),
            WaterTableElevationMeters = Bilerp(a.WaterTableElevationMeters, b.WaterTableElevationMeters,
                c.WaterTableElevationMeters, d.WaterTableElevationMeters, tx, ty),
            InfiltrationMillimetersPerYear = Bilerp(a.InfiltrationMillimetersPerYear, b.InfiltrationMillimetersPerYear,
                c.InfiltrationMillimetersPerYear, d.InfiltrationMillimetersPerYear, tx, ty),
            WindDepositMeters = Bilerp(a.WindDepositMeters, b.WindDepositMeters, c.WindDepositMeters, d.WindDepositMeters, tx, ty)
        };
    }

    private static double Bilerp(double a, double b, double c, double d, double tx, double ty) =>
        Noise.Lerp(Noise.Lerp(a, b, tx), Noise.Lerp(c, d, tx), ty);
}
