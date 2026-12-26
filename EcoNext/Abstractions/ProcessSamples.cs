using System.Numerics;

namespace EcoNext;

/// <summary>宏观地形与地壳状态的连续采样。</summary>
/// <param name="CrustalThicknessMeters">地壳厚度，单位米。</param>
/// <param name="OceanicCrustFraction">洋壳占比。</param>
/// <param name="UpliftRateMetersPerYear">构造抬升速率，单位米/年。</param>
/// <param name="SubsidenceRateMetersPerYear">沉降速率，单位米/年。</param>
/// <param name="BaseLevelMeters">侵蚀基准面高程，单位米。</param>
/// <param name="ReliefPotential">连续起伏潜力。</param>
/// <param name="SedimentSupply">沉积物供给强度。</param>
/// <param name="InitialElevationMeters">区域演化前的初始高程，单位米。</param>
public readonly record struct MacroTerrainSample(
    double CrustalThicknessMeters,
    double OceanicCrustFraction,
    double UpliftRateMetersPerYear,
    double SubsidenceRateMetersPerYear,
    double BaseLevelMeters,
    double ReliefPotential,
    double SedimentSupply,
    double InitialElevationMeters);

/// <summary>L0 粗层瓦片采样：解析宏观地形上求解填洼、D-∞ 汇流、湖泊与河槽刻蚀后的连续场（双线性插值）。</summary>
/// <param name="ElevationMeters">刻蚀后的地表高程，单位米。</param>
/// <param name="WaterSurfaceElevationMeters">水面高程，单位米（无地表水时等于高程）。</param>
/// <param name="WaterDepthMeters">水深，单位米。</param>
/// <param name="Flow">等效地表径流深度，单位米/年。</param>
/// <param name="GradX">解析宏观高程对世界 X 的偏导。</param>
/// <param name="GradY">解析宏观高程对世界 Y 的偏导。</param>
public readonly record struct CoarseHydrologySample(
    double ElevationMeters,
    double WaterSurfaceElevationMeters,
    double WaterDepthMeters,
    double Flow,
    double GradX,
    double GradY)
{
    /// <summary>最近粗格是否为湖泊（封闭洼地蓄水，区别于河槽水体）。</summary>
    public bool IsLake { get; init; }

    /// <summary>湖泊覆盖比例（粗格双线性插值，0..1），用于在细层按地形与湖面求交生成自然湖岸。</summary>
    public double LakeFraction { get; init; }

    /// <summary>L0 汇流方向（单位向量，指向下游）；无流动时为 0。</summary>
    public double FlowDirectionX { get; init; }
    /// <summary>L0 汇流方向（单位向量，指向下游）；无流动时为 0。</summary>
    public double FlowDirectionY { get; init; }

    /// <summary>河道横断面内的河道影响权重（0..1），在河槽内为 1、向河岸平滑收敛到 0。</summary>
    public double ChannelInfluence { get; init; }

    /// <summary>宽谷过渡带的河道影响权重（0..1，30–60 m 尺度平滑衰减），用于区域地形增量的自然谷坡过渡。</summary>
    public double ChannelValleyInfluence { get; init; }

    /// <summary>河道满槽断面流量（m³/s），非河道格为 0；随流域汇流与 Strahler 分级向下游增长。</summary>
    public double ChannelDischargeMetersPerSecond { get; init; }

    /// <summary>满槽河宽（米），非河道格为 0。</summary>
    public double ChannelWidthMeters { get; init; }

    /// <summary>Strahler 河道分级（河源为 1，同等级汇合升一级），非河道格为 0。</summary>
    public int ChannelOrder { get; init; }

    /// <summary>冲积、洪积或三角洲沉积物覆盖权重（0..1），由沉积厚度与超河漫滩高度连续给出。</summary>
    public double SedimentDepositFraction { get; init; }

    /// <summary>洪积粗粒组分占比（0..1），在冲积扇近端等高能量沉积区较大。</summary>
    public double ProluviumFraction { get; init; }

    /// <summary>分选后沉积物中值粒径 D50（米），用于河漫滩、冲积扇与三角洲材料区分。</summary>
    public double DepositedGrainSizeMeters { get; init; }

    /// <summary>解析宏观坡度（梯度模长）。</summary>
    public double Slope => Math.Sqrt(GradX * GradX + GradY * GradY);
}

