using System.Collections.Generic;
using Godot;

/// <summary>
/// Steers one mover (a truck, a distribution team, a runner) round the zombies near its route. The route itself comes from NavPath and is
/// left alone: twice a second the mover looks at the zombies about it, and if any are close to the way ahead it works out the least
/// dangerous way through the ground round it (NavGrid cells, buildings included) to a point further along the route, and follows that
/// until the way is clear again. Only zombies somebody can see count (fog of war). If every way on leads right up to zombies it waits at
/// a safe distance; if it is hemmed in it breaks out where they are thinnest. Distances: SupplySettings.
/// </summary>
public class ZombieAvoider
{
    /// <summary>Its owner is on wheels: no way round may go over ground too steep for them.</summary>
    public bool Wheels;
    /// <summary>Tests: switch all avoiding off, to compare.</summary>
    public static bool Off;

    public enum Result
    {
        /// <summary>Nothing in the way: carry on along the route.</summary>
        Route,
        /// <summary>Just finished going round something: plan the route anew from here.</summary>
        Replan,
        /// <summary>Moved (or stood still) to keep clear of zombies.</summary>
        Avoided
    }

    const float LookS = 0.5f;
    const float NearGoalM = 10f;        // this close to the end of the route it just goes there
    const float RefugeSlackM = 5f;

    List<Vector2> _way; int _i;         // the way round, while avoiding (empty: waiting)
    bool _avoiding;
    List<Vector2> _for;                 // the route it was looking along
    double _next;
    static double _lastPlan = -1;       // sim time of the last full plan by anybody
    /// <summary>Sim time since which it has been kept from going on by zombies, or -1.</summary>
    public double HeldSince = -1;
    public bool Held => HeldSince >= 0;

    public void Reset() { _avoiding = false; _way = null; _for = null; _next = 0; HeldSince = -1; }

    /// <summary>One step of at most step metres for a mover at p following route from leg on. mustArrive: go to the end of the route even if
    /// zombies are right beside it (a runner coming home to a unit that is under attack).</summary>
    public Result Steer(ref Vector2 p, List<Vector2> route, int leg, float step, float lookM, bool mustArrive, double now, out Vector2 dir)
    {
        dir = Vector2.Zero;
        if (Off) return Result.Route;
        if (!ReferenceEquals(route, _for)) { _for = route; _next = now; }
        // one mover plans per sim step, so a column of trucks doesn't cost a visible hitch; one that has waited long enough goes anyway
        if (now >= _next && (now != _lastPlan || now - _next > LookS * 0.5))
        {
            _next = now + LookS;
            bool was = _avoiding;
            _avoiding = Plan(p, route, leg, lookM, mustArrive, now);
            if (!_avoiding)
            {
                HeldSince = -1; _way = null;
                if (was) { _for = null; return Result.Replan; }
            }
        }
        if (!_avoiding) return Result.Route;
        while (_i < _way.Count)
        {
            var d = _way[_i] - p; float l = d.Length();
            if (l > 1e-4f) dir = d / l;
            if (l > step) { p += dir * step; return Result.Avoided; }
            p = _way[_i++]; step -= l;
        }
        if (!Held) _next = now;         // at the end of the way round: look again at once
        return Result.Avoided;
    }

    // ---------------------------------------------------------------- planning (main thread only, so the working arrays are shared)

    static readonly List<int> _near = new();
    static readonly List<Vector2> _seen = new();
    static readonly List<(Vector2 p, float left)> _ahead = new();      // points along the rest of the route and how far each is from its end
    static float[] _dist = System.Array.Empty<float>(), _cost = System.Array.Empty<float>();
    static int[] _from = System.Array.Empty<int>();
    static byte[] _state = System.Array.Empty<byte>();                  // how a cell is reached: Escaping, Safe or Through (right past zombies)
    const byte Escaping = 0, Safe = 1, Through = 2;
    static readonly PriorityQueue<int, float> _open = new();

