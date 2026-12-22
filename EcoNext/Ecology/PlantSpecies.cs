namespace EcoNext.Ecology;

/// <summary>植物功能型（形态/生活型性状分类，不表示群系或气候带）。</summary>
public enum PlantFunctionalType
{
    /// <summary>乔木。</summary>
    Tree,
    /// <summary>灌木。</summary>
    Shrub,
    /// <summary>草本（双子叶/杂类草）。</summary>
    Herb,
    /// <summary>禾草/莎草。</summary>
    Grass,
    /// <summary>苔藓。</summary>
    Moss,
    /// <summary>地衣。</summary>
    Lichen
}

/// <summary>
/// 物种对各类环境因子的适应度响应（强类型曲线集合）；未指定的因子使用 <see cref="FitnessCurve.Unconstrained"/>。
/// 所有因子均取自 <see cref="Environment.EnvironmentSample"/>，不包含群系/气候带字段。
/// </summary>
public sealed class SpeciesFitnessProfile
{
    /// <summary>近地表年均温响应（°C）。</summary>
    public IFitnessFunction Temperature { get; init; } = FitnessCurve.Unconstrained;
    /// <summary>生长度日 GDD 响应（°C·d）。</summary>
    public IFitnessFunction GrowingDegreeDays { get; init; } = FitnessCurve.Unconstrained;
    /// <summary>极端最低温响应（°C）。</summary>
    public IFitnessFunction MinimumTemperature { get; init; } = FitnessCurve.Unconstrained;
    /// <summary>年降水量响应（mm/yr）。</summary>
    public IFitnessFunction Precipitation { get; init; } = FitnessCurve.Unconstrained;
    /// <summary>土壤体积含水量响应（0..1，动态受根系竞争影响）。</summary>
    public IFitnessFunction SoilMoisture { get; init; } = FitnessCurve.Unconstrained;
    /// <summary>地下水埋深响应（m）。</summary>
    public IFitnessFunction WaterTableDepth { get; init; } = FitnessCurve.Unconstrained;
    /// <summary>光照响应（0..1，动态受冠层遮阴影响）。</summary>
    public IFitnessFunction Light { get; init; } = FitnessCurve.Unconstrained;
    /// <summary>土壤厚度响应（m）。</summary>
    public IFitnessFunction SoilDepth { get; init; } = FitnessCurve.Unconstrained;
    /// <summary>土壤质地（黏粒占比 0..1）响应。</summary>
    public IFitnessFunction SoilTexture { get; init; } = FitnessCurve.Unconstrained;
    /// <summary>全氮响应（g/kg，动态受根系竞争影响）。</summary>
    public IFitnessFunction Nitrogen { get; init; } = FitnessCurve.Unconstrained;
    /// <summary>有效磷响应（mg/kg，动态受根系竞争影响）。</summary>
    public IFitnessFunction Phosphorus { get; init; } = FitnessCurve.Unconstrained;
    /// <summary>有效钾响应（mg/kg，动态受根系竞争影响）。</summary>
    public IFitnessFunction Potassium { get; init; } = FitnessCurve.Unconstrained;
    /// <summary>土壤 pH 响应。</summary>
    public IFitnessFunction SoilPh { get; init; } = FitnessCurve.Unconstrained;
    /// <summary>土壤盐分（电导率 dS/m）响应。</summary>
    public IFitnessFunction Salinity { get; init; } = FitnessCurve.Unconstrained;
    /// <summary>坡度响应（度）。</summary>
    public IFitnessFunction Slope { get; init; } = FitnessCurve.Unconstrained;
    /// <summary>地表稳定性响应（0..1）。</summary>
    public IFitnessFunction SurfaceStability { get; init; } = FitnessCurve.Unconstrained;
    /// <summary>风暴露度响应（m/s）。</summary>
    public IFitnessFunction WindExposure { get; init; } = FitnessCurve.Unconstrained;
}

