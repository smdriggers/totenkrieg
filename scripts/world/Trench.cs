using Godot;

/// <summary>
/// A trench line. Infantry that occupy it (move order onto a trench) take its protection against melee hits.
/// Depth runs 0..1; digging in raises it over time ("the more time they have, the further they dig in").
/// </summary>
[Tool, GlobalClass]
public partial class Trench : DrapedPath
{
    float _depth = 1f, _w = 2.4f, _maxProt = 0.6f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float Depth { get => _depth; set { _depth = value; QueueBuild(); TrenchNet.Restamp(this); } }

    /// <summary>World rectangle this trench last wrote into the relief grid (cut + rampart).</summary>
    public Rect2 StampBox; public bool Stamped;
    [Export] public float WidthM { get => _w; set { _w = value; QueueBuild(); } }
    /// <summary>PLACEHOLDER: chance a zombie hit is negated at Depth 1.</summary>
    [Export] public float MaxProtection { get => _maxProt; set { _maxProt = value; } }
    /// <summary>PLACEHOLDER: soldiers per metre of trench.</summary>
    [Export] public float SoldiersPerMetre { get; set; } = 1.2f;

    /// <summary>Last known direction (unit vector) from this trench toward the zombies; ThreatKnown once any have been seen.</summary>
    public Vector2 ThreatDir; public bool ThreatKnown;

    /// <summary>XZ position of the trench's start (false) or end (true).</summary>
    public Vector2 EndXZ(bool end) { var p = PointAt(end ? LengthM : 0f); return new Vector2(p.X, p.Z); }

    public float Protection => _depth * _maxProt;
    public float LengthM => Curve != null ? Curve.GetBakedLength() : 0f;

    /// <summary>World position at distance d along the trench.</summary>
    public Vector3 PointAt(float d)
    {
        var l = Curve.SampleBaked(Mathf.Clamp(d, 0f, LengthM));
        var w = GlobalTransform * l;
        return new Vector3(w.X, Drape.Ground(w.X, w.Z), w.Z);
    }

    public Vector2 NearestPointXZ(Vector2 p, out float dist)
    {
        float best = float.MaxValue; Vector2 bp = p; float len = LengthM;
        for (float d = 0; d <= len; d += 4f)
        {
            var q = PointAt(d);
            float dd = (new Vector2(q.X, q.Z) - p).LengthSquared();
            if (dd < best) { best = dd; bp = new Vector2(q.X, q.Z); }
        }
        dist = Mathf.Sqrt(best);
        return bp;
    }

    /// <summary>Distance along the trench (m) of the point nearest to p.</summary>
    public float NearestDistanceAlong(Vector2 p)
    {
        float best = float.MaxValue, bd = 0f, len = LengthM;
        for (float d = 0; d <= len + 0.01f; d += 2f)
        {
            var q = PointAt(d);
            float dd = (new Vector2(q.X, q.Z) - p).LengthSquared();
            if (dd < best) { best = dd; bd = d; }
        }
        return bd;
    }

    protected override ArrayMesh BuildMesh()
    {
        // The cut and rampart are real (coarse, 5 m) terrain in Relief. This draws them crisply on top: a dark slot at
        // the trench lip and the spoil mound on the zombie side.
        Drape.UseSurface = true;
        try
        {
            var slot = Drape.Ribbon(this, _w, 0.12f, new Color(0.07f, 0.05f, 0.04f));
            var edge = Drape.Ribbon(this, _w + 1.4f, 0.08f, new Color(0.28f, 0.21f, 0.14f));
            var mid = PointAt(LengthM * 0.5f);
            var threat = TrenchNet.ThreatDir(this, new Vector2(mid.X, mid.Z));
            var th3 = new Vector3(threat.X, 0, threat.Y);
            float off = TrenchNet.RampartOffsetM * 0.75f, hgt = TrenchNet.RampartHeightM * _depth;
            var mound = hgt > 0.05f ? Drape.Wall(this, 2.6f, hgt, 0f, new Color(0.36f, 0.27f, 0.17f), sd => sd.Dot(th3) >= 0f ? off : -off) : null;
            if (slot == null) return mound;
            var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            if (edge != null) st.AppendFrom(edge, 0, Transform3D.Identity);
            st.AppendFrom(slot, 0, Transform3D.Identity);
            if (mound != null) st.AppendFrom(mound, 0, Transform3D.Identity);
            return st.Commit();
        }
        finally { Drape.UseSurface = false; }
    }

    public override void _EnterTree()
    {
        base._EnterTree();
        AddToGroup("trenches");
    }

    public override void _Ready()
    {
        base._Ready();
        if (!Engine.IsEditorHint()) CallDeferred(nameof(StampNow));
    }

    void StampNow() => TrenchNet.Restamp(this);

    public override void _ExitTree()
    {
        base._ExitTree();
        if (!Engine.IsEditorHint()) TrenchNet.Unstamp(this);
    }
}
