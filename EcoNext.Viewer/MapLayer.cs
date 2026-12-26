using System.Drawing;

namespace EcoNext.Viewer;

public enum MapLayer
{
    SurfaceMaterial,
    Elevation,
    WaterDepth,
    Flow,
    Precipitation,
    Temperature,
    Evaporation,
    Pressure,
    Humidity,
    Wind,
    OceanCurrent,
    Tectonics,
    Volcanism,
    UndergroundDensity,
    OutputSamples,
    CompressionError,
    NearSurfaceTemperature,
    GrowingDegreeDays,
    SolarIllumination,
    WindExposure,
    SoilMoisture,
    SoilPh,
    SoilTexture,
    SoilSalinity,
    VegetationCoverage,
    VegetationLeafAreaIndex,
    VegetationDominantSpecies,
    VegetationSpeciesRichness,
    VegetationTreeFraction
}

/// <summary>图层名称、图例与色带。</summary>
public static class MapLayers
{
    public static readonly MapLayer[] All = Enum.GetValues<MapLayer>();

    public static string DisplayName(MapLayer layer) => layer switch
    {
        MapLayer.SurfaceMaterial => "地表材料",
        MapLayer.Elevation => "高程",
        MapLayer.WaterDepth => "水深",
        MapLayer.Flow => "河网流量",
        MapLayer.Precipitation => "降水",
        MapLayer.Temperature => "气温",
        MapLayer.Evaporation => "潜在蒸发",
        MapLayer.Pressure => "气压",
        MapLayer.Humidity => "相对湿度",
        MapLayer.Wind => "近地面风",
        MapLayer.OceanCurrent => "洋流",
        MapLayer.Tectonics => "板块构造",
        MapLayer.Volcanism => "火山活动",
        MapLayer.UndergroundDensity => "地下密度",
        MapLayer.OutputSamples => "输出采样数",
        MapLayer.CompressionError => "压缩误差",
        MapLayer.NearSurfaceTemperature => "近地表气温",
        MapLayer.GrowingDegreeDays => "生长度日 GDD",
        MapLayer.SolarIllumination => "地表光照",
        MapLayer.WindExposure => "风暴露度",
        MapLayer.SoilMoisture => "土壤含水量",
        MapLayer.SoilPh => "土壤 pH",
        MapLayer.SoilTexture => "土壤质地",
        MapLayer.SoilSalinity => "土壤盐分",
        MapLayer.VegetationCoverage => "植被覆盖度",
        MapLayer.VegetationLeafAreaIndex => "叶面积指数 LAI",
        MapLayer.VegetationDominantSpecies => "优势物种",
        MapLayer.VegetationSpeciesRichness => "物种丰富度",
        MapLayer.VegetationTreeFraction => "乔木生物量占比",
        _ => layer.ToString()
    };

    public static string Legend(MapLayer layer) => layer switch
    {
        MapLayer.SurfaceMaterial => "放大按最上层材料着色；概览按高程底色叠加 L0 连续河湖水面",
        MapLayer.Elevation => "m（蓝=低，绿=平原，褐=山地，白=高山）",
        MapLayer.WaterDepth => "m（浅蓝=浅水，深蓝=深水，深灰=无地表水；概览直接采样 L0）",
        MapLayer.Flow => "L0 等效地表径流（对数色带，亮蓝=大流量河道）",
        MapLayer.Precipitation => "mm/yr（棕黄=干旱，蓝=湿润）",
        MapLayer.Temperature => "°C（蓝=寒冷，黄=温和，红=炎热）",
        MapLayer.Evaporation => "mm/yr（深蓝=低，红=高）",
        MapLayer.Pressure => "Pa（紫=低压，白=常压，红=高压）",
        MapLayer.Humidity => "%（棕=干燥，蓝=湿润）",
        MapLayer.Wind => "m/s（箭头为风向与风速）",
        MapLayer.OceanCurrent => "m/s（箭头为流向与流速）",
        MapLayer.Tectonics => "亮=陆壳板块，暗=洋壳板块；红=会聚，绿=张裂，黄=转换边界",
        MapLayer.Volcanism => "0–1（暗=无，橙红=俯冲弧/张裂/地幔柱热点）",
        MapLayer.UndergroundDensity => "所选高度区间内非空气、非水固体体素占比（蓝=低，红=高）",
        MapLayer.OutputSamples => "当前截面区块压缩后的每轴采样数 M",
        MapLayer.CompressionError => "当前截面区块减采样前后的最大密度误差（m）",
        MapLayer.NearSurfaceTemperature => "°C（年均气温 + 坡向光照修正）",
        MapLayer.GrowingDegreeDays => "°C·d（基温 5°C 年积温）",
        MapLayer.SolarIllumination => "0–1（坡向坡度 + 地形遮蔽）",
        MapLayer.WindExposure => "m/s（区域风速 × 地形暴露）",
        MapLayer.SoilMoisture => "体积含水率（0–1）",
        MapLayer.SoilPh => "pH（4.5 酸性–9 碱性）",
        MapLayer.SoilTexture => "黏粒占比（0–1）",
        MapLayer.SoilSalinity => "dS/m（电导率）",
        MapLayer.VegetationCoverage => "0–1（生态位模拟总覆盖度）",
        MapLayer.VegetationLeafAreaIndex => "m²/m²（冠层 LAI）",
        MapLayer.VegetationDominantSpecies => "按优势物种索引着色（灰=无植被）",
        MapLayer.VegetationSpeciesRichness => "物种数（覆盖度 > 1%）",
        MapLayer.VegetationTreeFraction => "0–1（乔木地上生物量占比）",
        _ => ""
    };

