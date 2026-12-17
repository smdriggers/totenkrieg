using System;
using Godot;

/// <summary>
/// Gameplay terrain relief: a 5 m grid of height changes layered on the analytic base terrain. Everything that
/// changes the ground writes here (trench cuts, ramparts, shell craters, corpse piles); vision, direct-fire line of
/// sight, unit heights and the terrain mesh all read the same numbers.
/// Layers (metres, added to the base height): Cut (trench dug down, &lt;= 0), Fill (ramparts, &gt;= 0),
/// Crater (shells, signed) and Pile (corpse mounds, &gt;= 0).
/// </summary>
public static class Relief
{
    public const float Cell = 5f;
    public static int N;            // vertices per side
    public static float Half;
    public static float[] Cut, Fill, Crater, Pile;
    public static bool Ready => Cut != null;

    /// <summary>Raised after any edit with the edited world rectangle (minX, minZ, maxX, maxZ).</summary>
    public static event Action<float, float, float, float> Edited;

    public static void Reset(float mapSize)
    {
        Half = mapSize * 0.5f;
        N = Mathf.RoundToInt(mapSize / Cell) + 1;
        Cut = new float[N * N]; Fill = new float[N * N]; Crater = new float[N * N]; Pile = new float[N * N];
    }

    public static void Notify(float x0, float z0, float x1, float z1) => Edited?.Invoke(x0, z0, x1, z1);

    // ---------------------------------------------------------------- sampling

    static float Bil(float[] a, float x, float z)
    {
        float fx = (x + Half) / Cell, fz = (z + Half) / Cell;
        int i = (int)Mathf.Floor(fx), j = (int)Mathf.Floor(fz);
        if (i < 0) { i = 0; fx = 0; } else if (i >= N - 1) { i = N - 2; fx = N - 1; }
        if (j < 0) { j = 0; fz = 0; } else if (j >= N - 1) { j = N - 2; fz = N - 1; }
        float tx = fx - i, tz = fz - j;
        int k = j * N + i;
        return Mathf.Lerp(Mathf.Lerp(a[k], a[k + 1], tx), Mathf.Lerp(a[k + N], a[k + N + 1], tx), tz);
    }

    /// <summary>Total height change from all layers at world x,z.</summary>
    public static float Delta(float x, float z) => Cut == null ? 0f : Bil(Cut, x, z) + Bil(Fill, x, z) + Bil(Crater, x, z) + Bil(Pile, x, z);

    /// <summary>Height change excluding built works (the parapet the shooter fires over).</summary>
    public static float DeltaNoWorks(float x, float z) => Cut == null ? 0f : Bil(Crater, x, z) + Bil(Pile, x, z);

    public static float PileAt(float x, float z) => Cut == null ? 0f : Bil(Pile, x, z);
    public static float CraterAt(float x, float z) => Cut == null ? 0f : Bil(Crater, x, z);
    public static float WorksAt(float x, float z) => Cut == null ? 0f : Bil(Cut, x, z) + Bil(Fill, x, z);

    // ---------------------------------------------------------------- edits

    /// <summary>A shell crater: a bowl with a low raised lip. Cumulative, deepest 5 m.</summary>
    public static void AddCrater(float cx, float cz, float radius, float depth)
    {
        if (Cut == null) return;
        float r = radius, lip = r * 1.35f;
        ForVertices(cx, cz, lip, (idx, d) =>
        {
            float v = d < r ? -depth * (1f - (d / r) * (d / r)) : depth * 0.12f * (1f - (d - r) / (lip - r));
            Crater[idx] = Mathf.Clamp(Crater[idx] + v, -5f, 3f);
        });
        Edited?.Invoke(cx - lip - Cell, cz - lip - Cell, cx + lip + Cell, cz + lip + Cell);
    }

    /// <summary>One corpse: adds a low sloped mound (gaussian, sigma ~2 m).</summary>
    public static void AddPile(float x, float z, float amount = 0.05f)
    {
        if (Cut == null) return;
        const float R = 7f;
        ForVertices(x, z, R, (idx, d) => { Pile[idx] = Mathf.Min(4f, Pile[idx] + amount * Mathf.Exp(-d * d / 8f)); });
        Edited?.Invoke(x - R - Cell, z - R - Cell, x + R + Cell, z + R + Cell);
    }

    static void ForVertices(float cx, float cz, float r, Action<int, float> f)
    {
        int i0 = Mathf.Max(0, Mathf.CeilToInt((cx - r + Half) / Cell)), i1 = Mathf.Min(N - 1, Mathf.FloorToInt((cx + r + Half) / Cell));
        int j0 = Mathf.Max(0, Mathf.CeilToInt((cz - r + Half) / Cell)), j1 = Mathf.Min(N - 1, Mathf.FloorToInt((cz + r + Half) / Cell));
        for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
            {
                float dx = -Half + i * Cell - cx, dz = -Half + j * Cell - cz;
                float d = Mathf.Sqrt(dx * dx + dz * dz);
                if (d <= r) f(j * N + i, d);
            }
    }

    // ---- built works: the caller clears a rectangle then re-stamps every work that touches it

    public static void ClearWorks(float x0, float z0, float x1, float z1)
    {
        if (Cut == null) return;
        int i0 = Mathf.Max(0, Mathf.FloorToInt((x0 + Half) / Cell)), i1 = Mathf.Min(N - 1, Mathf.CeilToInt((x1 + Half) / Cell));
        int j0 = Mathf.Max(0, Mathf.FloorToInt((z0 + Half) / Cell)), j1 = Mathf.Min(N - 1, Mathf.CeilToInt((z1 + Half) / Cell));
        for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++) { Cut[j * N + i] = 0f; Fill[j * N + i] = 0f; }
    }

    /// <summary>Dig: lowers the vertices near (x,z) to at most -depth*falloff. Min-merged, so overlapping cuts don't add.</summary>
    public static void StampCut(float x, float z, float depth, float reach)
    {
        ForVertices(x, z, reach, (idx, d) => { float v = -depth * Mathf.Min(1f, (1f - d / reach) * 1.8f); if (v < Cut[idx]) Cut[idx] = v; });
    }

    /// <summary>Rampart: raises the vertices near (x,z) to at most height*falloff. Max-merged.</summary>
    public static void StampFill(float x, float z, float height, float reach)
    {
        ForVertices(x, z, reach, (idx, d) => { float v = height * (1f - d / reach); if (v > Fill[idx]) Fill[idx] = v; });
    }
}
