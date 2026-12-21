namespace EcoNext.Meshing;

/// <summary>
/// 使用 Surface Nets 从区块有符号密度场提取无缝三角网格。
/// 每个跨越等值面的网格单元生成一个顶点，网格单元由 8 个相邻采样构成；
/// 相邻区块共享 halo 采样，因此边界处生成的顶点位置、法线与材料一致。
/// </summary>
public static class SurfaceNetsMesher
{
    /// <summary>提取区块核心及 halo 覆盖范围内的等值面网格。</summary>
    public static TerrainMesh Build(VoxelChunk chunk, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        cancellationToken.ThrowIfCancellationRequested();
        // 常量区块没有跨越等值面的单元；纯空气/水或纯实体都返回空网格。
        if (chunk.Representation.Kind == ChunkRepresentationKind.Constant)
            return new TerrainMesh([], []);

        var samples = chunk.CoreSize;
        var spacing = chunk.HorizontalVoxelSizeMeters;
        var verticalSpacing = chunk.VerticalVoxelSizeMeters;
        var density = chunk.StorageDensities.Span;
        var material = chunk.StorageMaterialIds.Span;
        var size = samples + 2;
        var origin = chunk.Origin;

        var vertices = new List<MeshVertex>(Math.Max(16, samples * samples / 2));
        var indices = new List<int>(Math.Max(48, samples * samples * 3));
        var vertexByCell = new Dictionary<long, int>(Math.Max(16, samples * samples / 2));

        static int SampleIndex(int x, int y, int z, int size) =>
            x + 1 + size * (y + 1 + size * (z + 1));

        int GetOrCreateVertex(int cellX, int cellY, int cellZ, ReadOnlySpan<double> density,
            ReadOnlySpan<ushort> material)
        {
            var key = CellKey(cellX, cellY, cellZ);
            if (vertexByCell.TryGetValue(key, out var existing)) return existing;

            var i000 = SampleIndex(cellX, cellY, cellZ, size);
            var i100 = SampleIndex(cellX + 1, cellY, cellZ, size);
            var i010 = SampleIndex(cellX, cellY + 1, cellZ, size);
            var i110 = SampleIndex(cellX + 1, cellY + 1, cellZ, size);
            var i001 = SampleIndex(cellX, cellY, cellZ + 1, size);
            var i101 = SampleIndex(cellX + 1, cellY, cellZ + 1, size);
            var i011 = SampleIndex(cellX, cellY + 1, cellZ + 1, size);
            var i111 = SampleIndex(cellX + 1, cellY + 1, cellZ + 1, size);
            var d000 = density[i000];
            var d100 = density[i100];
            var d010 = density[i010];
            var d110 = density[i110];
            var d001 = density[i001];
            var d101 = density[i101];
            var d011 = density[i011];
            var d111 = density[i111];
            var solidCount = (d000 > 0 ? 1 : 0) + (d100 > 0 ? 1 : 0) + (d010 > 0 ? 1 : 0) +
                             (d110 > 0 ? 1 : 0) + (d001 > 0 ? 1 : 0) + (d101 > 0 ? 1 : 0) +
                             (d011 > 0 ? 1 : 0) + (d111 > 0 ? 1 : 0);
            if (solidCount is 0 or 8) return -1;

            var crossingCount = 0;
            var px = 0.0;
            var py = 0.0;
            var pz = 0.0;
            AddCrossing(d000, d100, 0, 0, 0, 1, 0, 0, ref crossingCount, ref px, ref py, ref pz);
            AddCrossing(d010, d110, 0, 1, 0, 1, 1, 0, ref crossingCount, ref px, ref py, ref pz);
            AddCrossing(d001, d101, 0, 0, 1, 1, 0, 1, ref crossingCount, ref px, ref py, ref pz);
            AddCrossing(d011, d111, 0, 1, 1, 1, 1, 1, ref crossingCount, ref px, ref py, ref pz);
            AddCrossing(d000, d010, 0, 0, 0, 0, 1, 0, ref crossingCount, ref px, ref py, ref pz);
            AddCrossing(d100, d110, 1, 0, 0, 1, 1, 0, ref crossingCount, ref px, ref py, ref pz);
            AddCrossing(d001, d011, 0, 0, 1, 0, 1, 1, ref crossingCount, ref px, ref py, ref pz);
            AddCrossing(d101, d111, 1, 0, 1, 1, 1, 1, ref crossingCount, ref px, ref py, ref pz);
            AddCrossing(d000, d001, 0, 0, 0, 0, 0, 1, ref crossingCount, ref px, ref py, ref pz);
            AddCrossing(d100, d101, 1, 0, 0, 1, 0, 1, ref crossingCount, ref px, ref py, ref pz);
            AddCrossing(d010, d011, 0, 1, 0, 0, 1, 1, ref crossingCount, ref px, ref py, ref pz);
            AddCrossing(d110, d111, 1, 1, 0, 1, 1, 1, ref crossingCount, ref px, ref py, ref pz);
            if (crossingCount == 0) return -1;

            px /= crossingCount;
            py /= crossingCount;
            pz /= crossingCount;

            // 梯度指向实体内部，外法线取其反方向；用单元两侧面平均密度差保持稳定。
            var gx = ((d100 + d110 + d101 + d111) - (d000 + d010 + d001 + d011)) * 0.25 / spacing;
            var gy = ((d010 + d110 + d011 + d111) - (d000 + d100 + d001 + d101)) * 0.25 / spacing;
            var gz = ((d001 + d101 + d011 + d111) - (d000 + d100 + d010 + d110)) * 0.25 / verticalSpacing;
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

            var maxDensity = d000;
            var maxIndex = i000;
            if (d100 > maxDensity) { maxDensity = d100; maxIndex = i100; }
            if (d010 > maxDensity) { maxDensity = d010; maxIndex = i010; }
            if (d110 > maxDensity) { maxDensity = d110; maxIndex = i110; }
            if (d001 > maxDensity) { maxDensity = d001; maxIndex = i001; }
            if (d101 > maxDensity) { maxDensity = d101; maxIndex = i101; }
            if (d011 > maxDensity) { maxDensity = d011; maxIndex = i011; }
            if (d111 > maxDensity) { maxDensity = d111; maxIndex = i111; }

            var position = new WorldPosition(
                origin.X + (cellX + px) * spacing,
                origin.Y + (cellY + py) * spacing,
                origin.Z + (cellZ + pz) * verticalSpacing);
            var index = vertices.Count;
            vertices.Add(new MeshVertex(position, nx, ny, nz, material[maxIndex]));
            vertexByCell.Add(key, index);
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

        void AddQuad(int a, int b, int c, int d)
        {
            AddTriangle(a, b, c);
            AddTriangle(a, c, d);
        }

        // X 方向边：周围四个单元的 y/z 下界必须在 [-1, N-1] 内。
        for (var z = 0; z < samples; z++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var y = 0; y < samples; y++)
            for (var x = -1; x < samples; x++)
            {
                var d0 = density[SampleIndex(x, y, z, size)];
                var d1 = density[SampleIndex(x + 1, y, z, size)];
                if ((d0 > 0) == (d1 > 0)) continue;
                var v0 = GetOrCreateVertex(x, y - 1, z - 1, density, material);
                var v1 = GetOrCreateVertex(x, y, z - 1, density, material);
                var v2 = GetOrCreateVertex(x, y, z, density, material);
                var v3 = GetOrCreateVertex(x, y - 1, z, density, material);
                AddQuad(v0, v1, v2, v3);
            }
        }

        // Y 方向边。
        for (var z = 0; z < samples; z++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var x = 0; x < samples; x++)
            for (var y = -1; y < samples; y++)
            {
                var d0 = density[SampleIndex(x, y, z, size)];
                var d1 = density[SampleIndex(x, y + 1, z, size)];
                if ((d0 > 0) == (d1 > 0)) continue;
                var v0 = GetOrCreateVertex(x - 1, y, z - 1, density, material);
                var v1 = GetOrCreateVertex(x, y, z - 1, density, material);
                var v2 = GetOrCreateVertex(x, y, z, density, material);
                var v3 = GetOrCreateVertex(x - 1, y, z, density, material);
                AddQuad(v0, v1, v2, v3);
            }
        }

