using EcoNext.Meshing;

namespace EcoNext.Tests;

[TestClass]
public sealed class MeshingTests
{
    private const double Tolerance = 1e-7;

    [TestMethod]
    public async Task MarchingCubesMeshHasValidTopologyAndOutwardNormals()
    {
        using var world = TerrainWorld.Create(TestWorld.FastSettings());
        var (coordinate, mesh) = await FindSurfaceChunkAsync(world);
        var chunk = await world.GenerateChunkAsync(coordinate);
        var spacing = chunk.HorizontalVoxelSizeMeters;
        var origin = chunk.Origin;

        Assert.IsTrue(mesh.TriangleCount > 0, "Terrain chunk should produce surface triangles.");
        Assert.IsTrue(mesh.VertexCount > 0);
        Assert.AreEqual(0, mesh.Indices.Length % 3);

        var vertices = mesh.Vertices.Span;
        var indices = mesh.Indices.Span;
        var minX = origin.X - spacing - Tolerance;
        var minY = origin.Y - spacing - Tolerance;
        var minZ = origin.Z - spacing - Tolerance;
        var maxX = origin.X + (chunk.CoreSize - 1) * spacing + spacing + Tolerance;
        var maxY = origin.Y + (chunk.CoreSize - 1) * spacing + spacing + Tolerance;
        var maxZ = origin.Z + (chunk.CoreSize - 1) * spacing + spacing + Tolerance;
        foreach (var vertex in vertices)
        {
            var p = vertex.Position;
            Assert.IsTrue(double.IsFinite(p.X) && double.IsFinite(p.Y) && double.IsFinite(p.Z));
            Assert.IsTrue(p.X >= minX && p.X <= maxX);
            Assert.IsTrue(p.Y >= minY && p.Y <= maxY);
            Assert.IsTrue(p.Z >= minZ && p.Z <= maxZ);
            var length = Math.Sqrt(vertex.NormalX * vertex.NormalX +
                                   vertex.NormalY * vertex.NormalY +
                                   vertex.NormalZ * vertex.NormalZ);
            Assert.AreEqual(1.0, length, 1e-9);
        }

        for (var i = 0; i < indices.Length; i += 3)
        {
            var a = indices[i];
            var b = indices[i + 1];
            var c = indices[i + 2];
            Assert.IsTrue(a >= 0 && a < vertices.Length);
            Assert.IsTrue(b >= 0 && b < vertices.Length);
            Assert.IsTrue(c >= 0 && c < vertices.Length);
            Assert.IsTrue(a != b && b != c && a != c, "Triangle must reference three distinct vertices.");

            var va = vertices[a];
            var vb = vertices[b];
            var vc = vertices[c];
            var ux = vb.Position.X - va.Position.X;
            var uy = vb.Position.Y - va.Position.Y;
            var uz = vb.Position.Z - va.Position.Z;
            var vx = vc.Position.X - va.Position.X;
            var vy = vc.Position.Y - va.Position.Y;
            var vz = vc.Position.Z - va.Position.Z;
            var nx = uy * vz - uz * vy;
            var ny = uz * vx - ux * vz;
            var nz = ux * vy - uy * vx;
            var dot = nx * (va.NormalX + vb.NormalX + vc.NormalX) +
                      ny * (va.NormalY + vb.NormalY + vc.NormalY) +
                      nz * (va.NormalZ + vb.NormalZ + vc.NormalZ);
            Assert.IsTrue(dot > 0, "Triangle winding must agree with the outward vertex normals.");
        }
    }

    [TestMethod]
    public async Task MarchingCubesMeshIsSeamlessAcrossNeighborBoundaries()
    {
        using var world = TerrainWorld.Create(TestWorld.FastSettings());
        var (coordinate, mesh) = await FindSurfaceChunkAsync(world);
        var left = await world.GenerateChunkAsync(coordinate);
        var rightCoordinate = new ChunkCoordinate(coordinate.X + 1, coordinate.Y, coordinate.Z);
        var leftNeighborCoordinate = new ChunkCoordinate(coordinate.X - 1, coordinate.Y, coordinate.Z);
        var rightChunk = await world.GenerateChunkAsync(rightCoordinate);
        var leftNeighborChunk = await world.GenerateChunkAsync(leftNeighborCoordinate);
        var rightMesh = await world.GenerateMeshAsync(rightCoordinate);
        var leftNeighborMesh = await world.GenerateMeshAsync(leftNeighborCoordinate);

        var spacing = left.HorizontalVoxelSizeMeters;
        var rightBoundaryMin = left.Origin.X + (left.CoreSize - 1) * spacing - Tolerance;
        var rightBoundaryMax = left.Origin.X + left.CoreSize * spacing + Tolerance;
        var leftBoundaryMin = left.Origin.X - spacing - Tolerance;
        var leftBoundaryMax = left.Origin.X + Tolerance;

        var leftFar = CollectBoundary(mesh, v => v.Position.X >= rightBoundaryMin && v.Position.X <= rightBoundaryMax);
        var rightNear = CollectBoundary(rightMesh,
            v => v.Position.X >= rightChunk.Origin.X - spacing - Tolerance && v.Position.X <= rightChunk.Origin.X + Tolerance);
        Assert.IsTrue(leftFar.Count > 0, "Expected vertices on the shared X boundary.");
        AssertBoundaryMatches(leftFar, rightNear);

        var leftNear = CollectBoundary(mesh, v => v.Position.X >= leftBoundaryMin && v.Position.X <= leftBoundaryMax);
        var leftNeighborFar = CollectBoundary(leftNeighborMesh,
            v => v.Position.X >= leftNeighborChunk.Origin.X + (leftNeighborChunk.CoreSize - 1) * spacing - Tolerance &&
                 v.Position.X <= leftNeighborChunk.Origin.X + leftNeighborChunk.CoreSize * spacing + Tolerance);
        Assert.IsTrue(leftNear.Count > 0, "Expected vertices on the negative X boundary.");
        AssertBoundaryMatches(leftNear, leftNeighborFar);
    }

