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
    OceanCurrent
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
        _ => layer.ToString()
    };

    public static string Legend(MapLayer layer) => layer switch
    {
        MapLayer.SurfaceMaterial => "按最上层体素材料着色（放大后显示）",
        MapLayer.Elevation => "m（蓝=低，绿=平原，褐=山地，白=高山）",
        MapLayer.WaterDepth => "m（浅蓝=浅水，深蓝=深水，深灰=无地表水）",
        MapLayer.Flow => "m³/yr（对数色带，亮蓝=大流量）",
        MapLayer.Precipitation => "mm/yr（棕黄=干旱，蓝=湿润）",
        MapLayer.Temperature => "°C（蓝=寒冷，黄=温和，红=炎热）",
        MapLayer.Evaporation => "mm/yr（深蓝=低，红=高）",
        MapLayer.Pressure => "Pa（紫=低压，白=常压，红=高压）",
        MapLayer.Humidity => "%（棕=干燥，蓝=湿润）",
        MapLayer.Wind => "m/s（箭头为风向与风速）",
        MapLayer.OceanCurrent => "m/s（箭头为流向与流速）",
        _ => ""
    };

    public static bool IsVector(MapLayer layer) => layer is MapLayer.Wind or MapLayer.OceanCurrent;

    public static bool IsAnalyticTile(MapLayer layer) =>
        layer is MapLayer.Evaporation or MapLayer.Pressure or MapLayer.Humidity or MapLayer.Wind or MapLayer.OceanCurrent;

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
            _ => Color.FromArgb(128, 128, 128)
        };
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
    public static Color SampleColor(TerrainWorld world, MapLayer layer, double worldX, double worldY)
    {
        switch (layer)
        {
            case MapLayer.OceanCurrent:
            {
                var current = world.SampleOceanCurrent(worldX, worldY);
                return MapLayers.Colorize(layer, current is { } c ? c.CurrentMetersPerSecond.Length() : float.NaN);
            }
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
            default:
            {
                // 高程以及依赖模拟区的图层（地表材料、水深、流量）在概览尺度下以宏观地形高程显示。
                var macro = world.SampleMacroTerrain(worldX, worldY);
                return MapLayers.Colorize(MapLayer.Elevation, (float)macro.InitialElevationMeters);
            }
        }
    }

    public static string FormatAnalytic(TerrainWorld world, MapLayer layer, double worldX, double worldY)
    {
        switch (layer)
        {
            case MapLayer.OceanCurrent:
            {
                var current = world.SampleOceanCurrent(worldX, worldY);
                if (current is not { } c) return "—";
                var v = c.CurrentMetersPerSecond;
                return $"洋流 {v.Length():0.00} m/s ({v.X:0.00}, {v.Y:0.00}) 水温 {c.TemperatureCelsius:0.0} °C 盐度 {c.Salinity:0.0}";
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