        // Z 方向边。
        for (var y = 0; y < samples; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var x = 0; x < samples; x++)
            for (var z = -1; z < samples; z++)
            {
                var d0 = density[SampleIndex(x, y, z, size)];
                var d1 = density[SampleIndex(x, y, z + 1, size)];
                if ((d0 > 0) == (d1 > 0)) continue;
                var v0 = GetOrCreateVertex(x - 1, y - 1, z, density, material);
                var v1 = GetOrCreateVertex(x, y - 1, z, density, material);
                var v2 = GetOrCreateVertex(x, y, z, density, material);
                var v3 = GetOrCreateVertex(x - 1, y, z, density, material);
                AddQuad(v0, v1, v2, v3);
            }
        }

        return new TerrainMesh(vertices.ToArray(), indices.ToArray());
    }

    private static void AddCrossing(double d0, double d1, int x0, int y0, int z0, int x1, int y1, int z1,
        ref int count, ref double px, ref double py, ref double pz)
    {
        if ((d0 > 0) == (d1 > 0)) return;
        var t = d0 / (d0 - d1);
        px += x0 + (x1 - x0) * t;
        py += y0 + (y1 - y0) * t;
        pz += z0 + (z1 - z0) * t;
        count++;
    }

    private static long CellKey(int x, int y, int z) =>
        ((long)(x + 1) & 0xfff) | (((long)(y + 1) & 0xfff) << 12) | (((long)(z + 1) & 0xfff) << 24);
}
