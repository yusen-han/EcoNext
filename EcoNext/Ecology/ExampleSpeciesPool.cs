namespace EcoNext.Ecology;

/// <summary>
/// 示例通用物种池：仅使用形态/生理性状与连续环境适应度曲线构建的物种，不含任何群系、气候带或分布区字段。
/// 用于 Viewer/Headless 演示与生态位模拟验收测试；调用方可以完全替换为自定义物种列表。
/// </summary>
public static class ExampleSpeciesPool
{
    /// <summary>创建包含乔木、灌木、草本、禾草、苔藓与地衣的通用示例物种池。</summary>
    public static IReadOnlyList<PlantSpecies> Create()
    {
        return
        [
            new PlantSpeciesBuilder("evergreen-broadleaf", "常绿阔叶乔木", PlantFunctionalType.Tree)
                .Lifespan(240).Height(32).CrownRadius(4.5).MatureBiomass(46).LeafAreaIndex(6.5)
                .SpecificLeafArea(14).RootingDepth(2.2).GrowthRate(0.18).Fecundity(0.06)
                .DispersalDistance(160).ShadeTolerance(0.8).FireResistance(0.15).DisturbanceTolerance(0.25)
                .Fitness(new SpeciesFitnessProfile
                {
                    Temperature = FitnessCurve.Gaussian(12, 27, 38),
                    GrowingDegreeDays = FitnessCurve.Gaussian(2000, 6500, 14000),
                    MinimumTemperature = FitnessCurve.Gaussian(-2, 10, 30),
                    Precipitation = FitnessCurve.Gaussian(350, 1900, 6500),
                    SoilMoisture = FitnessCurve.Gaussian(0.30, 0.78, 1.45),
                    WaterTableDepth = FitnessCurve.Gaussian(-0.5, 2.5, 80),
                    Light = FitnessCurve.Gaussian(0.08, 0.5, 1.25),
                    SoilDepth = FitnessCurve.Gaussian(0.15, 2, 30),
                    SoilTexture = FitnessCurve.Gaussian(-0.2, 0.35, 1.2),
                    Nitrogen = FitnessCurve.Gaussian(-1, 22, 90),
                    Phosphorus = FitnessCurve.Gaussian(-0.5, 8, 80),
                    Potassium = FitnessCurve.Gaussian(-5, 120, 500),
                    SoilPh = FitnessCurve.Gaussian(3.5, 6.2, 10.5),
                    Salinity = FitnessCurve.Gaussian(-0.1, 1, 4),
                    Slope = FitnessCurve.Gaussian(-1, 8, 34),
                    SurfaceStability = FitnessCurve.Gaussian(0.25, 0.9, 1.2),
                    WindExposure = FitnessCurve.Gaussian(-1, 5, 16)
                })
                .Build(),
            new PlantSpeciesBuilder("deciduous-broadleaf", "落叶阔叶乔木", PlantFunctionalType.Tree)
                .Lifespan(180).Height(24).CrownRadius(3.8).MatureBiomass(33).LeafAreaIndex(5.2)
                .SpecificLeafArea(18).RootingDepth(1.8).GrowthRate(0.16).Fecundity(0.06)
                .DispersalDistance(120).ShadeTolerance(0.45).FireResistance(0.25).DisturbanceTolerance(0.35)
                .Fitness(new SpeciesFitnessProfile
                {
                    Temperature = FitnessCurve.Gaussian(-5, 12, 26),
                    GrowingDegreeDays = FitnessCurve.Gaussian(700, 2200, 6500),
                    MinimumTemperature = FitnessCurve.Gaussian(-26, -6, 8),
                    Precipitation = FitnessCurve.Gaussian(300, 1100, 4500),
                    SoilMoisture = FitnessCurve.Gaussian(0.28, 0.62, 0.95),
                    WaterTableDepth = FitnessCurve.Gaussian(-0.5, 2, 70),
                    Light = FitnessCurve.Gaussian(0.28, 0.72, 1.25),
                    SoilDepth = FitnessCurve.Gaussian(0.1, 1.8, 25),
                    SoilTexture = FitnessCurve.Gaussian(-0.2, 0.3, 1.2),
                    Nitrogen = FitnessCurve.Gaussian(-1, 16, 90),
                    Phosphorus = FitnessCurve.Gaussian(-0.5, 6, 80),
                    Potassium = FitnessCurve.Gaussian(-5, 90, 500),
                    SoilPh = FitnessCurve.Gaussian(3.5, 6.4, 10.5),
                    Salinity = FitnessCurve.Gaussian(-0.1, 1, 5),
                    Slope = FitnessCurve.Gaussian(-1, 10, 36),
                    SurfaceStability = FitnessCurve.Gaussian(0.2, 0.85, 1.2),
                    WindExposure = FitnessCurve.Gaussian(-1, 6, 18)
                })
                .Build(),
            new PlantSpeciesBuilder("cold-conifer", "耐寒针叶乔木", PlantFunctionalType.Tree)
                .Lifespan(220).Height(20).CrownRadius(3.0).MatureBiomass(28).LeafAreaIndex(4.5)
                .SpecificLeafArea(10).RootingDepth(1.4).GrowthRate(0.12).Fecundity(0.05)
                .DispersalDistance(100).ShadeTolerance(0.35).FireResistance(0.2).DisturbanceTolerance(0.3)
                .Fitness(new SpeciesFitnessProfile
                {
                    Temperature = FitnessCurve.Gaussian(-15, 3, 15),
                    GrowingDegreeDays = FitnessCurve.Gaussian(200, 900, 4000),
                    MinimumTemperature = FitnessCurve.Gaussian(-42, -16, 0),
                    Precipitation = FitnessCurve.Gaussian(150, 750, 3200),
                    SoilMoisture = FitnessCurve.Gaussian(0.2, 0.58, 0.92),
                    WaterTableDepth = FitnessCurve.Gaussian(-0.5, 1.5, 60),
                    Light = FitnessCurve.Gaussian(0.25, 0.68, 1.25),
                    SoilDepth = FitnessCurve.Gaussian(0.08, 1.4, 22),
                    SoilTexture = FitnessCurve.Gaussian(-0.2, 0.28, 1.2),
                    Nitrogen = FitnessCurve.Gaussian(-1, 11, 90),
                    Phosphorus = FitnessCurve.Gaussian(-0.5, 4, 80),
                    Potassium = FitnessCurve.Gaussian(-5, 70, 500),
                    SoilPh = FitnessCurve.Gaussian(3.2, 5.8, 10.5),
                    Salinity = FitnessCurve.Gaussian(-0.1, 1, 4),
                    Slope = FitnessCurve.Gaussian(-1, 12, 40),
                    SurfaceStability = FitnessCurve.Gaussian(0.2, 0.85, 1.2),
                    WindExposure = FitnessCurve.Gaussian(-1, 7, 20)
                })
                .Build(),
            new PlantSpeciesBuilder("dwarf-shrub", "矮灌木", PlantFunctionalType.Shrub)
                .Lifespan(60).Height(1.2).CrownRadius(0.8).MatureBiomass(2.2).LeafAreaIndex(1.8)
                .SpecificLeafArea(16).RootingDepth(0.6).GrowthRate(0.18).Fecundity(0.08)
                .DispersalDistance(40).ShadeTolerance(0.25).FireResistance(0.2).DisturbanceTolerance(0.35)
                .Fitness(new SpeciesFitnessProfile
                {
                    Temperature = FitnessCurve.Gaussian(-25, 0, 15),
                    GrowingDegreeDays = FitnessCurve.Gaussian(50, 480, 3000),
                    MinimumTemperature = FitnessCurve.Gaussian(-48, -22, 0),
                    Precipitation = FitnessCurve.Gaussian(80, 450, 2200),
                    SoilMoisture = FitnessCurve.Gaussian(0.18, 0.55, 0.9),
                    WaterTableDepth = FitnessCurve.Gaussian(-0.5, 1, 40),
                    Light = FitnessCurve.Gaussian(0.35, 0.8, 1.25),
                    SoilDepth = FitnessCurve.Gaussian(-0.05, 0.8, 12),
                    SoilTexture = FitnessCurve.Gaussian(-0.2, 0.3, 1.2),
                    Nitrogen = FitnessCurve.Gaussian(-1, 9, 90),
                    Phosphorus = FitnessCurve.Gaussian(-0.5, 3, 80),
                    Potassium = FitnessCurve.Gaussian(-5, 60, 500),
                    SoilPh = FitnessCurve.Gaussian(3.0, 5.8, 10.5),
                    Salinity = FitnessCurve.Gaussian(-0.1, 2, 8),
                    Slope = FitnessCurve.Gaussian(-1, 15, 45),
                    SurfaceStability = FitnessCurve.Gaussian(0.15, 0.8, 1.2),
                    WindExposure = FitnessCurve.Gaussian(-1, 10, 28)
                })
                .Build(),
            new PlantSpeciesBuilder("tundra-moss", "苔藓", PlantFunctionalType.Moss)
                .Lifespan(25).Height(0.08).CrownRadius(0.15).MatureBiomass(0.35).LeafAreaIndex(1.0)
                .SpecificLeafArea(30).RootingDepth(0.12).GrowthRate(0.25).Fecundity(0.1)
                .DispersalDistance(15).ShadeTolerance(0.7).FireResistance(0.05).DisturbanceTolerance(0.15)
                .Fitness(new SpeciesFitnessProfile
                {
                    Temperature = FitnessCurve.Gaussian(-30, -2, 12),
                    GrowingDegreeDays = FitnessCurve.Gaussian(-10, 300, 2500),
                    MinimumTemperature = FitnessCurve.Gaussian(-52, -28, -4),
                    Precipitation = FitnessCurve.Gaussian(40, 320, 1600),
                    SoilMoisture = FitnessCurve.Gaussian(0.2, 0.72, 1.55),
                    WaterTableDepth = FitnessCurve.Gaussian(-0.5, 0.6, 12),
                    Light = FitnessCurve.Gaussian(0.25, 0.68, 1.25),
                    SoilDepth = FitnessCurve.Gaussian(0.005, 0.25, 30),
                    SoilTexture = FitnessCurve.Gaussian(0.02, 0.25, 1.2),
                    Nitrogen = FitnessCurve.Gaussian(-1, 5, 90),
                    Phosphorus = FitnessCurve.Gaussian(-0.5, 2, 80),
                    Potassium = FitnessCurve.Gaussian(-5, 40, 500),
                    SoilPh = FitnessCurve.Gaussian(3.0, 5.6, 10.5),
                    Salinity = FitnessCurve.Gaussian(-0.1, 1, 4),
                    Slope = FitnessCurve.Gaussian(-1, 10, 35),
                    SurfaceStability = FitnessCurve.Gaussian(0.15, 0.8, 1.2),
                    WindExposure = FitnessCurve.Gaussian(-1, 6, 18)
                })
                .Build(),
            new PlantSpeciesBuilder("tundra-lichen", "地衣", PlantFunctionalType.Lichen)
                .Lifespan(40).Height(0.04).CrownRadius(0.12).MatureBiomass(0.15).LeafAreaIndex(0.5)
                .SpecificLeafArea(8).RootingDepth(0.03).GrowthRate(0.12).Fecundity(0.12)
                .DispersalDistance(20).ShadeTolerance(0.5).FireResistance(0.1).DisturbanceTolerance(0.1)
                .Fitness(new SpeciesFitnessProfile
                {
                    Temperature = FitnessCurve.Gaussian(-35, -5, 10),
                    GrowingDegreeDays = FitnessCurve.Gaussian(-10, 200, 1800),
                    MinimumTemperature = FitnessCurve.Gaussian(-56, -32, -8),
                    Precipitation = FitnessCurve.Gaussian(20, 180, 1000),
                    SoilMoisture = FitnessCurve.Gaussian(0.08, 0.34, 0.72),
                    WaterTableDepth = FitnessCurve.Gaussian(-0.5, 0.4, 10),
                    Light = FitnessCurve.Gaussian(0.35, 0.82, 1.25),
                    SoilDepth = FitnessCurve.Gaussian(0.005, 0.15, 30),
                    SoilTexture = FitnessCurve.Gaussian(0.02, 0.3, 1.2),
                    Nitrogen = FitnessCurve.Gaussian(-1, 2.5, 90),
                    Phosphorus = FitnessCurve.Gaussian(-0.5, 1, 80),
                    Potassium = FitnessCurve.Gaussian(-5, 20, 500),
                    SoilPh = FitnessCurve.Gaussian(3.0, 5.8, 10.5),
                    Salinity = FitnessCurve.Gaussian(-0.1, 2, 8),
                    Slope = FitnessCurve.Gaussian(-1, 14, 42),
                    SurfaceStability = FitnessCurve.Gaussian(0.1, 0.75, 1.2),
                    WindExposure = FitnessCurve.Gaussian(-1, 8, 24)
                })
                .Build(),
            new PlantSpeciesBuilder("savanna-grass", "禾草", PlantFunctionalType.Grass)
                .Lifespan(8).Height(1.0).CrownRadius(0.25).MatureBiomass(1.2).LeafAreaIndex(2.2)
                .SpecificLeafArea(22).RootingDepth(0.8).GrowthRate(0.35).Fecundity(0.2)
                .DispersalDistance(25).ShadeTolerance(0.05).FireResistance(0.75).DisturbanceTolerance(0.8)
                .Fitness(new SpeciesFitnessProfile
                {
                    Temperature = FitnessCurve.Gaussian(5, 25, 40),
                    GrowingDegreeDays = FitnessCurve.Gaussian(1200, 5200, 14000),
                    MinimumTemperature = FitnessCurve.Gaussian(-6, 12, 28),
                    Precipitation = FitnessCurve.Gaussian(80, 550, 2400),
                    SoilMoisture = FitnessCurve.Gaussian(0.12, 0.42, 0.82),
                    WaterTableDepth = FitnessCurve.Gaussian(-0.5, 1.5, 50),
                    Light = FitnessCurve.Gaussian(0.45, 0.9, 1.25),
                    SoilDepth = FitnessCurve.Gaussian(0.05, 0.9, 15),
                    SoilTexture = FitnessCurve.Gaussian(-0.2, 0.35, 1.2),
                    Nitrogen = FitnessCurve.Gaussian(-1, 9, 90),
                    Phosphorus = FitnessCurve.Gaussian(-0.5, 3.5, 80),
                    Potassium = FitnessCurve.Gaussian(-5, 70, 500),
                    SoilPh = FitnessCurve.Gaussian(3.8, 6.8, 11.0),
                    Salinity = FitnessCurve.Gaussian(-0.1, 3, 12),
                    Slope = FitnessCurve.Gaussian(-1, 12, 38),
                    SurfaceStability = FitnessCurve.Gaussian(0.15, 0.75, 1.2),
                    WindExposure = FitnessCurve.Gaussian(-1, 8, 24)
                })
                .Build(),
            new PlantSpeciesBuilder("arid-shrub", "旱生灌木", PlantFunctionalType.Shrub)
                .Lifespan(50).Height(1.5).CrownRadius(0.9).MatureBiomass(1.8).LeafAreaIndex(1.2)
                .SpecificLeafArea(7).RootingDepth(1.6).GrowthRate(0.2).Fecundity(0.08)
                .DispersalDistance(30).ShadeTolerance(0.1).FireResistance(0.35).DisturbanceTolerance(0.5)
                .Fitness(new SpeciesFitnessProfile
                {
                    Temperature = FitnessCurve.Gaussian(0, 24, 42),
                    GrowingDegreeDays = FitnessCurve.Gaussian(800, 4800, 14000),
                    MinimumTemperature = FitnessCurve.Gaussian(-10, 10, 30),
                    Precipitation = FitnessCurve.Gaussian(15, 170, 850),
                    SoilMoisture = FitnessCurve.Gaussian(0.04, 0.22, 0.5),
                    WaterTableDepth = FitnessCurve.Gaussian(-0.5, 2, 50),
                    Light = FitnessCurve.Gaussian(0.45, 0.9, 1.25),
                    SoilDepth = FitnessCurve.Gaussian(0.05, 1.0, 15),
                    SoilTexture = FitnessCurve.Gaussian(0.08, 0.35, 1.2),
                    Nitrogen = FitnessCurve.Gaussian(-1, 5, 90),
                    Phosphorus = FitnessCurve.Gaussian(-0.5, 2.5, 80),
                    Potassium = FitnessCurve.Gaussian(-5, 80, 500),
                    SoilPh = FitnessCurve.Gaussian(4.5, 7.6, 11.0),
                    Salinity = FitnessCurve.Gaussian(-0.1, 6, 20),
                    Slope = FitnessCurve.Gaussian(-1, 15, 42),
                    SurfaceStability = FitnessCurve.Gaussian(0.15, 0.8, 1.2),
                    WindExposure = FitnessCurve.Gaussian(-1, 10, 28)
                })
                .Build(),
            new PlantSpeciesBuilder("riparian-herb", "湿生草本", PlantFunctionalType.Herb)
                .Lifespan(10).Height(1.2).CrownRadius(0.3).MatureBiomass(1.0).LeafAreaIndex(2.5)
                .SpecificLeafArea(24).RootingDepth(0.5).GrowthRate(0.4).Fecundity(0.15)
                .DispersalDistance(20).ShadeTolerance(0.5).FireResistance(0.1).DisturbanceTolerance(0.3)
                .Fitness(new SpeciesFitnessProfile
                {
                    Temperature = FitnessCurve.Gaussian(0, 20, 36),
                    GrowingDegreeDays = FitnessCurve.Gaussian(400, 3200, 12000),
                    MinimumTemperature = FitnessCurve.Gaussian(-15, 2, 20),
                    Precipitation = FitnessCurve.Gaussian(250, 1400, 4200),
                    SoilMoisture = FitnessCurve.Gaussian(0.35, 0.8, 1.6),
                    WaterTableDepth = FitnessCurve.Gaussian(-0.5, 0.8, 5),
                    Light = FitnessCurve.Gaussian(0.05, 0.45, 1.25),
                    SoilDepth = FitnessCurve.Gaussian(0.08, 1.0, 18),
                    SoilTexture = FitnessCurve.Gaussian(-0.2, 0.35, 1.2),
                    Nitrogen = FitnessCurve.Gaussian(-1, 18, 90),
                    Phosphorus = FitnessCurve.Gaussian(-0.5, 6, 80),
                    Potassium = FitnessCurve.Gaussian(-5, 100, 500),
                    SoilPh = FitnessCurve.Gaussian(3.8, 6.5, 11.0),
                    Salinity = FitnessCurve.Gaussian(-0.1, 1.5, 6),
                    Slope = FitnessCurve.Gaussian(-1, 6, 25),
                    SurfaceStability = FitnessCurve.Gaussian(0.2, 0.8, 1.2),
                    WindExposure = FitnessCurve.Gaussian(-1, 5, 16)
                })
                .Build()
        ];
    }
}
