using System.Collections.Generic;
using System.Linq;
using Godot;

/// <summary>
/// Fire and advance / fire and withdraw: the unit moves in two halves (left and right of its line) that take turns. One half stands and
/// fires while the other runs past it to the next line, then they change over, until both are at the ordered place. Both orders use the
/// same movement; a withdrawing unit goes backwards and keeps facing the enemy. Numbers: UnitStats, group "Fire and movement".
/// </summary>
public partial class Unit
{
    /// <summary>Whether this unit can move by halves. Infantry companies only: an MG team has one gun, so nobody could cover it.</summary>
    public virtual bool CanBound => false;
    public bool Bounding => Order == OrderKind.Bound;
    /// <summary>Bounding away from the enemy (false: toward him).</summary>
    public bool Withdrawing { get; private set; }
    /// <summary>The half now running (0 left, 1 right), or -1 while both stand between two bounds.</summary>
    public int MovingHalf => Bounding && _running ? _mover : -1;

    List<Vector2> _bPath; float _bLen;      // the way there, round any buildings
    readonly float[] _bAt = new float[2];   // how far along it each half is
    byte[] _half;                           // which half the man in slot k belongs to
    int _mover; bool _running;
    float _bGoal, _bWait, _bLag;            // this bound's end along the path; time spent waiting; how far its men are from their places on average
    const float BoundInPlaceM = 2f, BoundStragglersS = 8f;      // the half has arrived once its men average this close, or after this long at the line

    /// <summary>Move to p by halves, firing. The unit fires at will, unless it already has a point to fire at.</summary>
    public void OrderBound(Vector2 p, bool withdraw)
    {
        if (!CanBound) return;
        bool held = InPosition;         // in a trench or building the heading says nothing about where the enemy is
        LeaveTrench(); LeaveBuilding();
        var way = p - Anchor;
        _hasFinal = false; Rejoining = false; _route = null;
        if (way.LengthSquared() > 1f)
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
        _bAt[0] = _bAt[1] = 0f;
        _mover = 1; _running = false; _bWait = 0f; _bLag = float.MaxValue;
        Order = OrderKind.Bound;
        if (Fire == FireOrder.HoldFire) Fire = FireOrder.AtWill;
        _targetCool = 0f;
        ReassignSlots();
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

    /// <summary>Which half the man in slot k belongs to: 0 left, 1 right (tests).</summary>
    public int HalfIndex(int k) => HalfOf(k);
    int HalfOf(int k) => _half != null && k < _half.Length ? _half[k] : 0;

    /// <summary>The point soldier k's place is measured from: the unit's centre, or his half's line.</summary>
    Vector2 CentreOf(int k) => InColumn ? ColumnPlace(k).centre : Bounding ? PathPoint(_bAt[HalfOf(k)]) : Anchor;

    /// <summary>Divide the living men by their place in the line, left and right.</summary>
    void AssignHalves()
    {
        var pool = Battle.I.Soldiers;
        _half = new byte[Ids.Length];
        var men = Enumerable.Range(0, Ids.Length).Where(k => pool.Alive[Ids[k]]).OrderBy(k => Offsets[Mathf.Min(k, Offsets.Length - 1)].X).ToList();
        for (int i = men.Count / 2; i < men.Count; i++) _half[men[i]] = 1;
    }

    (int left, int right) HalfStrength()
    {
        var pool = Battle.I.Soldiers; int l = 0, r = 0;
        for (int k = 0; k < Ids.Length; k++)
        {
            if (!pool.Alive[Ids[k]] || IsRunner(Ids[k])) continue;
            if (HalfOf(k) == 0) l++; else r++;
        }
        return (l, r);
    }

    /// <summary>Living men of half h, men away as runners aside.</summary>
    public int HalfCount(int h) { var (l, r) = HalfStrength(); return h == 0 ? l : r; }

    void TickBound(float dt)
    {
        if (AliveSoldiers < 2) { Order = OrderKind.Move; _route = null; return; }       // a lone man just goes
        var (l, r) = HalfStrength();
        // one half wiped out, or far weaker when its turn comes: share the men out again
        if ((l == 0 || r == 0 || (!_running && Mathf.Min(l, r) * 4 < l + r)) && l + r >= 2) AssignHalves();

        _bWait += dt;
        bool inPlace = _bLag <= BoundInPlaceM || _bWait >= BoundStragglersS;
        if (_running)
        {
            if (_bAt[_mover] < _bGoal) { _bAt[_mover] = Mathf.Min(_bGoal, _bAt[_mover] + _stats.BoundSpeedMps * dt); _bWait = 0f; }
            else if (inPlace) { _running = false; _bWait = 0f; }
        }
        else if (_bAt[0] >= _bLen && _bAt[1] >= _bLen) { if (inPlace) { Order = OrderKind.Idle; Anchor = _bPath[^1]; return; } }
        else if (_bWait >= _stats.BoundPauseS && inPlace)
        {
            _mover = 1 - _mover; _running = true; _bWait = 0f;
            _bGoal = Mathf.Min(_bLen, _bAt[1 - _mover] + Mathf.Max(5f, _stats.BoundM));
        }
        Anchor = PathPoint((_bAt[0] + _bAt[1]) * 0.5f);

        // a point to fire at that is out of reach or that the unit has gone past: back to firing at will
        if (Fire == FireOrder.AtPoint)
        {
            var to = FirePos - PathPoint(_bAt[1 - _mover]);
            if (to.Length() > _stats.RangeM || to.Dot(new Vector2(Mathf.Sin(Heading), Mathf.Cos(Heading))) <= 0f) { Fire = FireOrder.AtWill; _targetCool = 0f; }
        }
    }

    /// <summary>Where the men who are firing stand: the middle of the covering half while the other runs, else the unit's centre.</summary>
    Vector2 FiringCentre()
    {
        if (MovingHalf < 0) return Anchor;
        var pool = Battle.I.Soldiers; var sum = Vector2.Zero; int n = 0;
        for (int k = 0; k < Ids.Length; k++)
        {
            int id = Ids[k];
            if (!pool.Alive[id] || HalfOf(k) == _mover || IsRunner(id)) continue;
            sum += new Vector2(pool.X[id], pool.Z[id]); n++;
        }
        var line = PathPoint(_bAt[1 - _mover]);
        if (n == 0) return line;
        var mid = sum / n;
        return line + (mid - line) * Walls.OutsideFraction(line, mid);      // never from inside a house
    }

    /// <summary>Men who can fire now: everybody not away as a runner, or only the covering half while the other runs.</summary>
    int MenFiring(int alive) => MovingHalf < 0 ? alive - RunnersOut : HalfCount(1 - _mover);
}
