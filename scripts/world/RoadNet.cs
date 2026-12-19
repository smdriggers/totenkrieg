using System.Collections;
using System.Collections.Generic;
using Godot;
using Vec = System.Numerics.Vector<float>;

/// <summary>
/// All roads of the level as one network for marching units: which ground is road (units move faster on it), and the quickest way
/// between two places when the time saved on roads is worth the detour. Built from the Road nodes on first use.
/// Costs are in "metres of open ground": a metre of road costs 1 / roadSpeed. A route may join, leave or cut between roads anywhere.
/// </summary>
public static class RoadNet
{
    const float NodeM = 20f, PointM = 4f;       // spacing of the places a route can join or leave a road / of the points along it
    const float Cell = 2f, EdgeM = 0.5f;        // grid of road ground; a little verge counts too
    const float WorthM = 8f, WorthShare = 0.03f;    // PLACEHOLDER: a route by road must save at least this much over going straight

    static readonly List<Vector2> _pts = new();     // points of all roads, one road after the other
    static int[] _at;                               // node -> its point in _pts
    static float[] _next;                           // node -> length of road to the node after it (-1: none, the road ends here or is walled off)
    static Vector2[] _p;
    static BitArray _ground; static int _n; static float _half;
    static bool _built;

    // search state, reused between calls (main thread only)
    static float[] _g, _f, _h, _px, _pz; static int[] _from; static bool[] _byRoad, _done;

    public static int Nodes => _built ? _p.Length : 0;
    public static void Reset() { _built = false; _pts.Clear(); _ground = null; }

    static void Build()
    {
        _built = true; _pts.Clear();
        _half = 5000f; _n = (int)(2f * _half / Cell); _ground = new BitArray(_n * _n);
        var at = new List<int>(); var next = new List<float>();
        if (Engine.GetMainLoop() is SceneTree tree)
            foreach (var node in tree.GetNodesInGroup("roads"))
            {
                var road = (Road)node;
                var pts = Drape.SampleWorld(road, PointM);
                if (pts.Count < 2) continue;
                int first = _pts.Count; float run = 0f; bool clear = true;
                for (int i = 0; i < pts.Count; i++)
                {
                    var p = new Vector2(pts[i].X, pts[i].Z);
                    if (i == 0) at.Add(_pts.Count);
                    else
                    {
                        var a = _pts[^1]; run += (p - a).Length();
                        Mark(a, p, road.WidthM * 0.5f + EdgeM);
                        if (!Walls.Clear(a, p)) clear = false;
                        if (run >= NodeM || i == pts.Count - 1) { next.Add(clear ? run : -1f); at.Add(_pts.Count); run = 0f; clear = true; }
                    }
                    _pts.Add(p);
                }
                next.Add(-1f);
            }
        _at = at.ToArray(); _next = next.ToArray();
        _p = new Vector2[_at.Length];
        for (int i = 0; i < _at.Length; i++) _p[i] = _pts[_at[i]];
        int size = _p.Length;
        _g = new float[size]; _f = new float[size]; _h = new float[size];
        _px = new float[size]; _pz = new float[size];
        for (int i = 0; i < size; i++) { _px[i] = _p[i].X; _pz[i] = _p[i].Y; }
        _from = new int[_p.Length]; _byRoad = new bool[_p.Length]; _done = new bool[_p.Length];
    }

    static void Mark(Vector2 a, Vector2 b, float r)
    {
        int C(float v) => Mathf.Clamp((int)((v + _half) / Cell), 0, _n - 1);
        var ab = b - a; float l2 = Mathf.Max(ab.LengthSquared(), 1e-6f);
        for (int j = C(Mathf.Min(a.Y, b.Y) - r); j <= C(Mathf.Max(a.Y, b.Y) + r); j++)
            for (int i = C(Mathf.Min(a.X, b.X) - r); i <= C(Mathf.Max(a.X, b.X) + r); i++)
            {
                var c = new Vector2(-_half + (i + 0.5f) * Cell, -_half + (j + 0.5f) * Cell);
                var q = a + ab * Mathf.Clamp((c - a).Dot(ab) / l2, 0f, 1f);
                if ((c - q).LengthSquared() <= r * r) _ground[j * _n + i] = true;
            }
    }

    /// <summary>Whether (x,z) is on a road.</summary>
    public static bool On(float x, float z)
    {
        if (!_built) Build();
        int i = (int)((x + _half) / Cell), j = (int)((z + _half) / Cell);
        return i >= 0 && j >= 0 && i < _n && j < _n && _ground[j * _n + i];
    }
    public static bool On(Vector2 p) => On(p.X, p.Y);

