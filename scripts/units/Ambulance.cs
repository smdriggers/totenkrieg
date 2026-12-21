using System.Collections.Generic;
using System.Linq;
using Godot;

/// <summary>
/// An ambulance truck. Deployed where it stands it is a forward hospital: stretcher parties of two go out from it on their own to
/// men who are down within reach and carry them in (see Casualties). Its crew is the two drivers and the bearers.
/// </summary>
[Tool, GlobalClass]
public partial class Ambulance : Unit
{
    public const float ReachM = 400f;
    const float EmptyMps = 3f, LadenMps = 2f;       // PLACEHOLDER
    const int Drivers = 2;

    class Party
    {
        public List<int> Ids;
        public Casualties.Man Man;
        public List<Vector2> Route; public int Leg; public Vector2 Goal;
        public Vector2 At;
        public readonly ZombieAvoider Avoid = new();
    }
    readonly List<Party> _parties = new();
    readonly HashSet<int> _out = new();
    float _lookT;

    public bool Deployed { get; private set; }
    public int Patients => Battle.I == null ? 0 : Battle.I.Casualties.All.Count(m => m.Ward == this);
    public int PartiesOut => _parties.Count(p => p.Man != null);

    public override bool OnFoot => false;
    public override bool Armed => false;
    public override bool CrewRides => true;
    protected override bool NeedsBridge => true;
    protected override bool Walks => false;
    protected override bool AvoidsZombies => true;
    protected override float PortraitCrewM => 2.2f;
    public override bool IsRunner(int id) => _out.Contains(id);       // bearers on foot go their own way
    public override void OrderDigIn() { }
    public override void OrderOccupy(Trench t, float dAlong = -1f) { }
    public override void OrderDigOn(Trench t, float dAlong) { }
    public override bool CanGarrison(Building b) => false;
    public override void OrderFireAt(Vector2 p, float radius = 0f) { }
    public override void OrderFireAtWill() { }

    // its supplies (kept like anyone's ammunition) go on the patients; trucks and hub teams refill them
    public override bool UsesSupplies => true;
    public const float HealCost = 5f, PutDownCost = 1f;        // supplies a man
    public int Waiting => Battle.I == null ? 0 : Battle.I.Casualties.All.Count(m => m.Ward == this && !m.Paid);
    /// <summary>Take cost supplies if there are that many.</summary>
    public bool Spend(float cost)
    {
        float rounds = cost * Stats.RoundsPerSupply;
        if (Ammo < rounds) return false;
        Ammo -= rounds;
        return true;
    }

    MeshInstance3D _reachRing;

    public override void _Ready()
    {
        base._Ready();
        _reachRing = RangeRing.Make("HospitalRing", ReachM, new Color(0.9f, 0.35f, 0.3f, 0.35f));
        AddChild(_reachRing);
        BuildTent();
    }

    Node3D _tent;
    const float TentAsideM = 7f;

    /// <summary>Greybox of the hospital, put up beside the ambulance while it is deployed: a ridge tent with red crosses, a flag
    /// and a few cots outside.</summary>
    void BuildTent()
    {
        _tent = new Node3D { Name = "Hospital", Visible = false, Position = new Vector3(TentAsideM, 0f, 0f) };
        AddChild(_tent);
        var canvas = new StandardMaterial3D { AlbedoColor = new Color(0.86f, 0.84f, 0.76f) };
        var red = new StandardMaterial3D { AlbedoColor = new Color(0.75f, 0.08f, 0.08f) };
        var wood = new StandardMaterial3D { AlbedoColor = new Color(0.45f, 0.36f, 0.24f) };
        void Part(Mesh m, Vector3 p, Material mat, Vector3 rotDeg = default) =>
            _tent.AddChild(new MeshInstance3D { Mesh = m, Position = p, MaterialOverride = mat, RotationDegrees = rotDeg });
        const float Wide = 6f, Long = 8f, Wall = 1.6f, Roof = 1.8f;
        Part(new BoxMesh { Size = new Vector3(Wide, Wall, Long) }, new Vector3(0, Wall * 0.5f, 0), canvas);
        Part(new PrismMesh { Size = new Vector3(Wide + 0.4f, Roof, Long + 0.2f) }, new Vector3(0, Wall + Roof * 0.5f, 0), canvas);
        // a cross lying on each slope of the roof, where it can be seen from above
        float pitch = Mathf.RadToDeg(Mathf.Atan2(Roof, (Wide + 0.4f) * 0.5f));
        foreach (float side in new[] { -1f, 1f })
        {
            var at = new Vector3(side * (Wide + 0.4f) * 0.25f, Wall + Roof * 0.5f + 0.08f, 0);
            var tilt = new Vector3(0, 0, -side * pitch);
            Part(new BoxMesh { Size = new Vector3(2.4f, 0.06f, 0.7f) }, at, red, tilt);
            Part(new BoxMesh { Size = new Vector3(0.7f, 0.06f, 2.4f) }, at, red, tilt);
        }
        // the way in, at one end
        Part(new BoxMesh { Size = new Vector3(1.4f, 1.5f, 0.05f) }, new Vector3(0, 0.75f, -Long * 0.5f - 0.03f), wood);
        Part(new BoxMesh { Size = new Vector3(0.1f, 5f, 0.1f) }, new Vector3(Wide * 0.5f + 0.6f, 2.5f, -Long * 0.5f), wood);
        var flag = new Vector3(Wide * 0.5f + 1.45f, 4.4f, -Long * 0.5f);
        Part(new BoxMesh { Size = new Vector3(1.6f, 1.1f, 0.04f) }, flag, canvas);
        Part(new BoxMesh { Size = new Vector3(0.8f, 0.24f, 0.07f) }, flag, red);
        Part(new BoxMesh { Size = new Vector3(0.24f, 0.8f, 0.07f) }, flag, red);
        for (int k = 0; k < 3; k++) Part(new BoxMesh { Size = new Vector3(2f, 0.45f, 0.8f) }, new Vector3(Wide * 0.5f + 1.6f, 0.25f, -1.6f + k * 1.6f), canvas);
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        if (_reachRing != null) _reachRing.Visible = Active && Selected && Deployed && AliveSoldiers > 0;
        if (_tent == null) return;
        _tent.Visible = Deployed && AliveSoldiers > 0;
        if (!_tent.Visible) return;
        var p = _tent.GlobalPosition;       // on its own ground, not the ambulance's
        _tent.GlobalPosition = new Vector3(p.X, Terrain.Instance.HeightAt(p.X, p.Z), p.Z);
    }