    public static bool IsVector(MapLayer layer) => layer is MapLayer.Wind or MapLayer.OceanCurrent;

    public static bool IsAnalyticTile(MapLayer layer) =>
        layer is MapLayer.Evaporation or MapLayer.Pressure or MapLayer.Humidity or MapLayer.Wind or MapLayer.OceanCurrent;

    public static bool IsEnvironmentLayer(MapLayer layer) =>
        layer is MapLayer.NearSurfaceTemperature or MapLayer.GrowingDegreeDays or MapLayer.SolarIllumination
            or MapLayer.WindExposure or MapLayer.SoilMoisture or MapLayer.SoilPh or MapLayer.SoilTexture
            or MapLayer.SoilSalinity;

    public static bool IsVegetationLayer(MapLayer layer) =>
        layer is MapLayer.VegetationCoverage or MapLayer.VegetationLeafAreaIndex or MapLayer.VegetationDominantSpecies
            or MapLayer.VegetationSpeciesRichness or MapLayer.VegetationTreeFraction;

    public static string FormatValue(MapLayer layer, float value)
    {
        if (float.IsNaN(value)) return "—";
        return layer switch
        {
            MapLayer.Elevation => $"{value:0} m",
            MapLayer.WaterDepth => $"{value:0} m",
            MapLayer.Flow => $"{value * 1024:0} m³/yr",
            MapLayer.Precipitation => $"{value:0} mm/yr",
            MapLayer.Temperature => $"{value:0.0} °C",
            MapLayer.Evaporation => $"{value:0} mm/yr",
            MapLayer.Pressure => $"{value:0} Pa",
            MapLayer.Humidity => $"{value * 100:0} %",
            MapLayer.Wind => $"{value:0.0} m/s",
            MapLayer.OceanCurrent => $"{value:0.00} m/s",
            MapLayer.Tectonics => $"{value / 1000:0.0} km 至边界",
            MapLayer.Volcanism => $"{value:0.00}",
            MapLayer.UndergroundDensity => $"{value * 100:0.0}%",
            MapLayer.OutputSamples => $"{value:0} 样本/轴",
            MapLayer.CompressionError => $"{value:0.####} m",
            MapLayer.NearSurfaceTemperature => $"{value:0.0} °C",
            MapLayer.GrowingDegreeDays => $"{value:0} °C·d",
            MapLayer.SolarIllumination => $"{value:0.00}",
            MapLayer.WindExposure => $"{value:0.0} m/s",
            MapLayer.SoilMoisture => $"{value:0.00}",
            MapLayer.SoilPh => $"{value:0.0}",
            MapLayer.SoilTexture => $"黏粒 {value * 100:0}%",
            MapLayer.SoilSalinity => $"{value:0.00} dS/m",
            MapLayer.VegetationCoverage => $"{value * 100:0} %",
            MapLayer.VegetationLeafAreaIndex => $"{value:0.0}",
            MapLayer.VegetationDominantSpecies => value < 0 ? "无植被" : $"物种 #{value:0}",
            MapLayer.VegetationSpeciesRichness => $"{value:0} 种",
            MapLayer.VegetationTreeFraction => $"{value * 100:0} %",
            _ => $"{value:0.##}"
        };
    }

