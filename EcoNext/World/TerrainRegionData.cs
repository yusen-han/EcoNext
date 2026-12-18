namespace EcoNext;

/// <summary>一个水平位置的区域演化、地质、气候与水文采样。</summary>
/// <param name="ElevationMeters">地表高程，单位米。</param>
/// <param name="WaterSurfaceElevationMeters">水面高程，单位米。</param>
/// <param name="WaterDepthMeters">水深，单位米。</param>
/// <param name="Flow">等效地表径流深度，单位米/年。</param>
/// <param name="Slope">无量纲地表坡度。</param>
/// <param name="RockHardness">岩石硬度。</param>
/// <param name="RockSolubility">岩石溶解度。</param>
/// <param name="TalusAngleDegrees">安息角，单位度。</param>
/// <param name="StratigraphicCoordinate">连续地层坐标。</param>
/// <param name="BedrockMaterialId">优势基岩材料 ID。</param>
/// <param name="SedimentGrainSizeMeters">沉积物粒径，单位米。</param>
/// <param name="PrecipitationMillimetersPerYear">年降水量，单位毫米/年。</param>
/// <param name="TemperatureCelsius">气温，单位摄氏度。</param>
public readonly record struct RegionSample(
    double ElevationMeters,
    double WaterSurfaceElevationMeters,
    double WaterDepthMeters,
    double Flow,
    double Slope,
    double RockHardness,
    double RockSolubility,
    double TalusAngleDegrees,
    double StratigraphicCoordinate,
    ushort BedrockMaterialId,
    double SedimentGrainSizeMeters,
    double PrecipitationMillimetersPerYear,
    double TemperatureCelsius)
{
    /// <summary>冰川冰厚度（米），0 表示无冰川。</summary>
    public double GlacierIceThicknessMeters { get; init; }
    /// <summary>火山机构/熔岩台地厚度（米），0 表示非火山岩区。</summary>
    public double VolcanicThicknessMeters { get; init; }
    /// <summary>年潜在蒸发量（mm/yr）。</summary>
    public double EvaporationMillimetersPerYear { get; init; }
    /// <summary>渗透性（0..1）。</summary>
    public double Permeability { get; init; }
    /// <summary>地下水位高程（米）。</summary>
    public double WaterTableElevationMeters { get; init; }
    /// <summary>地下水年入渗补给量（mm/yr 水当量）。</summary>
    public double InfiltrationMillimetersPerYear { get; init; }
    /// <summary>风成沉积厚度（米）。</summary>
    public double WindDepositMeters { get; init; }
    /// <summary>断层与节理密度（0..1）。</summary>
    public double FractureDensity { get; init; }
    /// <summary>埋藏温度（摄氏度）。</summary>
    public double BurialTemperatureCelsius { get; init; }
    /// <summary>热成熟度（0..1）。</summary>
    public double ThermalMaturity { get; init; }
    /// <summary>地壳根厚度（米）。</summary>
    public double CrustalRootThicknessMeters { get; init; }
    /// <summary>均衡调整量（米，向下为正的挠曲量）。</summary>
    public double IsostaticAdjustmentMeters { get; init; }
    /// <summary>土壤体积含水量（0..1）。</summary>
    public double SoilMoisture { get; init; }
    /// <summary>土壤有机质面密度（kg/m²）。</summary>
    public double SoilOrganicMatterKgPerSquareMeter { get; init; }
    /// <summary>土壤盐分（电导率 dS/m）。</summary>
    public double SoilSalinityDecisiemensPerMeter { get; init; }
    /// <summary>化学风化强度指数（0..1）。</summary>
    public double WeatheringIndex { get; init; }
}