/// <summary>L0 粗层单个瓦片的陆面水量收支（体积，m³/yr）。</summary>
/// <param name="PrecipitationCubicMetersPerYear">陆面降水体积。</param>
/// <param name="EvaporationCubicMetersPerYear">陆面与湖泊实际蒸发体积。</param>
/// <param name="InfiltrationCubicMetersPerYear">深层入渗体积（粗层当前为 0）。</param>
/// <param name="StorageChangeCubicMetersPerYear">湖泊蓄水变化体积。</param>
/// <param name="OutflowCubicMetersPerYear">经汇流离开瓦片的出流体积。</param>
public readonly record struct CoarseTileBalance(
    double PrecipitationCubicMetersPerYear,
    double EvaporationCubicMetersPerYear,
    double InfiltrationCubicMetersPerYear,
    double StorageChangeCubicMetersPerYear,
    double OutflowCubicMetersPerYear)
{
    /// <summary>瓦片内侵蚀的泥沙体积（m³）。</summary>
    public double ErodedCubicMeters { get; init; }
    /// <summary>瓦片内淤积的泥沙体积（m³）。</summary>
    public double DepositedCubicMeters { get; init; }
    /// <summary>随水流输出瓦片边界的泥沙体积（m³）。</summary>
    public double ExportedSedimentCubicMeters { get; init; }
    /// <summary>以悬移质形式输出瓦片边界的泥沙体积（m³）。</summary>
    public double SuspendedSedimentCubicMeters { get; init; }
    /// <summary>泥沙质量收支残差：侵蚀 − 淤积 − 输出 − 悬移输出。</summary>
    public double SedimentBalanceResidual => ErodedCubicMeters - DepositedCubicMeters -
                                             ExportedSedimentCubicMeters - SuspendedSedimentCubicMeters;
}

/// <summary>宏观地形的连续采样值及其对世界 (X, Y) 的解析梯度。</summary>
/// <param name="Elevation">宏观初始高程，单位米。</param>
/// <param name="GradX">高程对世界 X 的偏导（无量纲，m/m）。</param>
/// <param name="GradY">高程对世界 Y 的偏导（无量纲，m/m）。</param>
public readonly record struct MacroGradient(double Elevation, double GradX, double GradY)
{
    /// <summary>梯度模长（坡度）。</summary>
    public double Slope => Math.Sqrt(GradX * GradX + GradY * GradY);

    /// <summary>下坡方向单位向量（世界 X 分量）；平地返回 0。</summary>
    public double DownhillX => Slope > 0 ? -GradX / Slope : 0;

    /// <summary>下坡方向单位向量（世界 Y 分量）；平地返回 0。</summary>
    public double DownhillY => Slope > 0 ? -GradY / Slope : 0;
}

/// <summary>一次地质采样所需的世界、位置及可选耦合场。</summary>
/// <param name="Definition">不可变世界定义。</param>
/// <param name="Position">采样世界坐标。</param>
/// <param name="MacroTerrain">同一位置的宏观地形采样。</param>
public readonly record struct GeologySampleContext(
    WorldDefinition Definition,
    WorldPosition Position,
    MacroTerrainSample MacroTerrain)
{
    /// <summary>同一位置的板块构造采样；未配置板块模型时为 null。</summary>
    public TectonicSample? Tectonics { get; init; }

    /// <summary>同一位置的区域气候采样（气温、降水、蒸发等）；未提供时为 null。</summary>
    public ClimateSample? Climate { get; init; }
}

/// <summary>岩性大类。</summary>
public enum LithologyClass
{
    /// <summary>侵入火成岩。</summary>
    IgneousIntrusive,
    /// <summary>喷出火成岩。</summary>
    IgneousExtrusive,
    /// <summary>沉积岩。</summary>
    Sedimentary,
    /// <summary>变质岩。</summary>
    Metamorphic
}