    public static Color Colorize(MapLayer layer, float value)
    {
        if (float.IsNaN(value)) return Color.FromArgb(24, 26, 32);
        return layer switch
        {
            MapLayer.Elevation => Ramp(value, ElevationStops),
            MapLayer.WaterDepth => Ramp(value, WaterDepthStops),
            MapLayer.Flow => Ramp(value, FlowStops),
            MapLayer.Precipitation => Ramp(value, PrecipitationStops),
            MapLayer.Temperature => Ramp(value, TemperatureStops),
            MapLayer.Evaporation => Ramp(value, EvaporationStops),
            MapLayer.Pressure => Ramp(value, PressureStops),
            MapLayer.Humidity => Ramp(value, HumidityStops),
            MapLayer.Wind => Ramp(value, WindStops),
            MapLayer.OceanCurrent => Ramp(value, OceanCurrentStops),
            MapLayer.Volcanism => Ramp(value, VolcanismStops),
            MapLayer.UndergroundDensity => Ramp(value, DensityStops),
            MapLayer.OutputSamples => Ramp(value, OutputSampleStops),
            MapLayer.CompressionError => Ramp(value, CompressionErrorStops),
            MapLayer.NearSurfaceTemperature => Ramp(value, TemperatureStops),
            MapLayer.GrowingDegreeDays => Ramp(value, GddStops),
            MapLayer.SolarIllumination => Ramp(value, IlluminationStops),
            MapLayer.WindExposure => Ramp(value, WindStops),
            MapLayer.SoilMoisture => Ramp(value, MoistureStops),
            MapLayer.SoilPh => Ramp(value, SoilPhStops),
            MapLayer.SoilTexture => Ramp(value, TextureStops),
            MapLayer.SoilSalinity => Ramp(value, SalinityStops),
            MapLayer.VegetationCoverage => Ramp(value, VegetationCoverageStops),
            MapLayer.VegetationLeafAreaIndex => Ramp(value, VegetationLaiStops),
            MapLayer.VegetationDominantSpecies => value < 0
                ? Color.FromArgb(28, 30, 34)
                : Hsv((value * 0.618034f) % 1f, 0.62f, 0.88f),
            MapLayer.VegetationSpeciesRichness => Ramp(value, VegetationRichnessStops),
            MapLayer.VegetationTreeFraction => Ramp(value, VegetationTreeStops),
            _ => Color.FromArgb(128, 128, 128)
        };
    }

    public static Color ColorizeTectonic(TectonicSample tectonic)
    {
        // 底色按板块 ID 着色：陆壳偏亮、洋壳偏暗；近边界处按边界类型叠加颜色。
        var hue = (tectonic.PlateId & 0xffff) / 65536f;
        var baseColor = Hsv(hue, 0.42f, 0.82f - 0.42f * (float)tectonic.OceanicCrustFraction);
        var proximity = 1f - Math.Clamp((float)(tectonic.BoundaryDistanceMeters / 52000.0), 0f, 1f);
        if (proximity <= 0.05f) return baseColor;
        var edge = tectonic.BoundaryKind switch
        {
            PlateBoundaryKind.Convergent => Color.FromArgb(232, 70, 52),
            PlateBoundaryKind.Divergent => Color.FromArgb(62, 196, 108),
            PlateBoundaryKind.Transform => Color.FromArgb(242, 208, 72),
            _ => baseColor
        };
        var blend = Math.Clamp(proximity * 1.35f, 0f, 1f);
        return Color.FromArgb(
            (int)(baseColor.R + (edge.R - baseColor.R) * blend),
            (int)(baseColor.G + (edge.G - baseColor.G) * blend),
            (int)(baseColor.B + (edge.B - baseColor.B) * blend));
    }

    private static Color Hsv(float hue, float saturation, float value)
    {
        var h = (hue - MathF.Floor(hue)) * 6f;
        var sector = (int)h;
        var f = h - sector;
        var p = value * (1 - saturation);
        var q = value * (1 - saturation * f);
        var t = value * (1 - saturation * (1 - f));
        var (r, g, b) = sector switch
        {
            0 => (value, t, p),
            1 => (q, value, p),
            2 => (p, value, t),
            3 => (p, q, value),
            4 => (t, p, value),
            _ => (value, p, q)
        };
        return Color.FromArgb((int)(r * 255), (int)(g * 255), (int)(b * 255));
    }

    private static readonly (float Value, Color Color)[] ElevationStops =
    [
        (-2048, Color.FromArgb(10, 28, 66)), (-500, Color.FromArgb(18, 52, 104)),
        (0, Color.FromArgb(48, 96, 138)), (0.5f, Color.FromArgb(86, 134, 82)),
        (250, Color.FromArgb(110, 146, 84)), (800, Color.FromArgb(168, 156, 94)),
        (1500, Color.FromArgb(148, 112, 82)), (2300, Color.FromArgb(150, 148, 152)),
        (3200, Color.FromArgb(240, 243, 248)), (4096, Color.FromArgb(255, 255, 255))
    ];