/// <summary>
/// 植物物种定义：稳定 ID、名称、功能型与通用生理/生态性状（寿命、高度、冠幅、生物量、LAI、比叶面积、
/// 根系深度、生长速率、繁殖力、扩散距离、耐阴性、耐火/耐干扰性）以及各环境因子适应度曲线。
/// 不包含任何群系、气候带或分布区字段；群系只能由模拟结果派生。
/// </summary>
public sealed class PlantSpecies
{
    /// <summary>稳定物种 ID（用于缓存指纹与输出标识）。</summary>
    public required string Id { get; init; }
    /// <summary>显示名称。</summary>
    public required string Name { get; init; }
    /// <summary>功能型。</summary>
    public required PlantFunctionalType FunctionalType { get; init; }
    /// <summary>寿命（年）。</summary>
    public required double LifespanYears { get; init; }
    /// <summary>最大高度（m）。</summary>
    public required double MaxHeightMeters { get; init; }
    /// <summary>最大冠幅半径（m）。</summary>
    public required double MaxCrownRadiusMeters { get; init; }
    /// <summary>成熟群落满覆盖时的地上生物量（kg/m²）。</summary>
    public required double MatureBiomassKgPerSquareMeter { get; init; }
    /// <summary>最大叶面积指数（LAI，m²/m²）。</summary>
    public required double MaxLeafAreaIndex { get; init; }
    /// <summary>比叶面积（m²/kg）。</summary>
    public required double SpecificLeafAreaSquareMetersPerKilogram { get; init; }
    /// <summary>有效根系深度（m），决定水分与养分竞争重叠。</summary>
    public required double RootingDepthMeters { get; init; }
    /// <summary>相对生长速率（1/yr）。</summary>
    public required double GrowthRatePerYear { get; init; }
    /// <summary>满覆盖繁殖力（相对种子雨，1/yr）。</summary>
    public required double FecundityPerYear { get; init; }
    /// <summary>扩散距离（m）。</summary>
    public required double DispersalDistanceMeters { get; init; }
    /// <summary>耐阴性（0..1，越大越能在遮阴下更新）。</summary>
    public required double ShadeTolerance { get; init; }
    /// <summary>耐火性（0..1，降低火灾死亡率）。</summary>
    public required double FireResistance { get; init; }
    /// <summary>耐干扰性（0..1，降低干扰后死亡率）。</summary>
    public required double DisturbanceTolerance { get; init; }
    /// <summary>各环境因子适应度响应。</summary>
    public required SpeciesFitnessProfile Fitness { get; init; }
    /// <summary>对气候与地表过程的反馈性状；未指定时使用通用默认值。</summary>
    public SpeciesFeedbackTraits Feedback { get; init; } = new();

    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(Id)) throw new ArgumentException("Species Id is required.");
        if (string.IsNullOrWhiteSpace(Name)) throw new ArgumentException("Species Name is required.");
        if (!(LifespanYears > 0) || !double.IsFinite(LifespanYears))
            throw new ArgumentOutOfRangeException(nameof(LifespanYears));
        if (!(MaxHeightMeters > 0) || !double.IsFinite(MaxHeightMeters))
            throw new ArgumentOutOfRangeException(nameof(MaxHeightMeters));
        if (!(MaxCrownRadiusMeters > 0) || !double.IsFinite(MaxCrownRadiusMeters))
            throw new ArgumentOutOfRangeException(nameof(MaxCrownRadiusMeters));
        if (!(MatureBiomassKgPerSquareMeter > 0) || !double.IsFinite(MatureBiomassKgPerSquareMeter))
            throw new ArgumentOutOfRangeException(nameof(MatureBiomassKgPerSquareMeter));
        if (!(MaxLeafAreaIndex > 0) || !double.IsFinite(MaxLeafAreaIndex))
            throw new ArgumentOutOfRangeException(nameof(MaxLeafAreaIndex));
        if (!(SpecificLeafAreaSquareMetersPerKilogram > 0) || !double.IsFinite(SpecificLeafAreaSquareMetersPerKilogram))
            throw new ArgumentOutOfRangeException(nameof(SpecificLeafAreaSquareMetersPerKilogram));
        if (!(RootingDepthMeters > 0) || !double.IsFinite(RootingDepthMeters))
            throw new ArgumentOutOfRangeException(nameof(RootingDepthMeters));
        if (!(GrowthRatePerYear > 0) || !double.IsFinite(GrowthRatePerYear))
            throw new ArgumentOutOfRangeException(nameof(GrowthRatePerYear));
        if (!(FecundityPerYear >= 0) || !double.IsFinite(FecundityPerYear))
            throw new ArgumentOutOfRangeException(nameof(FecundityPerYear));
        if (!(DispersalDistanceMeters >= 0) || !double.IsFinite(DispersalDistanceMeters))
            throw new ArgumentOutOfRangeException(nameof(DispersalDistanceMeters));
        if (!double.IsFinite(ShadeTolerance) || ShadeTolerance < 0 || ShadeTolerance > 1)
            throw new ArgumentOutOfRangeException(nameof(ShadeTolerance));
        if (!double.IsFinite(FireResistance) || FireResistance < 0 || FireResistance > 1)
            throw new ArgumentOutOfRangeException(nameof(FireResistance));
        if (!double.IsFinite(DisturbanceTolerance) || DisturbanceTolerance < 0 || DisturbanceTolerance > 1)
            throw new ArgumentOutOfRangeException(nameof(DisturbanceTolerance));
        if (Fitness is null) throw new ArgumentException("Fitness profile is required.");
        Feedback.Validate();
    }
}

