namespace EcoNext.Processes;

/// <summary>洞穴次生沉积统计量（用于验收与过程诊断）。</summary>
/// <param name="StalactiteCount">发育石钟乳的滴点列数。</param>
/// <param name="StalagmiteCount">发育石笋的滴点列数。</param>
/// <param name="ColumnCount">贯通形成石柱的列数。</param>
/// <param name="MeanColumnDiameterMeters">石柱平均直径（米）。</param>
/// <param name="MeanColumnSpacingMeters">相邻石柱平均间距（米）。</param>
/// <param name="MaxStalactiteLengthMeters">最大石钟乳长度（米）。</param>
/// <param name="TotalDepositedVolumeCubicMeters">总沉积体积（m³）。</param>
public sealed record SpeleothemStatistics(
    int StalactiteCount,
    int StalagmiteCount,
    int ColumnCount,
    double MeanColumnDiameterMeters,
    double MeanColumnSpacingMeters,
    double MaxStalactiteLengthMeters,
    double TotalDepositedVolumeCubicMeters);

/// <summary>
/// 洞穴次生沉积物理：裂隙补给给出滴水速率 Q = P·recharge·aperture·head；
/// 渗流水在土壤 CO₂ 下达到方解石平衡浓度，进入洞穴后因 CO₂ 脱气（洞穴 CO₂ 分压接近大气）而过饱和，
/// 过饱和度 ΔC = Ca_in − Ceq_cave；沉积速率由单位时间滴水量携带的过量 CaCO₃ 质量守恒给出：
/// R = Q·ΔC·M_CaCO3 / ρ_calcite · 脱气强化系数。石钟乳向下、石笋向上生长，相遇形成石柱；
/// 相邻滴点按滴率竞争（强滴点捕获弱滴点补给）；直径由沉积体积与高度守恒给出，不含任何形状模板。
/// </summary>
public static class SpeleothemPhysics
{
    /// <summary>方解石密度（kg/m³）。</summary>
    public const double CalciteDensity = 2700;
    /// <summary>CaCO₃ 摩尔质量（kg/mol）。</summary>
    public const double MolarMassCaCO3 = 0.1;
    /// <summary>洞穴空气 CO₂ 相对大气的倍数。</summary>
    public const double CavePco2Factor = 2.0;
    /// <summary>滴流脱气与薄流蒸发对沉积的强化系数。</summary>
    public const double DegassingEnhancement = 10.0;
    /// <summary>石笋沉积速率相对石钟乳的比例（溅落损失）。</summary>
    public const double StalagmiteShare = 0.8;
    /// <summary>滴点竞争捕获阈值：邻点滴率超过该倍数时弱滴点被抑制。</summary>
    public const double CompetitionRatio = 1.6;

    /// <summary>单滴点滴水速率（L/yr）：降水、补给系数、裂隙开度与上覆水头之积。</summary>
    public static double DripRateLitersPerYear(double precipitationMillimetersPerYear, double rechargeFraction,
        double fractureApertureMeters, double headMeters)
    {
        var precipitationMeters = Math.Max(0, precipitationMillimetersPerYear) * 0.001;
        var aperture = Math.Max(0, fractureApertureMeters);
        var head = Math.Max(0, headMeters);
        return precipitationMeters * Math.Clamp(rechargeFraction, 0, 2) * aperture * head * 1000.0;
    }

    /// <summary>渗流水进入洞穴前的钙浓度（mol/L）：与土壤 CO₂ 平衡并略高于洞穴平衡。</summary>
    public static double DripCalciumMolPerLiter(double temperatureCelsius, double soilMoisture, double enrichment = 1.15)
    {
        var soilPco2 = KarstPhysics.SoilPco2Atm(temperatureCelsius, soilMoisture);
        return KarstPhysics.CalciteEquilibriumConcentration(temperatureCelsius, soilPco2) * enrichment;
    }

    /// <summary>洞穴内过饱和度（mol/L）：滴水钙浓度减去洞穴 CO₂ 分压下的平衡浓度。</summary>
    public static double SupersaturationMolPerLiter(double temperatureCelsius, double calciumMolPerLiter)
    {
        var caveEquilibrium = KarstPhysics.CalciteEquilibriumConcentration(temperatureCelsius,
            KarstPhysics.AtmosphericPco2Atm * CavePco2Factor);
        return Math.Max(0, calciumMolPerLiter - caveEquilibrium);
    }