    private static readonly (float Value, Color Color)[] WaterDepthStops =
    [
        (0, Color.FromArgb(22, 26, 32)), (0.01f, Color.FromArgb(110, 168, 204)),
        (40, Color.FromArgb(56, 120, 176)), (120, Color.FromArgb(20, 60, 120)),
        (400, Color.FromArgb(8, 28, 72)), (2048, Color.FromArgb(4, 12, 40))
    ];

    private static readonly (float Value, Color Color)[] FlowStops =
    [
        (0, Color.FromArgb(24, 26, 32)), (0.5f, Color.FromArgb(34, 52, 80)),
        (5, Color.FromArgb(44, 92, 140)), (60, Color.FromArgb(70, 160, 210)),
        (400, Color.FromArgb(150, 220, 250)), (4000, Color.FromArgb(240, 250, 255))
    ];

    private static readonly (float Value, Color Color)[] PrecipitationStops =
    [
        (0, Color.FromArgb(214, 196, 150)), (300, Color.FromArgb(196, 190, 130)),
        (700, Color.FromArgb(140, 186, 120)), (1200, Color.FromArgb(70, 150, 170)),
        (1900, Color.FromArgb(40, 100, 180)), (3000, Color.FromArgb(24, 50, 140))
    ];

    private static readonly (float Value, Color Color)[] TemperatureStops =
    [
        (-25, Color.FromArgb(60, 60, 150)), (-5, Color.FromArgb(90, 130, 200)),
        (5, Color.FromArgb(140, 200, 220)), (15, Color.FromArgb(235, 235, 190)),
        (24, Color.FromArgb(240, 170, 70)), (32, Color.FromArgb(200, 60, 36)),
        (45, Color.FromArgb(150, 20, 20))
    ];

    private static readonly (float Value, Color Color)[] EvaporationStops =
    [
        (0, Color.FromArgb(24, 34, 58)), (300, Color.FromArgb(50, 96, 130)),
        (700, Color.FromArgb(100, 160, 160)), (1200, Color.FromArgb(235, 205, 120)),
        (1800, Color.FromArgb(225, 110, 55)), (2800, Color.FromArgb(170, 40, 30))
    ];

    private static readonly (float Value, Color Color)[] PressureStops =
    [
        (94000, Color.FromArgb(70, 50, 140)), (97000, Color.FromArgb(70, 120, 190)),
        (100000, Color.FromArgb(120, 190, 215)), (101500, Color.FromArgb(240, 240, 225)),
        (102500, Color.FromArgb(235, 170, 80)), (103500, Color.FromArgb(175, 55, 40))
    ];

    private static readonly (float Value, Color Color)[] HumidityStops =
    [
        (0, Color.FromArgb(150, 100, 50)), (0.25f, Color.FromArgb(214, 196, 140)),
        (0.5f, Color.FromArgb(160, 200, 200)), (0.75f, Color.FromArgb(70, 140, 200)),
        (1, Color.FromArgb(24, 60, 150))
    ];

    private static readonly (float Value, Color Color)[] WindStops =
    [
        (0, Color.FromArgb(20, 28, 44)), (3, Color.FromArgb(40, 80, 130)),
        (6, Color.FromArgb(70, 150, 180)), (9, Color.FromArgb(160, 210, 160)),
        (12, Color.FromArgb(250, 220, 110)), (18, Color.FromArgb(250, 120, 60))
    ];

    private static readonly (float Value, Color Color)[] OceanCurrentStops =
    [
        (0, Color.FromArgb(12, 30, 56)), (0.1f, Color.FromArgb(24, 70, 120)),
        (0.25f, Color.FromArgb(50, 130, 170)), (0.5f, Color.FromArgb(130, 205, 190)),
        (0.8f, Color.FromArgb(250, 225, 120)), (1.5f, Color.FromArgb(250, 120, 60))
    ];

    private static readonly (float Value, Color Color)[] VolcanismStops =
    [
        (0, Color.FromArgb(22, 24, 34)), (0.15f, Color.FromArgb(52, 40, 96)),
        (0.35f, Color.FromArgb(150, 50, 110)), (0.6f, Color.FromArgb(240, 100, 50)),
        (0.85f, Color.FromArgb(255, 210, 90)), (1, Color.FromArgb(255, 255, 230))
    ];

