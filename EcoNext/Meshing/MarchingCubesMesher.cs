namespace EcoNext.Meshing;

/// <summary>
/// 使用 Marching Cubes 从区块有符号密度场提取无缝三角网格。
/// 处理由 halo 覆盖的 (N+1)³ 个立方体单元；顶点按格边去重，相邻区块在共享格边上生成一致的顶点位置、法线与材料，
/// 能精确表达洞穴、悬垂和相互连通的内部空腔等任意等值面拓扑。
/// </summary>
public static class MarchingCubesMesher
{
    /// <summary>Marching Cubes 网格提取算法版本；算法输出变化时递增。</summary>
    public const int Version = 1;

    // 标准 Marching Cubes 边号：每条边的两个角点（角点顺序决定插值方向）。
    private static readonly byte[] EdgeLowCorner = [0, 1, 3, 0, 4, 5, 7, 4, 0, 1, 2, 3];
    private static readonly byte[] EdgeHighCorner = [1, 2, 2, 3, 5, 6, 6, 7, 4, 5, 6, 7];

    // 每条格边的低坐标端点偏移（相对所属立方体）与轴向（0=X, 1=Y, 2=Z）。
    // 以低坐标端点为边键，相邻立方体对同一条格边得到完全相同的键与插值方向。
    private static readonly sbyte[,] EdgeOffsets =
    {
        { 0, 0, 0, 0 }, { 1, 0, 0, 1 }, { 0, 1, 0, 0 }, { 0, 0, 0, 1 },
        { 0, 0, 1, 0 }, { 1, 0, 1, 1 }, { 0, 1, 1, 0 }, { 0, 0, 1, 1 },
        { 0, 0, 0, 2 }, { 1, 0, 0, 2 }, { 1, 1, 0, 2 }, { 0, 1, 0, 2 }
    };

    private static readonly byte[,] CornerOffsets =
    {
        { 0, 0, 0 }, { 1, 0, 0 }, { 1, 1, 0 }, { 0, 1, 0 },
        { 0, 0, 1 }, { 1, 0, 1 }, { 1, 1, 1 }, { 0, 1, 1 }
    };

