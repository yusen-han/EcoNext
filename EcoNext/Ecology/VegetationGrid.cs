namespace EcoNext.Ecology;

/// <summary>单个生态单元的植被组成与结构汇总（由模拟组成只读派生，不含群系掩码）。</summary>
public readonly record struct VegetationSample(
    double TotalCoverage,
    double LeafAreaIndex,
    double AbovegroundBiomassKgPerSquareMeter,
    double CarbonKgPerSquareMeter,
    double CanopyHeightMeters,
    double StemDensityPerHectare,
    int SpeciesRichness,
    int DominantSpeciesIndex,
    string? DominantSpeciesId,
    string? DominantSpeciesName,
    double TreeShare,
    double ShrubShare,
    double HerbShare,
    double GrassShare,
    double MossShare,
    double LichenShare,
    double DisturbanceRatePerYear)
{
    /// <summary>无植被单元（未设置物种列表或裸地）的零值汇总。</summary>
    public static VegetationSample Empty { get; } = new(0, 0, 0, 0, 0, 0, 0, -1, null, null,
        0, 0, 0, 0, 0, 0, 0);
}

/// <summary>
/// 生态位模拟输出的植被网格：覆盖世界坐标中的矩形生态单元区域，保存逐单元逐物种的生物量、覆盖度、
/// 株数密度以及汇总结构量、凋落物/可燃物状态，并记录模型版本与物种/参数指纹。
/// </summary>
public sealed class VegetationGrid
{
    private readonly PlantSpecies[] _species;
    private readonly double[] _biomass;
    private readonly double[] _coverage;
    private readonly double[] _stemDensity;
    private readonly double[] _totalCoverage;
    private readonly double[] _leafAreaIndex;
    private readonly double[] _canopyHeight;
    private readonly double[] _stemTotal;
    private readonly double[] _disturbance;
    private readonly double[] _litter;
    private readonly double[] _litterfall;
    private readonly double[] _organicInput;
    private readonly int[] _speciesRichness;
    private readonly int[] _dominantSpecies;
    private readonly double[] _shares;
    private readonly double _production;
    private readonly double _loss;
    private readonly string[] _speciesIds;
    private readonly string[] _speciesNames;
    private readonly double _carbonFraction;

    internal VegetationGrid(long originCellX, long originCellY, int width, int height, double cellSizeMeters,
        PlantSpecies[] species, double[] biomass, double[] coverage, double[] stemDensity,
        double[] totalCoverage, double[] leafAreaIndex, double[] canopyHeight, double[] stemTotal, double[] disturbance,
        double[] litter, double[] litterfall, double[] organicInput,
        int[] speciesRichness, int[] dominantSpecies, double[] shares, double production, double loss,
        int modelVersion, string speciesFingerprint, double carbonFraction)
    {
        _carbonFraction = carbonFraction;
        _species = species;
        _speciesIds = species.Select(item => item.Id).ToArray();
        _speciesNames = species.Select(item => item.Name).ToArray();
        OriginCellX = originCellX;
        OriginCellY = originCellY;
        Width = width;
        Height = height;
        CellSizeMeters = cellSizeMeters;
        _biomass = biomass;
        _coverage = coverage;
        _stemDensity = stemDensity;
        _totalCoverage = totalCoverage;
        _leafAreaIndex = leafAreaIndex;
        _canopyHeight = canopyHeight;
        _stemTotal = stemTotal;
        _disturbance = disturbance;
        _litter = litter;
        _litterfall = litterfall;
        _organicInput = organicInput;
        _speciesRichness = speciesRichness;
        _dominantSpecies = dominantSpecies;
        _shares = shares;
        _production = production;
        _loss = loss;
        ModelVersion = modelVersion;
        SpeciesFingerprint = speciesFingerprint;
        SpeciesIds = _speciesIds;
        SpeciesNames = _speciesNames;
        SpeciesCount = species.Length;
    }

    /// <summary>网格左下角（最小索引）单元的全局 X 索引。</summary>
    public long OriginCellX { get; }
    /// <summary>网格左下角（最小索引）单元的全局 Y 索引。</summary>
    public long OriginCellY { get; }
    /// <summary>网格宽度（单元数）。</summary>
    public int Width { get; }
    /// <summary>网格高度（单元数）。</summary>
    public int Height { get; }
    /// <summary>生态单元边长（米）。</summary>
    public double CellSizeMeters { get; }
    /// <summary>物种数量。</summary>
    public int SpeciesCount { get; }
    /// <summary>物种稳定 ID 列表。</summary>
    public IReadOnlyList<string> SpeciesIds { get; }
    /// <summary>物种显示名称列表。</summary>
    public IReadOnlyList<string> SpeciesNames { get; }
    /// <summary>模拟模型版本。</summary>
    public int ModelVersion { get; }
    /// <summary>物种列表与生态配置的指纹。</summary>
    public string SpeciesFingerprint { get; }
    /// <summary>模拟期间累计地上生物量生产总量（kg/m²，按单元面积归一）。</summary>
    public double CumulativeProductionKgPerSquareMeter => _production;
    /// <summary>模拟期间累计生物量损失总量（kg/m²，按单元面积归一）。</summary>
    public double CumulativeLossKgPerSquareMeter => _loss;
    /// <summary>网格平均地上生物量（kg/m²）。</summary>
    public double TotalBiomassKgPerSquareMeter
    {
        get
        {
            var sum = 0.0;
            for (var cell = 0; cell < Width * Height; cell++)
            for (var species = 0; species < SpeciesCount; species++)
                sum += _biomass[cell * SpeciesCount + species];
            return sum;
        }
    }
    /// <summary>网格平均地上碳储量（kg C/m²）。</summary>
    public double TotalCarbonKgPerSquareMeter => TotalBiomassKgPerSquareMeter * _carbonFraction;
    /// <summary>网格平均地表凋落物存量（kg/m²）。</summary>
    public double TotalLitterKgPerSquareMeter
    {
        get
        {
            var sum = 0.0;
            for (var cell = 0; cell < Width * Height; cell++) sum += _litter[cell];
            return sum;
        }
    }

