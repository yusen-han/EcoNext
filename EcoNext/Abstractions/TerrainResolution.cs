namespace EcoNext;

/// <summary>世界统一体素精度预设，也可由自定义米值隐式创建。</summary>
/// <param name="Meters">请求的体素尺寸，单位米；实际采样间距由 64 m 除以采样数归一化。</param>
public readonly record struct TerrainResolution(double Meters)
{
    /// <summary>16 m，每轴 4 个采样。</summary>
    public static TerrainResolution Meters16 => new(16);
    /// <summary>8 m，每轴 8 个采样。</summary>
    public static TerrainResolution Meters8 => new(8);
    /// <summary>4 m，每轴 16 个采样。</summary>
    public static TerrainResolution Meters4 => new(4);
    /// <summary>2 m，每轴 32 个采样。</summary>
    public static TerrainResolution Meters2 => new(2);
    /// <summary>1 m，每轴 64 个采样。</summary>
    public static TerrainResolution Meters1 => new(1);
    /// <summary>0.5 m，每轴 128 个采样。</summary>
    public static TerrainResolution Meters0_5 => new(0.5);
    /// <summary>0.25 m，每轴 256 个采样。</summary>
    public static TerrainResolution Meters0_25 => new(0.25);
    /// <summary>0.125 m，每轴 512 个采样。</summary>
    public static TerrainResolution Meters0_125 => new(0.125);
    /// <summary>0.0625 m，每轴 1024 个采样。</summary>
    public static TerrainResolution Meters0_0625 => new(0.0625);
    /// <summary>0.05 m，每轴 1280 个采样。</summary>
    public static TerrainResolution Meters0_05 => new(0.05);

    /// <summary>将精度预设转换为其请求的米值。</summary>
    public static implicit operator double(TerrainResolution resolution) => resolution.Meters;
    /// <summary>将自定义米值转换为精度描述。</summary>
    public static implicit operator TerrainResolution(double meters) => new(meters);
}
