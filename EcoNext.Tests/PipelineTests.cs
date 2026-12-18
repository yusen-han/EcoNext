namespace EcoNext.Tests;

[TestClass]
public sealed class PipelineTests
{
    [TestMethod]
    public void DefaultPipelineImplementsEveryContract()
    {
        var pipeline = TerrainPipeline.CreateDefault();
        Assert.HasCount(17, pipeline.Contracts);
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
        using var world = TerrainWorld.Create(TestWorld.FastSettings(), pipeline);
        Assert.AreEqual(10, world.Sampler.Sample(-3, 7).ElevationMeters);
    }

    [TestMethod]
    public void PipelineFingerprintIncludesProcessVersionsAndMaterialProperties()
    {
        var first = TestWorld.CreateVoxelPipeline(new NoOpVoxelProcess { Version = 1 });
        var second = TestWorld.CreateVoxelPipeline(new NoOpVoxelProcess { Version = 2 });
        Assert.AreNotEqual(first.Fingerprint, second.Fingerprint);
    }
}
