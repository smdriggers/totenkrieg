using System.Collections.Generic;
using System.Linq;
using Godot;

/// <summary>Where the unit is going or what position it holds. Independent of its fire order.</summary>
public enum OrderKind { Idle, Move, Occupy, Garrison, Bound }
/// <summary>When the unit shoots. Independent of its position: a unit in a trench or a building can be set to any of these.</summary>
public enum FireOrder { HoldFire, AtWill, AtPoint }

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
    public FireOrder Fire = FireOrder.HoldFire;
    public Vector2 FirePos;             // FireOrder.AtPoint: where to shoot
    public Building GarrisonBuilding;
    public bool InBuilding;
    int[] _windowSlots;                 // the building's window slots this unit holds (one per soldier)
    Vector2 _door;                      // where the unit forms up outside the building to go in / come out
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
    SoundSource _snd, _steps;
    double _lastShot = -999;
    int _sndCount;
    Vector2 _wasAt; bool _wasSet;
    static SoundProfile _footsteps;
    /// <summary>Its men go on their own feet, and are heard doing it.</summary>
    protected virtual bool Walks => true;
    /// <summary>Too heavy to wade: crosses a river only by a bridge.</summary>
    protected virtual bool NeedsBridge => false;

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

    public float FrontageM => Spread ? SkirmishSize(_skWidth).wide : Mathf.Max(8f, Mathf.Ceil(_count / (float)EffRanks) * _spacing);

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
        if (IsRunner(soldierIdx)) return 0f;       // out in the open
        if (Order == OrderKind.Occupy && InTrench && OccupyTrench != null && IsInstanceValid(OccupyTrench)) return OccupyTrench.Protection;
        if (Order == OrderKind.Garrison && InBuilding && GarrisonBuilding != null && IsInstanceValid(GarrisonBuilding)) return GarrisonBuilding.Protection;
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

    /// <summary>Its name is left off the map for now.</summary>
    protected virtual bool QuietLabel => false;

    /// <summary>One man as drawn: close up (standing on the origin, facing +Z), and the two distant stand-ins (centred).</summary>
    protected virtual (Mesh detail, Mesh capsule, Mesh box) SoldierMeshes()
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
        return (detail, cap, box);
    }

    void BuildVisuals()
    {
        var (detail, cap, box) = SoldierMeshes();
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
        _ring = new MeshInstance3D
        {
            Name = "SelectionRing", Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Mesh = RingMesh(),
            Position = new Vector3(0, 0.5f, 0),
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(0.3f, 1f, 0.3f), NoDepthTest = true }
        };
        AddChild(_ring);
        WeaponRoot = new Node3D { Name = "Weapon" };
        AddChild(WeaponRoot);
        BuildWeapon();
    }

    /// <summary>Put this unit's model under root for its card: three soldiers and the weapon, facing -Z. Returns its rough width in metres.</summary>
    public float BuildPortrait(Node3D root)
    {
        bool weapon = WeaponRoot.GetChildCount() > 0;
        if (weapon) root.AddChild(WeaponRoot.Duplicate());
        var mat = new StandardMaterial3D { AlbedoColor = _stats.Tint, Roughness = 0.9f };
        float side = PortraitCrewM;
        // placed so nobody hides behind anybody else from UnitPortrait's camera (front, a little to one side)
        var places = weapon ? new[] { new Vector3(-side, 0, 0.5f), new Vector3(side, 0, 0.5f), new Vector3(-0.1f - side * 0.65f, 0, side + 0.6f) }
                            : new[] { new Vector3(-0.2f, 0, -0.3f), new Vector3(-0.7f, 0, -0.45f), new Vector3(0.7f, 0, 0.45f) };
        foreach (var p in places) root.AddChild(new MeshInstance3D { Mesh = _l0.Mm.Mesh, MaterialOverride = mat, Position = p, RotationDegrees = new Vector3(0, 180, 0) });
        return weapon ? side * 2.8f + 0.8f : 2.6f;
    }
    /// <summary>How far to either side of the weapon the crew stand in the portrait.</summary>
    protected virtual float PortraitCrewM => 0.9f;

    // ---- ammunition
    /// <summary>Rounds (shells for a gun) left in the whole unit. Every shot uses one; below one, it can't fire.
    /// A supply truck can add part of a shell at a time, so this isn't always whole.</summary>
    public float Ammo;
    /// <summary>Most the unit can carry. Where it is per soldier it falls with losses: survivors take up what they can carry.</summary>
    public float MaxAmmo => _stats.AmmoPerSoldier ? _stats.MaxAmmo * AliveSoldiers : _stats.MaxAmmo;
    public bool OutOfAmmo => Armed && Ammo < 1f;

    /// <summary>The bar on the unit's card: what it is called, how full it is (0-1) and the numbers. Ammunition, or a truck's cargo.</summary>
    public virtual string StoreName => "Supplies";
    public virtual float StoreLeft => MaxAmmo > 0f ? Mathf.Clamp(Ammo / MaxAmmo, 0f, 1f) : 0f;
    public virtual string StoreText => $"{Mathf.Ceil(Ammo / _stats.RoundsPerSupply):N0} / {Mathf.Ceil(MaxAmmo / _stats.RoundsPerSupply):N0}";

    /// <summary>A healed man is back: give him a place among the others.</summary>
    public void ManBack()
    {
        AliveSoldiers++;
        if (Order != OrderKind.Garrison && !InTrenchSlotsActive) ReassignSlots();
    }

    /// <summary>Soldiers on foot: they can dig, occupy trenches and garrison buildings. Not guns or trucks.</summary>
    public virtual bool OnFoot => true;
    /// <summary>The men ride instead of walking.</summary>
    public virtual bool CrewRides => false;
    /// <summary>Has a weapon, so it takes fire orders.</summary>
    public virtual bool Armed => true;
    /// <summary>Uses up supplies, so hub teams bring it more.</summary>
    public virtual bool UsesSupplies => Armed;

    /// <summary>The unit's roll by condition: unhurt, wounded, infected (will turn), and lost (dead or turned).</summary>
    public (int fit, int wounded, int infected, int lost) Health()
    {
        var pool = Battle.I.Soldiers; int fit = 0, wounded = 0, infected = 0;
        foreach (var id in Ids)
        {
            if (!pool.Alive[id]) continue;
            if (pool.Infected[id]) infected++; else if (pool.Hits[id] > 0) wounded++; else fit++;
        }
        return (fit, wounded, infected, _count - fit - wounded - infected);
    }

    TorusMesh RingMesh()
    {
        float rr = Mathf.Max(FrontageM * 0.5f + 3f, 6f);
        return new TorusMesh { InnerRadius = rr - 0.6f, OuterRadius = rr, Rings = 32, RingSegments = 4 };
    }

    /// <summary>Called by Battle at start: creates the individual soldiers in the pool.</summary>
    public virtual void Activate()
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
        Ammo = MaxAmmo;
    }

    public Vector2 SlotWorld(int k)
    {
        if (_trenchSlots != null && InTrenchSlotsActive && !RoadAhead && k < _trenchSlots.Length) return _trenchSlots[k];
        if (Order == OrderKind.Garrison && _windowSlots != null && _windowSlots.Length > 0 && GarrisonBuilding != null)
            return GarrisonBuilding.Slot(_windowSlots[Mathf.Min(k, _windowSlots.Length - 1)]).pos;
        return FormationSlot(k);
    }

    /// <summary>Where soldier k is making for: his place, or on open ground, if that falls inside a building, the nearest
    /// point outside its walls toward the unit's centre.</summary>
    public Vector2 PlaceOf(int k)
    {
        var s = SlotWorld(k);
        if (OpenFormation && _reach != null && k < _reach.Length) { var c = CentreOf(k); s = c + (s - c) * _reach[k]; }
        return s;
    }

    /// <summary>Debug text on soldier k's movement state (tests).</summary>
    public string SoldierDebug(int k)
    {
        var pool = Battle.I.Soldiers; int id = Ids[k]; float x = pool.X[id], z = pool.Z[id];
        var r = _sRoute?[k];
        return $"los={(_losBlocked != null && _losBlocked[k])} routeT={(_routeT != null ? _routeT[k] : 0):F1} reach={(_reach != null ? _reach[k] : 1):F2} gridBlocked={NavGrid.Blocked(x, z)} route={(r == null ? "none" : string.Join(" ", r.Skip(_sRouteI[k]).Select(v => $"({v.X:F0},{v.Y:F0})")))} anchor={Anchor} place={PlaceOf(k)} slot={SlotWorld(k)}" + NavGrid.Dump(x, z, 6);
    }

    /// <summary>Soldier k's place in the unit's open-ground formation round the anchor (moving by halves: round his half's line).</summary>
    Vector2 FormationSlot(int k)
    {
        if (InColumn) return ColumnPlace(k).place;
        float s = Mathf.Sin(Heading), c = Mathf.Cos(Heading);
        var o = Offsets[Mathf.Min(k, Offsets.Length - 1)];
        var at = CentreOf(k);
        // right = (c, -s), forward = (s, c)
        return new Vector2(at.X + c * o.X + s * o.Y, at.Y - s * o.X + c * o.Y);
    }
    bool InTrenchSlotsActive => Order == OrderKind.Occupy && OccupyTrench != null;

    // ================================================================ orders

    /// <summary>Hold fire. Position (trench, building, open ground) is unchanged.</summary>
    public void CeaseFire() { Fire = FireOrder.HoldFire; }

    /// <summary>True while the unit holds (or is heading for) a position: a trench or a building.</summary>
    public bool InPosition => Order == OrderKind.Occupy || Order == OrderKind.Garrison;

    /// <summary>A fire order given to a unit marching in the open stops it where it is (as before). A unit holding or
    /// heading for a trench or building keeps its position: fire orders don't move it.</summary>
    void HaltIfMarching()
    {
        if (Order != OrderKind.Move) return;
        WireJob = null;
        Order = OrderKind.Idle; _hasFinal = false; Rejoining = false;
    }

    public virtual void OrderMove(Vector2 p)
    {
        Wake();
        LeaveTrench(); LeaveBuilding(); CloseUp();
        _hasFinal = false; Rejoining = false;
        Order = OrderKind.Move; OrderPos = p; _route = null; _avoid.Reset();
        var d0 = p - Anchor;
        if (d0.LengthSquared() > 4f) Heading = Mathf.Atan2(d0.X, d0.Y);
        if (!InColumn) ReassignSlots();         // a column on the road keeps its order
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

    /// <summary>Fire at a point (radius > 0: an area). Doesn't change the unit's position.</summary>
    public virtual void OrderFireAt(Vector2 p, float radius = 0f)
    {
        Wake();
        HaltIfMarching();
        Fire = FireOrder.AtPoint; FirePos = p; OrderRadius = radius;
        if (!InPosition && !Spread)        // a skirmish line keeps its front: the men just shoot that way
        {
            var d = p - Anchor;
            if (d.LengthSquared() > 1f) Heading = Mathf.Atan2(d.X, d.Y);
            ReassignSlots();
        }
        _targetCool = 0f;
    }

    /// <summary>Fire at will at anything visible in range. Doesn't change the unit's position.</summary>
    public virtual void OrderFireAtWill()
    {
        Wake();
        HaltIfMarching();
        Fire = FireOrder.AtWill; _targetCool = 0f;
    }

    float _occupyD;

    /// <summary>Occupy a trench. dAlong = where along it (metres) to centre the unit; soldiers spread both ways from there.</summary>
    public virtual void OrderOccupy(Trench t, float dAlong = -1f)
    {
        if (t == null) return;
        Wake();
        LeaveBuilding(); CloseUp();
        Digging = false; Rejoining = false;
        OccupyTrench = t; Order = OrderKind.Occupy; _route = null; InTrench = false; _side = 0f;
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
        LeaveTrench(); LeaveBuilding(); CloseUp();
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

    // ---------------------------------------------------------------- buildings

    /// <summary>Whether this unit can garrison b now (enough free window slots for every living soldier).</summary>
    public virtual bool CanGarrison(Building b) =>
        b != null && !b.Destroyed && AliveSoldiers > 0 && (b == GarrisonBuilding ? b.EffectiveCapacity : b.FreePlaces) >= AliveSoldiers;

    /// <summary>Go into building b and man its windows. The whole unit must fit; split a detachment off a company that is too big.</summary>
    public virtual bool OrderGarrison(Building b)
    {
        if (!CanGarrison(b)) return false;
        Wake();
        LeaveTrench();
        if (GarrisonBuilding != b) LeaveBuilding();
        CloseUp();
        var pool = Battle.I.Soldiers;
        Ids = Ids.Where(i => pool.Alive[i]).Concat(Ids.Where(i => !pool.Alive[i])).ToArray();
        var slots = b.Reserve(this, AliveSoldiers);
        if (slots == null) return false;
        GarrisonBuilding = b; InBuilding = false; _hasFinal = false; Rejoining = false;
        Order = OrderKind.Garrison; _route = null;
        _door = b.DoorToward(Anchor);
        OrderPos = _door;
        // each soldier (nearest first) takes the closest free window
        var alive = Ids.Where(i => pool.Alive[i]).ToList();
        var taken = new bool[slots.Length];
        var order = new int[alive.Count];
        for (int a = 0; a < alive.Count; a++)
        {
            int id = alive[a], best = -1; float bd = float.MaxValue;
            var sp = new Vector2(pool.X[id], pool.Z[id]);
            for (int f = 0; f < slots.Length; f++)
            {
                if (taken[f]) continue;
                float d = (b.Slot(slots[f]).pos - sp).LengthSquared();
                if (d < bd) { bd = d; best = f; }
            }
            taken[best] = true; order[a] = slots[best];
        }
        _windowSlots = order;
        return true;
    }

    /// <summary>Come out of the building (if in one): the unit re-forms from the door it went in by.</summary>
    void LeaveBuilding()
    {
        if (GarrisonBuilding == null) return;
        if (IsInstanceValid(GarrisonBuilding)) GarrisonBuilding.Release(this);
        if (InBuilding) Anchor = _door;
        GarrisonBuilding = null; InBuilding = false; _windowSlots = null;
        if (Order == OrderKind.Garrison) Order = OrderKind.Idle;
    }

    /// <summary>The building was shelled flat: the garrison is forced out and stands at the door. Fire order unchanged.</summary>
    public void EvictFromBuilding()
    {
        if (GarrisonBuilding == null) return;
        bool wasIn = InBuilding;
        GarrisonBuilding = null; InBuilding = false; _windowSlots = null;
        if (wasIn) Anchor = _door;
        Order = OrderKind.Idle;
        ReassignSlots();
    }

    // ---------------------------------------------------------------- splitting

    /// <summary>Whether part of this unit can be broken off as a detachment. Infantry companies only: an MG team or a gun crew has one weapon.</summary>
    public virtual bool CanSplit => false;
    /// <summary>An empty unit of the kind a detachment of this one is.</summary>
    protected virtual Unit NewDetachment() => null;
    Unit _company;                      // the company a detachment came from (null: this is the company itself)
    int _detached;                      // company: detachments made so far (numbers their names)
    const float SplitGapM = 5f;         // PLACEHOLDER: space left between the unit and the detachment formed up beside it

    /// <summary>Living soldiers that percent of the unit comes to. May round to nobody or everybody, which Split refuses.</summary>
    public int SplitSize(float percent) => Mathf.RoundToInt(AliveSoldiers * percent / 100f);

    /// <summary>
    /// Break n living soldiers off as a new unit beside this one and return it (null if either side would be left with nobody).
    /// The detachment faces the same way with the same fire order, but stands in the open: this unit keeps its orders and its
    /// trench or building. Wounded and infected soldiers stay wounded and infected; the fallen stay on this unit's roll.
    /// Call between sim steps.
    /// </summary>
    public Unit Split(int n)
    {
        if (!Active || !CanSplit || n <= 0 || n >= AliveSoldiers) return null;
        var pool = Battle.I.Soldiers;
        var d = NewDetachment();
        d._company = _company ?? this;
        d.UnitName = $"{d._company.UnitName} Det {++d._company._detached}";
        d.Name = d.UnitName.Replace(' ', '_');
        d._stats = _stats; d._count = n; d._ranks = _ranks; d._spacing = _spacing; d.FormationRanks = FormationRanks;
        d.DetailLodM = DetailLodM; d.CapsuleLodM = CapsuleLodM;
        d.Fire = Fire; d.FirePos = FirePos; d.OrderRadius = OrderRadius;
        d.Fatigue = Fatigue; d.Resting = Resting;
        d.Ammo = Ammo * n / AliveSoldiers; Ammo -= d.Ammo;      // everyone takes his own rounds along

        // who goes: the men nearest the detachment's place, so the two parts don't cross
        int left = _count - n;
        var (pos, heading, flank) = DetachmentPlace(d, left);
        float Out(int id) => (pool.X[id] - Anchor.X) * flank.X + (pool.Z[id] - Anchor.Y) * flank.Y;
        bool windows = Order == OrderKind.Garrison && _windowSlots != null;
        var alive = Enumerable.Range(0, Ids.Length).Where(k => pool.Alive[Ids[k]]);
        // at windows: the highest slots go, as any low run of slots still covers every wall (see Building.Slot)
        alive = windows ? alive.OrderByDescending(k => _windowSlots[Mathf.Min(k, _windowSlots.Length - 1)]) : alive.OrderByDescending(k => Out(Ids[k]));
        alive = alive.OrderBy(k => IsRunner(Ids[k]));       // men away as runners only if there is nobody else (keeps the order above)
        var go = alive.Take(n).ToHashSet();
        d.Ids = go.Select(k => Ids[k]).ToArray();

        GetParent().AddChild(d);        // builds its visuals
        d.Active = true; d.Anchor = pos; d.Heading = heading; d.AliveSoldiers = n;
        foreach (var id in d.Ids) pool.Transfer(id, d);
        Battle.I.Units.Add(d);
        SupplyHub.OnSplit(this, d);
        HandOverRunners(d);
        d.ReassignSlots();

        // this unit closes up where it is
        if (windows)
        {
            _windowSlots = Enumerable.Range(0, _windowSlots.Length).Where(k => !go.Contains(k)).Select(k => _windowSlots[k]).ToArray();
            GarrisonBuilding.Keep(this, _windowSlots);
        }
        Ids = Enumerable.Range(0, Ids.Length).Where(k => !go.Contains(k)).Select(k => Ids[k]).ToArray();
        _count = left; AliveSoldiers -= n;
        Offsets = BuildOffsets();
        _ring.Mesh = RingMesh();
        if (InTrenchSlotsActive) { ComputeTrenchSlots(OccupyTrench); AssignTrenchSlots(OccupyTrench); }
        else if (!windows) ReassignSlots();
        return d;
    }

    /// <summary>Where detachment d forms up once this unit is down to left soldiers: beside it in the open, behind its trench, or
    /// outside its building. The first spot clear of buildings and other units is taken. flank = the side the detached men come from.</summary>
    (Vector2 pos, float heading, Vector2 flank) DetachmentPlace(Unit d, int left)
    {
        var spots = new List<(Vector2 pos, float heading, Vector2 flank)>();
        float depth = EffRanks * _spacing * 1.2f;
        if (Order == OrderKind.Garrison && InBuilding)
        {
            var c = Anchor;             // the building's centre
            for (int k = 0; k < 4; k++)
            {
                var p = GarrisonBuilding.DoorToward(c + (_door - c).Rotated(k * Mathf.Pi * 0.5f));
                var o = p - c;
                spots.Add((p, Mathf.Atan2(o.X, o.Y), o));
            }
        }
        else if (InTrenchSlotsActive && InTrench)
        {
            var t = OccupyTrench;
            var mid = t.PointAt(_occupyD); var p1 = t.PointAt(_occupyD - 1.5f); var p2 = t.PointAt(_occupyD + 1.5f);
            var tan = new Vector2(p2.X - p1.X, p2.Z - p1.Z);
            tan = tan.LengthSquared() > 1e-4f ? tan.Normalized() : Vector2.Right;
            var rear = new Vector2(-tan.Y, tan.X) * _side;
            for (int k = 1; k <= 3; k++) spots.Add((new Vector2(mid.X, mid.Z) + rear * (12f * k), Mathf.Atan2(-rear.X, -rear.Y), tan));
        }
        else
        {
            var fwd = new Vector2(Mathf.Sin(Heading), Mathf.Cos(Heading)); var right = new Vector2(fwd.Y, -fwd.X);
            float mine = Mathf.Max(8f, Mathf.Ceil(left / (float)EffRanks) * _spacing);
            float side = (mine + d.FrontageM) * 0.5f + SplitGapM, back = depth + SplitGapM;
            foreach (var o in new[] { right * side, -right * side, -fwd * back, fwd * back, -fwd * (2f * back) }) spots.Add((Anchor + o, Heading, o));
        }
        foreach (var s in spots) if (ClearFor(d, s.pos, s.heading)) return s;
        return spots[0];
    }

    /// <summary>True if d can form up at p without standing in a building or on top of another unit.</summary>
    bool ClearFor(Unit d, Vector2 p, float heading)
    {
        float half = d.FrontageM * 0.5f;
        var right = new Vector2(Mathf.Cos(heading), -Mathf.Sin(heading));
        for (int k = -2; k <= 2; k++) { var q = p + right * (half * 0.5f * k); if (NavGrid.Blocked(q.X, q.Y)) return false; }
        foreach (var u in Battle.I.Units)
        {
            if (u == this || u.AliveSoldiers == 0) continue;
            if ((u.Anchor - p).Length() < half + u.FrontageM * 0.5f) return false;
        }
        return true;
    }

    // ---------------------------------------------------------------- rejoining

    const float RejoinReachM = 15f;     // PLACEHOLDER: a detachment whose flank is this close to a soldier of its company falls in
    public bool IsDetachment => _company != null;
    /// <summary>Marching back to its company. Any other order that moves or halts the unit cancels it.</summary>
    public bool Rejoining { get; private set; }

    /// <summary>The unit this detachment would rejoin: its company, or if that was wiped out the nearest other detachment of it. Null if none is left.</summary>
    public Unit RejoinTarget()
    {
        if (_company == null) return null;
        if (_company.AliveSoldiers > 0) return _company;
        Unit best = null; float bd = float.MaxValue;
        foreach (var u in Battle.I.Units)
        {
            if (u == this || u._company != _company || u.AliveSoldiers == 0) continue;
            float d = (u.Anchor - Anchor).LengthSquared();
            if (d < bd) { bd = d; best = u; }
        }
        return best;
    }

    /// <summary>Why this unit can't rejoin t (null: it can). A garrisoned company needs a window for every soldier, as when it went in;
    /// a trench takes any number, in extra ranks.</summary>
    string RejoinProblem(Unit t)
    {
        if (AliveSoldiers == 0 || t == null) return $"{UnitName}: nobody left to rejoin";
        if (t.Order != OrderKind.Garrison || t.GarrisonBuilding == null) return null;
        var b = t.GarrisonBuilding;
        int others = b.Reserved - b.PlacesOf(t) - b.PlacesOf(this);
        if (others + t.AliveSoldiers + AliveSoldiers <= b.EffectiveCapacity) return null;
        return $"{b.DisplayName}: {b.Reserved}/{b.EffectiveCapacity} places taken  |  won't fit: {UnitName} ({AliveSoldiers})";
    }

    /// <summary>Go back to the company: march to wherever it is and fall in on arrival (at once if already beside it).
    /// Returns why not, or null if the order was accepted. Call between sim steps.</summary>
    public string OrderRejoin()
    {
        var t = RejoinTarget();
        var problem = RejoinProblem(t);
        if (problem != null) return problem;
        OrderMove(RejoinPoint(t));
        Rejoining = true;
        TickRejoin();
        return null;
    }

    Vector2 RejoinPoint(Unit t) => t.Garrisoned ? t.GarrisonBuilding.DoorToward(Anchor) : t.Anchor;

    /// <summary>Follow the company and fall in once there. Called by Battle after the units have stepped, as it can remove this unit.</summary>
    public void TickRejoin()
    {
        if (!Rejoining || AliveSoldiers == 0) return;
        var t = RejoinTarget();
        var problem = RejoinProblem(t);     // it may have gone into a building, or others got there first
        if (problem != null) { HaltIfMarching(); Rejoining = false; Battle.I.Notify(problem); return; }
        if (t.DistanceToSoldiers(Anchor) <= FrontageM * 0.5f + RejoinReachM) { t.Absorb(this); return; }
        Order = OrderKind.Move; OrderPos = RejoinPoint(t);
    }

    /// <summary>Where the living soldier of this unit nearest p stands, runners aside (the unit's centre if nobody is left).</summary>
    public Vector2 NearestSoldier(Vector2 p)
    {
        var pool = Battle.I.Soldiers; float best = float.MaxValue; var at = Anchor;
        foreach (var id in Ids)
        {
            if (!pool.Alive[id] || IsRunner(id)) continue;
            var s = new Vector2(pool.X[id], pool.Z[id]); float d = (s - p).LengthSquared();
            if (d < best) { best = d; at = s; }
        }
        return at;
    }

    /// <summary>Distance from p to the nearest living soldier of this unit, runners aside.</summary>
    public float DistanceToSoldiers(Vector2 p) => (NearestSoldier(p) - p).Length();

    /// <summary>Take every soldier of d (wounds, infection and the fallen on its roll included) into this unit, which keeps its own
    /// orders, position and fire order. d is removed from the battle.</summary>
    void Absorb(Unit d)
    {
        var pool = Battle.I.Soldiers;
        d.LeaveTrench(); d.LeaveBuilding(); d.StopSound();
        var live = Enumerable.Range(0, Ids.Length).Where(k => pool.Alive[Ids[k]]).ToArray();
        var joining = d.Ids.Where(i => pool.Alive[i]).ToArray();
        bool windows = Order == OrderKind.Garrison && _windowSlots != null;
        if (windows)
        {
            // the living keep their windows, the fallen give theirs up, the newcomers get free ones
            var held = live.Select(k => _windowSlots[Mathf.Min(k, _windowSlots.Length - 1)]).ToArray();
            GarrisonBuilding.Keep(this, held);
            _windowSlots = held.Concat(GarrisonBuilding.ReserveMore(this, joining.Length)).ToArray();
        }
        Ids = live.Select(k => Ids[k]).Concat(joining)
                  .Concat(Ids.Where(i => !pool.Alive[i])).Concat(d.Ids.Where(i => !pool.Alive[i])).ToArray();
        foreach (var id in d.Ids) pool.Transfer(id, this);
        d.HandOverRunners(this);
        Fatigue = (Fatigue * live.Length + d.Fatigue * joining.Length) / Mathf.Max(1, live.Length + joining.Length);
        _count += d._count; AliveSoldiers = live.Length + joining.Length;
        Kills += d.Kills;
        Ammo = Mathf.Min(Ammo + d.Ammo, MaxAmmo);
        Offsets = BuildOffsets();
        _ring.Mesh = RingMesh();
        foreach (var l in new[] { _l0, _l1, _l2 }) l.Cap = Mathf.Max(l.Cap, _count);
        if (InTrenchSlotsActive) { ComputeTrenchSlots(OccupyTrench); AssignTrenchSlots(OccupyTrench); }
        else if (!windows) ReassignSlots();

        d.Ids = System.Array.Empty<int>(); d.AliveSoldiers = 0; d.Active = false; d.Rejoining = false;
        Battle.I.Units.Remove(d);
        SupplyHub.OnMerge(d, this);
        Battle.I.NotifyMerged(d, this);
        d.QueueFree();
    }

    bool Garrisoned => Order == OrderKind.Garrison && InBuilding && GarrisonBuilding != null;

    /// <summary>Where a shot at target leaves from: the window facing it when garrisoned, else the unit's centre.</summary>
    Vector2 FireOrigin(Vector2 target) => Garrisoned ? GarrisonBuilding.WindowToward(target) : _fireFrom;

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

    /// <summary>Put the unit and all its soldiers at p at once, facing heading (tests only).</summary>
    public void PlaceAt(Vector2 p, float heading)
    {
        OrderMove(p);
        Order = OrderKind.Idle; Anchor = p; Heading = heading; _runners.Clear(); StopSound();
        var pool = Battle.I.Soldiers;
        for (int k = 0; k < Ids.Length; k++) { var s = FormationSlot(k); pool.X[Ids[k]] = s.X; pool.Z[Ids[k]] = s.Y; }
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
        if (alive == 0) { StopSound(); StopSteps(); return; }
        TickSteps(dt, alive);
        Ammo = Mathf.Min(Ammo, MaxAmmo);
        TickRunners(dt, now);
        TickFatigue(dt, now);
        if (!Waking && !Asleep) TickWire(dt, alive);
        _pace = 1f;
        if (Order is OrderKind.Idle or OrderKind.Bound || InTrench || InBuilding) EndMarch();

        // order movement of the anchor (men just roused aren't going anywhere yet)
        if (!Waking) switch (Order)
        {
            case OrderKind.Move:
                {
                    float stepLen = _stats.MoveSpeedMps * Cohesion() * PaceScale * dt;
                    // along a route round any buildings in the way (NavPath), not straight into their walls
                    if (FollowRoute(OrderPos, stepLen, now, out var dir))
                    {
                        Order = OrderKind.Idle; _route = null;
                        if (_hasFinal) { Heading = _finalHeading; _hasFinal = false; ReassignSlots(); }
                    }
                    else if (dir != Vector2.Zero)
                    {
                        float target = Mathf.Atan2(dir.X, dir.Y);
                        Heading = Mathf.LerpAngle(Heading, _hasFinal && (OrderPos - Anchor).Length() < 30f ? _finalHeading : target, Mathf.Min(1f, dt * 2f));
                    }
                    break;
                }
            case OrderKind.Bound: TickBound(dt); break;
            case OrderKind.Occupy:
                {
                    var d = OrderPos - Anchor;
                    float dist = d.Length();
                    float stepLen = _stats.MoveSpeedMps * PaceScale * dt;
                    if (dist > 4f)
                    {
                        // a long way by road: march in formation, then file into the trench once off the road
                        bool was = RoadAhead;
                        FollowRoute(OrderPos, stepLen, now, out var dir);
                        if (RoadAhead && dir != Vector2.Zero) Heading = Mathf.LerpAngle(Heading, Mathf.Atan2(dir.X, dir.Y), Mathf.Min(1f, dt * 2f));
                        if (RoadAhead != was) { if (was) AssignTrenchSlots(OccupyTrench); else if (!InColumn) ReassignSlots(); }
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
                            if (!RoadAhead && UpdateSide(OccupyTrench, false)) { ComputeTrenchSlots(OccupyTrench); AssignTrenchSlots(OccupyTrench); }
                        }
                    }
                    if (Digging && !Asleep && OccupyTrench != null && IsInstanceValid(OccupyTrench))
                    {
                        // each unit digs its own stretch, so a long trench deepens faster the more units work on it
                        float share = Mathf.Min(1f, alive / t_Soldiers(OccupyTrench));
                        _digAcc += dt / _stats.DigTimeS * share * PaceScale;
                        if (_digAcc >= 0.04f || OccupyTrench.Depth + _digAcc >= 1f)
                        {
                            OccupyTrench.Depth = Mathf.Min(1f, OccupyTrench.Depth + _digAcc); _digAcc = 0f;
                        }
                        if (OccupyTrench.Depth >= 1f) Digging = false;
                    }
                    break;
                }
            case OrderKind.Garrison:
                {
                    var b = GarrisonBuilding;
                    if (b == null || !IsInstanceValid(b)) { EvictFromBuilding(); break; }
                    if (!InBuilding)
                    {
                        var d = _door - Anchor;
                        float dist = d.Length(), stepLen = _stats.MoveSpeedMps * PaceScale * dt;
                        if (dist > 1f)
                        {
                            FollowRoute(_door, stepLen, now, out var dir);
                            if (dir != Vector2.Zero) Heading = Mathf.LerpAngle(Heading, Mathf.Atan2(dir.X, dir.Y), Mathf.Min(1f, dt * 2f));
                        }
                        // in once most soldiers are at their windows
                        int near = 0, cnt = 0;
                        for (int k = 0; k < Ids.Length; k++)
                        {
                            int id = Ids[k]; if (!pool.Alive[id]) continue; cnt++;
                            if ((new Vector2(pool.X[id], pool.Z[id]) - SlotWorld(k)).LengthSquared() < 2.25f) near++;
                        }
                        if (cnt > 0 && near * 2 >= cnt)
                        {
                            InBuilding = true;
                            Anchor = new Vector2(b.GlobalPosition.X, b.GlobalPosition.Z);
                        }
                    }
                    break;
                }
        }

        // individual soldiers walk toward their slots
        float walk = _stats.MoveSpeedMps * 1.1f * _pace * dt, run = _stats.MoveSpeedMps * _stats.RunMultiplier * _pace * dt;
        float lagSum = 0f; int lagN = 0;
        if (_stuckT == null || _stuckT.Length != Ids.Length)
        {
            _stuckT = new float[Ids.Length]; _routeT = new float[Ids.Length]; _reach = new float[Ids.Length]; _losBlocked = new bool[Ids.Length];
            _sRoute = new List<Vector2>[Ids.Length]; _sRouteI = new int[Ids.Length]; _sRouteAt = new double[Ids.Length];
            System.Array.Fill(_reach, 1f); _losT = 0f;
        }
        // every half second: which places in the formation fall inside a building, and which soldiers have a building
        // between them and their place
        _losT -= dt;
        bool pass = _losT <= 0f;
        if (pass) _losT = 0.5f;
        bool formation = OpenFormation;
        for (int k = 0; k < Ids.Length; k++)
        {
            int id = Ids[k];
            if (!pool.Alive[id] || IsRunner(id)) continue;
            float x = pool.X[id], z = pool.Z[id];
            // garrisoning: soldiers make for the door, and once close to the walls go straight in to their windows
            bool direct = false;
            if (Order == OrderKind.Garrison && GarrisonBuilding != null)
            {
                if (GarrisonBuilding.DistanceOutside(new Vector2(x, z)) <= GarrisonEnterM) { direct = true; _routeT[k] = 0f; }
            }
            // standing inside a building's walls (coming out, or on rubble): walk out freely, but only out. If his
            // place in the formation is itself inside a building he heads for the unit's centre (always clear ground)
            // instead, so a unit marching past or out of a building never leaves soldiers standing in it.
            bool walkOut = false;
            if (!direct && BuildingIndex.At(x, z) != null) { direct = true; walkOut = true; _routeT[k] = 0f; }
            var s = SlotWorld(k);
            // not at the walls yet: march in formation with the unit, then file in through the door once it's there
            if (Order == OrderKind.Garrison && !direct) s = InBuilding ? _door : (Anchor - _door).LengthSquared() > 15f * 15f ? FormationSlot(k) : _door;
            // a place in the open-ground formation that falls inside a building moves in toward the unit's centre to just
            // outside the walls, so nobody is sent to stand in a house he wasn't ordered into (or left pressed against it)
            if (formation && !walkOut)
            {
                var centre = CentreOf(k);
                if (pass) _reach[k] = Walls.OutsideFraction(centre, s);
                s = centre + (s - centre) * _reach[k];
            }
            if (walkOut) { var tb = BuildingIndex.At(s.X, s.Y); if (tb != null) s = tb.PushedOut(s, 1f); }
            if (!direct) s = River.SoldierGoal(new Vector2(x, z), s, Anchor);
            float dx = s.X - x, dz = s.Y - z;
            float d2 = dx * dx + dz * dz;
            lagSum += Mathf.Sqrt(d2); lagN++;
            if (!direct)
            {
                if (pass) _losBlocked[k] = d2 > 9f && !Walls.Clear(new Vector2(x, z), s);
                if (_losBlocked[k] || _routeT[k] > 0f)
                {
                    // a building between him and his place: go round it by a short route of his own (NavPath)
                    _routeT[k] -= dt;
                    if (SoldierRoute(k, new Vector2(x, z), s, now, out var w))
                    {
                        float ddx = w.X - x, ddz = w.Y - z, dl = Mathf.Sqrt(ddx * ddx + ddz * ddz);
                        if (dl > 0.01f)
                        {
                            float step = Mathf.Min(run * River.Pace(x, z, NeedsBridge), dl), x0 = x, z0 = z;     // no slope: he has a gap to make up
                            Walls.Move(ref x, ref z, ddx / dl * step, ddz / dl * step);
                            // wedged in a corner where two walls meet: step off whichever way is open, nearest his way first
                            if ((x - x0) * (x - x0) + (z - z0) * (z - z0) < 0.01f * step * step)
                                Walls.StepAny(ref x, ref z, new Vector2(ddx, ddz) / dl, step);
                            River.KeepDry(ref x, ref z, x0, z0);
                            pool.X[id] = x; pool.Z[id] = z;
                        }
                        continue;
                    }
                    _routeT[k] = 0f;
                }
                else _sRoute[k] = null;
            }
            if (d2 < 0.01f) continue;
            float d = Mathf.Sqrt(d2);
            float m = Mathf.Min((d > 2.5f ? run : walk) * (0.94f + 0.12f * ((k * 37) % 17) / 16f) * River.Pace(x, z, NeedsBridge), d) / d;
            float ox = x, oz = z;
            if (direct) { x += dx * m; z += dz * m; }
            else Walls.Move(ref x, ref z, dx * m, dz * m);
            // only a soldier sent into a building goes inside one: anyone else who'd step over a wall stops at it
            if (!walkOut && !(direct && Order == OrderKind.Garrison))
            {
                var wb = BuildingIndex.At(x, z);
                if (wb != null) { var q = wb.PushedOut(new Vector2(x, z), 0.3f); x = q.X; z = q.Y; }
            }
            River.KeepDry(ref x, ref z, ox, oz);     // nor into deep water
            pool.X[id] = x; pool.Z[id] = z;
            float mv2 = (x - ox) * (x - ox) + (z - oz) * (z - oz), want2 = (d * m) * (d * m);
            if (!direct && d > 3f && mv2 < 0.05f * want2) { _stuckT[k] += dt; if (_stuckT[k] > 0.4f) { _stuckT[k] = 0f; _routeT[k] = 3f; } }
            else _stuckT[k] = 0f;
        }

        _lag = lagN > 0 ? lagSum / lagN : 0f;
        TickFire(dt, now, alive);
    }

    float _lag;
    float[] _stuckT, _routeT, _reach;
    bool[] _losBlocked;
    float _losT;
    List<Vector2>[] _sRoute; int[] _sRouteI; double[] _sRouteAt;
    const int SoldierRouteExpand = 8000;   // 1.5 m cells searched for one soldier's way round buildings (about a 135 m square)

    /// <summary>Soldier k's next waypoint on his own way round the buildings between p and his place s, re-planned when
    /// his place has moved where the end of it can't follow. False once he's at the end (he then walks straight).</summary>
    bool SoldierRoute(int k, Vector2 p, Vector2 s, double now, out Vector2 w)
    {
        var r = _sRoute[k];
        if (r != null && (r[^1] - s).LengthSquared() > 1f)
        {
            // his place has moved on: keep to the same way round (no dithering between the two sides of a house) by moving
            // the end of the route, as long as the last leg still runs clear
            var from = r.Count >= 2 && _sRouteI[k] < r.Count - 1 ? r[^2] : p;
            if (Walls.Clear(from, s)) r[^1] = s;
            else if ((r[^1] - s).LengthSquared() > 64f) r = null;
        }
        if (r == null || now - _sRouteAt[k] > 8.0)
        {
            r = _sRoute[k] = NavPath.FindFine(p, s, SoldierRouteExpand); _sRouteI[k] = 0; _sRouteAt[k] = now;
        }
        while (_sRouteI[k] < r.Count && (r[_sRouteI[k]] - p).LengthSquared() < 1f) _sRouteI[k]++;
        if (_sRouteI[k] >= r.Count) { w = s; _sRoute[k] = null; return false; }
        w = r[_sRouteI[k]];
        return true;
    }

    // ---- the anchor's route round buildings (NavPath)
    /// <summary>Whether it goes round zombies near its route (ZombieAvoider). Trucks and distribution teams.</summary>
    protected virtual bool AvoidsZombies => false;
    /// <summary>How far ahead it looks for them.</summary>
    protected virtual float AvoidLookM => 150f;
    readonly ZombieAvoider _avoid = new();
    /// <summary>Sim time since which zombies have kept it from going on, or -1.</summary>
    protected double HeldSince => Order == OrderKind.Move ? _avoid.HeldSince : -1;

    List<Vector2> _route; int _routeI; Vector2 _routeGoal; double _routeAt;

    /// <summary>Move the anchor up to stepLen along a route to goal, planned round buildings and re-planned when the goal
    /// moves (a rejoining detachment following its company). True once it is at the end of the route.</summary>
    bool FollowRoute(Vector2 goal, float stepLen, double now, out Vector2 dir)
    {
        dir = Vector2.Zero;
        if (_route == null || ((goal - _routeGoal).LengthSquared() > 25f && now - _routeAt > 1.0))
        {
            _route = NavPath.FindFastest(Anchor, goal, _stats.RoadSpeed, NeedsBridge); _routeI = 0; _routeGoal = goal; _routeAt = now;
            PlanMarch();
        }
        float usual = stepLen;
        stepLen *= River.Pace(Anchor.X, Anchor.Y, NeedsBridge);
        if (RoadNet.On(Anchor)) { _pace = Mathf.Max(0.1f, _stats.RoadSpeed); stepLen *= _pace; }
        if (AvoidsZombies)
        {
            var at = Anchor;
            _avoid.Wheels = NeedsBridge;
            var did = _avoid.Steer(ref at, _route, _routeI, stepLen, AvoidLookM, false, now, out dir);
            if (did == ZombieAvoider.Result.Avoided) { Anchor = at; return false; }
            if (did == ZombieAvoider.Result.Replan) { _route = null; return FollowRoute(goal, usual, now, out dir); }
        }
        if (_route.Count > _routeI) stepLen *= Topography.Pace(Anchor, _route[_routeI] - Anchor, NeedsBridge);
        bool there = Advance(stepLen, out dir);
        NoteTrail();
        _column = !there && OnFoot && FrontageM > ColumnWiderM && _legRoad[_routeI];
        return there;
    }

    bool Advance(float stepLen, out Vector2 dir)
    {
        dir = Vector2.Zero;
        while (true)
        {
            var w = _route[_routeI];
            var d = w - Anchor; float dist = d.Length();
            if (dist > 1e-4f) dir = d / dist;
            if (dist > stepLen) { Anchor += dir * stepLen; return false; }
            Anchor = w; stepLen -= dist;
            if (_routeI >= _route.Count - 1) return true;
            _routeI++;
        }
    }
    /// <summary>PLACEHOLDER: soldiers this close to the walls of the building they're garrisoning walk straight in.</summary>
    const float GarrisonEnterM = 11f;      // must be more than the door distance (Building.DoorToward, 9 m)
    /// <summary>The anchor slows down when the soldiers are straggling, so the unit keeps together on the march.</summary>
    float Cohesion() => 1f;   // stragglers run to catch up (RunMultiplier) instead of slowing the unit

    /// <summary>Hand out formation slots so soldiers don't cross each other when the unit turns.</summary>
    void ReassignSlots()
    {
        if (Ids.Length == 0 || Battle.I == null) return;
        var pool = Battle.I.Soldiers;
        float s = Mathf.Sin(Heading), c = Mathf.Cos(Heading);
        var alive = Ids.Where(i => pool.Alive[i]).ToList();
        if (Spread) Offsets = SkirmishOffsets(alive.Count);
        var dead = Ids.Where(i => !pool.Alive[i]);
        float Fwd(int i) => (pool.X[i] - Anchor.X) * s + (pool.Z[i] - Anchor.Y) * c;
        float Rgt(int i) => (pool.X[i] - Anchor.X) * c - (pool.Z[i] - Anchor.Y) * s;
        alive.Sort((a, b) => Fwd(b).CompareTo(Fwd(a)));
        int perRank = Spread ? SkirmishShape(alive.Count).perRow : Mathf.CeilToInt(_count / (float)EffRanks);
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
    float _areaStop = -1f;          // >= 0: area fire is blocked this far along the line to FirePos
    int _facing;                    // garrison: soldiers at windows facing the current target
    public int RoundsFired;         // rounds fired so far, each costing one of Ammo (tests / debugging)
    Vector2 _fireFrom;              // the middle of the men who are firing
    /// <summary>How far it can shoot from where it stands: farther from high ground, less from a hollow.</summary>
    public float ReachM => _stats.RangeM * Topography.RangeScale(Anchor);
    /// <summary>Somewhere it can shoot from: standing on open ground, in its trench, at the windows of its building, or moving by
    /// halves with one of them covering. Units don't fire on the march or while still getting into position.</summary>
    protected bool Settled => Order is OrderKind.Idle or OrderKind.Bound || (Order == OrderKind.Occupy && InTrench) || Garrisoned;
    protected bool CanFireNow => Fire != FireOrder.HoldFire && Settled && !Resting && !Waking;

    /// <summary>Garrison: how many soldiers are at windows on the walls facing p (only they can fire at it).</summary>
    int WindowsFacing(Vector2 p)
    {
        var pool = Battle.I.Soldiers; var b = GarrisonBuilding;
        int n = 0;
        for (int k = 0; k < Ids.Length && k < _windowSlots.Length; k++)
        {
            if (!pool.Alive[Ids[k]] || IsRunner(Ids[k])) continue;
            var (sp, nrm) = b.Slot(_windowSlots[k]);
            if (nrm.Dot(p - sp) > 0f) n++;
        }
        return n;
    }

    protected virtual void TickFire(float dt, double now, int alive)
    {
        var horde = Battle.I.Horde; var rng = Battle.I.Rng;
        if (Skirmishing) { TickSkirmishFire(dt, now, alive); return; }
        bool shooting = false;
        _fireFrom = Anchor;
        if (CanFireNow && Ammo >= 1f)
        {
            _targetCool -= dt;
            if (_targetCool <= 0f)
            {
                _targetCool = 0.25f;
                if (Fire == FireOrder.AtPoint)
                {
                    horde.GatherNear(FirePos, Mathf.Max(_stats.FireAreaRadiusM, OrderRadius), 64, Targets);
                    Targets.RemoveAll(i => (horde.PosOf(i) - _fireFrom).Length() > ReachM);
                }
                else
                {
                    horde.GatherNear(_fireFrom, ReachM, 64, Targets);
                }
                // line of sight: units only engage zombies somebody can see (fog of war)
                // direct fire: relief, ramparts, piles, trees and buildings between us and the target stop the bullet.
                // The gather can return hundreds of zombies; shots go at the closest, so test nearest-first and stop once
                // there are enough clear ones to keep firing between scans.
                var vis = Battle.I.Vision;
                _scan.Clear();
                foreach (var i in Targets) { var p = horde.PosOf(i); _scan.Add(((p - _fireFrom).LengthSquared(), i)); }
                _scan.Sort((a, b) => a.d2.CompareTo(b.d2));
                Targets.Clear();
                foreach (var (_, i) in _scan)
                {
                    if (Targets.Count >= MaxClearTargets) break;
                    var p = horde.PosOf(i);
                    var o = FireOrigin(p);
                    if (horde.Seen(i, vis) && vis.ShotClear(o.X, o.Y, p.X, p.Y, out _)) Targets.Add(i);
                }
                _areaStop = -1f;
                if (Fire == FireOrder.AtPoint) { var o = FireOrigin(FirePos); if (!vis.ShotClear(o.X, o.Y, FirePos.X, FirePos.Y, out _areaStop)) { } }
                // garrison: only the soldiers at windows on the side facing the enemy can shoot
                if (Garrisoned)
                {
                    Vector2 face = Fire == FireOrder.AtPoint ? FirePos : (Targets.Count > 0 ? horde.PosOf(Targets[0]) : Anchor);
                    _facing = WindowsFacing(face);
                }
            }
            // "Fire" at a point shoots at that area whether or not anything is in it (suppressive / bait fire).
            // "Hold position" only fires when a zombie is in range.
            bool areaFire = Fire == FireOrder.AtPoint && (FirePos - _fireFrom).Length() <= ReachM;
            if (Targets.Count > 0 || areaFire)
            {
                int shooters = _stats.RatePerSoldier ? (Garrisoned ? _facing : alive - RunnersOut) : 1;
                _shotAccum += shooters * _stats.ShotsPerMinute / 60f * dt;
                int n = (int)_shotAccum;
                _shotAccum -= n;
                n = Mathf.Min(n, (int)Ammo);
                for (int s = 0; s < n; s++)
                {
                    shooting = true;
                    Vector2 aim = FirePos;
                    if (OrderRadius > 0f)
                    {
                        // an area, not a point: bursts are sprayed over the whole disc
                        float aa = rng.Randf() * Mathf.Tau, rr = Mathf.Sqrt(rng.Randf()) * OrderRadius;
                        aim += new Vector2(Mathf.Cos(aa), Mathf.Sin(aa)) * rr;
                    }
                    // each shot is one man's: the next in turn along the unit, from where he stands
                    bool own = _stats.RatePerSoldier && !Garrisoned;
                    var from = own ? NextShooter() : _fireFrom;
                    int z = -1;
                    // default aim: the live zombie closest to him
                    float best = float.MaxValue;
                    for (int ti = Targets.Count - 1; ti >= 0; ti--)
                    {
                        int c = Targets[ti];
                        if (!horde.IsAlive(c)) { Targets.RemoveAt(ti); continue; }
                        float d2 = (horde.PosOf(c) - from).LengthSquared();
                        if (d2 < best) { best = d2; z = c; }
                    }
                    if (z >= 0) aim = horde.PosOf(z);
                    else if (!areaFire) break;
                    RoundsFired++; Ammo -= 1f;
                    // at a window it is the man on a wall that faces the target; a single gun fires from where it stands
                    if (!own) from = Garrisoned && _stats.RatePerSoldier ? NextShooter(aim) : FireOrigin(aim);
                    bool hit = z >= 0 && rng.Randf() < _stats.HitChanceAt((aim - from).Length()) * AimScale * Topography.PlungeScale(from, aim);
                    var tip = aim;
                    if (z < 0 && _areaStop >= 0f) { var dd = aim - from; tip = from + dd.Normalized() * _areaStop; }
                    Tracer(from, tip, z >= 0 && !hit);
                    if (hit) Shoot(z, _stats.Damage);
                }
            }
        }
        UpdateSound(shooting, now, !_stats.RatePerSoldier ? 1 : alive);
    }

    /// <summary>Zombies this unit has killed for good (one knocked down to crawl isn't dead yet).</summary>
    public int Kills;
    int _shooter;

    /// <summary>Damage zombie z, counting it if that finished it off.</summary>
    protected void Shoot(int z, float dmg) { if (Battle.I.Horde.Damage(z, dmg)) Kills++; }

    /// <summary>Where the next shot leaves from: the men take turns, a few places apart, so fire ripples all over the unit.
    /// Garrisoned, only a man at a window facing target.</summary>
    Vector2 NextShooter(Vector2? target = null)
    {
        var pool = Battle.I.Soldiers; int n = Ids.Length;
        int stride = n % 37 == 0 ? 1 : 37;      // visits everyone once before anyone fires again
        for (int tries = 0; tries < n; tries++)
        {
            _shooter = (_shooter + stride) % n;
            int id = Ids[_shooter];
            if (!pool.Alive[id] || IsRunner(id)) continue;
            if (target is Vector2 at && Garrisoned)
            {
                var (sp, nrm) = GarrisonBuilding.Slot(_windowSlots[Mathf.Min(_shooter, _windowSlots.Length - 1)]);
                if (nrm.Dot(at - sp) <= 0f) continue;
                return sp;
            }
            return new Vector2(pool.X[id], pool.Z[id]);
        }
        return target is Vector2 t ? FireOrigin(t) : _fireFrom;
    }

    /// <summary>Draw one bullet on its way; a miss flies on past where it was aimed.</summary>
    static void Tracer(Vector2 from, Vector2 to, bool miss)
    {
        var T = Terrain.Instance;
        if (miss)
        {
            var d = (to - from).Normalized();
            to += d * (float)GD.RandRange(6.0, 30.0) + new Vector2(-d.Y, d.X) * (float)GD.RandRange(-2.5, 2.5);
        }
        Battle.I.AddTracer(new Vector3(from.X, T.HeightAt(from.X, from.Y) + 1.4f, from.Y), new Vector3(to.X, T.HeightAt(to.X, to.Y) + 1f, to.Y));
    }

    protected void UpdateSound(bool shooting, double now, int count) => UpdateSound(_stats.FireSound, shooting, now, count);

    /// <summary>Keep the unit's noise going while it is making it (firing, or a truck's engine).</summary>
    protected void UpdateSound(SoundProfile noise, bool shooting, double now, int count)
    {
        if (shooting) _lastShot = now;
        bool active = now - _lastShot < 0.8;
        var sound = Battle.I.Sound;
        var T = Terrain.Instance;
        var pos = new Vector3(Anchor.X, T.HeightAt(Anchor.X, Anchor.Y) + 1.5f, Anchor.Y);
        if (active && _snd == null && noise != null)
        {
            _snd = sound.Begin(pos, noise, count); _sndCount = count;
        }
        // not while its map is still being worked out: at high game speed a moving source would start it over for ever and never be heard
        else if (active && _snd != null && !_snd.Dirty && (count != _sndCount || (new Vector2(_snd.Pos.X, _snd.Pos.Z) - Anchor).LengthSquared() > 400f))
        {
            sound.Move(_snd, pos, count, noise); _sndCount = count;
        }
        else if (!active && _snd != null) StopSound();
    }

    /// <summary>The noise of men on the march, apart from whatever else the unit is making.</summary>
    void TickSteps(float dt, int alive)
    {
        if (!Walks) return;
        bool walking = _wasSet && (Anchor - _wasAt).LengthSquared() > 0.04f * dt * dt;      // faster than 0.2 m/s
        _wasAt = Anchor; _wasSet = true;
        if (!walking) { StopSteps(); return; }
        var sound = Battle.I.Sound;
        var pos = new Vector3(Anchor.X, Terrain.Instance.HeightAt(Anchor.X, Anchor.Y) + 0.5f, Anchor.Y);
        _footsteps ??= GD.Load<SoundProfile>("res://data/sound_footsteps.tres");
        if (_steps == null) _steps = sound.Begin(pos, _footsteps, alive);
        // as for other moving noises: not while its map is still being worked out
        else if (!_steps.Dirty && (new Vector2(_steps.Pos.X, _steps.Pos.Z) - Anchor).LengthSquared() > 400f) sound.Move(_steps, pos, alive, _footsteps);
    }

    protected void StopSteps()
    {
        if (_steps != null) { Battle.I.Sound.End(_steps); _steps = null; }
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
            if (_label != null) { _label.Text = $"{UnitName} [{AliveSoldiers}]{(Resting ? " zz" : "")}"; _label.Visible = AliveSoldiers > 0 && !QuietLabel; }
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
            // men running back turn round
            float face = Withdrawing && Bounding && !Stopped(k) ? Heading + Mathf.Pi : Heading;
            if (d2 < l0) _l0.Add(x, y, z, 1, 1, 1, face, c);
            else if (d2 < l1) _l1.Add(x, y + 0.875f, z, 1, 1, 1, face, c);
            else
            {
                float s = Mathf.Clamp(Mathf.Sqrt(d2) / 150f, 1f, 14f);   // far soldiers are scaled up so they stay visible, like Total War blobs
                _l2.Add(x, y + 0.875f * s, z, s, s, s, face, c);
            }
        }
        _l0.Commit(); _l1.Commit(); _l2.Commit();
    }
}