    /// <summary>提取区块核心及 halo 覆盖范围内的等值面网格。</summary>
    public static TerrainMesh Build(VoxelChunk chunk, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        cancellationToken.ThrowIfCancellationRequested();
        // 常量区块没有跨越等值面的立方体；纯空气/水或纯实体都返回空网格。
        if (chunk.Representation.Kind == ChunkRepresentationKind.Constant)
            return new TerrainMesh([], []);

        var samples = chunk.CoreSize;
        var spacing = chunk.HorizontalVoxelSizeMeters;
        var verticalSpacing = chunk.VerticalVoxelSizeMeters;
        var density = chunk.StorageDensities.Span;
        var material = chunk.StorageMaterialIds.Span;
        var size = samples + 2;
        var origin = chunk.Origin;

        var vertices = new List<MeshVertex>(Math.Max(16, samples * samples * 2));
        var indices = new List<int>(Math.Max(48, samples * samples * 6));
        var vertexByEdge = new Dictionary<long, int>(Math.Max(16, samples * samples * 2));
        Span<double> corners = stackalloc double[8];
        Span<ushort> cornerMaterials = stackalloc ushort[8];
        Span<int> edgeVertex = stackalloc int[12];
        Span<double> canonical = stackalloc double[8];

        static int SampleIndex(int x, int y, int z, int size) =>
            x + 1 + size * (y + 1 + size * (z + 1));

        int CreateEdgeVertex(int cubeX, int cubeY, int cubeZ, int edge,
            ReadOnlySpan<double> d, ReadOnlySpan<ushort> mats,
            ReadOnlySpan<double> densityStorage, Span<double> canon)
        {
            var ex = cubeX + EdgeOffsets[edge, 0];
            var ey = cubeY + EdgeOffsets[edge, 1];
            var ez = cubeZ + EdgeOffsets[edge, 2];
            var axis = EdgeOffsets[edge, 3];
            var key = EdgeKey(ex, ey, ez, axis);
            if (vertexByEdge.TryGetValue(key, out var existing)) return existing;

            var lowCorner = EdgeLowCorner[edge];
            var highCorner = EdgeHighCorner[edge];
            var lowDensity = d[lowCorner];
            var highDensity = d[highCorner];
            if ((lowDensity > 0) == (highDensity > 0)) return -1;
            var t = lowDensity / (lowDensity - highDensity);
            if (!double.IsFinite(t)) t = 0.5;
            t = Math.Clamp(t, 0.0, 1.0);

            // 顶点全局采样坐标（相对区块局部）。
            var px = ex + (axis == 0 ? t : 0);
            var py = ey + (axis == 1 ? t : 0);
            var pz = ez + (axis == 2 ? t : 0);

            // 规范立方体：沿边轴取边的低坐标端点，其余轴按全局区块对齐规则选择相邻单元，
            // 保证相邻立方体与相邻区块对同一条格边生成完全相同的法线。
            var canonX = axis == 0 ? ex : CanonicalPerpendicularCube(ex, samples);
            var canonY = axis == 1 ? ey : CanonicalPerpendicularCube(ey, samples);
            var canonZ = axis == 2 ? ez : CanonicalPerpendicularCube(ez, samples);
            var u = px - canonX;
            var v = py - canonY;
            var w = pz - canonZ;
            for (var i = 0; i < 8; i++)
            {
                var cx = canonX + CornerOffsets[i, 0];
                var cy = canonY + CornerOffsets[i, 1];
                var cz = canonZ + CornerOffsets[i, 2];
                canon[i] = densityStorage[SampleIndex(cx, cy, cz, size)];
            }

            // 三线性插值场的梯度指向实体内部，外法线取反方向；洞穴内壁同样指向空腔一侧。
            var oneMinusU = 1 - u;
            var oneMinusV = 1 - v;
            var oneMinusW = 1 - w;
            var gx = ((canon[1] - canon[0]) * oneMinusV * oneMinusW +
                      (canon[2] - canon[3]) * v * oneMinusW +
                      (canon[5] - canon[4]) * oneMinusV * w +
                      (canon[6] - canon[7]) * v * w) / spacing;
            var gy = ((canon[3] - canon[0]) * oneMinusU * oneMinusW +
                      (canon[2] - canon[1]) * u * oneMinusW +
                      (canon[7] - canon[4]) * oneMinusU * w +
                      (canon[6] - canon[5]) * u * w) / spacing;
            var gz = ((canon[4] - canon[0]) * oneMinusU * oneMinusV +
                      (canon[5] - canon[1]) * u * oneMinusV +
                      (canon[7] - canon[3]) * oneMinusU * v +
                      (canon[6] - canon[2]) * u * v) / verticalSpacing;
            var length = Math.Sqrt(gx * gx + gy * gy + gz * gz);
            double nx, ny, nz;
            if (length > 1e-12)
            {
                nx = -gx / length;
                ny = -gy / length;
                nz = -gz / length;
            }
            else
            {
                nx = 0;
                ny = 0;
                nz = 1;
            }

            // 材料取格边密度更高的实体端点（同一格边在所有区块中一致）。
            var materialCorner = lowDensity >= highDensity ? lowCorner : highCorner;
            var position = new WorldPosition(
                origin.X + px * spacing,
                origin.Y + py * spacing,
                origin.Z + pz * verticalSpacing);
            var index = vertices.Count;
            vertices.Add(new MeshVertex(position, nx, ny, nz, mats[materialCorner]));
            vertexByEdge.Add(key, index);
            return index;
        }

        void AddTriangle(int a, int b, int c)
        {
            if (a < 0 || b < 0 || c < 0 || a == b || b == c || a == c) return;
            var pa = vertices[a].Position;
            var pb = vertices[b].Position;
            var pc = vertices[c].Position;
            var ux = pb.X - pa.X;
            var uy = pb.Y - pa.Y;
            var uz = pb.Z - pa.Z;
            var vx = pc.X - pa.X;
            var vy = pc.Y - pa.Y;
            var vz = pc.Z - pa.Z;
            var cx = uy * vz - uz * vy;
            var cy = uz * vx - ux * vz;
            var cz = ux * vy - uy * vx;
            if (cx * cx + cy * cy + cz * cz < 1e-24) return;
            var na = vertices[a];
            var nb = vertices[b];
            var nc = vertices[c];
            var dot = cx * (na.NormalX + nb.NormalX + nc.NormalX) +
                      cy * (na.NormalY + nb.NormalY + nc.NormalY) +
                      cz * (na.NormalZ + nb.NormalZ + nc.NormalZ);
            if (dot < 0) (b, c) = (c, b);
            indices.Add(a);
            indices.Add(b);
            indices.Add(c);
        }

        // 立方体索引范围 -1..N-1，全部角点都位于含 1 层 halo 的存储中。
        for (var z = -1; z < samples; z++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var y = -1; y < samples; y++)
            for (var x = -1; x < samples; x++)
            {
                var cubeIndex = 0;
                for (var i = 0; i < 8; i++)
                {
                    var sx = x + CornerOffsets[i, 0];
                    var sy = y + CornerOffsets[i, 1];
                    var sz = z + CornerOffsets[i, 2];
                    var sampleIndex = SampleIndex(sx, sy, sz, size);
                    var value = density[sampleIndex];
                    corners[i] = value;
                    cornerMaterials[i] = material[sampleIndex];
                    if (value > 0) cubeIndex |= 1 << i;
                }

                if (cubeIndex is 0 or 255) continue;
                var edgeMask = MarchingCubesTables.EdgeTable[cubeIndex];
                if (edgeMask == 0) continue;

                for (var i = 0; i < 12; i++)
                {
                    if ((edgeMask & (1 << i)) == 0)
                    {
                        edgeVertex[i] = -1;
                        continue;
                    }

                    edgeVertex[i] = CreateEdgeVertex(x, y, z, i, corners, cornerMaterials,
                        density, canonical);
                }

                var triBase = cubeIndex * 16;
                for (var i = 0; i < 16; i += 3)
                {
                    var e0 = MarchingCubesTables.TriTable[triBase + i];
                    if (e0 < 0) break;
                    var e1 = MarchingCubesTables.TriTable[triBase + i + 1];
                    var e2 = MarchingCubesTables.TriTable[triBase + i + 2];
                    AddTriangle(edgeVertex[e0], edgeVertex[e1], edgeVertex[e2]);
                }
            }
        }

        return new TerrainMesh(vertices.ToArray(), indices.ToArray());
    }

    private static int CanonicalPerpendicularCube(int sampleCoordinate, int samples) =>
        sampleCoordinate < 0 ? sampleCoordinate
        : sampleCoordinate % samples == 0 ? sampleCoordinate - 1
        : sampleCoordinate;

    private static long EdgeKey(int x, int y, int z, int axis) =>
        ((long)(x + 1) & 0xfff) | (((long)(y + 1) & 0xfff) << 12) |
        (((long)(z + 1) & 0xfff) << 24) | ((long)axis << 36);
}