/// <summary>同一位置多种岩性的占比（各分量之和为 1）。</summary>
/// <param name="Granite">花岗岩占比。</param>
/// <param name="Basalt">玄武岩占比。</param>
/// <param name="Andesite">安山岩占比。</param>
/// <param name="Tuff">凝灰岩占比。</param>
/// <param name="Sandstone">砂岩占比。</param>
/// <param name="Limestone">石灰岩占比。</param>
/// <param name="Shale">页岩占比。</param>
/// <param name="Marble">大理岩占比。</param>
/// <param name="Gneiss">片麻岩占比。</param>
public readonly record struct LithologyMix(
    double Granite,
    double Basalt,
    double Andesite,
    double Tuff,
    double Sandstone,
    double Limestone,
    double Shale,
    double Marble,
    double Gneiss)
{
    /// <summary>获取岩盐占比。</summary>
    public double RockSalt { get; init; }

    /// <summary>获取石膏占比。</summary>
    public double Gypsum { get; init; }

    /// <summary>获取含有机质泥岩占比。</summary>
    public double OrganicMudstone { get; init; }

    /// <summary>获取冲积物占比。</summary>
    public double Alluvium { get; init; }

    /// <summary>获取洪积物占比。</summary>
    public double Proluvium { get; init; }

    /// <summary>取得指定岩性材料 ID 的占比；非岩性材料返回零。</summary>
    public double Get(ushort materialId) => materialId switch
    {
        VoxelMaterials.Granite => Granite,
        VoxelMaterials.Basalt => Basalt,
        VoxelMaterials.Andesite => Andesite,
        VoxelMaterials.Tuff => Tuff,
        VoxelMaterials.Sandstone => Sandstone,
        VoxelMaterials.Limestone => Limestone,
        VoxelMaterials.Shale => Shale,
        VoxelMaterials.Marble => Marble,
        VoxelMaterials.Gneiss => Gneiss,
        VoxelMaterials.RockSalt => RockSalt,
        VoxelMaterials.Gypsum => Gypsum,
        VoxelMaterials.OrganicMudstone => OrganicMudstone,
        VoxelMaterials.Alluvium => Alluvium,
        VoxelMaterials.Proluvium => Proluvium,
        _ => 0
    };

    /// <summary>获取全部岩性占比之和。</summary>
    public double Total => Granite + Basalt + Andesite + Tuff + Sandstone + Limestone + Shale + Marble + Gneiss +
                           RockSalt + Gypsum + OrganicMudstone + Alluvium + Proluvium;

    /// <summary>返回占比最大的岩性材料 ID；并列时按材料声明顺序选择。</summary>
    public ushort DominantMaterialId()
    {
        var best = VoxelMaterials.Granite;
        var bestValue = Granite;
        if (Basalt > bestValue) { best = VoxelMaterials.Basalt; bestValue = Basalt; }
        if (Andesite > bestValue) { best = VoxelMaterials.Andesite; bestValue = Andesite; }
        if (Tuff > bestValue) { best = VoxelMaterials.Tuff; bestValue = Tuff; }
        if (Sandstone > bestValue) { best = VoxelMaterials.Sandstone; bestValue = Sandstone; }
        if (Limestone > bestValue) { best = VoxelMaterials.Limestone; bestValue = Limestone; }
        if (Shale > bestValue) { best = VoxelMaterials.Shale; bestValue = Shale; }
        if (Marble > bestValue) { best = VoxelMaterials.Marble; bestValue = Marble; }
        if (Gneiss > bestValue) { best = VoxelMaterials.Gneiss; bestValue = Gneiss; }
        if (RockSalt > bestValue) { best = VoxelMaterials.RockSalt; bestValue = RockSalt; }
        if (Gypsum > bestValue) { best = VoxelMaterials.Gypsum; bestValue = Gypsum; }
        if (OrganicMudstone > bestValue) { best = VoxelMaterials.OrganicMudstone; bestValue = OrganicMudstone; }
        if (Alluvium > bestValue) { best = VoxelMaterials.Alluvium; bestValue = Alluvium; }
        if (Proluvium > bestValue) { best = VoxelMaterials.Proluvium; }
        return best;
    }
}