    [TestMethod]
    public async Task ConstantChunkProducesEmptyMesh()
    {
        var pipeline = TestWorld.CreateVoxelPipeline(new UniformDensityProcess(-1.0));
        using var world = TerrainWorld.Create(TestWorld.FastSettings(), pipeline);
        var chunk = await world.GenerateChunkAsync(new ChunkCoordinate(0, 0, 0));
        Assert.AreEqual(ChunkRepresentationKind.Constant, chunk.Representation.Kind);
        var mesh = await world.GenerateMeshAsync(new ChunkCoordinate(0, 0, 0));
        Assert.IsTrue(mesh.IsEmpty);
        Assert.AreEqual(0, mesh.TriangleCount);
    }

    [TestMethod]
    public async Task MarchingCubesSurfaceFollowsSmoothElevationWithoutTerracing()
    {
        using var world = TerrainWorld.Create(new WorldSettings
        {
            Seed = 5,
            VoxelSizeMeters = 16,
            GeologicalTimeYears = 1_000_000
        });
        var coordinate = new ChunkCoordinate(60, 12, 32);
        var chunk = await world.GenerateChunkAsync(coordinate);
        var mesh = await world.GenerateMeshAsync(coordinate);
        Assert.IsTrue(mesh.TriangleCount > 0);

        // 非实体样本保留地表附近的真实负密度梯度，而不是全部钳制到 -1。
        var hasGradient = false;
        foreach (var cell in chunk.StorageDensities.Span)
        {
            if (cell < -1.01)
            {
                hasGradient = true;
                break;
            }
        }

        Assert.IsTrue(hasGradient, "Non-solid voxels near the surface must preserve negative density magnitude.");

        var samples = chunk.CoreSize;
        var minElevation = double.MaxValue;
        for (var y = 0; y < samples; y++)
        for (var x = 0; x < samples; x++)
            minElevation = Math.Min(minElevation,
                world.Sampler.Sample((long)coordinate.X * samples + x, (long)coordinate.Y * samples + y)
                    .ElevationMeters);

        var minMeshZ = double.MaxValue;
        foreach (var vertex in mesh.Vertices.Span)
            minMeshZ = Math.Min(minMeshZ, vertex.Position.Z);
        Assert.IsTrue(minMeshZ < minElevation + 4.0,
            $"Surface should track the smooth elevation field; min vertex Z {minMeshZ:0.00} m vs elevation {minElevation:0.00} m.");
    }

    [TestMethod]
    public async Task MarchingCubesExtractsCaveCavityWithInwardNormals()
    {
        var pipeline = TestWorld.CreateVoxelPipeline(new SphericalCavityProcess());
        using var world = TerrainWorld.Create(TestWorld.FastSettings(), pipeline);
        var coordinate = new ChunkCoordinate(0, 0, 0);
        var chunk = await world.GenerateChunkAsync(coordinate);
        var mesh = await world.GenerateMeshAsync(coordinate);

        Assert.IsTrue(mesh.TriangleCount > 0, "A hollow cavity enclosed by solid rock must produce cave wall triangles.");
        var spacing = chunk.HorizontalVoxelSizeMeters;
        var centerIndex = (chunk.CoreSize - 1) * 0.5;
        var center = new WorldPosition(
            chunk.Origin.X + centerIndex * spacing,
            chunk.Origin.Y + centerIndex * spacing,
            chunk.Origin.Z + centerIndex * spacing);

        var vertices = mesh.Vertices.Span;
        var indices = mesh.Indices.Span;
        foreach (var vertex in vertices)
        {
            Assert.AreEqual(VoxelMaterials.Granite, vertex.MaterialId);
            var dx = vertex.Position.X - center.X;
            var dy = vertex.Position.Y - center.Y;
            var dz = vertex.Position.Z - center.Z;
            var radialLength = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            Assert.IsTrue(radialLength > spacing * 0.5, "Cavity vertices should surround the hollow center.");
            // 洞穴壁面法线指向空腔内部，与从空腔中心指向壁面的径向方向相反。
            var radialDot = (vertex.NormalX * dx + vertex.NormalY * dy + vertex.NormalZ * dz) / radialLength;
            Assert.IsTrue(radialDot < -0.5, $"Cave normal should face the hollow interior, got dot {radialDot}.");
        }

        for (var i = 0; i < indices.Length; i += 3)
        {
            var a = vertices[indices[i]];
            var b = vertices[indices[i + 1]];
            var c = vertices[indices[i + 2]];
            var ux = b.Position.X - a.Position.X;
            var uy = b.Position.Y - a.Position.Y;
            var uz = b.Position.Z - a.Position.Z;
            var vx = c.Position.X - a.Position.X;
            var vy = c.Position.Y - a.Position.Y;
            var vz = c.Position.Z - a.Position.Z;
            var nx = uy * vz - uz * vy;
            var ny = uz * vx - ux * vz;
            var nz = ux * vy - uy * vx;
            var dot = nx * (a.NormalX + b.NormalX + c.NormalX) +
                      ny * (a.NormalY + b.NormalY + c.NormalY) +
                      nz * (a.NormalZ + b.NormalZ + c.NormalZ);
            Assert.IsTrue(dot > 0, "Cave wall winding must agree with the inward-facing normals.");
        }
    }

