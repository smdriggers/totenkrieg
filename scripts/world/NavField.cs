using System.Collections.Generic;
using Godot;

/// <summary>
/// Obstacle-aware flow field toward one goal, on the 5 m NavGrid, in a window of +/-R cells around the goal.
/// Zombies use it only when walking straight at their goal gets them stuck behind buildings.
/// </summary>
public class NavField
{
    public const int R = 70;                 // window radius in cells (350 m)
    public int Ox, Oz, W;                    // window origin (cell coords) and width
    public float[] D;

    public static NavField Build(int gi, int gj)
    {
        var f = new NavField { W = 2 * R + 1, Ox = gi - R, Oz = gj - R };
        f.D = new float[f.W * f.W];
        System.Array.Fill(f.D, float.MaxValue);
        var pq = new PriorityQueue<int, float>();
        int start = R * f.W + R;
        f.D[start] = 0f;
        pq.Enqueue(start, 0f);
        while (pq.TryDequeue(out int c, out float d))
        {
            if (d > f.D[c]) continue;
            int ci = c % f.W, cj = c / f.W;
            for (int dj = -1; dj <= 1; dj++)
                for (int di = -1; di <= 1; di++)
                {
                    if (di == 0 && dj == 0) continue;
                    int ni = ci + di, nj = cj + dj;
                    if (ni < 0 || nj < 0 || ni >= f.W || nj >= f.W) continue;
                    if (NavGrid.BlockedCell(f.Ox + ni, f.Oz + nj)) continue;
                    if (di != 0 && dj != 0 && (NavGrid.BlockedCell(f.Ox + ci + di, f.Oz + cj) || NavGrid.BlockedCell(f.Ox + ci, f.Oz + cj + dj))) continue;
                    float nd = d + (di != 0 && dj != 0 ? 1.4142f : 1f);
                    int n = nj * f.W + ni;
                    if (nd < f.D[n]) { f.D[n] = nd; pq.Enqueue(n, nd); }
                }
        }
        return f;
    }

    /// <summary>The centre of the neighbouring cell that is closest (by path) to the goal.</summary>
    public bool TryStep(float x, float z, out float tx, out float tz)
    {
        tx = tz = 0f;
        int ci = NavGrid.ToCell(x) - Ox, cj = NavGrid.ToCell(z) - Oz;
        if (ci < 1 || cj < 1 || ci >= W - 1 || cj >= W - 1) return false;
        float here = D[cj * W + ci];
        float best = here; int bi = ci, bj = cj;
        for (int dj = -1; dj <= 1; dj++)
            for (int di = -1; di <= 1; di++)
            {
                if (di == 0 && dj == 0) continue;
                if (di != 0 && dj != 0 && (NavGrid.BlockedCell(Ox + ci + di, Oz + cj) || NavGrid.BlockedCell(Ox + ci, Oz + cj + dj))) continue;   // no cutting across a blocked corner
                float d = D[(cj + dj) * W + ci + di];
                if (d < best) { best = d; bi = ci + di; bj = cj + dj; }
            }
        if (bi == ci && bj == cj) return false;
        tx = NavGrid.CenterOf(Ox + bi); tz = NavGrid.CenterOf(Oz + bj);
        return true;
    }
}

/// <summary>Shared cache of flow fields keyed by goal cell. Safe to ask from several threads; each field is built once.</summary>
public static class NavFields
{
    static readonly System.Collections.Concurrent.ConcurrentDictionary<long, System.Lazy<NavField>> _c = new();
    public static NavField Get(float gx, float gz)
    {
        int gi = NavGrid.ToCell(gx), gj = NavGrid.ToCell(gz);
        long key = ((long)gi << 20) | (uint)gj;
        if (_c.TryGetValue(key, out var f)) return f.Value;
        if (_c.Count > 60) _c.Clear();
        return _c.GetOrAdd(key, _ => new System.Lazy<NavField>(() => { System.Threading.Interlocked.Increment(ref PerfLog.NavBuilds); return NavField.Build(gi, gj); })).Value;
    }
}
