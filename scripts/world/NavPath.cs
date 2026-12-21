using System.Collections.Generic;
using Godot;

/// <summary>
/// Routes for unit anchors round buildings: A* on the 5 m NavGrid (8 neighbours, no cutting blocked corners), then
/// shortened to the fewest straight legs that stay on clear cells. Used for every march order (move, rejoin, garrison
/// approach, trench approach) so a unit goes round a building instead of pressing into its wall.
/// </summary>
public static class NavPath
{
    const int MaxExpand = 120000;      // cells; a whole 10 km map is 4 M, a village detour a few thousand

    /// <summary>True if the straight line a-b crosses no blocked NavGrid cell.</summary>
    public static bool Clear(Vector2 a, Vector2 b, bool noSteep = false)
    {
        float len = (b - a).Length();
        int n = Mathf.CeilToInt(len / (NavGrid.Cell * 0.25f));
        for (int i = 1; i <= n; i++) { var p = a.Lerp(b, i / (float)n); if (NavGrid.Blocked(p.X, p.Y) || (noSteep && NavGrid.Steep(p.X, p.Y))) return false; }
        return true;
    }

    /// <summary>The goal moved off any building footprint it lies in (a group move can drop a unit's spot onto a house).</summary>
    public static Vector2 SafeGoal(Vector2 goal)
    {
        var b = BuildingIndex.At(goal.X, goal.Y);
        return River.Dry(b != null ? b.PushedOut(goal, 2f) : goal);
    }

    /// <summary>The quickest way for somebody who is roadSpeed times as fast on a road: along roads where that saves time, round
    /// buildings on the open ground between. Same result as Find if no road helps.</summary>
    public static List<Vector2> FindFastest(Vector2 from, Vector2 to, float roadSpeed, bool bridgeOnly = false)
    {
        to = SafeGoal(to);
        // the other side of the river: by way of a crossing
        if (River.Apart(from, to) && River.Over(from, to, bridgeOnly, out var enter, out var leave))
        {
            var way = enter is Vector2 e ? FindFastest(from, e, roadSpeed, bridgeOnly) : new List<Vector2>();
            way.Add(leave);
            way.AddRange(FindFastest(leave, to, roadSpeed, bridgeOnly));
            return way;
        }
        var by = RoadNet.Route(from, to, roadSpeed);
        // wheels never leave a road for steep ground; somebody on foot climbs it unless going round is quicker
        List<Vector2> Along(bool noSteep)
        {
            if (by == null) return Find(from, to, noSteep: noSteep);
            var path = new List<Vector2>();
            foreach (var (p, road) in by)
            {
                if (road) path.Add(p); else path.AddRange(Find(path.Count > 0 ? path[^1] : from, p, noSteep: noSteep));
            }
            return path;
        }
        if (bridgeOnly) return Along(true);
        var over = Along(false);
        if (!CrossesSteep(from, over)) return over;
        var round = Along(true);
        return Time(from, round, roadSpeed) < Time(from, over, roadSpeed) ? round : over;
    }

    const float SampleM = 10f;

    static bool CrossesSteep(Vector2 from, List<Vector2> route)
    {
        foreach (var w in route)
        {
            int n = Mathf.CeilToInt((w - from).Length() / NavGrid.Cell);
            for (int i = 0; i <= n; i++) { var p = from.Lerp(w, n == 0 ? 0f : i / (float)n); if (NavGrid.Steep(p.X, p.Y)) return true; }
            from = w;
        }
        return false;
    }

    /// <summary>How long walking a route takes, in metres of open level ground.</summary>
    static float Time(Vector2 from, List<Vector2> route, float roadSpeed)
    {
        float sum = 0f;
        foreach (var w in route)
        {
            var d = w - from; float len = d.Length(); int n = Mathf.Max(1, Mathf.CeilToInt(len / SampleM));
            for (int i = 0; i < n; i++)
            {
                var p = from.Lerp(w, i / (float)n);
                sum += len / n / (Topography.Pace(p, d, false) * (RoadNet.On(p) ? Mathf.Max(roadSpeed, 1f) : 1f));
            }
            from = w;
        }
        return sum;
    }

