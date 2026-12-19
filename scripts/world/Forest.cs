using Godot;

/// <summary>A small forest: scatter of tree blobs (MultiMesh) over a rectangle, also a sound occlusion area.</summary>
[Tool, GlobalClass]
public partial class Forest : OcclusionArea
{
    float _density = 1.4f;
    int _seed = 1;
    [Export] public float TreesPer100m2 { get => _density; set { _density = value; OnChanged(); } }
    [Export] public int Seed { get => _seed; set { _seed = value; OnChanged(); } }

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
        int count = Mathf.Max(1, Mathf.RoundToInt(Size.X * Size.Y / 100f * _density));
        var rng = new RandomNumberGenerator { Seed = (ulong)_seed };
        var inv = GlobalTransform.AffineInverse();
        var gt = GlobalTransform;
        var trunkMesh = new CylinderMesh { TopRadius = 0.18f, BottomRadius = 0.28f, Height = 4f, RadialSegments = 3, Rings = 0, CapTop = false, CapBottom = false };
        var crownMesh = new CylinderMesh { TopRadius = 0f, BottomRadius = 2.6f, Height = 8f, RadialSegments = 4, Rings = 0, CapTop = false, CapBottom = false };
        var trunks = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = trunkMesh, InstanceCount = count };
        var crowns = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = crownMesh, InstanceCount = count };
        for (int i = 0; i < count; i++)
        {
            float lx = rng.RandfRange(-Size.X * 0.5f, Size.X * 0.5f), lz = rng.RandfRange(-Size.Y * 0.5f, Size.Y * 0.5f);
            var w = gt * new Vector3(lx, 0, lz);
            float gy = Drape.Ground(w.X, w.Z);
            var local = inv * new Vector3(w.X, gy, w.Z);
            float s = rng.RandfRange(0.75f, 1.4f);
            var b = Basis.FromScale(new Vector3(s, s, s)).Rotated(Vector3.Up, rng.Randf() * Mathf.Tau);
            trunks.SetInstanceTransform(i, new Transform3D(b, local + new Vector3(0, 2f * s, 0)));
            crowns.SetInstanceTransform(i, new Transform3D(b, local + new Vector3(0, (4f + 4f) * s - 0.5f * s, 0)));
        }
        var tm = new MultiMeshInstance3D { Name = "Trunks", VisibilityRangeEnd = TrunkSeenM, Multimesh = trunks, MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.32f, 0.22f, 0.14f) }, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        var cm = new MultiMeshInstance3D { Name = "Crowns", Multimesh = crowns, MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.12f, 0.30f, 0.14f) }, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        _trunks = tm; _crowns = cm;
        AddChild(tm);
        AddChild(cm);
    }
}