/// <summary>地质采样结果及连续岩性物性。</summary>
/// <param name="Hardness">岩石硬度。</param>
/// <param name="Solubility">岩石溶解度。</param>
/// <param name="TalusAngleDegrees">安息角，单位度。</param>
/// <param name="StratigraphicCoordinate">连续地层坐标。</param>
/// <param name="BedrockMaterialId">优势基岩材料 ID。</param>
/// <param name="SedimentGrainSizeMeters">沉积物粒径，单位米。</param>
public readonly record struct GeologySample(
    double Hardness,
    double Solubility,
    double TalusAngleDegrees,
    double StratigraphicCoordinate,
    ushort BedrockMaterialId,
    double SedimentGrainSizeMeters)
{
    /// <summary>岩性大类（侵入岩、喷出岩、沉积岩、变质岩），取占比最大的岩性。</summary>
    public LithologyClass Lithology { get; init; }

    /// <summary>该位置各岩性的连续占比；未提供时仅以 <see cref="BedrockMaterialId"/> 表达。</summary>
    public LithologyMix LithologyMix { get; init; }

    /// <summary>渗透性（0..1），用于地下水入渗与流动。</summary>
    public double Permeability { get; init; }

    /// <summary>埋藏温度（摄氏度），由地表温度与地温梯度计算。</summary>
    public double BurialTemperatureCelsius { get; init; }

    /// <summary>热成熟度（0..1），由温度—时间积分（Lopatin TTI）给出。</summary>
    public double ThermalMaturity { get; init; }

    /// <summary>变质程度（0..1），由热成熟度连续映射。</summary>
    public double MetamorphicGrade { get; init; }

    /// <summary>断层与节理密度（0..1），增强侵蚀与岩溶的各向异性。</summary>
    public double FractureDensity { get; init; }
}

/// <summary>板块边界类型。</summary>
public enum PlateBoundaryKind
{
    /// <summary>板块内部。</summary>
    Interior,
    /// <summary>张裂边界。</summary>
    Divergent,
    /// <summary>会聚边界。</summary>
    Convergent,
    /// <summary>转换边界。</summary>
    Transform
}

/// <summary>板块构造状态的连续采样。</summary>
/// <param name="PlateId">稳定板块标识。</param>
/// <param name="BoundaryKind">板块边界类型。</param>
/// <param name="BoundaryDistanceMeters">到最近板块边界的距离，单位米。</param>
/// <param name="ConvergenceRate">会聚速率；负值表示张裂。</param>
/// <param name="ShearRate">转换剪切速率。</param>
/// <param name="OceanicCrustFraction">洋壳占比。</param>
/// <param name="CrustalThicknessMeters">地壳厚度，单位米。</param>
/// <param name="UpliftRateMetersPerYear">抬升速率，单位米/年。</param>
/// <param name="SubsidenceRateMetersPerYear">沉降速率，单位米/年。</param>
/// <param name="VolcanicActivity">火山活动强度。</param>
/// <param name="SeismicActivity">地震活动强度。</param>
public readonly record struct TectonicSample(
    int PlateId,
    PlateBoundaryKind BoundaryKind,
    double BoundaryDistanceMeters,
    double ConvergenceRate,
    double ShearRate,
    double OceanicCrustFraction,
    double CrustalThicknessMeters,
    double UpliftRateMetersPerYear,
    double SubsidenceRateMetersPerYear,
    double VolcanicActivity,
    double SeismicActivity)
{
    /// <summary>洋壳年龄（年），由距扩张脊距离与半扩张速率估算；陆壳为零。</summary>
    public double OceanicCrustAgeYears { get; init; }

    /// <summary>洋壳热沉降深度（米），按半空间冷却模型 d = 2500 + 350·√(age/Myr)。</summary>
    public double ThermalSubsidenceMeters { get; init; }
}

/// <summary>一次气候采样所需的位置、地形及可选大气和海洋耦合场。</summary>
/// <param name="Definition">不可变世界定义。</param>
/// <param name="Position">采样世界坐标。</param>
/// <param name="Time">模型时间参数。</param>
/// <param name="OceanicCrustFraction">当前位置洋壳占比。</param>
/// <param name="UpwindSlope">上风方向地形坡度。</param>
/// <param name="UpwindOceanicFraction">上风位置洋壳占比。</param>
public readonly record struct ClimateSampleContext(
    WorldDefinition Definition,
    WorldPosition Position,
    double Time,
    double OceanicCrustFraction,
    double UpwindSlope,
    double UpwindOceanicFraction)
{
    /// <summary>同一位置的大洋环流采样（海表温度、盐度、流速）；未配置洋流模型时为 null。</summary>
    public OceanCurrentSample? Ocean { get; init; }

    /// <summary>同一位置的大气环流采样（气温、气压、湿度、近地面风）；未配置大气模型时为 null。</summary>
    public AtmosphereSample? Atmosphere { get; init; }
}

