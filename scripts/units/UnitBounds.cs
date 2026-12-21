using System.Collections.Generic;
using Godot;

/// <summary>
/// Fire and advance / fire and withdraw: a walking skirmish line. The unit spreads into three staggered rows and each man walks, stops,
/// shoots and walks on in his own time. Advancing, a man comes no nearer to a zombie than the stand-off distance; withdrawing, the men
/// back off to the ordered place and keep facing the enemy. The line stays spread, and each man shoots for himself, until another order.
/// Numbers: UnitStats, group "Skirmish line".
/// </summary>
public partial class Unit
{
    /// <summary>Whether this unit can fight as a skirmish line. Infantry companies only.</summary>
    public virtual bool CanBound => false;
    public bool Bounding => Order == OrderKind.Bound;
    /// <summary>Falling back (false: advancing).</summary>
    public bool Withdrawing { get; private set; }
    /// <summary>In the open skirmish formation, on the way or standing where it arrived.</summary>
    public bool Spread { get; private set; }
    bool Skirmishing => Spread && Order is OrderKind.Bound or OrderKind.Idle;

    class Man
    {
        public float At;                    // how far along the way his place is
        public float Walk, Stop;            // seconds left walking, or stopped to shoot
        public bool Fired, Held;            // has shot during this stop; a zombie ahead is as near as he'll go
        public int Sector;
    }
    readonly Dictionary<int, Man> _men = new();     // by soldier id, so it survives reshuffled slots, splits and merges

    class Sector
    {
        public Vector2 Sum; public int Count;
        public readonly List<int> Targets = new();
    }
    readonly List<Sector> _sectors = new();

    List<Vector2> _bPath; float _bLen, _bMean;      // the way there, round any buildings; the line's average progress
    float _bCheckT, _bAimT;

    const int SkirmishRows = 3;          // at least; a line dragged narrower than that is as many rows deep as it takes
    float _skWidth;                     // the width it was ordered to fill, or 0 for the usual three rows
    const float SectorM = 45f;          // men this close along the line share one look for targets
    const float LeadM = 12f;            // PLACEHOLDER: a man this far ahead of the line waits for it
    const float StopS = 2f;             // PLACEHOLDER: how long he stands to take a shot ...
    const float CycleS = 6f;            // PLACEHOLDER: walk and stop together, for a weapon quick enough to fire more than once in it
    const float ShotAtS = 0.8f;         // ... which goes off with this much of the stop left

    /// <summary>Skirmish to p. With a width (a dragged line), form up that wide facing heading; otherwise three rows, facing the way it goes
    /// (withdrawing: away from it).</summary>
    public void OrderBound(Vector2 p, bool withdraw, float width = 0f, float heading = 0f)
    {
        if (!CanBound) return;
        _skWidth = width;
        bool held = InPosition;         // in a trench or building the heading says nothing about where the enemy is
        LeaveTrench(); LeaveBuilding();
        WireJob = null;
        var way = p - Anchor;
        _hasFinal = false; Rejoining = false; _route = null;
        if (width > 0f) Heading = heading;
        else if (way.LengthSquared() > 1f)
        {
            float face = withdraw ? Mathf.Atan2(-way.X, -way.Y) : Mathf.Atan2(way.X, way.Y);
            // a line already facing more or less away from where it is going keeps its front
            if (!withdraw || held || Mathf.Abs(Mathf.AngleDifference(Heading, face)) > Mathf.Pi * 0.25f) Heading = face;
        }
        Withdrawing = withdraw; OrderPos = p;
        _bPath = NavPath.Find(Anchor, p);
        if (_bPath.Count == 0 || (_bPath[0] - Anchor).LengthSquared() > 0.01f) _bPath.Insert(0, Anchor);
        _bLen = 0f;
        for (int i = 1; i < _bPath.Count; i++) _bLen += (_bPath[i] - _bPath[i - 1]).Length();
        _bMean = 0f; _bCheckT = 0f; _men.Clear();
        Order = OrderKind.Bound; Spread = true;
        if (Fire == FireOrder.HoldFire) Fire = FireOrder.AtWill;
        _targetCool = 0f;
        ReassignSlots();
    }

