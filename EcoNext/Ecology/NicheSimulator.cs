using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using EcoNext.Environment;

namespace EcoNext.Ecology;

/// <summary>
/// 生态位与植被模拟器：按环境因子适应度、限制因子/加权几何平均综合、冠层光照衰减、根系水分与养分竞争、
/// 扩散限制、空间占位与竞争排斥、干扰更新与独立生态时间演替，计算逐生态单元的植被组成与结构。
/// 模拟结果完全由物种性状与适应度响应、环境场和确定性规则涌现；不包含群系/气候带规则或掩码。
/// </summary>
public sealed class NicheSimulator
{
    /// <summary>当前模拟模型版本（参与缓存指纹）。</summary>
    public const int ModelVersion = 2;

    private readonly PlantSpecies[] _species;
    private readonly EcologySettings _settings;
    private readonly double[] _weights;
    private readonly double _totalWeight;

    /// <summary>创建生态位模拟器并校验物种列表与配置。</summary>
    public NicheSimulator(IReadOnlyList<PlantSpecies> species, EcologySettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(species);
        _species = species.ToArray();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in _species)
        {
            if (item is null) throw new ArgumentException("Species list must not contain null entries.", nameof(species));
            item.Validate();
            if (!ids.Add(item.Id))
                throw new ArgumentException($"Duplicate species id '{item.Id}'.", nameof(species));
        }

        _settings = settings ?? new EcologySettings();
        _settings.Validate();
        _weights = new double[Enum.GetValues<EcologyFactor>().Length];
        var total = 0.0;
        foreach (var factor in Enum.GetValues<EcologyFactor>())
        {
            var weight = _settings.Weight(factor);
            _weights[(int)factor] = weight;
            total += weight;
        }