    /// <summary>Waypoints from 'from' to 'to' (the last one is 'to' itself). Straight line if nothing is in the way.</summary>
    public static List<Vector2> Find(Vector2 from, Vector2 to, int maxExpand = MaxExpand, bool noSteep = false)
    {
        to = SafeGoal(to);
        var path = new List<Vector2>();
        if (Clear(from, to, noSteep)) { path.Add(to); return path; }
        int si = NavGrid.ToCell(from.X), sj = NavGrid.ToCell(from.Y);
        int gi = NavGrid.ToCell(to.X), gj = NavGrid.ToCell(to.Y);
        // start or goal on a blocked cell (right by a wall): use the nearest clear cell
        if (NavGrid.BlockedCell(si, sj)) Nearest(ref si, ref sj, from);
        if (NavGrid.BlockedCell(gi, gj)) Nearest(ref gi, ref gj, to);
        int n = NavGrid.N;
        int start = sj * n + si, goal = gj * n + gi;
        var g = new Dictionary<int, float> { [start] = 0f };
        var parent = new Dictionary<int, int> { [start] = start };
        var open = new PriorityQueue<int, float>();
        open.Enqueue(start, H(si, sj, gi, gj));
        int best = start; float bestH = H(si, sj, gi, gj);
        int expanded = 0;
        var closed = new HashSet<int>();
        while (open.TryDequeue(out int c, out _))
        {
            if (c == goal) { best = c; break; }
            if (!closed.Add(c)) continue;
            if (++expanded > maxExpand) break;
            int ci = c % n, cj = c / n;
            float gc = g[c];
            float hc = H(ci, cj, gi, gj);
            if (hc < bestH) { bestH = hc; best = c; }
            for (int dj = -1; dj <= 1; dj++)
                for (int di = -1; di <= 1; di++)
                {
                    if (di == 0 && dj == 0) continue;
                    int ni = ci + di, nj = cj + dj;
                    if (NavGrid.BlockedCell(ni, nj, noSteep)) continue;
                    if (di != 0 && dj != 0 && (NavGrid.BlockedCell(ci + di, cj, noSteep) || NavGrid.BlockedCell(ci, cj + dj, noSteep))) continue;
                    int nc = nj * n + ni;
                    float ng = gc + (di != 0 && dj != 0 ? 1.4142f : 1f);
                    if (g.TryGetValue(nc, out float og) && og <= ng) continue;
                    g[nc] = ng; parent[nc] = c;
                    open.Enqueue(nc, ng + H(ni, nj, gi, gj));
                }
        }
        PerfLog.NavBuilds++;
        // cells from start to the goal (or to the closest cell reached, if the goal is cut off)
        var cells = new List<Vector2>();
        for (int c = best; ; c = parent[c])
        {
            cells.Add(new Vector2(NavGrid.CenterOf(c % n), NavGrid.CenterOf(c / n)));
            if (c == start) break;
        }
        cells.Reverse();
        // string-pull: from each point, jump to the farthest later point in a clear straight line
        var p = from; int k = 0;
        while (k < cells.Count)
        {
            int far = k;
            for (int m = cells.Count - 1; m > k; m--) if (Clear(p, cells[m], noSteep)) { far = m; break; }
            p = cells[far]; path.Add(p); k = far + 1;
        }
        // last leg to the goal itself, which may lie on a padded cell by a wall; or, if the goal is cut off on the coarse grid
        // (its padding closes gaps between houses that are wide enough to walk), finish on the fine, true-wall grid
        var end = path.Count > 0 ? path[^1] : from;
        if (FineClear(end, to)) path.Add(to);
        else path.AddRange(FindFine(end, to, maxExpand / 4));
        return path;
    }

    // ---------------------------------------------------------------- fine grid against the true walls
    public const float FineCell = 1.5f, FineClearM = 0.6f;

    /// <summary>A point too close to a wall to walk (inside a building or within FineClearM of one).</summary>
    public static bool FineBlocked(float x, float z)
    {
        const float m = FineClearM;
        return BuildingIndex.At(x, z) != null || BuildingIndex.At(x + m, z) != null || BuildingIndex.At(x - m, z) != null
            || BuildingIndex.At(x, z + m) != null || BuildingIndex.At(x, z - m) != null;
    }

    static bool FineClear(Vector2 a, Vector2 b)
    {
        float len = (b - a).Length();
        int n = Mathf.CeilToInt(len / 0.5f);
        for (int i = 1; i <= n; i++) { var p = a.Lerp(b, i / (float)n); if (BuildingIndex.At(p.X, p.Y) != null) return false; }
        return true;
    }

