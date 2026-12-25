namespace EcoNext.Tests;

[TestClass]
public sealed class CancellationAndCacheTests
{
    [TestMethod]
    public async Task CancelledWaiterDoesNotRestartSharedBuild()
    {
        var constant = new ConstantVoxelProcess();
        using var blocking = new BlockingVoxelProcess();
        var pipeline = TestWorld.CreateVoxelPipeline(constant, blocking);
        using var world = TerrainWorld.Create(TestWorld.FastSettings(), pipeline);
        using var cancellation = new CancellationTokenSource();
        var coordinate = new ChunkCoordinate(0, 0, 0);

        var first = world.GenerateChunkAsync(coordinate, cancellation.Token);
        await blocking.Entered.WaitAsync(TimeSpan.FromSeconds(30));
        var second = world.GenerateChunkAsync(coordinate);
        await cancellation.CancelAsync();
        await AssertCancelled(first);
        var third = world.GenerateChunkAsync(coordinate);
        blocking.Release();
        var completed = await Task.WhenAll(second, third).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.AreEqual(1, constant.ExecutionCount);
        Assert.AreEqual(1, blocking.ExecutionCount);
        Assert.AreSame(completed[0], completed[1]);
    }

    [TestMethod]
    public async Task PreCancelledRequestCanBeRetried()
    {
        var pipeline = TestWorld.CreateVoxelPipeline(new ConstantVoxelProcess());
        using var world = TerrainWorld.Create(TestWorld.FastSettings(), pipeline);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var coordinate = new ChunkCoordinate(-1, 2, 0);
        await AssertCancelled(world.GenerateChunkAsync(coordinate, cancellation.Token));
        var chunk = await world.GenerateChunkAsync(coordinate);
        Assert.AreEqual(coordinate, chunk.Coordinate);
    }

    [TestMethod]
    public async Task StreamDeduplicatesCoordinates()
    {
        var pipeline = TestWorld.CreateVoxelPipeline(new ConstantVoxelProcess());
        using var world = TerrainWorld.Create(TestWorld.FastSettings(), pipeline);
        ChunkCoordinate[] coordinates = [new(0, 0, 0), new(1, 0, 0), new(0, 0, 0), new(-1, 0, 0)];
        var results = new List<ChunkCoordinate>();
        await foreach (var chunk in world.StreamChunksAsync(coordinates)) results.Add(chunk.Coordinate);
        Assert.HasCount(3, results);
        Assert.AreEqual(3, results.Distinct().Count());
    }

    [TestMethod]
    public async Task StreamCanBeAbandonedAndCancelled()
    {
        var pipeline = TestWorld.CreateVoxelPipeline(new ConstantVoxelProcess());
        using var world = TerrainWorld.Create(TestWorld.FastSettings(), pipeline);
        using var cancellation = new CancellationTokenSource();
        var coordinates = Enumerable.Range(0, 12).Select(x => new ChunkCoordinate(x, 0, 0));
        await foreach (var unused in world.StreamChunksAsync(coordinates, cancellation.Token))
        {
            await cancellation.CancelAsync();
            break;
        }

        await AssertCancelled(world.GenerateChunkAsync(new ChunkCoordinate(0, 0, 0), cancellation.Token));
    }

    [TestMethod]
    public async Task ClearVolatileCachesRebuildsIdenticalData()
    {
        var pipeline = TestWorld.CreateVoxelPipeline(new ConstantVoxelProcess());
        using var world = TerrainWorld.Create(TestWorld.FastSettings(), pipeline);
        var coordinate = new ChunkCoordinate(-2, 3, 0);
        var first = await world.GenerateChunkAsync(coordinate);
        var cached = await world.GenerateChunkAsync(coordinate);
        Assert.AreSame(first, cached);

        world.ClearVolatileCaches();
        var rebuilt = await world.GenerateChunkAsync(coordinate);
        Assert.AreNotSame(first, rebuilt);
        TestWorld.AssertSameData(first, rebuilt);
    }

    private static async Task AssertCancelled(Task task)
    {
        try
        {
            await task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Fail("The operation was expected to be cancelled.");
        }
        catch (OperationCanceledException)
        {
        }
    }
}