        _totalWeight = total > 0 ? total : 1;
        SpeciesFingerprint = ComputeFingerprint(_species, _settings);
    }

    /// <summary>获取物种列表。</summary>
    public IReadOnlyList<PlantSpecies> Species => _species;
    /// <summary>获取生态配置。</summary>
    public EcologySettings Settings => _settings;
    /// <summary>获取模型版本、物种列表与配置的确定性指纹。</summary>
    public string SpeciesFingerprint { get; }

    /// <summary>
    /// 在给定生态单元矩形区域上运行生态位模拟。环境采样器按全局生态单元坐标返回环境因子；
    /// 结果按索引顺序确定，同一输入并行/串行结果一致。
    /// </summary>
    public VegetationGrid Simulate(long originCellX, long originCellY, int width, int height, double cellSizeMeters,
        Func<long, long, EnvironmentSample> environmentSampler, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(environmentSampler);
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
        if (!double.IsFinite(cellSizeMeters) || cellSizeMeters <= 0)
            throw new ArgumentOutOfRangeException(nameof(cellSizeMeters));
        var cells = checked(width * height);
        var speciesCount = _species.Length;
        var envs = new EnvironmentSample[cells];
        var parallelOptions = new ParallelOptions { CancellationToken = cancellationToken };
        Parallel.For(0, height, parallelOptions, y =>
        {
            var globalY = originCellY + y;
            for (var x = 0; x < width; x++)
                envs[x + y * width] = environmentSampler(originCellX + x, globalY);
        });

        var biomass = new double[cells * speciesCount];
        var nextBiomass = new double[cells * speciesCount];
        var cover = new double[cells * speciesCount];
        var lai = new double[cells * speciesCount];
        var heightState = new double[cells * speciesCount];
        var cellTotalCover = new double[cells];
        var cellTotalBiomass = new double[cells];
        var staticLog = new double[cells * speciesCount];
        var staticMin = new double[cells * speciesCount];
        var habitable = new bool[cells];
        var disturbanceBase = new double[cells];
        var cellProduction = new double[cells];
        var cellLoss = new double[cells];
        var litter = new double[cells];
        var litterfall = new double[cells];
        var organicInput = new double[cells];
        var fireCount = new double[cells];

        // 静态（非竞争/非遮阴）适应度与干扰基底按单元预计算。
        Parallel.For(0, height, parallelOptions, y =>
        {
            for (var x = 0; x < width; x++)
            {
                var cell = x + y * width;
                var env = envs[cell];
                var isHabitable = env.WaterDepthMeters <= 0.5 && env.GlacierIceThicknessMeters <= 0.25;
                habitable[cell] = isHabitable;
                var stabilityRisk = Math.Clamp(1 - env.SurfaceStability, 0, 1);
                var slopeRisk = Math.Clamp(env.SlopeDegrees / 45.0, 0, 1);
                var windRisk = Math.Clamp((env.WindExposure - 6) / 14.0, 0, 1);
                var floodRisk = env.WaterTableDepthMeters < 0.5 ? 0.5 : 0;
                var glacierRisk = env.GlacierIceThicknessMeters > 0 ? 0.1 : 0;
                disturbanceBase[cell] = (double)(_settings.DisturbanceIntensity *
                    (0.015 * stabilityRisk + 0.01 * slopeRisk + 0.008 * windRisk + 0.005 * floodRisk + 0.02 * glacierRisk));
                for (var s = 0; s < speciesCount; s++)
                {
                    var index = cell * speciesCount + s;
                    if (!isHabitable)
                    {
                        staticLog[index] = double.NegativeInfinity;
                        staticMin[index] = 0;
                        continue;
                    }

                    var profile = _species[s].Fitness;
                    var min = 1.0;
                    var logSum = 0.0;
                    var zero = false;
                    Accumulate(profile.Temperature, env.NearSurfaceTemperatureCelsius,
                        _weights[(int)EcologyFactor.Temperature], ref min, ref logSum, ref zero);
                    Accumulate(profile.GrowingDegreeDays, env.GrowingDegreeDays,
                        _weights[(int)EcologyFactor.GrowingDegreeDays], ref min, ref logSum, ref zero);
                    Accumulate(profile.MinimumTemperature, env.MinimumTemperatureCelsius,
                        _weights[(int)EcologyFactor.MinimumTemperature], ref min, ref logSum, ref zero);
                    Accumulate(profile.Precipitation, env.PrecipitationMillimetersPerYear,
                        _weights[(int)EcologyFactor.Precipitation], ref min, ref logSum, ref zero);
                    Accumulate(profile.WaterTableDepth, env.WaterTableDepthMeters,
                        _weights[(int)EcologyFactor.WaterTableDepth], ref min, ref logSum, ref zero);
                    Accumulate(profile.SoilDepth, env.SoilDepthMeters,
                        _weights[(int)EcologyFactor.SoilDepth], ref min, ref logSum, ref zero);
                    Accumulate(profile.SoilTexture, env.ClayFraction,
                        _weights[(int)EcologyFactor.SoilTexture], ref min, ref logSum, ref zero);
                    Accumulate(profile.SoilPh, env.SoilPh,
                        _weights[(int)EcologyFactor.SoilPh], ref min, ref logSum, ref zero);
                    Accumulate(profile.Salinity, env.SoilSalinityDecisiemensPerMeter,
                        _weights[(int)EcologyFactor.Salinity], ref min, ref logSum, ref zero);
                    Accumulate(profile.Slope, env.SlopeDegrees,
                        _weights[(int)EcologyFactor.Slope], ref min, ref logSum, ref zero);
                    Accumulate(profile.SurfaceStability, env.SurfaceStability,
                        _weights[(int)EcologyFactor.SurfaceStability], ref min, ref logSum, ref zero);
                    Accumulate(profile.WindExposure, env.WindExposure,
                        _weights[(int)EcologyFactor.WindExposure], ref min, ref logSum, ref zero);
                    staticLog[index] = zero ? double.NegativeInfinity : (double)logSum;
                    staticMin[index] = zero ? 0 : (double)min;
                }
            }
        });

        var traits = new double[speciesCount * 11];
        for (var s = 0; s < speciesCount; s++)
        {
            var species = _species[s];
            traits[s * 11] = species.LifespanYears;
            traits[s * 11 + 1] = species.MaxHeightMeters;
            traits[s * 11 + 2] = species.MaxCrownRadiusMeters;
            traits[s * 11 + 3] = species.MatureBiomassKgPerSquareMeter;
            traits[s * 11 + 4] = species.MaxLeafAreaIndex;
            traits[s * 11 + 5] = species.RootingDepthMeters;
            traits[s * 11 + 6] = species.GrowthRatePerYear;
            traits[s * 11 + 7] = species.FecundityPerYear;
            traits[s * 11 + 8] = species.ShadeTolerance;
            traits[s * 11 + 9] = species.FireResistance;
            traits[s * 11 + 10] = species.DisturbanceTolerance;
        }

        var dispersalStep = new double[speciesCount];
        for (var s = 0; s < speciesCount; s++)
        {
            var p = 0.15 * _settings.TimeStepYears * _species[s].DispersalDistanceMeters / (cellSizeMeters * 100.0);
            dispersalStep[s] = Math.Clamp(p, 0, 0.25);
        }

        var iterations = Math.Max(1, (int)Math.Round(_settings.EcologicalYears / _settings.TimeStepYears));
        var dt = _settings.EcologicalYears / iterations;
        var extinction = _settings.LightExtinctionCoefficient;
        var competitionStrength = _settings.CompetitionStrength;
        var backgroundSeed = _settings.BackgroundSeedRainPerYear;
        var establishment = _settings.SeedEstablishmentRate;
        var geometric = _settings.Aggregation == PotentialFitnessMode.WeightedGeometricMean;
        var weights = _weights;
        var totalWeight = _totalWeight;
        var totalProduction = 0.0;
        var totalLoss = 0.0;
        var ignitionProbability = _settings.FireIgnitionProbabilityPerYear;
        var fireSpread = _settings.FireSpreadProbability;
        var fireSeverity = _settings.FireSeverity;
        var fuelThreshold = _settings.FireFuelThresholdKgPerSquareMeter;
        var litterFallFraction = _settings.LitterFallFraction;
        var decompositionRate = _settings.LitterDecompositionRatePerYear;
        var windRadians = _settings.WindDirectionDegrees * Math.PI / 180.0;
        // 气象学风向为来向：下风方向单位向量（东为 +X、北为 +Y）。
        var downwindX = -Math.Sin(windRadians);
        var downwindY = -Math.Cos(windRadians);

        void ApplyFire(int iteration)
        {
            var fuel = new double[cells];
            for (var cell = 0; cell < cells; cell++)
            {
                var total = litter[cell];
                var offset = cell * speciesCount;
                for (var s = 0; s < speciesCount; s++) total += biomass[offset + s];
                fuel[cell] = total;
            }

            var burned = new bool[cells];
            var queue = new int[cells];
            var head = 0;
            var tail = 0;
            for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var cell = x + y * width;
                var dryness = Math.Clamp((1 - envs[cell].SoilMoisture) * 2, 0, 1);
                var fuelFactor = Math.Min(1, fuel[cell] / fuelThreshold);
                var probability = Math.Min(1, ignitionProbability * dt * dryness * fuelFactor);
                if (probability <= 0) continue;
                if (Hash01(originCellX + x, originCellY + y, iteration, 0) < probability)
                {
                    burned[cell] = true;
                    queue[tail++] = cell;
                }
            }

            while (head < tail)
            {
                var cell = queue[head++];
                var x = cell % width;
                var y = cell / width;
                var offset = cell * speciesCount;
                var consumedTotal = 0.0;
                for (var s = 0; s < speciesCount; s++)
                {
                    var before = biomass[offset + s];
                    if (before <= 0) continue;
                    var consumed = before * fireSeverity * (1 - traits[s * 11 + 9]);
                    if (consumed <= 0) continue;
                    biomass[offset + s] = before - consumed;
                    consumedTotal += consumed;
                }

                if (consumedTotal > 0)
                {
                    cellLoss[cell] += consumedTotal;
                    litter[cell] += consumedTotal * 0.05; // 燃烧残余进入凋落物/死可燃物
                }

                fireCount[cell] += 1;
                for (var d = 0; d < 4; d++)
                {
                    var dx = d == 0 ? 1 : d == 1 ? -1 : 0;
                    var dy = d == 2 ? 1 : d == 3 ? -1 : 0;
                    var nx = x + dx;
                    var ny = y + dy;
                    if ((uint)nx >= (uint)width || (uint)ny >= (uint)height) continue;
                    var neighbor = nx + ny * width;
                    if (burned[neighbor]) continue;
                    var neighborFuel = fuel[neighbor];
                    if (neighborFuel <= 0) continue;
                    var dryness = Math.Clamp((1 - envs[neighbor].SoilMoisture) * 2, 0, 1);
                    var windFactor = Math.Clamp(1 + 0.8 * (dx * downwindX + dy * downwindY), 0.2, 1.8);
                    var probability = fireSpread * Math.Min(1, neighborFuel / fuelThreshold) *
                                      (0.35 + 0.65 * dryness) * windFactor;
                    if (probability <= 0) continue;
                    if (Hash01(originCellX + nx, originCellY + ny, iteration, 1) < probability)
                    {
                        burned[neighbor] = true;
                        queue[tail++] = neighbor;
                    }
                }
            }
        }

        void DecomposeLitter()
        {
            Parallel.For(0, height, parallelOptions, y =>
            {
                for (var x = 0; x < width; x++)
                {
                    var cell = x + y * width;
                    var current = litter[cell];
                    if (current <= 0) continue;
                    var env = envs[cell];
                    var temperatureFactor = Math.Clamp((env.NearSurfaceTemperatureCelsius + 5) / 25.0, 0.15, 2.0);
                    var moistureFactor = Math.Clamp(0.3 + env.SoilMoisture, 0.3, 1.5);
                    var rate = decompositionRate * temperatureFactor * moistureFactor;
                    var decomposed = current * (1 - Math.Exp(-rate * dt));
                    litter[cell] = current - decomposed;
                    organicInput[cell] += decomposed;
                }
            });
        }

        for (var iteration = 0; iteration < iterations; iteration++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // 1) 由当前生物量推导覆盖度、LAI、株高与单元总量（旧状态，供并行更新只读访问）。
            Parallel.For(0, height, parallelOptions, y =>
            {
                for (var x = 0; x < width; x++)
                {
                    var cell = x + y * width;
                    var baseIndex = cell * speciesCount;
                    double totalCover = 0;
                    double totalBiomass = 0;
                    for (var s = 0; s < speciesCount; s++)
                    {
                        var index = baseIndex + s;
                        var mature = traits[s * 11 + 3];
                        var rel = biomass[index] / mature;
                        cover[index] = (double)Math.Min(1.2, rel);
                        lai[index] = (double)(traits[s * 11 + 4] * Math.Min(1.2, rel));
                        heightState[index] = (double)(traits[s * 11 + 1] * Math.Pow(Math.Max(0, rel), 0.33));
                        totalCover += Math.Min(1.0, rel);
                        totalBiomass += biomass[index];
                    }

                    cellTotalCover[cell] = (double)totalCover;
                    cellTotalBiomass[cell] = (double)totalBiomass;
                    cellProduction[cell] = 0;
                    cellLoss[cell] = 0;
                }
            });

            // 2) 更新各单元各物种生物量：扩散、遮阴、资源竞争、适应度、生长/定殖/死亡。
            Parallel.For(0, height, parallelOptions, y =>
            {
                for (var x = 0; x < width; x++)
                {
                    var cell = x + y * width;
                    var env = envs[cell];
                    var baseIndex = cell * speciesCount;
                    var totalCover = cellTotalCover[cell];
                    var totalBiomass = cellTotalBiomass[cell];
                    var fireRisk = 0.01 * Math.Clamp((1 - env.SoilMoisture) * 2, 0, 1) *
                                   Math.Clamp((env.NearSurfaceTemperatureCelsius - 5) / 25.0, 0, 1) *
                                   Math.Clamp(totalBiomass / 5.0, 0, 1);
                    var disturbance = disturbanceBase[cell] + _settings.DisturbanceIntensity * fireRisk;
                    var left = x > 0 ? cell - 1 : cell;
                    var right = x + 1 < width ? cell + 1 : cell;
                    var down = y > 0 ? cell - width : cell;
                    var up = y + 1 < height ? cell + width : cell;
                    double production = 0;
                    for (var s = 0; s < speciesCount; s++)
                    {
                        var index = baseIndex + s;
                        var before = biomass[index];
                        if (!habitable[cell])
                        {
                            nextBiomass[index] = 0;
                            cellLoss[cell] += before; // 生境丧失：生物量全部进入损失项
                            continue;
                        }

                        var mature = traits[s * 11 + 3];
                        var fecundity = traits[s * 11 + 7];
                        var localSeed = (cover[index] * fecundity + backgroundSeed) * dt;
                        var neighborCover = (cover[left * speciesCount + s] + cover[right * speciesCount + s] +
                                             cover[down * speciesCount + s] + cover[up * speciesCount + s]) * 0.25;
                        var neighborSeed = (neighborCover * fecundity + backgroundSeed) * dt;
                        var p = dispersalStep[s];
                        var seed = localSeed * (1 - p) + neighborSeed * p;

                        double shade = 0;
                        double demand = 0;
                        var ownHeight = heightState[index];
                        var ownRoot = traits[s * 11 + 5];
                        for (var t = 0; t < speciesCount; t++)
                        {
                            if (t == s) continue;
                            var otherIndex = baseIndex + t;
                            var otherLai = lai[otherIndex];
                            if (otherLai <= 0) continue;
                            shade += otherLai * (heightState[otherIndex] >= ownHeight ? 1.0 : 0.15);
                            demand += Math.Min(1.0, cover[otherIndex]) *
                                      Math.Min(ownRoot, traits[t * 11 + 5]) / Math.Max(ownRoot, traits[t * 11 + 5]);
                        }

                        var effectiveShade = shade * (1 - 0.6 * traits[s * 11 + 8]);
                        var light = Math.Clamp(env.SolarIllumination * Math.Exp(-extinction * effectiveShade), 0, 1);
                        var resource = 1.0 / (1.0 + competitionStrength * demand);
                        var moisture = env.SoilMoisture * resource;
                        var nitrogen = env.TotalNitrogenGramsPerKilogram * resource;
                        var phosphorus = env.AvailablePhosphorusMilligramsPerKilogram * resource;
                        var potassium = env.AvailablePotassiumMilligramsPerKilogram * resource;
                        var profile = _species[s].Fitness;

                        var potential = ComputePotential(staticLog[index], staticMin[index], profile,
                            light, moisture, nitrogen, phosphorus, potassium, weights, totalWeight, geometric);

                        var growth = before * traits[s * 11 + 6] * potential *
                                     Math.Max(0, 1 - before / mature) * dt;
                        var recruit = seed * mature * establishment * potential *
                                      Math.Max(0, 1 - Math.Min(1.0, cover[index]));
                        var mortality = 1.0 / traits[s * 11] + (1 - potential) * 0.05 +
                                        disturbance * Math.Max(0, 1 - 0.5 * traits[s * 11 + 9] - 0.5 * traits[s * 11 + 10]) +
                                        0.02 * Math.Max(0, totalCover - 1);
                        var death = before * (1 - Math.Exp(-mortality * dt));
                        if (litterFallFraction > 0)
                        {
                            var litterGain = death * litterFallFraction;
                            litter[cell] += litterGain;
                            litterfall[cell] += litterGain;
                        }

                        var after = before + growth + recruit - death;
                        if (after < 0) after = 0;
                        if (after > mature) after = mature;
                        nextBiomass[index] = (double)after;
                        var gained = growth + recruit;
                        production += gained;
                        cellLoss[cell] += gained + before - after;
                    }

                    cellProduction[cell] += production;
                }
            });

            var temp = biomass;
            biomass = nextBiomass;
            nextBiomass = temp;
            if (ignitionProbability > 0) ApplyFire(iteration);
            if (decompositionRate > 0) DecomposeLitter();
            for (var cell = 0; cell < cells; cell++)
            {
                totalProduction += cellProduction[cell];
                totalLoss += cellLoss[cell];
            }
        }

        // 汇总输出。
        var totalCoverage = new double[cells];
        var leafAreaIndex = new double[cells];
        var canopyHeight = new double[cells];
        var stemTotal = new double[cells];
        var disturbanceOut = new double[cells];
        var richness = new int[cells];
        var dominant = new int[cells];
        var shares = new double[cells * 6];
        var coverageOut = new double[cells * speciesCount];
        var stemOut = new double[cells * speciesCount];
        Parallel.For(0, height, parallelOptions, y =>
        {
            for (var x = 0; x < width; x++)
            {
                var cell = x + y * width;
                var env = envs[cell];
                var baseIndex = cell * speciesCount;
                double totalBiomass = 0;
                double totalCover = 0;
                double totalLai = 0;
                double maxHeight = 0;
                double stems = 0;
                var rich = 0;
                var dominantIndex = -1;
                var maxBiomass = 0.0;
                double[] typeBiomass = new double[6];
                for (var s = 0; s < speciesCount; s++)
                {
                    var index = baseIndex + s;
                    var b = biomass[index];
                    if (b <= 1e-9) continue;
                    var mature = traits[s * 11 + 3];
                    var rel = b / mature;
                    var cov = Math.Min(1.0, rel);
                    var laiValue = traits[s * 11 + 4] * Math.Min(1.2, rel);
                    var height = traits[s * 11 + 1] * Math.Pow(Math.Max(0, rel), 0.33);
                    var crownArea = Math.PI * traits[s * 11 + 2] * traits[s * 11 + 2];
                    var stemDensity = cov * 10000.0 / Math.Max(1e-6, crownArea);
                    coverageOut[index] = (double)cov;
                    stemOut[index] = (double)stemDensity;
                    totalBiomass += b;
                    totalCover += cov;
                    totalLai += laiValue;
                    if (height > maxHeight) maxHeight = height;
                    stems += stemDensity;
                    if (cov > 0.01) rich++;
                    if (b > maxBiomass)
                    {
                        maxBiomass = b;
                        dominantIndex = s;
                    }

                    typeBiomass[(int)_species[s].FunctionalType] += b;
                }

                totalCoverage[cell] = (double)Math.Min(1.0, totalCover);
                leafAreaIndex[cell] = (double)totalLai;
                canopyHeight[cell] = (double)maxHeight;
                stemTotal[cell] = (double)stems;
                richness[cell] = rich;
                dominant[cell] = dominantIndex;
                if (totalBiomass > 0)
                {
                    for (var t = 0; t < 6; t++)
                        shares[cell * 6 + t] = (double)(typeBiomass[t] / totalBiomass);
                }

                var fireRisk = 0.01 * Math.Clamp((1 - env.SoilMoisture) * 2, 0, 1) *
                               Math.Clamp((env.NearSurfaceTemperatureCelsius - 5) / 25.0, 0, 1) *
                               Math.Clamp(totalBiomass / 5.0, 0, 1);
                disturbanceOut[cell] = (double)(disturbanceBase[cell] + _settings.DisturbanceIntensity * fireRisk +
                                               fireCount[cell] / _settings.EcologicalYears);
                litterfall[cell] /= _settings.EcologicalYears;
                organicInput[cell] /= _settings.EcologicalYears;
            }
        });

        return new VegetationGrid(originCellX, originCellY, width, height, cellSizeMeters, _species,
            biomass, coverageOut, stemOut, totalCoverage, leafAreaIndex, canopyHeight, stemTotal, disturbanceOut,
            litter, litterfall, organicInput, richness, dominant, shares, totalProduction, totalLoss,
            ModelVersion, SpeciesFingerprint, _settings.CarbonFraction);
    }

    /// <summary>跨平台稳定的确定性伪随机数（SplitMix64，输入为全局单元坐标、迭代与盐值）。</summary>
    private static double Hash01(long x, long y, int iteration, int salt)
    {
        var h = (ulong)x * 0x9E3779B97F4A7C15UL;
        h ^= (ulong)y * 0xC2B2AE3D27D4EB4FUL;
        h ^= (ulong)(uint)iteration * 0x165667B19E3779F9UL;
        h ^= (ulong)(uint)salt * 0x27D4EB2F165667C5UL;
        h ^= h >> 30;
        h *= 0xBF58476D1CE4E5B9UL;
        h ^= h >> 27;
        h *= 0x94D049BB133111EBUL;
        h ^= h >> 31;
        return (h >> 11) * (1.0 / 9007199254740992.0);
    }

    private static void Accumulate(IFitnessFunction function, double value, double weight, ref double min,
        ref double logSum, ref bool zero)
    {
        if (zero) return;
        var fitness = function.Evaluate(value);
        if (!(fitness > 0))
        {
            zero = true;
            min = 0;
            return;
        }

        if (fitness > 1) fitness = 1;
        if (fitness < min) min = fitness;
        if (weight > 0) logSum += weight * Math.Log(fitness);
    }

    private static double ComputePotential(double staticLog, double staticMin, SpeciesFitnessProfile profile,
        double light, double moisture, double nitrogen, double phosphorus, double potassium, double[] weights,
        double totalWeight, bool geometric)
    {
        if (staticMin <= 0 || double.IsNegativeInfinity(staticLog)) return 0;
        var min = (double)staticMin;
        var logSum = (double)staticLog;
        var zero = false;
        Accumulate(profile.Light, light, weights[(int)EcologyFactor.Light], ref min, ref logSum, ref zero);
        Accumulate(profile.SoilMoisture, moisture, weights[(int)EcologyFactor.SoilMoisture], ref min, ref logSum, ref zero);
        Accumulate(profile.Nitrogen, nitrogen, weights[(int)EcologyFactor.Nitrogen], ref min, ref logSum, ref zero);
        Accumulate(profile.Phosphorus, phosphorus, weights[(int)EcologyFactor.Phosphorus], ref min, ref logSum, ref zero);
        Accumulate(profile.Potassium, potassium, weights[(int)EcologyFactor.Potassium], ref min, ref logSum, ref zero);
        if (zero) return 0;
        return geometric ? Math.Exp(logSum / totalWeight) : min;
    }


    private static void AppendCurve(StringBuilder builder, IFitnessFunction function)
    {
        builder.Append(';');
        if (function is FitnessCurve curve)
        {
            builder.Append(curve.Minimum.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                .Append(curve.Optimum.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                .Append(curve.Maximum.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                .Append((int)curve.Shape);
        }
        else
        {
            builder.Append(function.GetType().FullName);
        }
    }

    private static string ComputeFingerprint(PlantSpecies[] species, EcologySettings settings)
    {
        var builder = new StringBuilder();
        builder.Append(ModelVersion).Append('|').Append(settings.Fingerprint());
        foreach (var item in species)
        {
            builder.Append('|').Append(item.Id).Append(',').Append(item.Name).Append(',')
                .Append((int)item.FunctionalType).Append(',')
                .Append(item.LifespanYears.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                .Append(item.MaxHeightMeters.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                .Append(item.MaxCrownRadiusMeters.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                .Append(item.MatureBiomassKgPerSquareMeter.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                .Append(item.MaxLeafAreaIndex.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                .Append(item.SpecificLeafAreaSquareMetersPerKilogram.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                .Append(item.RootingDepthMeters.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                .Append(item.GrowthRatePerYear.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                .Append(item.FecundityPerYear.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                .Append(item.DispersalDistanceMeters.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                .Append(item.ShadeTolerance.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                .Append(item.FireResistance.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                .Append(item.DisturbanceTolerance.ToString("R", CultureInfo.InvariantCulture));
            item.Feedback.AppendFingerprint(builder);
            var fitness = item.Fitness;
            AppendCurve(builder, fitness.Temperature);
            AppendCurve(builder, fitness.GrowingDegreeDays);
            AppendCurve(builder, fitness.MinimumTemperature);
            AppendCurve(builder, fitness.Precipitation);
            AppendCurve(builder, fitness.SoilMoisture);
            AppendCurve(builder, fitness.WaterTableDepth);
            AppendCurve(builder, fitness.Light);
            AppendCurve(builder, fitness.SoilDepth);
            AppendCurve(builder, fitness.SoilTexture);
            AppendCurve(builder, fitness.Nitrogen);
            AppendCurve(builder, fitness.Phosphorus);
            AppendCurve(builder, fitness.Potassium);
            AppendCurve(builder, fitness.SoilPh);
            AppendCurve(builder, fitness.Salinity);
            AppendCurve(builder, fitness.Slope);
            AppendCurve(builder, fitness.SurfaceStability);
            AppendCurve(builder, fitness.WindExposure);
        }

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()));
        return Convert.ToHexString(bytes);
    }
}