internal sealed class TerrainRegionData
{
    private TerrainRegionData(RegionScaleContext context)
    {
        Coordinate = context.Coordinate;
        Size = context.Grid.CoreSize;
        Boundaries = context.Boundaries;
        MassBalance = context.MassBalance;
        var length = checked(Size * Size);
        Elevation = Copy(context.Grid.Elevation, context.Grid);
        WaterSurface = Copy(context.Grid.WaterSurface, context.Grid);
        WaterDepth = Copy(context.Grid.WaterDepth, context.Grid);
        Flow = Copy(context.Grid.Flow, context.Grid);
        GlacierThickness = Copy(context.Grid.GlacierThickness, context.Grid);
        VolcanicThickness = Copy(context.Grid.VolcanicThickness, context.Grid);
        Evaporation = Copy(context.Grid.Evaporation, context.Grid);
        Permeability = Copy(context.Grid.Permeability, context.Grid);
        WaterTable = Copy(context.Grid.WaterTable, context.Grid);
        Infiltration = Copy(context.Grid.Infiltration, context.Grid);
        WindDeposit = Copy(context.Grid.WindDeposit, context.Grid);
        FractureDensity = Copy(context.Grid.FractureDensity, context.Grid);
        IsostaticAdjustment = Copy(context.Grid.IsostaticAdjustmentMeters, context.Grid);
        CrustalRoot = Copy(context.Grid.CrustalRootMeters, context.Grid);
        BurialTemperature = Copy(context.Grid.BurialTemperature, context.Grid);
        ThermalMaturity = Copy(context.Grid.ThermalMaturity, context.Grid);
        SoilMoisture = Copy(context.Grid.SoilMoisture, context.Grid);
        SoilOrganicMatter = Copy(context.Grid.SoilOrganicMatter, context.Grid);
        SoilSalinity = Copy(context.Grid.SoilSalinity, context.Grid);
        WeatheringIndex = Copy(context.Grid.WeatheringIndex, context.Grid);
        Hardness = Copy(context.Grid.Hardness, context.Grid);
        Solubility = Copy(context.Grid.Solubility, context.Grid);
        TalusAngle = Copy(context.Grid.TalusAngleDegrees, context.Grid);
        StratigraphicCoordinate = Copy(context.Grid.StratigraphicCoordinate, context.Grid);
        BedrockMaterialId = new ushort[length];
        GrainSize = Copy(context.Grid.SedimentGrainSize, context.Grid);
        Precipitation = Copy(context.Grid.Precipitation, context.Grid);
        Temperature = Copy(context.Grid.Temperature, context.Grid);
        for (var y = 0; y < Size; y++)
        for (var x = 0; x < Size; x++)
            BedrockMaterialId[x + y * Size] = context.Grid.BedrockMaterialId[context.Grid.CoreIndex(x, y)];
    }

    public RegionCoordinate Coordinate { get; }
    public int Size { get; }
    public RegionBoundaryState Boundaries { get; }
    public RegionMassBalance MassBalance { get; }
    public float[] Elevation { get; }
    public float[] WaterSurface { get; }
    public float[] WaterDepth { get; }
    public float[] Flow { get; }
    public float[] GlacierThickness { get; }
    public float[] VolcanicThickness { get; }
    public float[] Evaporation { get; }
    public float[] Permeability { get; }
    public float[] WaterTable { get; }
    public float[] Infiltration { get; }
    public float[] WindDeposit { get; }
    public float[] FractureDensity { get; }
    public float[] IsostaticAdjustment { get; }
    public float[] CrustalRoot { get; }
    public float[] BurialTemperature { get; }
    public float[] ThermalMaturity { get; }
    public float[] SoilMoisture { get; }
    public float[] SoilOrganicMatter { get; }
    public float[] SoilSalinity { get; }
    public float[] WeatheringIndex { get; }
    public float[] Hardness { get; }
    public float[] Solubility { get; }
    public float[] TalusAngle { get; }
    public float[] StratigraphicCoordinate { get; }
    public ushort[] BedrockMaterialId { get; }
    public float[] GrainSize { get; }
    public float[] Precipitation { get; }
    public float[] Temperature { get; }

    public static TerrainRegionData FromContext(RegionScaleContext context) => new(context);

    public RegionSample SampleLocal(int x, int y)
    {
        var index = x + y * Size;
        var left = Elevation[Math.Max(0, x - 1) + y * Size];
        var right = Elevation[Math.Min(Size - 1, x + 1) + y * Size];
        var down = Elevation[x + Math.Max(0, y - 1) * Size];
        var up = Elevation[x + Math.Min(Size - 1, y + 1) * Size];
        var slope = Math.Sqrt(Math.Pow(right - left, 2) + Math.Pow(up - down, 2)) * 0.5;
        return new RegionSample(Elevation[index], WaterSurface[index], WaterDepth[index], Flow[index], slope,
            Hardness[index], Solubility[index], TalusAngle[index], StratigraphicCoordinate[index],
            BedrockMaterialId[index], GrainSize[index], Precipitation[index], Temperature[index])
        {
            GlacierIceThicknessMeters = GlacierThickness[index],
            VolcanicThicknessMeters = VolcanicThickness[index],
            EvaporationMillimetersPerYear = Evaporation[index],
            Permeability = Permeability[index],
            WaterTableElevationMeters = WaterTable[index],
            InfiltrationMillimetersPerYear = Infiltration[index] * 1000.0,
            WindDepositMeters = WindDeposit[index],
            FractureDensity = FractureDensity[index],
            BurialTemperatureCelsius = BurialTemperature[index],
            ThermalMaturity = ThermalMaturity[index],
            CrustalRootThicknessMeters = CrustalRoot[index],
            IsostaticAdjustmentMeters = IsostaticAdjustment[index],
            SoilMoisture = SoilMoisture[index],
            SoilOrganicMatterKgPerSquareMeter = SoilOrganicMatter[index],
            SoilSalinityDecisiemensPerMeter = SoilSalinity[index],
            WeatheringIndex = WeatheringIndex[index]
        };
    }

    private static float[] Copy(float[] source, RegionGrid grid)
    {
        var result = new float[grid.CoreSize * grid.CoreSize];
        for (var y = 0; y < grid.CoreSize; y++)
        for (var x = 0; x < grid.CoreSize; x++)
            result[x + y * grid.CoreSize] = source[grid.CoreIndex(x, y)];
        return result;
    }
}