    protected override Vector2[] BuildOffsets()
    {
        var o = new Vector2[SoldierCount];
        for (int k = 0; k < o.Length; k++) o[k] = new Vector2(k % 2 == 0 ? -0.45f : 0.45f, 1.5f - k / 2 * 0.45f);     // a full load: the drivers and six parties
        return o;
    }

    protected override void BuildWeapon()
    {
        // faces local -Z
        var body = new StandardMaterial3D { AlbedoColor = new Color(0.30f, 0.33f, 0.24f) };
        var canvas = new StandardMaterial3D { AlbedoColor = new Color(0.86f, 0.84f, 0.76f) };
        var red = new StandardMaterial3D { AlbedoColor = new Color(0.75f, 0.08f, 0.08f) };
        var dark = new StandardMaterial3D { AlbedoColor = new Color(0.10f, 0.10f, 0.10f) };
        void Part(Mesh m, Vector3 p, Material mat, Vector3 rotDeg = default) =>
            WeaponRoot.AddChild(new MeshInstance3D { Mesh = m, Position = p, MaterialOverride = mat, RotationDegrees = rotDeg });
        Part(new BoxMesh { Size = new Vector3(1.9f, 0.25f, 5.6f) }, new Vector3(0, 0.85f, 0), body);
        Part(new BoxMesh { Size = new Vector3(1.3f, 0.9f, 1.1f) }, new Vector3(0, 1.35f, -2.3f), body);
        Part(new BoxMesh { Size = new Vector3(1.9f, 1.5f, 1.3f) }, new Vector3(0, 1.7f, -1.15f), body);
        Part(new BoxMesh { Size = new Vector3(2.1f, 1.7f, 3.2f) }, new Vector3(0, 1.85f, 1.2f), canvas);
        // the red cross, on the roof and both sides
        Part(new BoxMesh { Size = new Vector3(0.35f, 0.04f, 1.3f) }, new Vector3(0, 2.72f, 1.2f), red);
        Part(new BoxMesh { Size = new Vector3(1.3f, 0.04f, 0.35f) }, new Vector3(0, 2.72f, 1.2f), red);
        foreach (float x in new[] { -1.07f, 1.07f })
        {
            Part(new BoxMesh { Size = new Vector3(0.04f, 1.1f, 0.32f) }, new Vector3(x, 1.85f, 1.2f), red);
            Part(new BoxMesh { Size = new Vector3(0.04f, 0.32f, 1.1f) }, new Vector3(x, 1.85f, 1.2f), red);
        }
        var wheel = new CylinderMesh { TopRadius = 0.5f, BottomRadius = 0.5f, Height = 0.25f, RadialSegments = 12 };
        foreach (float x in new[] { -0.95f, 0.95f })
            foreach (float z in new[] { -2.0f, 1.6f })
                Part(wheel, new Vector3(x, 0.5f, z), dark, new Vector3(0, 0, 90));
    }

