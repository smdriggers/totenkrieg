using System.Collections.Generic;
using System.Linq;
using Godot;

public enum OrderKind { Idle, Move, FireAt, Hold, Occupy }

/// <summary>
/// A selectable group of individual soldiers (rifle squad, MG team, one gun and its crew).
/// Place these in the level scene and edit SoldierCount / formation / Stats in the inspector.
/// Each soldier is a real individual in the SoldierPool; rendering drops from detailed blobs to boxes with distance.
/// </summary>
[Tool, GlobalClass]
public partial class Unit : Node3D
{
    int _count = 10, _ranks = 2;
    float _spacing = 1.5f;
    UnitStats _stats;

    [Export] public UnitStats Stats { get => _stats; set { _stats = value; Queue(); } }
    [Export] public string UnitName { get; set; } = "Unit";
    [Export] public int SoldierCount { get => _count; set { _count = Mathf.Max(1, value); Queue(); } }
    [Export] public int Ranks { get => _ranks; set { _ranks = Mathf.Max(1, value); Queue(); } }
    [Export] public float SpacingM { get => _spacing; set { _spacing = value; Queue(); } }
    /// <summary>Camera distance (m) below which soldiers are drawn as detailed blobs (body, head, rifle).</summary>
    [Export] public float DetailLodM { get; set; } = 70f;
    /// <summary>Below this: plain capsules. Beyond: boxes scaled up so they stay visible.</summary>
    [Export] public float CapsuleLodM { get; set; } = 450f;

    // ---- runtime state
    public bool Active;                 // in a running battle
    public Vector2 Anchor;
    public float Heading;               // forward = (sin h, cos h) in (x, z)
    public OrderKind Order = OrderKind.Idle;
    public Vector2 OrderPos;
    public Trench OccupyTrench;
    public bool InTrench, Digging;
    public bool Selected;
    public int[] Ids = System.Array.Empty<int>();
    public int AliveSoldiers;
    protected Vector2[] Offsets = System.Array.Empty<Vector2>();
    Vector2[] _trenchSlots;
    float _digAcc;                      // dig progress not yet applied to the trench depth
    float _side;                        // +1/-1: which side of the trench line the rear ranks stand on (away from the zombies)
    float _threatT;

    // ---- visuals
    MmLayer _l0, _l1, _l2;
    Label3D _label;
    MeshInstance3D _ring;
    protected Node3D WeaponRoot;
    bool _layersDirty = true;
    bool _queued;

    // ---- fire state
    protected readonly List<int> Targets = new();
    float _targetCool;
    float _shotAccum;
    SoundSource _snd;
    double _lastShot = -999;
    int _sndCount;

    void Queue()
    {
        if (!IsInsideTree() || _queued) return;
        _queued = true;
        CallDeferred(nameof(Refresh));
    }

    void Refresh()
    {
        _queued = false;
        Offsets = BuildOffsets();
        _layersDirty = true;
    }

    public float FrontageM => Mathf.Max(8f, Mathf.Ceil(_count / (float)EffRanks) * _spacing);

    /// <summary>Ranks in use. A drag-formation order overrides the exported Ranks so the unit fills the dragged width.</summary>
    public int FormationRanks;
    int EffRanks => FormationRanks > 0 ? FormationRanks : _ranks;
    public float NaturalWidthM => Mathf.Max(5f, _count * _spacing / Mathf.Max(1, _ranks) * 1f);

    protected virtual Vector2[] BuildOffsets()
    {
        int n = _count, perRank = Mathf.CeilToInt(n / (float)EffRanks);
        var o = new Vector2[n];
        for (int k = 0; k < n; k++)
        {
            int r = k / perRank, f = k % perRank;
            o[k] = new Vector2((f - (perRank - 1) * 0.5f) * _spacing, -r * _spacing * 1.2f);
        }
        return o;
    }

    protected virtual void BuildWeapon() { }

    public virtual float ProtectionFor(int soldierIdx)
    {
        if (Order == OrderKind.Occupy && InTrench && OccupyTrench != null && IsInstanceValid(OccupyTrench)) return OccupyTrench.Protection;
        return 0f;
    }