    /// <summary>Like Find, but on a 1.5 m grid laid round 'from', against the buildings' true walls: for soldiers on foot, who
    /// fit through gaps the 5 m NavGrid closes. If 'to' can't be reached it ends at the closest point that can.</summary>
    public static List<Vector2> FindFine(Vector2 from, Vector2 to, int maxExpand = 8000)
    {
        to = SafeGoal(to);
        var path = new List<Vector2>();
        if (FineClear(from, to)) { path.Add(to); return path; }
        const int W = 1 << 12, Half = W / 2;                        // cells keyed relative to 'from' (+/- 3 km)
        Vector2 C(int i, int j) => from + new Vector2((i - Half) * FineCell, (j - Half) * FineCell);
        int gi = Half + Mathf.RoundToInt((to.X - from.X) / FineCell), gj = Half + Mathf.RoundToInt((to.Y - from.Y) / FineCell);
        gi = Mathf.Clamp(gi, 1, W - 2); gj = Mathf.Clamp(gj, 1, W - 2);
        int start = Half * W + Half, goal = gj * W + gi;
        var blocked = new Dictionary<int, bool>();
        bool B(int i, int j)
        {
            int c = j * W + i;
            if (i <= 0 || j <= 0 || i >= W - 1 || j >= W - 1) return true;
            // right round the start only the walls themselves count, so a man wedged in a narrow corner can get out of it
            bool nearStart = Mathf.Abs(i - Half) <= 2 && Mathf.Abs(j - Half) <= 2;
            if (!blocked.TryGetValue(c, out bool v)) { var p = C(i, j); blocked[c] = v = nearStart ? BuildingIndex.At(p.X, p.Y) != null : FineBlocked(p.X, p.Y); }
            return v;
        }
        var g = new Dictionary<int, float> { [start] = 0f };
        var parent = new Dictionary<int, int> { [start] = start };
        var open = new PriorityQueue<int, float>();
        open.Enqueue(start, H(Half, Half, gi, gj));
        var closed = new HashSet<int>();
        int best = start; float bestH = H(Half, Half, gi, gj), expanded = 0;
        while (open.TryDequeue(out int c, out _))
        {
            int ci = c % W, cj = c / W;
            float hc = H(ci, cj, gi, gj);
            if (hc < bestH) { bestH = hc; best = c; }
            if (c == goal || hc <= 1.5f && FineClear(C(ci, cj), to)) { best = c; break; }
            if (!closed.Add(c)) continue;
            if (++expanded > maxExpand) break;
            float gc = g[c];
            for (int dj = -1; dj <= 1; dj++)
                for (int di = -1; di <= 1; di++)
                {
                    if (di == 0 && dj == 0) continue;
                    int ni = ci + di, nj = cj + dj;
                    if (B(ni, nj)) continue;
                    if (di != 0 && dj != 0 && (B(ci + di, cj) || B(ci, cj + dj))) continue;
                    int nc = nj * W + ni;
                    float ng = gc + (di != 0 && dj != 0 ? 1.4142f : 1f);
                    if (g.TryGetValue(nc, out float og) && og <= ng) continue;
                    g[nc] = ng; parent[nc] = c;
                    open.Enqueue(nc, ng + H(ni, nj, gi, gj));
                }
        }
        var cells = new List<Vector2>();
        for (int c = best; ; c = parent[c])
        {
            cells.Add(c == start ? from : C(c % W, c / W));
            if (c == start) break;
        }
        cells.Reverse();
        if (FineClear(cells[^1], to)) cells.Add(to);
        var p = from; int k = 1;
        while (k < cells.Count)
        {
            int far = k;
            for (int m = cells.Count - 1; m > k; m--) if (FineClear(p, cells[m])) { far = m; break; }
            p = cells[far]; path.Add(p); k = far + 1;
        }
        if (path.Count == 0) path.Add(from);
        return path;
    }

    static float H(int i, int j, int gi, int gj)
    {
        int dx = Mathf.Abs(i - gi), dz = Mathf.Abs(j - gj);
        return Mathf.Max(dx, dz) + 0.4142f * Mathf.Min(dx, dz);
    }

    static void Nearest(ref int i, ref int j, Vector2 p)
    {
        int bi = i, bj = j; float bd = float.MaxValue;
        for (int r = 1; r <= 8 && bd == float.MaxValue; r++)
            for (int dj = -r; dj <= r; dj++)
                for (int di = -r; di <= r; di++)
                {
                    if (Mathf.Max(Mathf.Abs(di), Mathf.Abs(dj)) != r || NavGrid.BlockedCell(i + di, j + dj)) continue;
                    float d = (new Vector2(NavGrid.CenterOf(i + di), NavGrid.CenterOf(j + dj)) - p).LengthSquared();
                    if (d < bd) { bd = d; bi = i + di; bj = j + dj; }
                }
        i = bi; j = bj;
    }
}
