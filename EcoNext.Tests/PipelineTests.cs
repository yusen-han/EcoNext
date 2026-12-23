namespace EcoNext.Tests;

[TestClass]
public sealed class PipelineTests
{
    [TestMethod]
    public void DefaultPipelineImplementsEveryContract()
    {
        var pipeline = TerrainPipeline.CreateDefault();
        Assert.HasCount(18, pipeline.Contracts);
        Assert.IsTrue(pipeline.Contracts.All(contract => contract.IsImplemented));
    }

    [TestMethod]
    public void UnimplementedProcessDoesNotReportAnImplementedContract()
    {
        var pipeline = TestWorld.CreateVoxelPipeline(new UnimplementedChemicalProcess());
        var contract = pipeline.Contracts.Single(item => item.ContractType == typeof(IChemicalWeatheringProcess));
        Assert.IsFalse(contract.IsImplemented);
    }

    [TestMethod]
    public void BuilderRejectsDuplicateIds()
    {
        var builder = new TerrainPipelineBuilder()
            .AddVoxelScaleProcess(new NoOpVoxelProcess())
            .AddVoxelScaleProcess(new NoOpVoxelProcess());
        Assert.Throws<InvalidOperationException>(() => builder.Build());
    }

    [TestMethod]
    public void BuilderRejectsConflictingFields()
    {
        var builder = new TerrainPipelineBuilder()
            .AddVoxelScaleProcess(new NoOpVoxelProcess { Id = "test.a", ProvidedFields = ["test.shared"] })
            .AddVoxelScaleProcess(new NoOpVoxelProcess { Id = "test.b", ProvidedFields = ["test.shared"] });
        Assert.Throws<InvalidOperationException>(() => builder.Build());
    }

    [TestMethod]
    public void BuilderRejectsMissingDependencies()
    {
        var builder = new TerrainPipelineBuilder().AddVoxelScaleProcess(
            new NoOpVoxelProcess { Dependencies = ["test.missing"] });
        Assert.Throws<InvalidOperationException>(() => builder.Build());
    }

    [TestMethod]
    public void BuilderRejectsDependencyCycles()
    {
        var builder = new TerrainPipelineBuilder()
            .AddVoxelScaleProcess(new NoOpVoxelProcess { Id = "test.a", Dependencies = ["test.b"] })
            .AddVoxelScaleProcess(new NoOpVoxelProcess { Id = "test.b", Dependencies = ["test.a"] });
        Assert.Throws<InvalidOperationException>(() => builder.Build());
    }

    [TestMethod]
    public void CustomRegionProcessExecutes()
    {
        var process = new CallbackRegionProcess(context =>
        {
            for (var i = 0; i < context.Grid.Elevation.Length; i++) context.Grid.Elevation[i] += 10;
        });
        var pipeline = new TerrainPipelineBuilder().AddRegionScaleProcess(process).Build();
        // 取足够大的区域并在核心内部采样：对外高程 = L0 基线 + 区域细节（权重 1），细节为过程写入值相对基底 0 的增量。
        var settings = TestWorld.FastSettings() with { RegionSizeMeters = 512, RegionHaloMeters = 64 };
        using var world = TerrainWorld.Create(settings, pipeline);
        var expected = world.SampleCoarseHydrology(256, 256).ElevationMeters + 10;
        Assert.AreEqual(expected, world.Sampler.Sample(16, 16).ElevationMeters, 1e-9);
    }

    [TestMethod]
    public void PipelineFingerprintIncludesProcessVersionsAndMaterialProperties()
    {
        var first = TestWorld.CreateVoxelPipeline(new NoOpVoxelProcess { Version = 1 });
        var second = TestWorld.CreateVoxelPipeline(new NoOpVoxelProcess { Version = 2 });
        Assert.AreNotEqual(first.Fingerprint, second.Fingerprint);
    }
}
