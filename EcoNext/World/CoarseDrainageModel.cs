namespace EcoNext.Internal;

internal sealed class CoarseDrainageModel
{
    public RegionBoundaryState Compute(RegionCoordinate coordinate, WorldScaleContext world)
    {
        var east = ComputeShared(coordinate, new RegionCoordinate(coordinate.X + 1, coordinate.Y), 1, 0, world);
        var westFlux = ComputeShared(new RegionCoordinate(coordinate.X - 1, coordinate.Y), coordinate, 1, 0, world);
        var west = new BoundaryFlux(-westFlux.WaterFlow, -westFlux.SedimentFlow,
            westFlux.WaterSurfaceElevationMeters, -1, 0);
        var north = ComputeShared(coordinate, new RegionCoordinate(coordinate.X, coordinate.Y + 1), 0, 1, world);
        var southFlux = ComputeShared(new RegionCoordinate(coordinate.X, coordinate.Y - 1), coordinate, 0, 1, world);
        var south = new BoundaryFlux(-southFlux.WaterFlow, -southFlux.SedimentFlow,
            southFlux.WaterSurfaceElevationMeters, 0, -1);
        return new RegionBoundaryState(coordinate, west, east, south, north);
    }

    private static BoundaryFlux ComputeShared(RegionCoordinate a, RegionCoordinate b,
        double directionX, double directionY, WorldScaleContext world)
    {
        var definition = world.Definition;
        var size = definition.RegionSize;
        var spacing = definition.Settings.HorizontalVoxelSizeMeters;
        var ax = ((long)a.X * size + size * 0.5) * spacing;
        var ay = ((long)a.Y * size + size * 0.5) * spacing;
        var bx = ((long)b.X * size + size * 0.5) * spacing;
        var by = ((long)b.Y * size + size * 0.5) * spacing;
        var macroA = world.SampleMacro(ax, ay);
        var macroB = world.SampleMacro(bx, by);
        var climateA = world.SampleClimate(ax, ay, macroA.InitialElevationMeters, macroA);
        var climateB = world.SampleClimate(bx, by, macroB.InitialElevationMeters, macroB);
        var difference = macroA.InitialElevationMeters - macroB.InitialElevationMeters;
        var sign = difference >= 0 ? 1 : -1;
        var magnitude = 40 + Math.Min(6000, Math.Abs(difference) * 3.5 +
            (climateA.PrecipitationMillimetersPerYear + climateB.PrecipitationMillimetersPerYear) * 0.08);
        var water = sign * magnitude;
        var sediment = water * (0.000008 + (macroA.SedimentSupply + macroB.SedimentSupply) * 0.000006);
        var midpoint = world.SampleMacro((ax + bx) * 0.5, (ay + by) * 0.5);
        var waterSurface = Math.Max(definition.Settings.SeaLevelMeters, midpoint.InitialElevationMeters);
        return new BoundaryFlux(water, sediment, waterSurface, directionX, directionY);
    }
}