    /// <summary>Out of the skirmish line, back to the usual close formation. Every other order that moves the unit does this.</summary>
    void CloseUp()
    {
        WireJob = null;                 // any new order drops the wiring
        if (!Spread) return;
        Spread = false; _men.Clear();
        Offsets = BuildOffsets();
    }

    /// <summary>Men to a row, rows, and the space between men in a row, for n men.</summary>
    (int perRow, int rows, float gap) SkirmishShape(int n)
    {
        float gap = _stats.SkirmishSpacingM;
        int perRow = Mathf.Max(1, Mathf.CeilToInt(n / (float)SkirmishRows));
        if (_skWidth > 0f)
        {
            int fit = Mathf.Max(2, Mathf.FloorToInt(_skWidth / gap));
            if (fit < perRow) perRow = fit;                     // narrower: more rows
            else gap = _skWidth / perRow;                       // wider: three rows, further apart
        }
        return (perRow, Mathf.Max(1, Mathf.CeilToInt(n / (float)perRow)), gap);
    }

    /// <summary>Places for n men: rows, each a third of a space over from the one in front.</summary>
    Vector2[] SkirmishOffsets(int n)
    {
        var (perRow, rows, gap) = SkirmishShape(n);
        var o = new Vector2[_count];
        for (int k = 0; k < o.Length; k++)
        {
            int r = Mathf.Min(k / perRow, rows - 1), f = k % perRow;
            o[k] = new Vector2((f - (perRow - 1) * 0.5f + (r % 3 - 1) / 3f) * gap, ((rows - 1) * 0.5f - r) * _stats.SkirmishSpacingM);
        }
        return o;
    }

    /// <summary>How wide and deep the line this unit would form, dragged width metres wide.</summary>
    public (float wide, float deep) SkirmishSize(float width)
    {
        float was = _skWidth; _skWidth = width;
        var (perRow, rows, gap) = SkirmishShape(Mathf.Max(1, AliveSoldiers));
        _skWidth = was;
        return (perRow * gap, rows * _stats.SkirmishSpacingM);
    }

    Vector2 PathPoint(float s)
    {
        for (int i = 1; i < _bPath.Count; i++)
        {
            float l = (_bPath[i] - _bPath[i - 1]).Length();
            if (s <= l) return l > 0f ? _bPath[i - 1].Lerp(_bPath[i], s / l) : _bPath[i];
            s -= l;
        }
        return _bPath[^1];
    }

    Man ManOf(int id)
    {
        if (!_men.TryGetValue(id, out var m))
        {
            // not all off on the same foot
            _men[id] = m = new Man { At = _bMean, Walk = Battle.I.Rng.RandfRange(0f, WalkS) };
        }
        return m;
    }

    /// <summary>Rounds a man gets off in one stop: one aimed shot from a rifle, a burst from a quicker weapon.</summary>
    int Burst => Mathf.Max(1, Mathf.RoundToInt(_stats.ShotsPerMinute * CycleS / 60f));
    /// <summary>Seconds walked between stops, so that a walk and a stop use the unit's rate of fire.</summary>
    float WalkS => Mathf.Max(0.5f, Burst * 60f / Mathf.Max(0.1f, _stats.ShotsPerMinute) - StopS);

    /// <summary>The point soldier k's place is measured from: the unit's centre, or how far along the way he has got.</summary>
    Vector2 CentreOf(int k) => InColumn ? ColumnPlace(k).centre : Bounding ? PathPoint(ManOf(Ids[k]).At) : Anchor;

    /// <summary>Soldier k is standing to shoot (tests, drawing).</summary>
    public bool Stopped(int k) => _men.TryGetValue(Ids[k], out var m) && m.Stop > 0f;