    // ================================================================ lifecycle

    public override void _Ready()
    {
        _stats ??= new UnitStats();
        Offsets = BuildOffsets();
        BuildVisuals();
        Heading = GlobalTransform.Basis.GetEuler().Y + Mathf.Pi;
        Anchor = new Vector2(GlobalPosition.X, GlobalPosition.Z);
    }

    public override void _EnterTree() { AddToGroup("units"); }

    void BuildVisuals()
    {
        var body = new CapsuleMesh { Radius = 0.22f, Height = 1.5f, RadialSegments = 6, Rings = 2 };
        var head = new SphereMesh { Radius = 0.13f, Height = 0.26f, RadialSegments = 6, Rings = 3 };
        var rifle = new BoxMesh { Size = new Vector3(0.06f, 0.06f, 0.95f) };
        var detail = MeshUtil.Merge(
            (body, new Transform3D(Basis.Identity, new Vector3(0, 0.78f, 0))),
            (head, new Transform3D(Basis.Identity, new Vector3(0, 1.66f, 0))),
            (rifle, new Transform3D(Basis.Identity, new Vector3(0.24f, 1.05f, 0.25f))));
        var cap = new CapsuleMesh { Radius = 0.25f, Height = 1.75f, RadialSegments = 6, Rings = 2 };
        var box = new BoxMesh { Size = new Vector3(0.5f, 1.75f, 0.5f) };
        int cap0 = Mathf.Max(_count, 1);
        _l0 = new MmLayer(this, "LodDetail", detail, cap0);
        _l1 = new MmLayer(this, "LodCapsule", cap, cap0);
        _l2 = new MmLayer(this, "LodBox", box, cap0);
        _label = new Label3D
        {
            Name = "Marker", Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, FixedSize = true, NoDepthTest = true,
            PixelSize = 0.0011f, FontSize = 26, OutlineSize = 8, Position = new Vector3(0, 8f, 0), Text = UnitName,
            Modulate = new Color(0.9f, 0.95f, 0.8f), Visible = !Engine.IsEditorHint()
        };
        AddChild(_label);
        float rr = Mathf.Max(FrontageM * 0.5f + 3f, 6f);
        _ring = new MeshInstance3D
        {
            Name = "SelectionRing", Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Mesh = new TorusMesh { InnerRadius = rr - 0.6f, OuterRadius = rr, Rings = 32, RingSegments = 4 },
            Position = new Vector3(0, 0.5f, 0),
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(0.3f, 1f, 0.3f), NoDepthTest = true }
        };
        AddChild(_ring);
        WeaponRoot = new Node3D { Name = "Weapon" };
        AddChild(WeaponRoot);
        BuildWeapon();
    }

    /// <summary>Called by Battle at start: creates the individual soldiers in the pool.</summary>
    public void Activate()
    {
        Active = true;
        Anchor = new Vector2(GlobalPosition.X, GlobalPosition.Z);
        Heading = GlobalTransform.Basis.GetEuler().Y + Mathf.Pi;
        Offsets = BuildOffsets();
        Ids = new int[_count];
        var pool = Battle.I.Soldiers;
        for (int k = 0; k < _count; k++)
        {
            var p = SlotWorld(k);
            Ids[k] = pool.Add(this, p.X, p.Y);
        }
        AliveSoldiers = _count;
    }

    public Vector2 SlotWorld(int k)
    {
        if (_trenchSlots != null && InTrenchSlotsActive && k < _trenchSlots.Length) return _trenchSlots[k];
        float s = Mathf.Sin(Heading), c = Mathf.Cos(Heading);
        var o = Offsets[Mathf.Min(k, Offsets.Length - 1)];
        // right = (c, -s), forward = (s, c)
        return new Vector2(Anchor.X + c * o.X + s * o.Y, Anchor.Y - s * o.X + c * o.Y);
    }
    bool InTrenchSlotsActive => Order == OrderKind.Occupy && OccupyTrench != null;

    // ================================================================ orders

    public void CeaseFire() { if (Order == OrderKind.FireAt || Order == OrderKind.Hold) Order = OrderKind.Idle; }

    public virtual void OrderMove(Vector2 p)
    {
        LeaveTrench();
        _hasFinal = false;
        Order = OrderKind.Move; OrderPos = p;
        var d0 = p - Anchor;
        if (d0.LengthSquared() > 4f) Heading = Mathf.Atan2(d0.X, d0.Y);
        ReassignSlots();
    }

    bool _hasFinal; float _finalHeading;

    /// <summary>Move to center and form up width metres wide, facing heading (forward = (sin h, cos h)). Used by right-drag.</summary>
    public virtual void OrderMoveFormation(Vector2 center, float heading, float width)
    {
        int perRank = Mathf.Max(1, Mathf.FloorToInt(width / Mathf.Max(0.5f, _spacing)));
        FormationRanks = Mathf.Max(1, Mathf.CeilToInt(_count / (float)perRank));
        Offsets = BuildOffsets();
        OrderMove(center);
        _hasFinal = true; _finalHeading = heading;
    }

    /// <summary>Radius (m) of the area being fired at; 0 = a point.</summary>
    public float OrderRadius;

    public virtual void OrderFireAt(Vector2 p, float radius = 0f)
    {
        LeaveTrench();
        Order = OrderKind.FireAt; OrderPos = p; OrderRadius = radius;
        var d = p - Anchor;
        if (d.LengthSquared() > 1f) Heading = Mathf.Atan2(d.X, d.Y);
        ReassignSlots();
        _targetCool = 0f;
    }

    public virtual void OrderHold()
    {
        LeaveTrench();
        Order = OrderKind.Hold; _targetCool = 0f;
    }

    float _occupyD;

    /// <summary>Occupy a trench. dAlong = where along it (metres) to centre the unit; soldiers spread both ways from there.</summary>
    public virtual void OrderOccupy(Trench t, float dAlong = -1f)
    {
        if (t == null) return;
        Digging = false;
        OccupyTrench = t; Order = OrderKind.Occupy; InTrench = false; _side = 0f;
        _occupyD = dAlong < 0f ? t.LengthM * 0.5f : dAlong;
        ComputeTrenchSlots(t);
        AssignTrenchSlots(t);
        var mid = t.PointAt(_occupyD);
        OrderPos = new Vector2(mid.X, mid.Z);
    }

    /// <summary>Give each soldier the trench slot that keeps ranks and files from crossing.</summary>
    void AssignTrenchSlots(Trench t)
    {
        if (Ids.Length == 0 || Battle.I == null) return;
        var pool = Battle.I.Soldiers;
        int perLine = Mathf.Max(1, TrenchPerLine(t));
        var alive = Ids.Where(i => pool.Alive[i]).ToList();
        var dead = Ids.Where(i => !pool.Alive[i]);
        var along = new Dictionary<int, float>(); var off = new Dictionary<int, float>();
        foreach (var i in alive)
        {
            var p = new Vector2(pool.X[i], pool.Z[i]);
            var np = t.NearestPointXZ(p, out float dist);
            off[i] = dist; along[i] = t.NearestDistanceAlong(p);
        }
        alive.Sort((a, b) => off[a].CompareTo(off[b]));
        for (int st = 0; st < alive.Count; st += perLine)
        {
            int len = Mathf.Min(perLine, alive.Count - st);
            alive.Sort(st, len, Comparer<int>.Create((a, b) => along[a].CompareTo(along[b])));
        }
        Ids = alive.Concat(dead).ToArray();
    }

    float t_Soldiers(Trench t) => Mathf.Max(1f, t.LengthM * t.SoldiersPerMetre);

    int TrenchPerLine(Trench t)
    {
        float s = 1f / t.SoldiersPerMetre;
        int max = Mathf.Max(1, Mathf.FloorToInt(Mathf.Max(t.LengthM, 1f) / s));
        return Mathf.Min(_count, max);
    }

    public virtual void OrderDigIn()
    {
        LeaveTrench();
        // new trench across the unit's front, in front of the anchor; it joins any trench whose end is close by
        float len = FrontageM;
        float sn = Mathf.Sin(Heading), c = Mathf.Cos(Heading);
        var fwd = new Vector2(sn, c); var right = new Vector2(c, -sn);
        var centre = Anchor + fwd * 3f;
        var a = centre - right * (len * 0.5f); var b = centre + right * (len * 0.5f);
        var t = TrenchNet.Create(UnitName + "_Dug", new[] { a, (a + b) * 0.5f, b }, _stats.MaxDigProtection);
        t = TrenchNet.Connect(t, TrenchNet.ConnectDistance());
        OrderDigOn(t, t.NearestDistanceAlong(centre));
    }

    /// <summary>Walk to a trench and dig it deeper, standing on the stretch centred dAlong metres along it.</summary>
    public virtual void OrderDigOn(Trench t, float dAlong)
    {
        LeaveTrench();
        OrderOccupy(t, dAlong);
        Digging = true; _digAcc = 0f;
    }

    /// <summary>The trench this unit occupies was merged into t: keep the same stretch of ground.</summary>
    public void RebindTrench(Trench t)
    {
        if (Order != OrderKind.Occupy) return;
        OccupyTrench = t;
        _occupyD = t.NearestDistanceAlong(OrderPos);
        var mid = t.PointAt(_occupyD); OrderPos = new Vector2(mid.X, mid.Z);
        UpdateSide(t, true);
        ComputeTrenchSlots(t);
        AssignTrenchSlots(t);
    }

    /// <summary>Pick the side of the trench the rear ranks stand on: away from where zombies are known or expected.</summary>
    bool UpdateSide(Trench t, bool force)
    {
        var p = t.PointAt(_occupyD); var p2 = t.PointAt(_occupyD + 1.5f); var p1 = t.PointAt(_occupyD - 1.5f);
        var tan = new Vector2(p2.X - p1.X, p2.Z - p1.Z);
        tan = tan.LengthSquared() > 1e-4f ? tan.Normalized() : Vector2.Right;
        var perp = new Vector2(-tan.Y, tan.X);
        var threat = TrenchNet.ThreatDir(t, new Vector2(p.X, p.Z));
        float dot = perp.Dot(threat);
        float want = dot > 0f ? -1f : 1f;
        if (_side == 0f) { _side = want; return true; }
        if (want != _side && (force || Mathf.Abs(dot) > 0.35f)) { _side = want; return true; }   // hysteresis: ignore threats near edge-on
        return false;
    }

    void LeaveTrench()
    {
        Digging = false; InTrench = false; OccupyTrench = null; _trenchSlots = null; _side = 0f;
    }

    void ComputeTrenchSlots(Trench t)
    {
        int n = _count;
        if (_side == 0f) UpdateSide(t, true);
        float len = Mathf.Max(t.LengthM, 1f);
        float spacing = 1f / t.SoldiersPerMetre;
        int perLine = Mathf.Max(1, TrenchPerLine(t));
        // one rank of soldiers, centred on the clicked point and spread both ways; extra ranks only if the trench is too short
        float width = perLine * spacing;
        float startD = Mathf.Clamp(_occupyD - width * 0.5f, 0f, Mathf.Max(0f, len - width));
        _trenchSlots = new Vector2[n];
        for (int k = 0; k < n; k++)
        {
            int rank = k / perLine, idx = k % perLine;
            float d = startD + (idx + 0.5f) * spacing;
            var p = t.PointAt(d);
            var p2 = t.PointAt(d + 1.5f); var p1 = t.PointAt(d - 1.5f);
            var tan = new Vector2(p2.X - p1.X, p2.Z - p1.Z);
            tan = tan.LengthSquared() > 1e-4f ? tan.Normalized() : Vector2.Right;
            var perp = new Vector2(-tan.Y, tan.X);
            _trenchSlots[k] = new Vector2(p.X, p.Z) + perp * (_side * rank * 1.6f);
        }
    }

    // ================================================================ simulation step

    public void Step(float dt, double now)
    {
        var pool = Battle.I.Soldiers;
        int alive = 0; float cx = 0, cz = 0;
        for (int k = 0; k < Ids.Length; k++)
        {
            int id = Ids[k];
            if (!pool.Alive[id]) continue;
            alive++; cx += pool.X[id]; cz += pool.Z[id];
        }
        AliveSoldiers = alive;
        if (alive == 0) { StopSound(); return; }

        // order movement of the anchor
        switch (Order)
        {
            case OrderKind.Move:
                {
                    var d = OrderPos - Anchor;
                    float dist = d.Length();
                    float stepLen = _stats.MoveSpeedMps * Cohesion() * dt;
                    if (dist <= stepLen)
                    {
                        Anchor = OrderPos; Order = OrderKind.Idle;
                        if (_hasFinal) { Heading = _finalHeading; _hasFinal = false; ReassignSlots(); }
                    }
                    else
                    {
                        var dir = d / dist;
                        float ax = Anchor.X, az = Anchor.Y;
                        NavGrid.Move(ref ax, ref az, dir.X * stepLen, dir.Y * stepLen);
                        Anchor = new Vector2(ax, az);
                        float target = Mathf.Atan2(dir.X, dir.Y);
                        Heading = Mathf.LerpAngle(Heading, _hasFinal && dist < 30f ? _finalHeading : target, Mathf.Min(1f, dt * 2f));
                    }
                    break;
                }
            case OrderKind.Occupy:
                {
                    var d = OrderPos - Anchor;
                    float dist = d.Length();
                    float stepLen = _stats.MoveSpeedMps * dt;
                    if (dist > 4f)
                    {
                        var dir = d / dist;
                        Anchor += dir * Mathf.Min(stepLen, dist);
                    }
                    // soldiers are "in" the trench once most are close to their slots
                    if (!InTrench)
                    {
                        int near = 0, cnt = 0;
                        for (int k = 0; k < Ids.Length; k++)
                        {
                            int id = Ids[k]; if (!pool.Alive[id]) continue; cnt++;
                            var s = _trenchSlots[Mathf.Min(k, _trenchSlots.Length - 1)];
                            if ((new Vector2(pool.X[id], pool.Z[id]) - s).LengthSquared() < 9f) near++;
                        }
                        if (cnt > 0 && near * 2 >= cnt) InTrench = true;
                    }
                    if (OccupyTrench != null && IsInstanceValid(OccupyTrench))
                    {
                        _threatT -= dt;
                        if (_threatT <= 0f)
                        {
                            _threatT = 2f;
                            if (UpdateSide(OccupyTrench, false)) { ComputeTrenchSlots(OccupyTrench); AssignTrenchSlots(OccupyTrench); }
                        }
                    }
                    if (Digging && OccupyTrench != null && IsInstanceValid(OccupyTrench))
                    {
                        // each unit digs its own stretch, so a long trench deepens faster the more units work on it
                        float share = Mathf.Min(1f, alive / t_Soldiers(OccupyTrench));
                        _digAcc += dt / _stats.DigTimeS * share;
                        if (_digAcc >= 0.04f || OccupyTrench.Depth + _digAcc >= 1f)
                        {
                            OccupyTrench.Depth = Mathf.Min(1f, OccupyTrench.Depth + _digAcc); _digAcc = 0f;
                        }
                        if (OccupyTrench.Depth >= 1f) Digging = false;
                    }
                    break;
                }
        }

        // individual soldiers walk toward their slots
        float walk = _stats.MoveSpeedMps * 1.1f * dt, run = _stats.MoveSpeedMps * _stats.RunMultiplier * dt;
        float lagSum = 0f; int lagN = 0;
        if (_stuckT == null || _stuckT.Length != Ids.Length) { _stuckT = new float[Ids.Length]; _fieldT = new float[Ids.Length]; }
        for (int k = 0; k < Ids.Length; k++)
        {
            int id = Ids[k];
            if (!pool.Alive[id]) continue;
            if (_fieldT[k] > 0f)
            {
                // stuck behind a building: follow the obstacle-aware flow field toward the unit's destination
                _fieldT[k] -= dt;
                var goal = Order == OrderKind.Move || Order == OrderKind.Occupy ? OrderPos : Anchor;
                var nf = NavFields.Get(goal.X, goal.Y);
                float fx0 = pool.X[id], fz0 = pool.Z[id];
                if (nf.TryStep(fx0, fz0, out float fx, out float fz))
                {
                    float ddx = fx - fx0, ddz = fz - fz0, dl = Mathf.Sqrt(ddx * ddx + ddz * ddz);
                    if (dl > 0.01f) { NavGrid.Move(ref fx0, ref fz0, ddx / dl * run, ddz / dl * run); pool.X[id] = fx0; pool.Z[id] = fz0; }
                    continue;
                }
                _fieldT[k] = 0f;
            }
            var s = SlotWorld(k);
            float dx = s.X - pool.X[id], dz = s.Y - pool.Z[id];
            float d2 = dx * dx + dz * dz;
            lagSum += Mathf.Sqrt(d2); lagN++;
            if (d2 < 0.01f) continue;
            float d = Mathf.Sqrt(d2);
            float m = Mathf.Min((d > 2.5f ? run : walk) * (0.94f + 0.12f * ((k * 37) % 17) / 16f), d) / d;
            float x = pool.X[id], z = pool.Z[id];
            float ox = x, oz = z;
            NavGrid.Move(ref x, ref z, dx * m, dz * m);
            pool.X[id] = x; pool.Z[id] = z;
            float mv2 = (x - ox) * (x - ox) + (z - oz) * (z - oz), want2 = (d * m) * (d * m);
            if (d > 3f && mv2 < 0.05f * want2) { _stuckT[k] += dt; if (_stuckT[k] > 0.4f) { _stuckT[k] = 0f; _fieldT[k] = 6f; } }
            else _stuckT[k] = 0f;
        }

        _lag = lagN > 0 ? lagSum / lagN : 0f;
        TickFire(dt, now, alive);
    }

    float _lag;
    float[] _stuckT, _fieldT;
    /// <summary>The anchor slows down when the soldiers are straggling, so the unit keeps together on the march.</summary>
    float Cohesion() => 1f;   // stragglers run to catch up (RunMultiplier) instead of slowing the unit

    /// <summary>Hand out formation slots so soldiers don't cross each other when the unit turns.</summary>
    void ReassignSlots()
    {
        if (Ids.Length == 0 || Battle.I == null) return;
        var pool = Battle.I.Soldiers;
        float s = Mathf.Sin(Heading), c = Mathf.Cos(Heading);
        var alive = Ids.Where(i => pool.Alive[i]).ToList();
        var dead = Ids.Where(i => !pool.Alive[i]);
        float Fwd(int i) => (pool.X[i] - Anchor.X) * s + (pool.Z[i] - Anchor.Y) * c;
        float Rgt(int i) => (pool.X[i] - Anchor.X) * c - (pool.Z[i] - Anchor.Y) * s;
        alive.Sort((a, b) => Fwd(b).CompareTo(Fwd(a)));
        int perRank = Mathf.CeilToInt(_count / (float)EffRanks);
        for (int st = 0; st < alive.Count; st += perRank)
        {
            int len = Mathf.Min(perRank, alive.Count - st);
            alive.Sort(st, len, Comparer<int>.Create((a, b) => Rgt(a).CompareTo(Rgt(b))));
        }
        Ids = alive.Concat(dead).ToArray();
    }

    // ---------------------------------------------------------------- direct fire (rifles, MGs)

    const int MaxClearTargets = 16;
    readonly List<(float d2, int i)> _scan = new();
    float _areaStop = -1f;          // >= 0: area fire is blocked this far along the line to OrderPos
    protected bool CanFireNow => Order == OrderKind.FireAt || Order == OrderKind.Hold || (Order == OrderKind.Occupy && InTrench);

    protected virtual void TickFire(float dt, double now, int alive)
    {
        var horde = Battle.I.Horde; var rng = Battle.I.Rng;
        bool shooting = false;
        if (CanFireNow)
        {
            _targetCool -= dt;
            if (_targetCool <= 0f)
            {
                _targetCool = 0.25f;
                if (Order == OrderKind.FireAt)
                {
                    horde.GatherNear(OrderPos, Mathf.Max(_stats.FireAreaRadiusM, OrderRadius), 64, Targets);
                    Targets.RemoveAll(i => (horde.PosOf(i) - Anchor).Length() > _stats.RangeM);
                }
                else
                {
                    horde.GatherNear(Anchor, _stats.RangeM, 64, Targets);
                }
                // line of sight: units only engage zombies somebody can see (fog of war)
                // direct fire: relief, ramparts, piles, trees and buildings between us and the target stop the bullet.
                // The gather can return hundreds of zombies; shots go at the closest, so test nearest-first and stop once
                // there are enough clear ones to keep firing between scans.
                var vis = Battle.I.Vision;
                _scan.Clear();
                foreach (var i in Targets) { var p = horde.PosOf(i); _scan.Add(((p - Anchor).LengthSquared(), i)); }
                _scan.Sort((a, b) => a.d2.CompareTo(b.d2));
                Targets.Clear();
                foreach (var (_, i) in _scan)
                {
                    if (Targets.Count >= MaxClearTargets) break;
                    var p = horde.PosOf(i);
                    if (vis.IsVisible(p.X, p.Y) && vis.ShotClear(Anchor.X, Anchor.Y, p.X, p.Y, out _)) Targets.Add(i);
                }
                _areaStop = -1f;
                if (Order == OrderKind.FireAt && !vis.ShotClear(Anchor.X, Anchor.Y, OrderPos.X, OrderPos.Y, out _areaStop)) { }
            }
            // "Fire" at a point shoots at that area whether or not anything is in it (suppressive / bait fire).
            // "Hold position" only fires when a zombie is in range.
            bool areaFire = Order == OrderKind.FireAt && (OrderPos - Anchor).Length() <= _stats.RangeM;
            if (Targets.Count > 0 || areaFire)
            {
                int shooters = _stats.RatePerSoldier ? alive : 1;
                _shotAccum += shooters * _stats.ShotsPerMinute / 60f * dt;
                int n = (int)_shotAccum;
                _shotAccum -= n;
                int tracers = 0;
                var T = Terrain.Instance;
                for (int s = 0; s < n; s++)
                {
                    shooting = true;
                    Vector2 aim = OrderPos;
                    if (OrderRadius > 0f)
                    {
                        // an area, not a point: bursts are sprayed over the whole disc
                        float aa = rng.Randf() * Mathf.Tau, rr = Mathf.Sqrt(rng.Randf()) * OrderRadius;
                        aim += new Vector2(Mathf.Cos(aa), Mathf.Sin(aa)) * rr;
                    }
                    int z = -1;
                    // default aim: the closest live zombie
                    float best = float.MaxValue;
                    for (int ti = Targets.Count - 1; ti >= 0; ti--)
                    {
                        int c = Targets[ti];
                        if (!horde.IsAlive(c)) { Targets.RemoveAt(ti); continue; }
                        float d2 = (horde.PosOf(c) - Anchor).LengthSquared();
                        if (d2 < best) { best = d2; z = c; }
                    }
                    if (z >= 0) aim = horde.PosOf(z);
                    else if (!areaFire) break;
                    if (tracers < 2 && rng.Randf() < 0.15f)
                    {
                        tracers++;
                        var tip = aim;
                        if (z < 0 && _areaStop >= 0f) { var dd = aim - Anchor; tip = Anchor + dd.Normalized() * _areaStop; }
                        Battle.I.AddTracer(new Vector3(Anchor.X, T.HeightAt(Anchor.X, Anchor.Y) + 1.4f, Anchor.Y), new Vector3(tip.X, T.HeightAt(tip.X, tip.Y) + 1f, tip.Y));
                    }
                    if (z >= 0)
                    {
                        float dist = (aim - Anchor).Length();
                        float t = Mathf.Clamp(dist / _stats.RangeM, 0f, 1f);
                        if (rng.Randf() < Mathf.Lerp(_stats.HitChanceNear, _stats.HitChanceFar, t)) horde.Damage(z, _stats.Damage);
                    }
                }
            }
        }
        UpdateSound(shooting, now, _stats.RatePerSoldier ? alive : 1);
    }

    protected void UpdateSound(bool shooting, double now, int count)
    {
        if (shooting) _lastShot = now;
        bool active = now - _lastShot < 0.8;
        var sound = Battle.I.Sound;
        var T = Terrain.Instance;
        var pos = new Vector3(Anchor.X, T.HeightAt(Anchor.X, Anchor.Y) + 1.5f, Anchor.Y);
        if (active && _snd == null && _stats.FireSound != null)
        {
            _snd = sound.Begin(pos, _stats.FireSound, count); _sndCount = count;
        }
        else if (active && _snd != null && (count != _sndCount || (new Vector2(_snd.Pos.X, _snd.Pos.Z) - Anchor).LengthSquared() > 400f))
        {
            sound.Move(_snd, pos, count, _stats.FireSound); _sndCount = count;
        }
        else if (!active && _snd != null) StopSound();
    }

    protected void StopSound()
    {
        if (_snd != null) { Battle.I.Sound.End(_snd); _snd = null; }
    }

    // ================================================================ rendering

    public override void _Process(double delta)
    {
        if (_l0 == null) return;
        float ground = Terrain.Instance != null ? Terrain.Instance.HeightAt(Anchor.X, Anchor.Y) : 0f;
        if (Active)
        {
            GlobalPosition = new Vector3(Anchor.X, ground, Anchor.Y);
            Rotation = new Vector3(0, Heading - Mathf.Pi, 0);
            if (_label != null) { _label.Text = $"{UnitName} [{AliveSoldiers}]"; _label.Visible = AliveSoldiers > 0; }
            if (_ring != null) _ring.Visible = Selected && AliveSoldiers > 0;
        }
        else if (Engine.IsEditorHint())
        {
            if (_layersDirty) { _layersDirty = false; }
            Anchor = new Vector2(GlobalPosition.X, GlobalPosition.Z);
            Heading = GlobalTransform.Basis.GetEuler().Y + Mathf.Pi;
            RenderPreview();
        }
    }

    void RenderPreview()
    {
        _l0.Begin(); _l1.Begin(); _l2.Begin();
        var col = _stats.Tint;
        for (int k = 0; k < _count && k < Offsets.Length; k++)
        {
            var p = SlotWorld(k);
            float y = Terrain.Instance != null ? Terrain.Instance.HeightAt(p.X, p.Y) : 0f;
            _l0.Add(p.X, y, p.Y, 1, 1, 1, Heading, col);
        }
        _l0.Commit(); _l1.Commit(); _l2.Commit();
    }

    public void Render(Vector3 cam)
    {
        if (_l0 == null) return;
        var pool = Battle.I.Soldiers; var T = Terrain.Instance;
        _l0.Begin(); _l1.Begin(); _l2.Begin();
        float l0 = DetailLodM * DetailLodM, l1 = CapsuleLodM * CapsuleLodM;
        for (int k = 0; k < Ids.Length; k++)
        {
            int id = Ids[k];
            if (!pool.Alive[id]) continue;
            float x = pool.X[id], z = pool.Z[id], y = T.HeightAt(x, z);
            float dx = x - cam.X, dy = y - cam.Y, dz = z - cam.Z;
            float d2 = dx * dx + dy * dy + dz * dz;
            Color c = _stats.Tint;
            if (pool.Infected[id]) c = new Color(0.55f, 0.75f, 0.25f);
            else if (pool.Hits[id] > 0) c = new Color(0.85f, 0.5f, 0.2f);
            if (d2 < l0) _l0.Add(x, y, z, 1, 1, 1, Heading, c);
            else if (d2 < l1) _l1.Add(x, y + 0.875f, z, 1, 1, 1, Heading, c);
            else
            {
                float s = Mathf.Clamp(Mathf.Sqrt(d2) / 150f, 1f, 14f);   // far soldiers are scaled up so they stay visible, like Total War blobs
                _l2.Add(x, y + 0.875f * s, z, s, s, s, Heading, c);
            }
        }
        _l0.Commit(); _l1.Commit(); _l2.Commit();
    }
}
