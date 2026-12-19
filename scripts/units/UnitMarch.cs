using System.Collections.Generic;
using System.Linq;
using Godot;

/// <summary>
/// Marching by road: a unit moves faster while it is on a road (UnitStats.RoadSpeed), and infantry in a line too wide for the road
/// falls into a column, four abreast, that follows the way its centre went. It spreads into its line again where it leaves the road.
/// </summary>
public partial class Unit
{
    const float ColumnFileM = 1.1f, ColumnRowM = 1.6f;      // PLACEHOLDER: spacing across / along the road
    const float ColumnRoadM = 100f, ColumnGapM = 40f;       // a stretch of road this long is worth forming column for; shorter gaps in it don't count
    const float ColumnWiderM = 12f, TrailStepM = 2f;

    float _pace = 1f;                       // this step's speed, as a multiple of the usual
    bool _column;
    bool[] _legRoad; int _lastRoadLeg = -1; // route legs that belong to a long stretch of road; the last of them
    readonly List<Vector2> _trail = new();  // where the centre came along, a point every TrailStepM, oldest first
    float _trailHeading;
    Vector2[] _colFor; (int row, float side)[] _col; int _colRows;

    /// <summary>Marching along a road in column.</summary>
    public bool InColumn => _column && Order is OrderKind.Move or OrderKind.Occupy or OrderKind.Garrison;
    /// <summary>The points still ahead on the planned way (tests).</summary>
    public IEnumerable<Vector2> RouteAhead => _route == null ? Enumerable.Empty<Vector2>() : _route.Skip(_routeI);
    /// <summary>There is still a long stretch of road to come on this march.</summary>
    bool RoadAhead => _route != null && _routeI <= _lastRoadLeg;
    bool OpenFormation => Order is OrderKind.Move or OrderKind.Idle or OrderKind.Bound || (Order == OrderKind.Occupy && RoadAhead);

    /// <summary>After planning: find the long stretches of road on the route.</summary>
    void PlanMarch()
    {
        int n = _route.Count;
        _legRoad = new bool[n]; _lastRoadLeg = -1;
        var len = new float[n]; var on = new bool[n]; var a = Anchor;
        for (int i = 0; i < n; i++) { len[i] = (_route[i] - a).Length(); on[i] = RoadNet.On(a, _route[i]); a = _route[i]; }
        for (int i = 0; i < n; i++)
        {
            if (!on[i]) continue;
            float road = 0f, gap = 0f; int last = i;
            for (int j = i; j < n && gap <= ColumnGapM; j++)
                if (on[j]) { road += len[j]; gap = 0f; last = j; } else gap += len[j];
            if (road >= ColumnRoadM) { for (int j = i; j <= last; j++) _legRoad[j] = true; _lastRoadLeg = last; }
            i = last;
        }
        // turned back: the column starts afresh instead of following the old way back and forth
        if (_trail.Count > 1 && n > 0 && (_trail[^1] - _trail[^2]).Dot(_route[0] - Anchor) < 0f) _trail.Clear();
    }

    void NoteTrail()
    {
        if (_trail.Count == 0 || (Anchor - _trail[^1]).LengthSquared() > 900f) { _trail.Clear(); _trail.Add(Anchor); _trailHeading = Heading; }
        while (true)
        {
            var d = Anchor - _trail[^1]; float l = d.Length();
            if (l < TrailStepM) break;
            _trail.Add(_trail[^1] + d / l * TrailStepM);
        }
        int keep = Mathf.CeilToInt(_count / 4f * ColumnRowM / TrailStepM) + 8;
        if (_trail.Count > keep * 2) _trail.RemoveRange(0, _trail.Count - keep);
    }

    void EndMarch() { _column = false; _trail.Clear(); _lastRoadLeg = -1; }

    /// <summary>Which place in the column each place in the line has: the middle of the line leads, the left half takes the left files.</summary>
    void BuildColumn()
    {
        _colFor = Offsets; _col = new (int, float)[Offsets.Length]; _colRows = 0;
        foreach (int side in new[] { -1, 1 })
        {
            int i = 0;
            foreach (int k in Enumerable.Range(0, Offsets.Length).Where(k => Offsets[k].X < 0f == side < 0).OrderBy(k => Mathf.Abs(Offsets[k].X)).ThenByDescending(k => Offsets[k].Y))
            {
                _col[k] = (i / 2, side * (0.5f + i % 2) * ColumnFileM); i++;
            }
            _colRows = Mathf.Max(_colRows, (i + 1) / 2);
        }
    }

    /// <summary>Soldier k's place in the column and the middle of the road beside him. Men for whom there is no room behind the head yet
    /// wait in the line it set off from.</summary>
    (Vector2 place, Vector2 centre) ColumnPlace(int k)
    {
        if (_colFor != Offsets) BuildColumn();
        k = Mathf.Min(k, Offsets.Length - 1);
        var (row, side) = _col[k];
        float back = row * ColumnRowM - (Anchor - _trail[^1]).Length();
        if (back > (_trail.Count - 1) * TrailStepM)
        {
            float s = Mathf.Sin(_trailHeading), c = Mathf.Cos(_trailHeading); var o = Offsets[k];
            return (_trail[0] + new Vector2(c * o.X + s * o.Y, -s * o.X + c * o.Y), _trail[0]);
        }
        Vector2 at, ahead;
        if (back <= 0f) { ahead = Anchor; at = Anchor - (Anchor - _trail[^1]).Normalized() * (row * ColumnRowM); if (_trail.Count > 1) ahead = at + (Anchor - _trail[^2]); }
        else
        {
            float f = back / TrailStepM; int i = Mathf.Min((int)f, _trail.Count - 2);
            at = _trail[_trail.Count - 1 - i].Lerp(_trail[_trail.Count - 2 - i], f - i);
            ahead = at + (_trail[_trail.Count - 1 - i] - _trail[_trail.Count - 2 - i]);
        }
        var t = (ahead - at).Normalized();
        return (at + new Vector2(t.Y, -t.X) * side, at);
    }
}