/// <summary>植物物种流式构建器。</summary>
public sealed class PlantSpeciesBuilder
{
    private readonly string _id;
    private readonly string _name;
    private readonly PlantFunctionalType _functionalType;
    private double _lifespanYears = 50;
    private double _maxHeightMeters = 1;
    private double _maxCrownRadiusMeters = 0.5;
    private double _matureBiomass = 1;
    private double _maxLeafAreaIndex = 2;
    private double _specificLeafArea = 15;
    private double _rootingDepth = 0.5;
    private double _growthRate = 0.1;
    private double _fecundity = 0.05;
    private double _dispersalDistance = 20;
    private double _shadeTolerance = 0.4;
    private double _fireResistance = 0.2;
    private double _disturbanceTolerance = 0.3;
    private SpeciesFitnessProfile _fitness = new();
    private SpeciesFeedbackTraits _feedback = new();

    /// <summary>创建指定 ID、名称与功能型的物种构建器。</summary>
    public PlantSpeciesBuilder(string id, string name, PlantFunctionalType functionalType)
    {
        _id = id;
        _name = name;
        _functionalType = functionalType;
    }

    /// <summary>设置寿命（年）。</summary>
    public PlantSpeciesBuilder Lifespan(double years) { _lifespanYears = years; return this; }
    /// <summary>设置最大高度（m）。</summary>
    public PlantSpeciesBuilder Height(double meters) { _maxHeightMeters = meters; return this; }
    /// <summary>设置最大冠幅半径（m）。</summary>
    public PlantSpeciesBuilder CrownRadius(double meters) { _maxCrownRadiusMeters = meters; return this; }
    /// <summary>设置满覆盖成熟地上生物量（kg/m²）。</summary>
    public PlantSpeciesBuilder MatureBiomass(double kilogramsPerSquareMeter) { _matureBiomass = kilogramsPerSquareMeter; return this; }
    /// <summary>设置最大叶面积指数。</summary>
    public PlantSpeciesBuilder LeafAreaIndex(double maxLai) { _maxLeafAreaIndex = maxLai; return this; }
    /// <summary>设置比叶面积（m²/kg）。</summary>
    public PlantSpeciesBuilder SpecificLeafArea(double squareMetersPerKilogram) { _specificLeafArea = squareMetersPerKilogram; return this; }
    /// <summary>设置根系深度（m）。</summary>
    public PlantSpeciesBuilder RootingDepth(double meters) { _rootingDepth = meters; return this; }
    /// <summary>设置相对生长速率（1/yr）。</summary>
    public PlantSpeciesBuilder GrowthRate(double perYear) { _growthRate = perYear; return this; }
    /// <summary>设置繁殖力（1/yr）。</summary>
    public PlantSpeciesBuilder Fecundity(double perYear) { _fecundity = perYear; return this; }
    /// <summary>设置扩散距离（m）。</summary>
    public PlantSpeciesBuilder DispersalDistance(double meters) { _dispersalDistance = meters; return this; }
    /// <summary>设置耐阴性（0..1）。</summary>
    public PlantSpeciesBuilder ShadeTolerance(double value) { _shadeTolerance = value; return this; }
    /// <summary>设置耐火性（0..1）。</summary>
    public PlantSpeciesBuilder FireResistance(double value) { _fireResistance = value; return this; }
    /// <summary>设置耐干扰性（0..1）。</summary>
    public PlantSpeciesBuilder DisturbanceTolerance(double value) { _disturbanceTolerance = value; return this; }
    /// <summary>设置环境因子适应度响应集合。</summary>
    public PlantSpeciesBuilder Fitness(SpeciesFitnessProfile profile) { _fitness = profile; return this; }
    /// <summary>设置气候与地表过程反馈性状。</summary>
    public PlantSpeciesBuilder Feedback(SpeciesFeedbackTraits traits) { _feedback = traits; return this; }

    /// <summary>构建物种并校验性状合法性。</summary>
    public PlantSpecies Build()
    {
        var species = new PlantSpecies
        {
            Id = _id,
            Name = _name,
            FunctionalType = _functionalType,
            LifespanYears = _lifespanYears,
            MaxHeightMeters = _maxHeightMeters,
            MaxCrownRadiusMeters = _maxCrownRadiusMeters,
            MatureBiomassKgPerSquareMeter = _matureBiomass,
            MaxLeafAreaIndex = _maxLeafAreaIndex,
            SpecificLeafAreaSquareMetersPerKilogram = _specificLeafArea,
            RootingDepthMeters = _rootingDepth,
            GrowthRatePerYear = _growthRate,
            FecundityPerYear = _fecundity,
            DispersalDistanceMeters = _dispersalDistance,
            ShadeTolerance = _shadeTolerance,
            FireResistance = _fireResistance,
            DisturbanceTolerance = _disturbanceTolerance,
            Fitness = _fitness,
            Feedback = _feedback
        };
        species.Validate();
        return species;
    }
}