    void TickBound(float dt)
    {
        var pool = Battle.I.Soldiers;
        var fwd = new Vector2(Mathf.Sin(Heading), Mathf.Cos(Heading));
        _bCheckT -= dt;
        bool check = _bCheckT <= 0f;
        if (check) _bCheckT = 0.5f;
        float sum = 0f; int n = 0; bool arrived = true;
        foreach (var id in Ids)
        {
            if (!pool.Alive[id]) continue;
            var m = ManOf(id);
            if (IsRunner(id)) { m.At = _bMean; continue; }      // falls back in with the line when he's back
            var pos = new Vector2(pool.X[id], pool.Z[id]);
            if (Withdrawing) m.Held = false;
            else if (check) m.Held = ZombieAhead(pos, fwd);
            if (m.Stop <= 0f && !m.Held && m.At < _bMean + LeadM)
                m.At = Mathf.Min(_bLen, m.At + _stats.SkirmishSpeedMps * River.Pace(pos.X, pos.Y, NeedsBridge) * Topography.Pace(pos, _bPath[^1] - pos, NeedsBridge) * dt);
            sum += m.At; n++;
            if (m.At < _bLen) arrived = false;
        }
        if (n == 0) return;
        _bMean = sum / n;
        Anchor = PathPoint(_bMean);
        if (arrived) { Order = OrderKind.Idle; Anchor = _bPath[^1]; return; }

        // a point to fire at that is out of reach or that the unit has gone past: back to firing at will
        if (Fire == FireOrder.AtPoint)
        {
            var to = FirePos - Anchor;
            if (to.Length() > ReachM || to.Dot(fwd) <= 0f) { Fire = FireOrder.AtWill; _targetCool = 0f; }
        }
    }

    readonly List<int> _near = new();
    bool ZombieAhead(Vector2 pos, Vector2 fwd)
    {
        var horde = Battle.I.Horde; var vis = Battle.I.Vision;
        horde.GatherNear(pos, _stats.SkirmishStandOffM, 32, _near);
        foreach (var i in _near)
        {
            var z = horde.PosOf(i);
            if ((z - pos).Dot(fwd) > 0f && vis.IsVisible(z.X, z.Y)) return true;
        }
        return false;
    }

    /// <summary>How far out the men pick targets for themselves: nearer on the move than standing.</summary>
    float SkirmishRange => Bounding ? Mathf.Min(_stats.SkirmishFireM, ReachM) : ReachM;

    /// <summary>Every man of the line shoots for himself, from where he stands.</summary>
    void TickSkirmishFire(float dt, double now, int alive)
    {
        var pool = Battle.I.Soldiers; var horde = Battle.I.Horde; var vis = Battle.I.Vision;
        bool shooting = false, firing = Fire != FireOrder.HoldFire;
        _bAimT -= dt;
        if (_bAimT <= 0f) { _bAimT = 0.5f; FindTargets(); }
        var T = Terrain.Instance; var rng = Battle.I.Rng;
        int tracers = 0;
        for (int k = 0; k < Ids.Length; k++)
        {
            int id = Ids[k];
            if (!pool.Alive[id] || IsRunner(id)) continue;
            var m = ManOf(id);
            var from = new Vector2(pool.X[id], pool.Z[id]);
            if (m.Stop > 0f)
            {
                m.Stop -= dt;
                if (!m.Fired && m.Stop <= ShotAtS && firing)
                {
                    for (int b = Burst; b > 0 && Ammo >= 1f && PickTarget(m, from, out int z, out var aim); b--)
                    {
                        m.Fired = true; shooting = true; RoundsFired++; Ammo -= 1f;
                        if (tracers < 2 && rng.Randf() < 0.15f)
                        {
                            tracers++;
                            Battle.I.AddTracer(new Vector3(from.X, T.HeightAt(from.X, from.Y) + 1.4f, from.Y), new Vector3(aim.X, T.HeightAt(aim.X, aim.Y) + 1f, aim.Y));
                        }
                        if (z >= 0 && rng.Randf() < _stats.HitChanceAt((aim - from).Length()) * Topography.PlungeScale(from, aim)) horde.Damage(z, _stats.Damage);
                    }
                }
                if (m.Stop <= 0f) m.Walk = WalkS * rng.RandfRange(0.7f, 1.3f);
            }
            else
            {
                m.Walk -= dt;
                if (m.Walk > 0f) continue;
                if (firing && Ammo >= 1f && PickTarget(m, from, out _, out _)) { m.Stop = StopS; m.Fired = false; }
                else m.Walk = 0.5f;         // nothing to shoot at: walk on and look again
            }
        }
        UpdateSound(shooting, now, alive);
    }

