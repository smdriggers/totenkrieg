using Godot;

/// <summary>A small forest: scatter of tree blobs (MultiMesh) over a rectangle, also a sound occlusion area.</summary>
[Tool, GlobalClass]
public partial class Forest : OcclusionArea
{
    float _density = 1.4f;
    int _seed = 1;
    [Export] public float TreesPer100m2 { get => _density; set { _density = value; OnChanged(); } }
    [Export] public int Seed { get => _seed; set { _seed = value; OnChanged(); } }

    /// <summary>Small trees planted in rows: hides and hinders much less than a wood.</summary>
    [Export] public bool Orchard { get; set; }
    public const float RowM = 11f;
    /// <summary>A ragged outline instead of the whole rectangle, with a dark floor to match.</summary>
    [Export] public bool Ragged { get; set; }
    MeshInstance3D _floor;

    MultiMeshInstance3D _trunks, _crowns;
    const float TrunkSeenM = 700f;     // further off than this the crowns hide the trunks anyway

    public override void _EnterTree()
    {
        base._EnterTree();
        Terrain.Rebuilt += OnTerrain;
    }

    public override void _ExitTree()
    {
        Terrain.Rebuilt -= OnTerrain;
        base._ExitTree();
    }

    void OnTerrain() => OnChanged();

    /// <summary>Does the circle (x,z,r) overlap this forest's rectangle?</summary>
    public bool Overlaps(float x, float z, float r)
    {
        var l = GlobalTransform.AffineInverse() * new Vector3(x, 0, z);
        return Mathf.Abs(l.X) <= Size.X * 0.5f + r && Mathf.Abs(l.Z) <= Size.Y * 0.5f + r;
    }

    /// <summary>Fell every tree within r of (x,z). Returns how many went.</summary>
    public int Fell(float x, float z, float r)
    {
        if (_trunks == null || _crowns == null) return 0;
        var gt = GlobalTransform; int n = 0;
        var tm = _trunks.Multimesh; var cm = _crowns.Multimesh;
        for (int i = 0; i < tm.InstanceCount; i++)
        {
            var t = tm.GetInstanceTransform(i);
            if (t.Basis.Scale.X < 0.01f) continue;
            var w = gt * t.Origin;
            float dx = w.X - x, dz = w.Z - z;
            if (dx * dx + dz * dz > r * r) continue;
            var dead = new Transform3D(Basis.FromScale(Vector3.One * 0.001f), t.Origin);
            tm.SetInstanceTransform(i, dead);
            cm.SetInstanceTransform(i, new Transform3D(Basis.FromScale(Vector3.One * 0.001f), cm.GetInstanceTransform(i).Origin));
            n++;
        }
        return n;
    }

