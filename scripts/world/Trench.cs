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
        // The trench and its rampart are real terrain now (Relief); this is just the dark floor of the cut.
        return Drape.Ribbon(this, _w * 0.55f, 0.05f, new Color(0.10f, 0.08f, 0.06f));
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