    /// <summary>Whether the whole straight line a-b is on roads.</summary>
    public static bool On(Vector2 a, Vector2 b)
    {
        int n = Mathf.Max(1, Mathf.CeilToInt((b - a).Length() / PointM));
        for (int i = 0; i <= n; i++) if (!On(a.Lerp(b, i / (float)n))) return false;
        return true;
    }

    /// <summary>What walking a route costs, in metres of open ground.</summary>
    public static float Cost(Vector2 from, List<Vector2> route, float roadSpeed)
    {
        float sum = 0f;
        foreach (var w in route)
        {
            float len = (w - from).Length(); int n = Mathf.Max(1, Mathf.CeilToInt(len / Cell));
            for (int i = 0; i < n; i++) sum += len / n / (On(from.Lerp(w, (i + 0.5f) / n)) ? roadSpeed : 1f);
            from = w;
        }
        return sum;
    }

    /// <summary>The quickest way using roads, or null if going straight there is as good. Each entry is a point to go to and whether the
    /// way to it from the one before is along a road (else it is open ground, and the caller has to get round buildings).</summary>
    public static List<(Vector2 p, bool road)> Route(Vector2 from, Vector2 to, float roadSpeed)
    {
        if (!_built) Build();
        float direct = (to - from).Length(), k = 1f / roadSpeed;
        float best = direct - Mathf.Max(WorthM, direct * WorthShare); int end = -1;
        if (roadSpeed <= 1f || best <= direct * k) return null;
        int n = _p.Length;
        for (int i = 0; i < n; i++)
        {
            _g[i] = (_p[i] - from).Length(); _h[i] = (_p[i] - to).Length() * k; _f[i] = _g[i] + _h[i];
            _from[i] = -1; _byRoad[i] = _done[i] = false;
        }
        while (true)
        {
            // the open node with the lowest possible total; nothing that can't beat the best way so far
            int c = Lowest(n, best);
            if (c < 0) break;
            _done[c] = true; _f[c] = float.MaxValue;
            float gc = _g[c]; var pc = _p[c];
            if (gc + (to - pc).Length() < best && _byRoad[c]) { best = gc + (to - pc).Length(); end = c; }
            if (_next[c] >= 0f) Relax(c, c + 1, gc + _next[c] * k, true);
            if (c > 0 && _next[c - 1] >= 0f) Relax(c, c - 1, gc + _next[c - 1] * k, true);
            if (!_byRoad[c]) continue;          // came here over open ground: going on over open ground is never shorter than straight
            RelaxOpen(c, n, best);
        }
        if (end < 0) return null;
        var res = new List<(Vector2, bool)> { (to, false) };
        for (int c = end; c >= 0; c = _from[c])
        {
            if (!_byRoad[c]) { res.Add((_p[c], false)); continue; }
            int a = _at[_from[c]], b = _at[c], d = a < b ? -1 : 1;
            for (int i = b; i != a; i += d) res.Add((_pts[i], true));
        }
        res.Reverse();
        return res;
    }

    static void Relax(int from, int to, float g, bool road)
    {
        if (_done[to] || g >= _g[to]) return;
        _g[to] = g; _f[to] = g + _h[to]; _from[to] = from; _byRoad[to] = road;
    }

    // The two passes over all nodes, several at a time: they are nearly all of the work.

    static int Lowest(int n, float below)
    {
        int w = Vec.Count, i = 0; var m = new Vec(float.MaxValue);
        for (; i <= n - w; i += w) m = System.Numerics.Vector.Min(m, new Vec(_f, i));
        float low = float.MaxValue;
        for (int j = 0; j < w; j++) low = Mathf.Min(low, m[j]);
        for (; i < n; i++) low = Mathf.Min(low, _f[i]);
        return low < below ? System.Array.IndexOf(_f, low, 0, n) : -1;
    }

    /// <summary>From node c over open ground to every other node that gets nearer that way and can still be part of a way better than best.</summary>
    static void RelaxOpen(int c, int n, float best)
    {
        int w = Vec.Count, i = 0; var x = new Vec(_px[c]); var z = new Vec(_pz[c]); var gc = new Vec(_g[c]); var b = new Vec(best);
        for (; i <= n - w; i += w)
        {
            var dx = new Vec(_px, i) - x; var dz = new Vec(_pz, i) - z;
            var g = gc + System.Numerics.Vector.SquareRoot(dx * dx + dz * dz);
            var hit = System.Numerics.Vector.LessThan(g, new Vec(_g, i)) & System.Numerics.Vector.LessThan(g + new Vec(_h, i), b);
            if (System.Numerics.Vector.EqualsAll(hit, System.Numerics.Vector<int>.Zero)) continue;
            for (int j = 0; j < w; j++) if (hit[j] != 0) Relax(c, i + j, g[j], false);
        }
        for (; i < n; i++) Relax(c, i, _g[c] + (_p[i] - _p[c]).Length(), false);
    }
}