    /// <summary>Work out a way round. False if there is nothing to avoid.</summary>
    bool Plan(Vector2 p, List<Vector2> route, int leg, float lookM, bool mustArrive, double now)
    {
        var goal = route[^1];
        if ((goal - p).Length() <= NearGoalM) return false;
        var battle = Battle.I; var s = SupplyHub.Settings;
        float margin = s.ZombieMarginM, close = s.ZombieCloseM;
        battle.Horde.GatherNear(p, lookM * 1.42f + margin, int.MaxValue, _near);
        if (_near.Count == 0) return false;
        _seen.Clear();
        foreach (int i in _near) { var z = battle.Horde.PosOf(i); if (battle.Vision == null || battle.Horde.Seen(i, battle.Vision)) _seen.Add(z); }
        if (_seen.Count == 0) return false;
        if (!InTheWay(p, route, leg, lookM, margin)) return false;

        _lastPlan = now;
        // ---- a window of cells round the mover: distance of each to the nearest zombie (two-pass chamfer)
        const float C = NavGrid.Cell;
        int r = Mathf.CeilToInt(lookM / C), w = 2 * r + 1;
        int ox = NavGrid.ToCell(p.X) - r, oz = NavGrid.ToCell(p.Y) - r;
        if (_dist.Length < w * w) { _dist = new float[w * w]; _cost = new float[w * w]; _from = new int[w * w]; _state = new byte[w * w]; }
        Vector2 At(int c) => new(NavGrid.CenterOf(ox + c % w), NavGrid.CenterOf(oz + c / w));
        System.Array.Fill(_dist, 1e6f, 0, w * w);
        foreach (var z in _seen)
        {
            int zi = NavGrid.ToCell(z.X) - ox, zj = NavGrid.ToCell(z.Y) - oz;
            int ci = Mathf.Clamp(zi, 0, w - 1), cj = Mathf.Clamp(zj, 0, w - 1);        // just outside: counts from the edge
            float d = (ci == zi && cj == zj) ? 0f : (At(cj * w + ci) - z).Length();
            if (d < _dist[cj * w + ci]) _dist[cj * w + ci] = d;
        }
        void Relax(int c, int i, int j, int di, int dj)
        {
            i += di; j += dj;
            if (i < 0 || j < 0 || i >= w || j >= w) return;
            float d = _dist[j * w + i] + (di != 0 && dj != 0 ? 1.4142f * C : C);
            if (d < _dist[c]) _dist[c] = d;
        }
        for (int j = 0; j < w; j++)
            for (int i = 0; i < w; i++) { int c = j * w + i; Relax(c, i, j, -1, 0); Relax(c, i, j, 0, -1); Relax(c, i, j, -1, -1); Relax(c, i, j, 1, -1); }
        for (int j = w - 1; j >= 0; j--)
            for (int i = w - 1; i >= 0; i--) { int c = j * w + i; Relax(c, i, j, 1, 0); Relax(c, i, j, 0, 1); Relax(c, i, j, 1, 1); Relax(c, i, j, -1, 1); }

        // ---- cheapest way from the mover to every cell; ground near zombies costs more the nearer they are
        float Weight(int c)
        {
            float d = _dist[c];
            if (d >= margin) return 1f;
            float t = 1f - d / margin;
            return 1f + s.ZombieDanger * t * t + (d < close ? 100f : 0f);
        }
        System.Array.Fill(_cost, float.MaxValue, 0, w * w);
        int start = r * w + r;
        _cost[start] = 0f; _from[start] = start; _state[start] = _dist[start] < close ? Escaping : Safe;
        _open.Clear(); _open.Enqueue(start, 0f);
        while (_open.TryDequeue(out int c, out float cc))
        {
            if (cc > _cost[c]) continue;
            int ci = c % w, cj = c / w;
            for (int dj = -1; dj <= 1; dj++)
                for (int di = -1; di <= 1; di++)
                {
                    int ni = ci + di, nj = cj + dj;
                    if ((di == 0 && dj == 0) || ni < 0 || nj < 0 || ni >= w || nj >= w || NavGrid.BlockedCell(ox + ni, oz + nj, Wheels)) continue;
                    if (di != 0 && dj != 0 && (NavGrid.BlockedCell(ox + ni, oz + cj, Wheels) || NavGrid.BlockedCell(ox + ci, oz + nj, Wheels))) continue;
                    int n = nj * w + ni;
                    float nc = cc + (di != 0 && dj != 0 ? 1.4142f * C : C) * Weight(n);
                    if (nc >= _cost[n]) continue;
                    _cost[n] = nc; _from[n] = c;
                    bool hard = _dist[n] < close;
                    _state[n] = _state[c] == Through ? Through : hard ? (_state[c] == Escaping && _dist[n] >= _dist[c] ? Escaping : Through) : Safe;
                    _open.Enqueue(n, nc);
                }
        }

        // ---- where to: the end of the route if it is in the window, else the edge, counting what is left to go from there
        int best = -1; float bc = float.MaxValue;
        int gi = NavGrid.ToCell(goal.X) - ox, gj = NavGrid.ToCell(goal.Y) - oz;
        if (gi >= 0 && gj >= 0 && gi < w && gj < w)
        {
            for (int dj = -3; dj <= 3; dj++)
                for (int di = -3; di <= 3; di++)
                {
                    int i = gi + di, j = gj + dj;
                    if (i < 0 || j < 0 || i >= w || j >= w || _cost[j * w + i] == float.MaxValue) continue;
                    float off = (At(j * w + i) - goal).Length();        // the goal's own cell can be blocked, by a wall
                    float k = _cost[j * w + i] + off * 50f;
                    if (k < bc) { bc = k; best = j * w + i; }
                }
        }
        else
        {
            for (int c = 0; c < w * w; c++)
            {
                int i = c % w, j = c / w;
                if ((i != 0 && j != 0 && i != w - 1 && j != w - 1) || _cost[c] == float.MaxValue) continue;
                var at = At(c);
                float left = float.MaxValue;
                foreach (var (a, l) in _ahead) left = Mathf.Min(left, (a - at).Length() + l);
                if (_cost[c] + left < bc) { bc = _cost[c] + left; best = c; }
            }
        }
        _i = 0;
        if (best >= 0 && (_state[best] != Through || mustArrive)) { HeldSince = -1; _way = WayTo(best, start, w, At, p); return true; }

        // ---- no way on that keeps clear of them: wait where it is safe
        if (_dist[start] >= margin) { Hold(now); _way = new(); return true; }
        int refuge = -1; bc = float.MaxValue;
        for (int c = 0; c < w * w; c++)
            if (_state[c] != Through && _cost[c] < bc && _dist[c] >= margin + RefugeSlackM) { bc = _cost[c]; refuge = c; }
        if (refuge >= 0) { Hold(now); _way = WayTo(refuge, start, w, At, p); return true; }

        // ---- surrounded: out through the thinnest place
        HeldSince = -1;
        if (best < 0) return false;
        _way = WayTo(best, start, w, At, p);
        return true;
    }