    private static readonly (float Value, Color Color)[] DensityStops =
    [
        (0, Color.FromArgb(16, 20, 32)), (0.15f, Color.FromArgb(24, 62, 112)),
        (0.35f, Color.FromArgb(30, 132, 148)), (0.55f, Color.FromArgb(72, 176, 96)),
        (0.75f, Color.FromArgb(226, 196, 64)), (0.9f, Color.FromArgb(236, 118, 42)),
        (1, Color.FromArgb(214, 46, 38))
    ];

    private static readonly (float Value, Color Color)[] OutputSampleStops =
    [
        (1, Color.FromArgb(24, 32, 54)), (4, Color.FromArgb(36, 86, 132)),
        (16, Color.FromArgb(42, 156, 160)), (64, Color.FromArgb(126, 190, 92)),
        (256, Color.FromArgb(236, 190, 70)), (1280, Color.FromArgb(230, 82, 50))
    ];

    private static readonly (float Value, Color Color)[] CompressionErrorStops =
    [
        (0, Color.FromArgb(20, 28, 42)), (0.01f, Color.FromArgb(40, 100, 140)),
        (0.1f, Color.FromArgb(56, 170, 154)), (0.25f, Color.FromArgb(212, 198, 88)),
        (0.5f, Color.FromArgb(230, 130, 58)), (1, Color.FromArgb(218, 54, 44))
    ];

    private static readonly (float Value, Color Color)[] GddStops =
    [
        (0, Color.FromArgb(30, 40, 70)), (500, Color.FromArgb(60, 120, 160)),
        (1500, Color.FromArgb(120, 190, 150)), (3000, Color.FromArgb(240, 210, 90)),
        (5000, Color.FromArgb(236, 130, 50)), (7000, Color.FromArgb(200, 50, 30))
    ];

    private static readonly (float Value, Color Color)[] IlluminationStops =
    [
        (0, Color.FromArgb(14, 18, 34)), (0.25f, Color.FromArgb(40, 60, 110)),
        (0.5f, Color.FromArgb(110, 140, 130)), (0.75f, Color.FromArgb(230, 210, 120)),
        (1, Color.FromArgb(255, 248, 210))
    ];

    private static readonly (float Value, Color Color)[] VegetationCoverageStops =
    [
        (0, Color.FromArgb(36, 34, 28)), (0.15f, Color.FromArgb(92, 104, 58)),
        (0.4f, Color.FromArgb(96, 150, 66)), (0.7f, Color.FromArgb(46, 132, 52)),
        (1, Color.FromArgb(16, 92, 34))
    ];

    private static readonly (float Value, Color Color)[] VegetationLaiStops =
    [
        (0, Color.FromArgb(32, 34, 30)), (1, Color.FromArgb(90, 110, 58)),
        (2.5f, Color.FromArgb(88, 156, 70)), (4.5f, Color.FromArgb(38, 132, 54)),
        (6, Color.FromArgb(18, 96, 38)), (8, Color.FromArgb(10, 64, 28))
    ];

    private static readonly (float Value, Color Color)[] VegetationRichnessStops =
    [
        (0, Color.FromArgb(32, 34, 30)), (1, Color.FromArgb(92, 118, 72)),
        (3, Color.FromArgb(72, 150, 92)), (6, Color.FromArgb(200, 190, 80)),
        (9, Color.FromArgb(228, 126, 52)), (14, Color.FromArgb(200, 60, 44))
    ];

    private static readonly (float Value, Color Color)[] VegetationTreeStops =
    [
        (0, Color.FromArgb(70, 82, 44)), (0.25f, Color.FromArgb(100, 132, 60)),
        (0.6f, Color.FromArgb(46, 116, 56)), (1, Color.FromArgb(16, 72, 34))
    ];

    private static readonly (float Value, Color Color)[] MoistureStops =
    [
        (0, Color.FromArgb(150, 110, 60)), (0.15f, Color.FromArgb(200, 170, 110)),
        (0.35f, Color.FromArgb(160, 200, 170)), (0.6f, Color.FromArgb(70, 150, 190)),
        (1, Color.FromArgb(24, 70, 150))
    ];

    private static readonly (float Value, Color Color)[] SoilPhStops =
    [
        (4.5f, Color.FromArgb(190, 70, 50)), (5.5f, Color.FromArgb(220, 150, 70)),
        (6.8f, Color.FromArgb(150, 190, 110)), (7.5f, Color.FromArgb(120, 170, 190)),
        (9, Color.FromArgb(110, 70, 160))
    ];