    /// <summary>A few clear targets for each stretch of the line.</summary>
    void FindTargets()
    {
        var pool = Battle.I.Soldiers; var horde = Battle.I.Horde; var vis = Battle.I.Vision;
        foreach (var s in _sectors) { s.Sum = Vector2.Zero; s.Count = 0; s.Targets.Clear(); }
        for (int k = 0; k < Ids.Length; k++)
        {
            int id = Ids[k];
            if (!pool.Alive[id] || IsRunner(id)) continue;
            int i = Mathf.Max(0, (int)((Offsets[Mathf.Min(k, Offsets.Length - 1)].X + FrontageM * 0.5f) / SectorM));
            while (_sectors.Count <= i) _sectors.Add(new Sector());
            ManOf(id).Sector = i;
            _sectors[i].Sum += new Vector2(pool.X[id], pool.Z[id]); _sectors[i].Count++;
        }
        if (Fire == FireOrder.HoldFire) return;
        foreach (var s in _sectors)
        {
            if (s.Count == 0) continue;
            var at = s.Sum / s.Count;
            if (Fire == FireOrder.AtPoint)
            {
                horde.GatherNear(FirePos, Mathf.Max(_stats.FireAreaRadiusM, OrderRadius), 64, Targets);
                Targets.RemoveAll(i => (horde.PosOf(i) - at).Length() > ReachM);
            }
            else horde.GatherNear(at, SkirmishRange, 64, Targets);
            _scan.Clear();
            foreach (var i in Targets) _scan.Add(((horde.PosOf(i) - at).LengthSquared(), i));
            _scan.Sort((a, b) => a.d2.CompareTo(b.d2));
            foreach (var (_, i) in _scan)
            {
                if (s.Targets.Count >= MaxClearTargets) break;
                var p = horde.PosOf(i);
                if (vis.IsVisible(p.X, p.Y) && vis.ShotClear(at.X, at.Y, p.X, p.Y, out _)) s.Targets.Add(i);
            }
        }
        Targets.Clear();
    }

    /// <summary>The nearest of his stretch's targets that he can hit. With a point to fire at and nothing seen there, the point itself (zombie -1).</summary>
    bool PickTarget(Man m, Vector2 from, out int zombie, out Vector2 aim)
    {
        var horde = Battle.I.Horde;
        zombie = -1; aim = FirePos;
        float best = float.MaxValue, reach = Fire == FireOrder.AtPoint ? ReachM : SkirmishRange;
        if (m.Sector < _sectors.Count)
            foreach (var i in _sectors[m.Sector].Targets)
            {
                if (!horde.IsAlive(i)) continue;
                float d2 = (horde.PosOf(i) - from).LengthSquared();
                if (d2 < best && d2 <= reach * reach) { best = d2; zombie = i; }
            }
        if (zombie >= 0)
        {
            aim = horde.PosOf(zombie);
            return Battle.I.Vision.ShotClear(from.X, from.Y, aim.X, aim.Y, out _);
        }
        if (Fire != FireOrder.AtPoint || (FirePos - from).Length() > ReachM) return false;
        if (OrderRadius > 0f)
        {
            var rng = Battle.I.Rng;
            float a = rng.Randf() * Mathf.Tau, r = Mathf.Sqrt(rng.Randf()) * OrderRadius;
            aim += new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
        }
        return true;
    }
}