    void Hold(double now) { if (HeldSince < 0) HeldSince = now; }

    /// <summary>Whether a zombie in _seen is within margin of the mover or of the next lookM metres of its route. Fills _ahead.</summary>
    static bool InTheWay(Vector2 p, List<Vector2> route, int leg, float lookM, float margin)
    {
        // after a detour the mover may be beside a later leg than the one it left
        int at = Mathf.Min(leg, route.Count - 1); var on = p; float bd = float.MaxValue;
        for (int k = at; k < route.Count; k++)
        {
            var a = k == at ? (k > 0 ? route[k - 1] : p) : route[k - 1];
            var q = Geometry2D.GetClosestPointToSegment(p, a, route[k]);
            float d = (q - p).LengthSquared();
            if (d < bd - 1f) { bd = d; on = q; leg = k; }
        }
        float left = 0f;
        for (int k = leg + 1; k < route.Count; k++) left += (route[k] - route[k - 1]).Length();
        left += (route[leg] - on).Length();
        _ahead.Clear();
        _ahead.Add((on, left));
        var from = on;
        for (int k = leg; k < route.Count; k++)
        {
            float len = (route[k] - from).Length();
            int n = Mathf.Max(1, Mathf.CeilToInt(len / 25f));
            for (int m = 1; m <= n; m++) _ahead.Add((from.Lerp(route[k], m / (float)n), left - len * m / n));
            left -= len; from = route[k];
        }
        float m2 = margin * margin;
        foreach (var z in _seen)
        {
            if ((z - p).LengthSquared() < m2 || (z - Geometry2D.GetClosestPointToSegment(z, p, on)).LengthSquared() < m2) return true;
            float gone = 0f;
            for (int k = 1; k < _ahead.Count && gone < lookM; k++)
            {
                if ((z - Geometry2D.GetClosestPointToSegment(z, _ahead[k - 1].p, _ahead[k].p)).LengthSquared() < m2) return true;
                gone += _ahead[k - 1].left - _ahead[k].left;
            }
        }
        return false;
    }

    /// <summary>The way found to cell c, straightened where that brings it no nearer to the zombies.</summary>
    List<Vector2> WayTo(int c, int start, int w, System.Func<int, Vector2> at, Vector2 p)
    {
        var cells = new List<int>();
        for (; c != start; c = _from[c]) cells.Add(c);
        cells.Reverse();
        var way = new List<Vector2>();
        var o = at(start);
        var from = p; int k = 0;
        while (k < cells.Count)
        {
            int far = k; float least = _dist[cells[k]];
            for (int m = k + 1; m < cells.Count && m < k + 24; m++)
            {
                least = Mathf.Min(least, _dist[cells[m]]);
                if (Straight(from, at(cells[m]), least)) far = m;
            }
            from = at(cells[far]); way.Add(from); k = far + 1;
        }
        return way;

        bool Straight(Vector2 a, Vector2 b, float least)
        {
            int n = Mathf.CeilToInt((b - a).Length() / (NavGrid.Cell * 0.5f));
            for (int q = 1; q <= n; q++)
            {
                var v = a.Lerp(b, q / (float)n);
                if (NavGrid.Blocked(v.X, v.Y) || (Wheels && NavGrid.Steep(v.X, v.Y))) return false;
                int i = NavGrid.ToCell(v.X) - NavGrid.ToCell(o.X) + w / 2, j = NavGrid.ToCell(v.Y) - NavGrid.ToCell(o.Y) + w / 2;
                if (i < 0 || j < 0 || i >= w || j >= w || _dist[j * w + i] < Mathf.Min(least, SupplyHub.Settings.ZombieMarginM) - 2.5f) return false;
            }
            return true;
        }
    }
}
