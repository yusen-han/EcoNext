namespace EcoNext.Meshing;

/// <summary>等值面网格中的一个顶点；法线由密度场梯度给出并指向实体外侧。</summary>
/// <param name="Position">顶点世界坐标（米）。</param>
/// <param name="NormalX">单位法线 X 分量。</param>
/// <param name="NormalY">单位法线 Y 分量。</param>
/// <param name="NormalZ">单位法线 Z 分量。</param>
/// <param name="MaterialId">顶点所在实体表面的材料 ID。</param>
public readonly record struct MeshVertex(
    WorldPosition Position, double NormalX, double NormalY, double NormalZ, ushort MaterialId);

/// <summary>由区块密度场提取的三角网格；索引按每三个一组构成逆时针三角形。</summary>
public sealed class TerrainMesh
{
    internal TerrainMesh(MeshVertex[] vertices, int[] indices)
    {
        Vertices = vertices;
        Indices = indices;
    }

    /// <summary>获取顶点数组。</summary>
    public ReadOnlyMemory<MeshVertex> Vertices { get; }
    /// <summary>获取三角形索引数组。</summary>
    public ReadOnlyMemory<int> Indices { get; }
    /// <summary>获取顶点数。</summary>
    public int VertexCount => Vertices.Length;
    /// <summary>获取三角形数。</summary>
    public int TriangleCount => Indices.Length / 3;
    /// <summary>获取网格是否为空。</summary>
    public bool IsEmpty => Vertices.IsEmpty;
}