    private static readonly (float Value, Color Color)[] TextureStops =
    [
        (0, Color.FromArgb(226, 205, 152)), (0.15f, Color.FromArgb(196, 180, 130)),
        (0.3f, Color.FromArgb(170, 150, 120)), (0.5f, Color.FromArgb(150, 120, 100)),
        (1, Color.FromArgb(120, 80, 70))
    ];

    private static readonly (float Value, Color Color)[] SalinityStops =
    [
        (0, Color.FromArgb(30, 60, 80)), (0.5f, Color.FromArgb(70, 140, 150)),
        (2, Color.FromArgb(190, 190, 120)), (6, Color.FromArgb(220, 130, 60)),
        (15, Color.FromArgb(190, 40, 40))
    ];

    private static Color Ramp(float value, (float Value, Color Color)[] stops)
    {
        if (value <= stops[0].Value) return stops[0].Color;
        for (var i = 1; i < stops.Length; i++)
        {
            if (value > stops[i].Value) continue;
            var a = stops[i - 1];
            var b = stops[i];
            var t = (value - a.Value) / (b.Value - a.Value);
            return Color.FromArgb(
                (int)(a.Color.R + (b.Color.R - a.Color.R) * t),
                (int)(a.Color.G + (b.Color.G - a.Color.G) * t),
                (int)(a.Color.B + (b.Color.B - a.Color.B) * t));
        }

        return stops[^1].Color;
    }
}

