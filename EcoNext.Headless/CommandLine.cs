using System.Globalization;
using EcoNext.Viewer;

namespace EcoNext.Headless;

/// <summary>Headless 工具统一命令行选项：截图、多种子批量与 OBJ 网格导出共用同一套解析与校验。</summary>
internal sealed class HeadlessOptions
{
    public string? Output { get; private set; }
    public MapLayer Layer { get; private set; } = MapLayer.SurfaceMaterial;
    public int Seed { get; private set; } = 5;
    public int[]? Seeds { get; private set; }
    public double CenterX { get; private set; } = 64;
    public double CenterY { get; private set; } = 64;
    public double Scale { get; private set; } = 6;
    public bool ScaleExplicit { get; private set; }
    public double VoxelSize { get; private set; } = 16;
    public int Width { get; private set; } = 1306;
    public int Height { get; private set; } = 800;
    public double Section { get; private set; } = 4096;
    public double DensityMin { get; private set; } = -200;
    public double DensityMax { get; private set; } = 100;
    public double TimeYears { get; private set; } = 1_000_000;
    public string? ExportObj { get; private set; }
    public int ChunkX { get; private set; }
    public int ChunkY { get; private set; }
    public int? ChunkZ { get; private set; }
    public int ObjRadius { get; private set; }
    public bool Benchmark { get; private set; }

    public static HeadlessOptions Parse(string[] args, out string? error)
    {
        var options = new HeadlessOptions();
        error = null;
        var positional = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            var token = args[i];
            if (!token.StartsWith("--", StringComparison.Ordinal))
            {
                positional.Add(token);
                continue;
            }

            string key;
            string? inlineValue = null;
            var equals = token.IndexOf('=');
            if (equals >= 0)
            {
                key = token[..equals];
                inlineValue = token[(equals + 1)..];
            }
            else
            {
                key = token;
            }

            string? Next()
            {
                if (inlineValue is not null) return inlineValue;
                if (i + 1 >= args.Length) return null;
                return args[++i];
            }

            try
            {
                switch (key.ToLowerInvariant())
                {
                    case "--bench":
                        options.Benchmark = true;
                        break;
                    case "--layer":
                        options.Layer = Enum.Parse<MapLayer>(Required(key), true);
                        break;
                    case "--seed":
                        options.Seed = int.Parse(Required(key), CultureInfo.InvariantCulture);
                        break;
                    case "--seeds":
                        options.Seeds = Required(key).Split([',', ';'],
                            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                            .Select(item => int.Parse(item, CultureInfo.InvariantCulture)).ToArray();
                        break;
                    case "--centerx":
                        options.CenterX = ParseDouble(key, Required(key));
                        break;
                    case "--centery":
                        options.CenterY = ParseDouble(key, Required(key));
                        break;
                    case "--scale":
                        options.Scale = ParseDouble(key, Required(key));
                        options.ScaleExplicit = true;
                        break;
                    case "--voxelsize":
                        options.VoxelSize = ParseDouble(key, Required(key));
                        break;
                    case "--width":
                        options.Width = int.Parse(Required(key), CultureInfo.InvariantCulture);
                        break;
                    case "--height":
                        options.Height = int.Parse(Required(key), CultureInfo.InvariantCulture);
                        break;
                    case "--section":
                        options.Section = ParseDouble(key, Required(key));
                        break;
                    case "--densitymin":
                        options.DensityMin = ParseDouble(key, Required(key));
                        break;
                    case "--densitymax":
                        options.DensityMax = ParseDouble(key, Required(key));
                        break;
                    case "--time":
                        options.TimeYears = ParseDouble(key, Required(key));
                        break;
                    case "--export-obj":
                        options.ExportObj = Required(key);
                        break;
                    case "--chunkx":
                        options.ChunkX = int.Parse(Required(key), CultureInfo.InvariantCulture);
                        break;
                    case "--chunky":
                        options.ChunkY = int.Parse(Required(key), CultureInfo.InvariantCulture);
                        break;
                    case "--chunkz":
                        options.ChunkZ = int.Parse(Required(key), CultureInfo.InvariantCulture);
                        break;
                    case "--objradius":
                        options.ObjRadius = Math.Clamp(int.Parse(Required(key), CultureInfo.InvariantCulture), 0, 4);
                        break;
                    default:
                        error = $"未知参数: {key}";
                        return options;
                }
            }
            catch (Exception exception) when (exception is FormatException or ArgumentException or OverflowException)
            {
                error = $"参数 {key} 的值无效: {exception.Message}";
                return options;
            }

            string Required(string name)
            {
                var value = Next();
                if (value is null)
                {
                    // 使用异常类型由外层统一转为错误信息。
                    throw new ArgumentException($"缺少参数 {name} 的取值");
                }

                return value;
            }
        }

        if (options.ExportObj is null && positional.Count > 0) options.Output = positional[0];
        if (options.Width <= 0 || options.Height <= 0)
        {
            error = "--width 与 --height 必须为正整数";
            return options;
        }

        if (!(options.VoxelSize > 0) || !double.IsFinite(options.VoxelSize))
        {
            error = "--voxelSize 必须为正数";
            return options;
        }

        if (!(options.TimeYears >= 0) || !double.IsFinite(options.TimeYears))
        {
            error = "--time 必须为非负有限数";
            return options;
        }

        if (!(options.Scale > 0) || !double.IsFinite(options.Scale))
        {
            error = "--scale 必须为正数";
            return options;
        }

        if (options.Seeds is { Length: 0 }) options.Seeds = null;
        return options;
    }

    private static double ParseDouble(string key, string value)
    {
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result) ||
            !double.IsFinite(result))
            throw new ArgumentException($"参数 {key} 需要有限数值");
        return result;
    }

    public static string Usage =>
        "用法: EcoNext.Headless <output.png> [--layer 名称] [--seed 5] [--seeds 1,2,3] [--centerX 64] [--centerY 64]\n" +
        "       [--scale 1.26] [--width 1306] [--height 800] [--section 4096] [--densityMin -200] [--densityMax 100]\n" +
        "       [--time 1000000] [--voxelSize 16]\n" +
        "OBJ 导出: EcoNext.Headless --export-obj out.obj [--seed 5] [--voxelSize 16] [--time 1000000]\n" +
        "       [--chunkX 0] [--chunkY 0] [--chunkZ 自动] [--objRadius 0]\n" +
        "性能基准: EcoNext.Headless --bench [--seed 5] [--time 1000000]\n" +
        "参数支持 --key value 与 --key=value 两种写法；数值使用不变区域性格式。";
}