    /// <summary>沉积速率（m/yr，单位面积）：单位时间滴水携带的过量 CaCO₃ 体积换算为厚度。</summary>
    public static double DepositionRateMetersPerYear(double dripRateLitersPerYear, double supersaturationMolPerLiter,
        double degassingEnhancement = DegassingEnhancement)
    {
        var dripCubicMetersPerYear = Math.Max(0, dripRateLitersPerYear) * 0.001;
        var supersaturationMolPerCubicMeter = Math.Max(0, supersaturationMolPerLiter) * 1000.0;
        var massKgPerYear = dripCubicMetersPerYear * supersaturationMolPerCubicMeter * MolarMassCaCO3;
        return massKgPerYear / CalciteDensity * degassingEnhancement;
    }

    /// <summary>时间 T 内的轴向生长长度（米）。</summary>
    public static double GrowthLengthMeters(double depositionRateMetersPerYear, double timeYears) =>
        Math.Max(0, depositionRateMetersPerYear) * Math.Max(0, timeYears);

    /// <summary>由沉积体积守恒给出的石柱半径：r = √(V / (π·H))。</summary>
    public static double ColumnRadiusMeters(double dripRateLitersPerYear, double supersaturationMolPerLiter,
        double timeYears, double heightMeters, double degassingEnhancement = DegassingEnhancement)
    {
        if (heightMeters <= 0) return 0;
        var volume = Math.Max(0, dripRateLitersPerYear) * 0.001 * Math.Max(0, supersaturationMolPerLiter) * 1000.0 *
                     MolarMassCaCO3 / CalciteDensity * degassingEnhancement * Math.Max(0, timeYears);
        return Math.Sqrt(volume / (Math.PI * heightMeters));
    }

    /// <summary>
    /// 一维滴点列模拟：给定各列滴率、洞高、温度、土壤湿度与作用时间，模拟滴点竞争、石钟乳/石笋生长与石柱形成，
    /// 返回统计量（用于解析基准与单调性验证）。
    /// </summary>
    public static SpeleothemStatistics Simulate(int columnCount, double spacingMeters,
        IReadOnlyList<double> dripRatesLitersPerYear, double caveHeightMeters, double temperatureCelsius,
        double soilMoisture, double timeYears, bool competition = true)
    {
        if (columnCount <= 0 || dripRatesLitersPerYear.Count < columnCount) return new SpeleothemStatistics(0, 0, 0, 0, 0, 0, 0);
        var calcium = DripCalciumMolPerLiter(temperatureCelsius, soilMoisture);
        var supersaturation = SupersaturationMolPerLiter(temperatureCelsius, calcium);
        var effective = new double[columnCount];
        for (var i = 0; i < columnCount; i++) effective[i] = Math.Max(0, dripRatesLitersPerYear[i]);
        if (competition)
        {
            var copy = (double[])effective.Clone();
            for (var i = 0; i < columnCount; i++)
            {
                var neighborMax = Math.Max(i > 0 ? copy[i - 1] : 0, i < columnCount - 1 ? copy[i + 1] : 0);
                if (neighborMax > effective[i] * CompetitionRatio) effective[i] *= 0.35;
            }
        }

        var stalactites = 0;
        var stalagmites = 0;
        var columns = 0;
        double diameterSum = 0, spacingSum = 0, maxLength = 0, totalVolume = 0;
        var previousColumn = -1;
        for (var i = 0; i < columnCount; i++)
        {
            var drip = effective[i];
            if (drip <= 0) continue;
            var rate = DepositionRateMetersPerYear(drip, supersaturation);
            var length = GrowthLengthMeters(rate, timeYears);
            maxLength = Math.Max(maxLength, length);
            var height = Math.Max(0.1, caveHeightMeters);
            if (length >= 0.02 * height) stalactites++;
            if (length * StalagmiteShare >= 0.02 * height) stalagmites++;
            var volume = drip * 0.001 * supersaturation * 1000.0 * MolarMassCaCO3 / CalciteDensity *
                         DegassingEnhancement * timeYears;
            totalVolume += volume;
            if (length * (1 + StalagmiteShare) >= height)
            {
                columns++;
                diameterSum += 2 * ColumnRadiusMeters(drip, supersaturation, timeYears, height);
                if (previousColumn >= 0) spacingSum += (i - previousColumn) * spacingMeters;
                previousColumn = i;
            }
        }

        return new SpeleothemStatistics(stalactites, stalagmites, columns,
            columns > 0 ? diameterSum / columns : 0,
            columns > 1 ? spacingSum / (columns - 1) : 0,
            maxLength, totalVolume);
    }
}