/// <summary>低倍缩放下的宏观概览采样：直接用解析模型（宏观地形、气候、大气、洋流）取色，无需构建模拟区。</summary>
public static class OverviewSampler
{
    public static Color SampleColor(TerrainWorld world, MapLayer layer, double worldX, double worldY,
        double densityMinZ = -2048, double densityMaxZ = 4096, double footprintMeters = 32.0)
    {
        switch (layer)
        {
            case MapLayer.WaterDepth:
            {
                // 概览直接读取 L0 解析河道与连续水深（不再退回宏观高程导致看不到河流）。
                var sample = world.SampleCoarseHydrology(worldX, worldY, Math.Max(0.0, footprintMeters));
                return MapLayers.Colorize(MapLayer.WaterDepth, (float)sample.WaterDepthMeters);
            }
            case MapLayer.Flow:
            {
                var sample = world.SampleCoarseHydrology(worldX, worldY, Math.Max(0.0, footprintMeters));
                return MapLayers.Colorize(MapLayer.Flow, (float)Math.Clamp(sample.Flow, 0.0, 8000.0));
            }
            case MapLayer.SurfaceMaterial:
            {
                // 概览尺度不构建体素区块：以高程色带为陆地底色，按像素足迹内河道/湖海水面覆盖率叠加连续蓝色水体。
                var sample = world.SampleCoarseHydrology(worldX, worldY, Math.Max(0.0, footprintMeters));
                var seaLevel = world.Definition.Settings.SeaLevelMeters;
                var isStanding = sample.ElevationMeters < seaLevel || sample.IsLake;
                var waterDepth = sample.WaterDepthMeters;
                var baseColor = MapLayers.Colorize(MapLayer.Elevation, (float)sample.ElevationMeters);
                if (sample.ElevationMeters > seaLevel && sample.SedimentDepositFraction > 0.25)
                {
                    // 冲积扇/三角洲在概览中以柔和低对比度的冲积土色调提示，避免形成孤立的重色椭圆斑。
                    var grain = sample.DepositedGrainSizeMeters;
                    var (sr, sg, sb) = grain > 0.002 ? (154, 142, 114) : (176, 166, 132);
                    var sedBlend = Math.Clamp((sample.SedimentDepositFraction - 0.25) / 0.65, 0.0, 1.0) * 0.38;
                    baseColor = Color.FromArgb(
                        (int)(baseColor.R + (sr - baseColor.R) * sedBlend),
                        (int)(baseColor.G + (sg - baseColor.G) * sedBlend),
                        (int)(baseColor.B + (sb - baseColor.B) * sedBlend));
                }

                var coverage = 0.0;
                var waterLevelAboveSea = isStanding && sample.ElevationMeters < seaLevel;
                if (isStanding)
                    coverage = Math.Clamp(waterDepth / 0.4, 0.0, 1.0);
                else if (!waterLevelAboveSea)
                {
                    // 河道：横断面连续覆盖权重（满槽核心为 1，跨岸坡平滑归零）直接作为制图覆盖率，保证鲜蓝连续水色。
                    coverage = sample.ChannelInfluence;
                }
                if (coverage <= 0.01) return baseColor;
                if (coverage <= 0.01)
                    return baseColor;
                var t = Math.Clamp(waterDepth / 12.0, 0.0, 1.0);
                var fresh = sample.ElevationMeters >= seaLevel;
                var wr = fresh ? (int)(62 + (30 - 62) * t) : 44;
                var wg = fresh ? (int)(138 + (92 - 138) * t) : 110;
                var wb = fresh ? (int)(210 + (168 - 210) * t) : 176;
                var r = (int)Math.Round(baseColor.R + (wr - baseColor.R) * coverage);
                var g = (int)Math.Round(baseColor.G + (wg - baseColor.G) * coverage);
                var b = (int)Math.Round(baseColor.B + (wb - baseColor.B) * coverage);
                return Color.FromArgb(r, g, b);
            }
            case MapLayer.UndergroundDensity:
            {
                var surface = world.SampleMacroTerrain(worldX, worldY).InitialElevationMeters;
                return MapLayers.Colorize(layer, (float)DensityFraction(surface, densityMinZ, densityMaxZ));
            }
            case MapLayer.OceanCurrent:
            {
                var current = world.SampleOceanCurrent(worldX, worldY);
                return MapLayers.Colorize(layer, current is { } c ? c.CurrentMetersPerSecond.Length() : float.NaN);
            }
            case MapLayer.OutputSamples:
            case MapLayer.CompressionError:
            case MapLayer.VegetationCoverage:
            case MapLayer.VegetationLeafAreaIndex:
            case MapLayer.VegetationDominantSpecies:
            case MapLayer.VegetationSpeciesRichness:
            case MapLayer.VegetationTreeFraction:
                return MapLayers.Colorize(layer, float.NaN);
            case MapLayer.Tectonics:
                return MapLayers.ColorizeTectonic(world.SampleTectonics(worldX, worldY));
            case MapLayer.Volcanism:
                return MapLayers.Colorize(layer, (float)world.SampleTectonics(worldX, worldY).VolcanicActivity);
            case MapLayer.Wind:
            {
                var macro = world.SampleMacroTerrain(worldX, worldY);
                var air = world.SampleAtmosphere(worldX, worldY, macro.InitialElevationMeters);
                return MapLayers.Colorize(layer, air is { } a ? a.WindMetersPerSecond.Length() : float.NaN);
            }
            case MapLayer.Pressure:
            case MapLayer.Humidity:
            {
                var macro = world.SampleMacroTerrain(worldX, worldY);
                var air = world.SampleAtmosphere(worldX, worldY, macro.InitialElevationMeters);
                if (air is not { } a) return MapLayers.Colorize(layer, float.NaN);
                return MapLayers.Colorize(layer, layer == MapLayer.Pressure
                    ? (float)a.PressurePascals
                    : (float)a.RelativeHumidity);
            }
            case MapLayer.Precipitation:
            case MapLayer.Temperature:
            case MapLayer.Evaporation:
            {
                var climate = world.SampleClimate(worldX, worldY);
                var value = layer switch
                {
                    MapLayer.Precipitation => climate.PrecipitationMillimetersPerYear,
                    MapLayer.Temperature => climate.TemperatureCelsius,
                    _ => climate.EvaporationMillimetersPerYear
                };
                return MapLayers.Colorize(layer, (float)value);
            }
            case MapLayer.NearSurfaceTemperature:
            case MapLayer.GrowingDegreeDays:
            case MapLayer.SolarIllumination:
            case MapLayer.WindExposure:
            case MapLayer.SoilMoisture:
            case MapLayer.SoilPh:
            case MapLayer.SoilTexture:
            case MapLayer.SoilSalinity:
            {
                // 宏观概览用解析气候/宏观地形近似环境因子，不触发模拟区构建。
                var macro = world.SampleMacroTerrain(worldX, worldY);
                var climate = world.SampleClimate(worldX, worldY);
                var p = Math.Max(0, climate.PrecipitationMillimetersPerYear) * 0.001;
                var e = Math.Max(0, climate.EvaporationMillimetersPerYear) * 0.001;
                var moisture = p / Math.Max(1e-6, p + e);
                var value = layer switch
                {
                    MapLayer.NearSurfaceTemperature => climate.TemperatureCelsius,
                    MapLayer.GrowingDegreeDays => Math.Max(0, climate.TemperatureCelsius - 5) * 365,
                    MapLayer.SolarIllumination => 0.55,
                    MapLayer.WindExposure => climate.WindMetersPerSecond.Length(),
                    MapLayer.SoilMoisture => moisture,
                    MapLayer.SoilPh => Math.Clamp(7.2 - 1.8 * (moisture - 0.5) + 0.8 * (1 - moisture), 4.5, 9),
                    MapLayer.SoilTexture => 0.2 + 0.3 * (1 - moisture),
                    _ => Math.Clamp(0.2 + 6 * (1 - moisture) * (1 - 0.5 * moisture), 0, 20)
                };
                return MapLayers.Colorize(layer, (float)value);
            }
            default:
            {
                // 高程以及依赖模拟区的图层（地表材料、水深、流量）在概览尺度下以宏观地形高程显示。
                var macro = world.SampleMacroTerrain(worldX, worldY);
                return MapLayers.Colorize(MapLayer.Elevation, (float)macro.InitialElevationMeters);
            }
        }
    }