    private static async Task<(ChunkCoordinate Coordinate, TerrainMesh Mesh)> FindSurfaceChunkAsync(TerrainWorld world)
    {
        var verticalCount = world.Definition.VerticalChunkCount;
        for (var z = 0; z < verticalCount; z++)
        {
            var coordinate = new ChunkCoordinate(0, 0, z);
            var mesh = await world.GenerateMeshAsync(coordinate);
            if (!mesh.IsEmpty) return (coordinate, mesh);
        }
        Assert.Fail("Expected at least one chunk with a terrain surface.");
        return default;
    }

    private static List<MeshVertex> CollectBoundary(TerrainMesh mesh, Func<MeshVertex, bool> predicate)
    {
        var result = new List<MeshVertex>();
        foreach (var vertex in mesh.Vertices.Span)
            if (predicate(vertex)) result.Add(vertex);
        return result;
    }

    private static void AssertBoundaryMatches(List<MeshVertex> first, List<MeshVertex> second)
    {
        Assert.AreEqual(first.Count, second.Count, "Both sides of the chunk boundary must emit the same vertices.");
        var matched = new bool[second.Count];
        foreach (var a in first)
        {
            var found = false;
            for (var j = 0; j < second.Count; j++)
            {
                if (matched[j]) continue;
                var b = second[j];
                if (a.MaterialId != b.MaterialId) continue;
                if (Math.Abs(a.Position.X - b.Position.X) > Tolerance ||
                    Math.Abs(a.Position.Y - b.Position.Y) > Tolerance ||
                    Math.Abs(a.Position.Z - b.Position.Z) > Tolerance) continue;
                if (Math.Abs(a.NormalX - b.NormalX) > Tolerance ||
                    Math.Abs(a.NormalY - b.NormalY) > Tolerance ||
                    Math.Abs(a.NormalZ - b.NormalZ) > Tolerance) continue;
                matched[j] = true;
                found = true;
                break;
            }
            Assert.IsTrue(found, $"No matching boundary vertex for ({a.Position.X}, {a.Position.Y}, {a.Position.Z}).");
        }
    }

    private sealed class SphericalCavityProcess : IVoxelScaleProcess
    {
        public string Id => "test.voxel.cavity";
        public int Version => 1;
        public IReadOnlyList<string> ProvidedFields { get; } = ["test.density", "test.material"];

        public void Execute(VoxelBuildContext context, CancellationToken cancellationToken)
        {
            var core = context.CoreSize;
            var storage = context.StorageSize;
            var center = (core - 1) * 0.5;
            var radius = core * 0.3;
            var radiusSquared = radius * radius;
            for (var z = 0; z < storage; z++)
            for (var y = 0; y < storage; y++)
            for (var x = 0; x < storage; x++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var dx = x - 1 - center;
                var dy = y - 1 - center;
                var dz = z - 1 - center;
                var inside = dx * dx + dy * dy + dz * dz < radiusSquared;
                var index = context.StorageIndex(x, y, z);
                context.Densities[index] = inside ? -1.0 : 1.0;
                context.MaterialIds[index] = inside ? VoxelMaterials.Air : VoxelMaterials.Granite;
            }
        }
    }

    private sealed class UniformDensityProcess(double density) : IVoxelScaleProcess
    {
        public string Id => "test.voxel.uniform";
        public int Version => 1;
        public IReadOnlyList<string> ProvidedFields { get; } = ["test.density", "test.material"];

        public void Execute(VoxelBuildContext context, CancellationToken cancellationToken)
        {
            var count = context.StorageSize * context.StorageSize * context.StorageSize;
            context.Densities[..count].Fill(density);
            context.MaterialIds[..count].Fill(VoxelMaterials.Air);
        }
    }
}