    /// <summary>判断指定生态单元坐标是否在本网格范围内。</summary>
    public bool Contains(long cellX, long cellY) =>
        cellX >= OriginCellX && cellY >= OriginCellY &&
        cellX < OriginCellX + Width && cellY < OriginCellY + Height;

    /// <summary>读取指定生态单元的植被汇总。</summary>
    public VegetationSample GetCell(long cellX, long cellY)
    {
        var cell = CellIndex(cellX, cellY);
        var dominant = _dominantSpecies[cell];
        var speciesOffset = cell * SpeciesCount;
        return new VegetationSample(
            _totalCoverage[cell],
            _leafAreaIndex[cell],
            SumBiomass(speciesOffset),
            SumBiomass(speciesOffset) * _carbonFraction,
            _canopyHeight[cell],
            _stemTotal[cell],
            _speciesRichness[cell],
            dominant,
            dominant >= 0 ? _speciesIds[dominant] : null,
            dominant >= 0 ? _speciesNames[dominant] : null,
            _shares[cell * 6],
            _shares[cell * 6 + 1],
            _shares[cell * 6 + 2],
            _shares[cell * 6 + 3],
            _shares[cell * 6 + 4],
            _shares[cell * 6 + 5],
            _disturbance[cell]);
    }

    /// <summary>读取指定生态单元的植被反馈量（按物种覆盖度/LAI 聚合性状，并附带凋落物与成土状态）。</summary>
    public VegetationFeedback GetFeedback(long cellX, long cellY)
    {
        var cell = CellIndex(cellX, cellY);
        var speciesOffset = cell * SpeciesCount;
        var cover = _totalCoverage[cell];
        var leafArea = _leafAreaIndex[cell];
        var litter = _litter[cell];
        var biomass = SumBiomass(speciesOffset);
        if (biomass <= 0 && litter <= 0) return VegetationFeedback.Empty;

        double albedo = 0, transpiration = 0, interception = 0, roughness = 0, cohesion = 0;
        double coverWeight = 0, laiWeight = 0;
        for (var s = 0; s < SpeciesCount; s++)
        {
            var b = _biomass[speciesOffset + s];
            if (b <= 1e-9) continue;
            var species = _species[s];
            var traits = species.Feedback;
            var relative = b / species.MatureBiomassKgPerSquareMeter;
            var speciesCover = Math.Min(1.0, Math.Max(0, relative));
            var speciesLai = species.MaxLeafAreaIndex * Math.Min(1.2, Math.Max(0, relative));
            albedo += traits.Albedo * speciesCover;
            transpiration += traits.TranspirationMillimetersPerYear * Math.Min(1.2, Math.Max(0, relative));
            interception += traits.InterceptionFraction * speciesLai;
            roughness += traits.SurfaceRoughnessMeters * speciesCover;
            cohesion += traits.RootCohesionKilopascals * speciesCover;
            coverWeight += speciesCover;
            laiWeight += speciesLai;
        }

        albedo = coverWeight > 0 ? albedo / coverWeight : 0;
        interception = laiWeight > 0 ? interception / laiWeight : 0;
        roughness = coverWeight > 0 ? roughness / coverWeight : 0;
        cohesion = coverWeight > 0 ? cohesion / coverWeight : 0;
        return new VegetationFeedback(
            cover,
            leafArea,
            albedo,
            transpiration,
            interception,
            roughness,
            cohesion,
            litter,
            biomass + litter,
            _litterfall[cell],
            _organicInput[cell]);
    }

    /// <summary>读取指定单元某物种的地上生物量（kg/m²）。</summary>
    public double GetSpeciesBiomass(long cellX, long cellY, int speciesIndex)
    {
        var cell = CellIndex(cellX, cellY);
        ValidateSpecies(speciesIndex);
        return _biomass[cell * SpeciesCount + speciesIndex];
    }

    /// <summary>读取指定单元某物种的覆盖度（0..1）。</summary>
    public double GetSpeciesCoverage(long cellX, long cellY, int speciesIndex)
    {
        var cell = CellIndex(cellX, cellY);
        ValidateSpecies(speciesIndex);
        return _coverage[cell * SpeciesCount + speciesIndex];
    }

    /// <summary>读取指定单元某物种的株数密度（株/公顷）。</summary>
    public double GetSpeciesStemDensity(long cellX, long cellY, int speciesIndex)
    {
        var cell = CellIndex(cellX, cellY);
        ValidateSpecies(speciesIndex);
        return _stemDensity[cell * SpeciesCount + speciesIndex];
    }

    private double SumBiomass(int speciesOffset)
    {
        var sum = 0.0;
        for (var species = 0; species < SpeciesCount; species++) sum += _biomass[speciesOffset + species];
        return sum;
    }

    private int CellIndex(long cellX, long cellY)
    {
        if (!Contains(cellX, cellY))
            throw new ArgumentOutOfRangeException(nameof(cellX), $"Cell ({cellX}, {cellY}) is outside the vegetation grid.");
        return (int)(cellX - OriginCellX) + (int)(cellY - OriginCellY) * Width;
    }

    private void ValidateSpecies(int speciesIndex)
    {
        if ((uint)speciesIndex >= (uint)SpeciesCount)
            throw new ArgumentOutOfRangeException(nameof(speciesIndex));
    }
}