    protected override void RebuildContent()
    {
        _trunks?.QueueFree();
        _crowns?.QueueFree();
        int cols = Mathf.Max(1, (int)(Size.X / RowM)), rows = Mathf.Max(1, (int)(Size.Y / RowM));
        int count = Orchard ? cols * rows : Mathf.Max(1, Mathf.RoundToInt(Size.X * Size.Y / 100f * _density * (Ragged ? 0.52f : 1f)));
        var rng = new RandomNumberGenerator { Seed = (ulong)_seed };
        var inv = GlobalTransform.AffineInverse();
        var gt = GlobalTransform;
        var trunkMesh = new CylinderMesh { TopRadius = 0.18f, BottomRadius = 0.28f, Height = 4f, RadialSegments = 3, Rings = 0, CapTop = false, CapBottom = false };
        var crownMesh = new CylinderMesh { TopRadius = 0f, BottomRadius = 2.6f, Height = 8f, RadialSegments = 4, Rings = 0, CapTop = false, CapBottom = false };
        // fruit trees are low and round, and lighter than the dark pointed trees of a wood
        Mesh crown = Orchard ? new SphereMesh { Radius = 3f, Height = 5f, RadialSegments = 6, Rings = 2 } : crownMesh;
        var trunks = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = trunkMesh, InstanceCount = count };
        var crowns = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = crown, InstanceCount = count };
        for (int i = 0; i < count; i++)
        {
            float lx = rng.RandfRange(-Size.X * 0.5f, Size.X * 0.5f), lz = rng.RandfRange(-Size.Y * 0.5f, Size.Y * 0.5f);
            for (int go = 0; Ragged && go < 30 && !Woods.Inside(lx, lz, Size, _seed); go++)
            { lx = rng.RandfRange(-Size.X * 0.5f, Size.X * 0.5f); lz = rng.RandfRange(-Size.Y * 0.5f, Size.Y * 0.5f); }
            if (Orchard) { lx = -Size.X * 0.5f + (i % cols + 0.5f) * (Size.X / cols); lz = -Size.Y * 0.5f + (i / cols + 0.5f) * (Size.Y / rows); }
            var w = gt * new Vector3(lx, 0, lz);
            float gy = Drape.Ground(w.X, w.Z);
            var local = inv * new Vector3(w.X, gy, w.Z);
            bool open = Ragged && Woods.Cleared(w.X, w.Z);       // a road or a village runs through here
            float s = Orchard ? rng.RandfRange(0.7f, 0.8f) : rng.RandfRange(0.75f, 1.4f);
            if (open) s = 0.001f;
            var b = Basis.FromScale(new Vector3(s, s, s)).Rotated(Vector3.Up, rng.Randf() * Mathf.Tau);
            trunks.SetInstanceTransform(i, new Transform3D(b, local + new Vector3(0, 2f * s, 0)));
            crowns.SetInstanceTransform(i, new Transform3D(b, local + new Vector3(0, (Orchard ? 5f : 7.5f) * s, 0)));
        }
        var tm = new MultiMeshInstance3D { Name = "Trunks", VisibilityRangeEnd = TrunkSeenM, Multimesh = trunks, MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.32f, 0.22f, 0.14f) }, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        var cm = new MultiMeshInstance3D { Name = "Crowns", Multimesh = crowns, MaterialOverride = new StandardMaterial3D { AlbedoColor = Orchard ? new Color(0.56f, 0.70f, 0.22f) : new Color(0.10f, 0.26f, 0.13f) }, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        _trunks = tm; _crowns = cm;
        AddChild(tm);
        AddChild(cm);
        _floor?.QueueFree();
        _floor = null;
        if (Ragged) AddChild(_floor = Floor());
    }

    MeshInstance3D Floor()
    {
        const int around = 40;
        int rings = Mathf.Max(2, Mathf.CeilToInt(Mathf.Max(Size.X, Size.Y) * 0.5f / 20f));
        var gt = GlobalTransform; var inv = gt.AffineInverse();
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        st.SetColor(new Color(0.13f, 0.24f, 0.12f));
        st.SetNormal(Vector3.Up);
        Vector3 P(int i, int ring)
        {
            float a = Mathf.Tau * i / around, r = Woods.Edge(a, _seed) * ring / rings;
            var w = gt * new Vector3(Mathf.Cos(a) * r * Size.X * 0.5f, 0f, Mathf.Sin(a) * r * Size.Y * 0.5f);
            return inv * new Vector3(w.X, Drape.Ground(w.X, w.Z) + 0.12f, w.Z);
        }
        for (int j = 0; j < rings; j++)
            for (int i = 0; i < around; i++)
            {
                var a = P(i, j); var b = P(i + 1, j); var c = P(i, j + 1); var d = P(i + 1, j + 1);
                foreach (var v in new[] { a, c, b, c, d, b }) st.AddVertex(v);
            }
        var mesh = st.Commit();
        mesh.SurfaceSetMaterial(0, Wear.GroundMaterial());
        return new MeshInstance3D { Name = "Floor", Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    }
}
