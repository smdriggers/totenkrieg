using Godot;

/// <summary>A MultiMesh of one mesh with per-instance colour, filled from a plain float[] each frame (fast path for thousands of blobs).</summary>
public class MmLayer
{
    public MultiMeshInstance3D Node;
    public MultiMesh Mm;
    public float[] Buf;
    public int N;
    public int Cap;
    const int Stride = 16, MinAlloc = 256;
    int _alloc;

    public MmLayer(Node3D parent, string name, Mesh mesh, int cap, Color? albedo = null)
    {
        Cap = Mathf.Max(cap, 1);
        // the GPU buffer is only as big as needed (it is re-sent in full every frame): it grows by doubling up to Cap, shrinks when mostly empty
        _alloc = Mathf.Min(Cap, MinAlloc);
        Mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = mesh, InstanceCount = _alloc };
        Mm.VisibleInstanceCount = 0;
        Buf = new float[_alloc * Stride];
        Node = new MultiMeshInstance3D
        {
            Name = name,
            TopLevel = true,
            Multimesh = Mm,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            CustomAabb = new Aabb(new Vector3(-6000, -300, -6000), new Vector3(12000, 3000, 12000)),
            MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, AlbedoColor = albedo ?? Colors.White, Roughness = 0.9f },
        };
        parent.AddChild(Node);
    }

    public void Begin() { N = 0; }

    public void Add(float ox, float oy, float oz, float sx, float sy, float sz, float yaw, Color c)
    {
        if (N >= _alloc)
        {
            if (N >= Cap) return;
            _alloc = Mathf.Min(Cap, _alloc * 2);
            System.Array.Resize(ref Buf, _alloc * Stride);
        }
        int o = N * Stride;
        float cs = 1f, sn = 0f;
        if (yaw != 0f) { cs = Mathf.Cos(yaw); sn = Mathf.Sin(yaw); }
        Buf[o + 0] = cs * sx; Buf[o + 1] = 0; Buf[o + 2] = sn * sz; Buf[o + 3] = ox;
        Buf[o + 4] = 0; Buf[o + 5] = sy; Buf[o + 6] = 0; Buf[o + 7] = oy;
        Buf[o + 8] = -sn * sx; Buf[o + 9] = 0; Buf[o + 10] = cs * sz; Buf[o + 11] = oz;
        Buf[o + 12] = c.R; Buf[o + 13] = c.G; Buf[o + 14] = c.B; Buf[o + 15] = c.A;
        N++;
    }

    public const int FloatsPerInstance = Stride;

    /// <summary>Append one plain unrotated unit-scale instance (overflow from a full detailed layer, drawn as far-size).</summary>
    public void AddRaw(float ox, float oy, float oz, Color c) => Add(ox, oy, oz, 1f, 1f, 1f, 0f, c);

    /// <summary>Write one instance into any buffer (thread-safe: touches only buf).</summary>
    public static void Put(float[] buf, int n, float ox, float oy, float oz, float sx, float sy, float sz, Color c)
    {
        int o = n * Stride;
        buf[o + 0] = sx; buf[o + 1] = 0; buf[o + 2] = 0; buf[o + 3] = ox;
        buf[o + 4] = 0; buf[o + 5] = sy; buf[o + 6] = 0; buf[o + 7] = oy;
        buf[o + 8] = 0; buf[o + 9] = 0; buf[o + 10] = sz; buf[o + 11] = oz;
        buf[o + 12] = c.R; buf[o + 13] = c.G; buf[o + 14] = c.B; buf[o + 15] = c.A;
    }

    /// <summary>Like Put, for an upright mesh laid flat on the ground with its top toward (dx,dz), a unit vector: len scales
    /// its height, thick its width.</summary>
    public static void PutLying(float[] buf, int n, float ox, float oy, float oz, float dx, float dz, float len, float thick, Color c)
    {
        int o = n * Stride;
        buf[o + 0] = dz * thick; buf[o + 1] = dx * len; buf[o + 2] = 0; buf[o + 3] = ox;
        buf[o + 4] = 0; buf[o + 5] = 0; buf[o + 6] = -thick; buf[o + 7] = oy;
        buf[o + 8] = -dx * thick; buf[o + 9] = dz * len; buf[o + 10] = 0; buf[o + 11] = oz;
        buf[o + 12] = c.R; buf[o + 13] = c.G; buf[o + 14] = c.B; buf[o + 15] = c.A;
    }

    /// <summary>Append count instances already laid out in src (as written by Put). Returns how many fitted.</summary>
    public int AddBlock(float[] src, int count)
    {
        count = Mathf.Min(count, Cap - N);
        if (count <= 0) return 0;
        if (N + count > _alloc)
        {
            _alloc = Mathf.Min(Cap, Mathf.Max(_alloc * 2, N + count));
            System.Array.Resize(ref Buf, _alloc * Stride);
        }
        System.Buffer.BlockCopy(src, 0, Buf, N * Stride * sizeof(float), count * Stride * sizeof(float));
        N += count;
        return count;
    }

    public void Commit()
    {
        if (_alloc > MinAlloc && N * 4 < _alloc)
        {
            _alloc = Mathf.Max(MinAlloc, Mathf.Min(Cap, N * 2));
            System.Array.Resize(ref Buf, _alloc * Stride);
        }
        if (Mm.InstanceCount != _alloc) Mm.InstanceCount = _alloc;
        RenderingServer.MultimeshSetBuffer(Mm.GetRid(), Buf);
        Mm.VisibleInstanceCount = N;
    }
}

public static class MeshUtil
{
    /// <summary>Merge primitive meshes into one ArrayMesh (single surface).</summary>
    public static ArrayMesh Merge(params (Mesh m, Transform3D t)[] parts)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        foreach (var (m, t) in parts) st.AppendFrom(m, 0, t);
        return st.Commit();
    }
}