    private static double DensityFraction(double surfaceElevation, double minZ, double maxZ)
    {
        var range = maxZ - minZ;
        if (range <= 1e-6) return surfaceElevation >= maxZ ? 1 : 0;
        return Math.Clamp((surfaceElevation - minZ) / range, 0, 1);
    }

    public static string FormatAnalytic(TerrainWorld world, MapLayer layer, double worldX, double worldY,
        double densityMinZ = -2048, double densityMaxZ = 4096)
    {
        switch (layer)
        {
            case MapLayer.OutputSamples:
            case MapLayer.CompressionError:
                return "压缩诊断请在精细视图中查看";
            case MapLayer.UndergroundDensity:
            {
                var surface = world.SampleMacroTerrain(worldX, worldY).InitialElevationMeters;
                var fraction = DensityFraction(surface, densityMinZ, densityMaxZ);
                return $"地下密度约 {fraction * 100:0}%（{densityMinZ:0}~{densityMaxZ:0} m，概览按宏观高程估计）";
            }
            case MapLayer.OceanCurrent:
            {
                var current = world.SampleOceanCurrent(worldX, worldY);
                if (current is not { } c) return "—";
                var v = c.CurrentMetersPerSecond;
                return $"洋流 {v.Length():0.00} m/s ({v.X:0.00}, {v.Y:0.00}) 水温 {c.TemperatureCelsius:0.0} °C 盐度 {c.Salinity:0.0}";
            }
            case MapLayer.Tectonics:
            {
                var t = world.SampleTectonics(worldX, worldY);
                var kind = t.BoundaryKind switch
                {
                    PlateBoundaryKind.Convergent => "会聚",
                    PlateBoundaryKind.Divergent => "张裂",
                    PlateBoundaryKind.Transform => "转换",
                    _ => "板内"
                };
                return $"板块 #{t.PlateId} {kind} 距边界 {t.BoundaryDistanceMeters / 1000:0.0} km 抬升 {t.UpliftRateMetersPerYear * 1000:0.0} mm/yr";
            }
            case MapLayer.Volcanism:
            {
                var t = world.SampleTectonics(worldX, worldY);
                return $"火山活动 {t.VolcanicActivity:0.00} 地震 {t.SeismicActivity:0.00} 抬升 {t.UpliftRateMetersPerYear * 1000:0.0} mm/yr";
            }
            case MapLayer.Wind:
            case MapLayer.Pressure:
            case MapLayer.Humidity:
            {
                var macro = world.SampleMacroTerrain(worldX, worldY);
                var air = world.SampleAtmosphere(worldX, worldY, macro.InitialElevationMeters);
                if (air is not { } a) return "—";
                var v = a.WindMetersPerSecond;
                return layer switch
                {
                    MapLayer.Wind => $"风 {v.Length():0.0} m/s ({v.X:0.0}, {v.Y:0.0})",
                    MapLayer.Pressure => $"气压 {a.PressurePascals:0} Pa",
                    _ => $"湿度 {a.RelativeHumidity * 100:0} %"
                };
            }
            case MapLayer.Precipitation:
            case MapLayer.Temperature:
            case MapLayer.Evaporation:
            {
                var climate = world.SampleClimate(worldX, worldY);
                return layer switch
                {
                    MapLayer.Precipitation => $"降水 {climate.PrecipitationMillimetersPerYear:0} mm/yr",
                    MapLayer.Temperature => $"气温 {climate.TemperatureCelsius:0.0} °C",
                    _ => $"潜在蒸发 {climate.EvaporationMillimetersPerYear:0} mm/yr"
                };
            }
            default:
            {
                var macro = world.SampleMacroTerrain(worldX, worldY);
                return $"宏观高程 {macro.InitialElevationMeters:0} m";
            }
        }
    }
}
