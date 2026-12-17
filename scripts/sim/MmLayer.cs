using Godot;

/// <summary>A MultiMesh of one mesh with per-instance colour, filled from a plain float[] each frame (fast path for thousands of blobs).</summary>
public class MmLayer
{
    public MultiMeshInstance3D Node;
    public MultiMesh Mm;
    public float[] Buf;
    public int N;
    public int Cap;
    const int Stride = 16;

    public MmLayer(Node3D parent, string name, Mesh mesh, int cap, Color? albedo = null)
    {
        Cap = Mathf.Max(cap, 1);
        Mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = mesh, InstanceCount = Cap };
        Mm.VisibleInstanceCount = 0;
        Buf = new float[Cap * Stride];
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
        if (N >= Cap) return;
        int o = N * Stride;
        float cs = Mathf.Cos(yaw), sn = Mathf.Sin(yaw);
        Buf[o + 0] = cs * sx; Buf[o + 1] = 0; Buf[o + 2] = sn * sz; Buf[o + 3] = ox;
        Buf[o + 4] = 0; Buf[o + 5] = sy; Buf[o + 6] = 0; Buf[o + 7] = oy;
        Buf[o + 8] = -sn * sx; Buf[o + 9] = 0; Buf[o + 10] = cs * sz; Buf[o + 11] = oz;
        Buf[o + 12] = c.R; Buf[o + 13] = c.G; Buf[o + 14] = c.B; Buf[o + 15] = c.A;
        N++;
    }

    public void Commit()
    {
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