/// <summary>稳态气候采样结果。</summary>
/// <param name="TemperatureCelsius">气温，单位摄氏度。</param>
/// <param name="PressurePascals">气压，单位帕斯卡。</param>
/// <param name="RelativeHumidity">相对湿度。</param>
/// <param name="WindMetersPerSecond">近地面风矢量，单位米/秒。</param>
/// <param name="PrecipitationMillimetersPerYear">年降水量，单位毫米/年。</param>
/// <param name="EvaporationMillimetersPerYear">年潜在蒸发量，单位毫米/年。</param>
/// <param name="SnowAccumulationMillimetersPerYear">年积雪量，单位毫米/年水当量。</param>
/// <param name="SnowMeltMillimetersPerYear">年融雪量，单位毫米/年水当量。</param>
public readonly record struct ClimateSample(
    double TemperatureCelsius,
    double PressurePascals,
    double RelativeHumidity,
    Vector2 WindMetersPerSecond,
    double PrecipitationMillimetersPerYear,
    double EvaporationMillimetersPerYear,
    double SnowAccumulationMillimetersPerYear,
    double SnowMeltMillimetersPerYear)
{
    /// <summary>地表反照率（0..1），由海冰、积雪与陆面/海面类型决定。</summary>
    public double SurfaceAlbedo { get; init; }

    /// <summary>能量平衡求得的地表温度（摄氏度）。</summary>
    public double SurfaceTemperatureCelsius { get; init; }

    /// <summary>云量（0..1）。</summary>
    public double CloudFraction { get; init; }

    /// <summary>海冰覆盖率（0..1），仅海面非零。</summary>
    public double SeaIceFraction { get; init; }

    /// <summary>地表净辐射通量（W/m²，向下为正）。</summary>
    public double NetRadiationWattsPerSquareMeter { get; init; }
}

/// <summary>一次地下水解析采样所需的上下文。</summary>
/// <param name="Definition">不可变世界定义。</param>
/// <param name="Position">采样世界坐标。</param>
/// <param name="SurfaceElevationMeters">地表高程，单位米。</param>
/// <param name="RockSolubility">岩石溶解度。</param>
/// <param name="PrecipitationMillimetersPerYear">年降水量，单位毫米/年。</param>
public readonly record struct GroundwaterSampleContext(
    WorldDefinition Definition,
    WorldPosition Position,
    double SurfaceElevationMeters,
    double RockSolubility,
    double PrecipitationMillimetersPerYear);

/// <summary>地下水解析采样结果。</summary>
/// <param name="WaterTableElevationMeters">地下水位高程，单位米。</param>
/// <param name="Saturation">饱和度。</param>
/// <param name="FlowMetersPerYear">达西流速矢量，单位米/年。</param>
public readonly record struct GroundwaterSample(
    double WaterTableElevationMeters,
    double Saturation,
    Vector2 FlowMetersPerYear);

/// <summary>大气环流采样结果。</summary>
/// <param name="TemperatureCelsius">气温，单位摄氏度。</param>
/// <param name="PressurePascals">气压，单位帕斯卡。</param>
/// <param name="RelativeHumidity">相对湿度。</param>
/// <param name="WindMetersPerSecond">近地面风矢量，单位米/秒。</param>
public readonly record struct AtmosphereSample(
    double TemperatureCelsius,
    double PressurePascals,
    double RelativeHumidity,
    Vector2 WindMetersPerSecond)
{
    /// <summary>地表空气动力学粗糙度长度（米）。</summary>
    public double RoughnessLengthMeters { get; init; }

    /// <summary>摩擦速度（m/s）。</summary>
    public double FrictionVelocityMetersPerSecond { get; init; }

    /// <summary>地形加速后的近地面风速（m/s）。</summary>
    public double WindSpeedMetersPerSecond { get; init; }
}

/// <summary>大洋环流采样结果。</summary>
/// <param name="CurrentMetersPerSecond">海流矢量，单位米/秒。</param>
/// <param name="TemperatureCelsius">海表温度，单位摄氏度。</param>
/// <param name="Salinity">盐度。</param>
public readonly record struct OceanCurrentSample(
    Vector2 CurrentMetersPerSecond,
    double TemperatureCelsius,
    double Salinity);
