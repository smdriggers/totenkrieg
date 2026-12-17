using Godot;

/// <summary>A field: a coloured, ground-hugging rectangle with furrow stripes. Move/rotate/scale in the editor.</summary>
[Tool, GlobalClass]
public partial class FieldPatch : Node3D
{
    Vector2 _size = new(150, 100);
    Color _col = new(0.52f, 0.60f, 0.25f);
    MeshInstance3D _mi;
    bool _pending;

    [Export] public Vector2 SizeM { get => _size; set { _size = value; Queue(); } }
    [Export] public Color CropColor { get => _col; set { _col = value; Queue(); } }

    void Queue()
    {
        if (!IsInsideTree() || _pending) return;
        _pending = true;
        CallDeferred(nameof(Build));
    }

    public override void _EnterTree()
    {
        Terrain.Rebuilt += Queue;
        SetNotifyTransform(true);
    }

    public override void _ExitTree() { Terrain.Rebuilt -= Queue; }

    public override void _Notification(int what)
    {
        if (what == NotificationTransformChanged && Engine.IsEditorHint()) Queue();
    }

    public override void _Ready() => Queue();

    void Build()
    {
        _pending = false;
        _mi?.QueueFree();
        const float step = 12f;
        int nx = Mathf.Max(1, Mathf.CeilToInt(_size.X / step)), nz = Mathf.Max(1, Mathf.CeilToInt(_size.Y / step));
        var gt = GlobalTransform; var inv = gt.AffineInverse();
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        Vector3 P(int i, int j)
        {
            float lx = -_size.X * 0.5f + _size.X * i / nx, lz = -_size.Y * 0.5f + _size.Y * j / nz;
            var w = gt * new Vector3(lx, 0, lz);
            return inv * new Vector3(w.X, Drape.Ground(w.X, w.Z) + 0.10f, w.Z);
        }
        for (int j = 0; j < nz; j++)
            for (int i = 0; i < nx; i++)
            {
                var c = (i % 2 == 0) ? _col : _col.Darkened(0.07f);
                var a = P(i, j); var b = P(i + 1, j); var cc = P(i, j + 1); var d = P(i + 1, j + 1);
                foreach (var v in new[] { a, cc, b, b, cc, d }) { st.SetColor(c); st.SetNormal(Vector3.Up); st.AddVertex(v); }
            }
        var mesh = st.Commit();
        mesh.SurfaceSetMaterial(0, Drape.VertexColorMaterial());
        _mi = new MeshInstance3D { Name = "Mesh", Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(_mi);
    }
}