    /// <summary>Become a forward hospital where it stands: the stretcher parties get out.</summary>
    public void Deploy()
    {
        if (Deployed || AliveSoldiers == 0) return;
        base.OrderMove(Anchor);                 // stop where it is
        Order = OrderKind.Idle;
        Deployed = true;
        var pool = Battle.I.Soldiers;
        var bearers = Ids.Where(i => pool.Alive[i]).Skip(Drivers).ToList();
        for (int i = 0; i + 1 < bearers.Count; i += 2)
        {
            var party = new Party { Ids = new List<int> { bearers[i], bearers[i + 1] }, At = Anchor + Vector2.FromAngle(i * 1.3f) * 4f };
            _parties.Add(party);
            foreach (var id in party.Ids) _out.Add(id);
            Place(party);
        }
    }

    /// <summary>The parties get back aboard (whoever they were carrying is left where he is). Patients ride along.</summary>
    public void PackUp()
    {
        if (!Deployed) return;
        Deployed = false;
        foreach (var p in _parties) Drop(p);
        _parties.Clear();
        var pool = Battle.I.Soldiers;
        foreach (var id in _out) { pool.X[id] = Anchor.X; pool.Z[id] = Anchor.Y; }
        _out.Clear();
    }

    public override void OrderMove(Vector2 p) { PackUp(); base.OrderMove(p); }

    void Drop(Party p)
    {
        if (p.Man != null && !p.Man.Gone) { p.Man.Claimed = p.Man.Carried = false; }
        p.Man = null; p.Route = null;
    }

    void Place(Party p)
    {
        var pool = Battle.I.Soldiers;
        for (int k = 0; k < p.Ids.Count; k++)
        {
            if (!pool.Alive[p.Ids[k]]) continue;
            var q = p.At + new Vector2(0f, k * 1.8f - 0.9f);      // a stretcher's length apart
            pool.X[p.Ids[k]] = q.X; pool.Z[p.Ids[k]] = q.Y;
        }
    }

    // unarmed: nothing to fire, but this is where the parties are moved each step
    protected override void TickFire(float dt, double now, int alive)
    {
        if (!Deployed) return;
        var pool = Battle.I.Soldiers; var cas = Battle.I.Casualties;
        _lookT -= dt;
        bool look = _lookT <= 0f;
        if (look) _lookT = 1f;
        for (int n = _parties.Count - 1; n >= 0; n--)
        {
            var p = _parties[n];
            int fit = p.Ids.Count(id => pool.Alive[id]);
            if (fit == 0) { Drop(p); _parties.RemoveAt(n); continue; }
            if (p.Man != null && (p.Man.Gone || fit < 2)) Drop(p);        // one man can't carry a stretcher
            if (p.Man == null && look && fit == 2)
            {
                // the nearest man who can still be got in before it is too late
                Casualties.Man best = null; float bd = float.MaxValue;
                foreach (var m in cas.All)
                {
                    if (m.Claimed || m.Ward != null || m.Gone || (m.At - Anchor).Length() > ReachM) continue;
                    float there = (m.At - p.At).Length();
                    if (there / EmptyMps + (m.At - Anchor).Length() / LadenMps > m.Left) continue;
                    if (there < bd) { bd = there; best = m; }
                }
                if (best != null) { p.Man = best; best.Claimed = true; p.Route = null; }
            }
            var goal = p.Man == null || p.Man.Carried ? Anchor : p.Man.At;
            float near = p.Man == null ? 6f : p.Man.Carried ? 5f : 1.5f;
            if ((goal - p.At).Length() <= near)
            {
                if (p.Man == null) continue;
                if (!p.Man.Carried) p.Man.Carried = true;
                else { cas.Admit(p.Man, this); p.Man = null; }
                p.Route = null;
                continue;
            }
            if (p.Route == null || (goal - p.Goal).LengthSquared() > 4f) { p.Goal = goal; p.Route = NavPath.Find(p.At, goal); p.Leg = 0; }
            float step = (p.Man is { Carried: true } ? LadenMps : EmptyMps) * River.Pace(p.At.X, p.At.Y) * dt;
            var at = p.At;
            var did = p.Avoid.Steer(ref at, p.Route, p.Leg, step, 100f, true, now, out _);
            if (did == ZombieAvoider.Result.Replan) p.Route = null;
            else if (did == ZombieAvoider.Result.Route)
            {
                while (p.Leg < p.Route.Count)
                {
                    var d = p.Route[p.Leg] - at; float l = d.Length();
                    if (l > step) { at += d / l * step; step = 0f; break; }
                    at = p.Route[p.Leg++]; step -= l;
                }
                if (p.Leg >= p.Route.Count) { at = at.MoveToward(goal, step); p.Route = null; }
            }
            p.At = at;
            Place(p);
            if (p.Man is { Carried: true }) p.Man.At = p.At;
        }
    }
}
