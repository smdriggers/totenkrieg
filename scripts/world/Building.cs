using Godot;

/// <summary>Greybox house / barn / church. Blocks movement at runtime. Resize in the inspector.</summary>
[Tool, GlobalClass]
public partial class Building : Node3D
{
    Vector3 _size = new(10f, 5f, 8f);
    float _roof = 3f;
    Color _wall = new(0.66f, 0.60f, 0.50f), _roofCol = new(0.45f, 0.20f, 0.14f);
    MeshInstance3D _mi;

    [Export] public Vector3 SizeM { get => _size; set { _size = value; Queue(); } }
    [Export] public float RoofHeightM { get => _roof; set { _roof = value; Queue(); } }
    [Export] public Color WallColor { get => _wall; set { _wall = value; Queue(); } }
    [Export] public Color RoofColor { get => _roofCol; set { _roofCol = value; Queue(); } }
    /// <summary>Drop the building onto the terrain when the scene loads.</summary>
    [Export] public bool SnapToGround { get; set; } = true;

    public bool Destroyed { get; private set; }

    /// <summary>Shelled flat: becomes a low heap of rubble (still in the way of movement for now).</summary>
    public void Destroy()
    {
        if (Destroyed) return;
        Destroyed = true;
        _size = new Vector3(_size.X, 0.9f, _size.Z); _roof = 0.15f;
        _wall = new Color(0.34f, 0.31f, 0.28f); _roofCol = new Color(0.27f, 0.22f, 0.19f);
        Build();
    }

    void Queue() { if (IsInsideTree()) CallDeferred(nameof(Build)); }

    public override void _EnterTree() { AddToGroup("buildings"); }

    public override void _Ready()
    {
        if (SnapToGround && Terrain.Instance != null)
            Position = new Vector3(Position.X, Terrain.Instance.HeightAt(GlobalPosition.X, GlobalPosition.Z), Position.Z);
        Build();
        if (!Engine.IsEditorHint())
            NavGrid.AddBox(GlobalPosition, new Vector2(_size.X, _size.Z) * 0.5f, GlobalTransform.Basis.GetEuler().Y);
    }

    void Build()
    {
        _mi?.QueueFree();
        float w = _size.X * 0.5f, d = _size.Z * 0.5f, h = _size.Y;
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        // walls (box without roof)
        var walls = new BoxMesh { Size = new Vector3(_size.X, h, _size.Z) };
        st.SetColor(_wall);
        // Build with explicit quads so each part can have its own colour.
        var bm = new SurfaceTool(); bm.Begin(Mesh.PrimitiveType.Triangles);
        AddBox(bm, new Vector3(-w, 0, -d), new Vector3(w, h, d), _wall);
        // gable roof: prism along X
        var r0 = new Vector3(-w - 0.4f, h, -d - 0.4f); var r1 = new Vector3(w + 0.4f, h, -d - 0.4f);
        var r2 = new Vector3(w + 0.4f, h, d + 0.4f); var r3 = new Vector3(-w - 0.4f, h, d + 0.4f);
        var ra = new Vector3(-w - 0.4f, h + _roof, 0); var rb = new Vector3(w + 0.4f, h + _roof, 0);
        AddQuad(bm, r1, rb, ra, r0, _roofCol);          // back slope
        AddQuad(bm, r3, ra, rb, r2, _roofCol);          // front slope
        AddTri(bm, r0, ra, r3, _wall); AddTri(bm, r1, r2, rb, _wall); // gables
        var mesh = bm.Commit();
        mesh.SurfaceSetMaterial(0, Drape.VertexColorMaterial());
        _mi = new MeshInstance3D { Name = "Mesh", Mesh = mesh };
        AddChild(_mi);
    }

    static void AddTri(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Color col)
    {
        var n = (b - a).Cross(c - a).Normalized();
        // Godot: clockwise from outside is front. cross points inward for CW, so use -n for normal and keep order.
        foreach (var v in new[] { a, b, c }) { st.SetColor(col); st.SetNormal(-n); st.AddVertex(v); }
    }

    static void AddQuad(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color col)
    {
        AddTri(st, a, b, c, col); AddTri(st, a, c, d, col);
    }

    static void AddBox(SurfaceTool st, Vector3 min, Vector3 max, Color col)
    {
        var p000 = new Vector3(min.X, min.Y, min.Z); var p100 = new Vector3(max.X, min.Y, min.Z);
        var p010 = new Vector3(min.X, max.Y, min.Z); var p110 = new Vector3(max.X, max.Y, min.Z);
        var p001 = new Vector3(min.X, min.Y, max.Z); var p101 = new Vector3(max.X, min.Y, max.Z);
        var p011 = new Vector3(min.X, max.Y, max.Z); var p111 = new Vector3(max.X, max.Y, max.Z);
        AddQuad(st, p001, p011, p111, p101, col); // +Z
        AddQuad(st, p100, p110, p010, p000, col); // -Z
        AddQuad(st, p101, p111, p110, p100, col); // +X
        AddQuad(st, p000, p010, p011, p001, col); // -X
    }
}
