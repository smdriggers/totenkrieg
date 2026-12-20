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
    /// <summary>Grid spacing (m). Layers are stored in 240 m chunks that only exist once something has edited them.</summary>
    public const float Cell = 2f;
    public const int ChunkCells = 120;
    public const int LCut = 0, LFill = 1, LCrater = 2, LPile = 3;
    /// <summary>Derived layers kept equal to the sums (so a height lookup is one bilinear sample, not four): everything, and everything but built works.</summary>
    const int LAll = 4, LNoWorks = 5;
    public static int N;            // vertices per side
    public static float Half;
    static int _nc;
    static bool[] _touched;         // per chunk: has any layer been written?
    static float[][][] _L;          // [layer][chunk] -> ChunkCells+1 squared (null = all zero)
    public static bool Ready => _L != null;

    /// <summary>Raised (batched, from Flush) for each edited block with its world rectangle (minX, minZ, maxX, maxZ).</summary>
    public static event Action<float, float, float, float> Edited;

    public static void Reset(float mapSize)
    {
        Half = mapSize * 0.5f;
        N = Mathf.RoundToInt(mapSize / Cell) + 1;
        _nc = (N - 1 + ChunkCells - 1) / ChunkCells;
        _L = new float[6][][];
        for (int l = 0; l < 6; l++) _L[l] = new float[_nc * _nc][];
        _touched = new bool[_nc * _nc];
        _blocks.Clear();
    }

    const int CW = ChunkCells + 1;

    /// <summary>Layer value at vertex (i,j); 0 where nothing has been edited.</summary>
    public static float At(int layer, int i, int j)
    {
        if (i < 0) i = 0; else if (i >= N) i = N - 1;
        if (j < 0) j = 0; else if (j >= N) j = N - 1;
        int ci = Math.Min(i / ChunkCells, _nc - 1), cj = Math.Min(j / ChunkCells, _nc - 1);
        var c = _L[layer][cj * _nc + ci];
        return c == null ? 0f : c[(j - cj * ChunkCells) * CW + (i - ci * ChunkCells)];
    }

    /// <summary>Set a layer value, keeping the summed layers in step.</summary>
    static void Put(int layer, int i, int j, float v)
    {
        float old = At(layer, i, j);
        if (v == old) return;
        Write(layer, i, j, v);
        float d = v - old;
        Write(LAll, i, j, At(LAll, i, j) + d);
        if (layer >= LCrater) Write(LNoWorks, i, j, At(LNoWorks, i, j) + d);
    }

    static void Write(int layer, int i, int j, float v)
    {
        int ci = Math.Min(i / ChunkCells, _nc - 1), cj = Math.Min(j / ChunkCells, _nc - 1);
        _touched[cj * _nc + ci] = true;
        var arr = _L[layer][cj * _nc + ci] ??= new float[CW * CW];
        arr[(j - cj * ChunkCells) * CW + (i - ci * ChunkCells)] = v;
        // vertices on a chunk border are shared with the neighbour: keep both copies equal
        int li = i - ci * ChunkCells, lj = j - cj * ChunkCells;
        if (li == 0 && ci > 0) PutRaw(layer, ci - 1, cj, ChunkCells, lj, v);
        if (lj == 0 && cj > 0) PutRaw(layer, ci, cj - 1, li, ChunkCells, v);
        if (li == 0 && lj == 0 && ci > 0 && cj > 0) PutRaw(layer, ci - 1, cj - 1, ChunkCells, ChunkCells, v);
    }

    static void PutRaw(int layer, int ci, int cj, int li, int lj, float v)
    {
        _touched[cj * _nc + ci] = true;
        var arr = _L[layer][cj * _nc + ci] ??= new float[CW * CW];
        arr[lj * CW + li] = v;
    }

    static float Bil(int layer, float x, float z)
    {
        float fx = (x + Half) / Cell, fz = (z + Half) / Cell;
        int i = (int)Mathf.Floor(fx), j = (int)Mathf.Floor(fz);
        if (i < 0) { i = 0; fx = 0; } else if (i >= N - 1) { i = N - 2; fx = N - 1; }
        if (j < 0) { j = 0; fz = 0; } else if (j >= N - 1) { j = N - 2; fz = N - 1; }
        int ci = i / ChunkCells, cj = j / ChunkCells;
        // fast path: all four corners in one untouched chunk
        if ((i + 1) / ChunkCells == ci && (j + 1) / ChunkCells == cj && _L[layer][Math.Min(cj, _nc - 1) * _nc + Math.Min(ci, _nc - 1)] == null) return 0f;
        float tx = fx - i, tz = fz - j;
        return Mathf.Lerp(Mathf.Lerp(At(layer, i, j), At(layer, i + 1, j), tx), Mathf.Lerp(At(layer, i, j + 1), At(layer, i + 1, j + 1), tx), tz);
    }

    // ---------------------------------------------------------------- sampling

    /// <summary>True if no chunk the bilinear footprint of (x,z) touches has ever been edited (the common case far from the fighting).</summary>
    static bool Untouched(float x, float z)
    {
        int i = (int)Mathf.Floor((x + Half) / Cell), j = (int)Mathf.Floor((z + Half) / Cell);
        int c0 = Math.Clamp(i / ChunkCells, 0, _nc - 1), c1 = Math.Clamp((i + 1) / ChunkCells, 0, _nc - 1);
        int r0 = Math.Clamp(j / ChunkCells, 0, _nc - 1), r1 = Math.Clamp((j + 1) / ChunkCells, 0, _nc - 1);
        return !_touched[r0 * _nc + c0] && !_touched[r0 * _nc + c1] && !_touched[r1 * _nc + c0] && !_touched[r1 * _nc + c1];
    }

    /// <summary>Total height change from all layers at world x,z.</summary>
    public static float Delta(float x, float z) => _L == null || Untouched(x, z) ? 0f : Bil(LAll, x, z);

    /// <summary>Height change excluding built works (the parapet the shooter fires over).</summary>
    public static float DeltaNoWorks(float x, float z) => _L == null || Untouched(x, z) ? 0f : Bil(LNoWorks, x, z);

    // ---------------------------------------------------------------- edits

    static void ForVertices(float cx, float cz, float r, Action<int, int, float> f)
    {
        int i0 = Mathf.Max(0, Mathf.CeilToInt((cx - r + Half) / Cell)), i1 = Mathf.Min(N - 1, Mathf.FloorToInt((cx + r + Half) / Cell));
        int j0 = Mathf.Max(0, Mathf.CeilToInt((cz - r + Half) / Cell)), j1 = Mathf.Min(N - 1, Mathf.FloorToInt((cz + r + Half) / Cell));
        for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
            {
                float dx = -Half + i * Cell - cx, dz = -Half + j * Cell - cz;
                float d = Mathf.Sqrt(dx * dx + dz * dz);
                if (d <= r) f(i, j, d);
            }
    }

    // edits are reported in 16 m blocks and flushed in batches
    const float Block = 16f;
    static readonly System.Collections.Generic.HashSet<long> _blocks = new();

    public static void Notify(float x0, float z0, float x1, float z1)
    {
        int b0 = Mathf.FloorToInt((x0 + Half) / Block), b1 = Mathf.FloorToInt((x1 + Half) / Block);
        int c0 = Mathf.FloorToInt((z0 + Half) / Block), c1 = Mathf.FloorToInt((z1 + Half) / Block);
        for (int cz = c0; cz <= c1; cz++) for (int bx = b0; bx <= b1; bx++) _blocks.Add(((long)cz << 32) | (uint)bx);
    }

    /// <summary>Report all edits since the last flush. Called a few times a second by the terrain.</summary>
    public static void Flush()
    {
        if (_blocks.Count == 0) return;
        var list = new System.Collections.Generic.List<long>(_blocks);
        _blocks.Clear();
        foreach (var k in list)
        {
            float x0 = (int)(k & 0xffffffff) * Block - Half, z0 = (int)(k >> 32) * Block - Half;
            Edited?.Invoke(x0, z0, x0 + Block, z0 + Block);
        }
    }

    /// <summary>A shell crater: a bowl with a low raised lip. Cumulative, deepest 5 m.</summary>
    public static void AddCrater(float cx, float cz, float radius, float depth)
    {
        if (_L == null) return;
        float r = radius, lip = r * 1.35f;
        ForVertices(cx, cz, lip, (i, j, d) =>
        {
            float v = d < r ? -depth * (1f - (d / r) * (d / r)) : depth * 0.12f * (1f - (d - r) / (lip - r));
            Put(LCrater, i, j, Mathf.Clamp(At(LCrater, i, j) + v, -5f, 3f));
        });
        Notify(cx - lip - Cell, cz - lip - Cell, cx + lip + Cell, cz + lip + Cell);
    }

    /// <summary>Fire: the corpse mounds within radius are burned away.</summary>
    public static void Burn(float cx, float cz, float radius)
    {
        if (_L == null) return;
        bool any = false;
        ForVertices(cx, cz, radius, (i, j, d) => { if (At(LPile, i, j) > 0.001f) { Put(LPile, i, j, 0f); any = true; } });
        if (any) Notify(cx - radius - Cell, cz - radius - Cell, cx + radius + Cell, cz + radius + Cell);
    }

    /// <summary>One corpse: adds a low sloped mound (gaussian, sigma ~1.7 m).</summary>
    public static void AddPile(float x, float z, float amount = 0.05f)
    {
        if (_L == null) return;
        const float R = 5.5f;
        ForVertices(x, z, R, (i, j, d) => Put(LPile, i, j, Mathf.Min(4f, At(LPile, i, j) + amount * Mathf.Exp(-d * d / 6f))));
        Notify(x - R - Cell, z - R - Cell, x + R + Cell, z + R + Cell);
    }

    // ---- built works: the caller clears a rectangle then re-stamps every work that touches it

    public static void ClearWorks(float x0, float z0, float x1, float z1)
    {
        if (_L == null) return;
        int i0 = Mathf.Max(0, Mathf.FloorToInt((x0 + Half) / Cell)), i1 = Mathf.Min(N - 1, Mathf.CeilToInt((x1 + Half) / Cell));
        int j0 = Mathf.Max(0, Mathf.FloorToInt((z0 + Half) / Cell)), j1 = Mathf.Min(N - 1, Mathf.CeilToInt((z1 + Half) / Cell));
        for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
            {
                if (At(LCut, i, j) != 0f) Put(LCut, i, j, 0f);
                if (At(LFill, i, j) != 0f) Put(LFill, i, j, 0f);
            }
    }

    /// <summary>Dig: lowers the vertices near (x,z) to at most -depth. Full depth within flat of the centre, sloping out to reach. Min-merged.</summary>
    public static void StampCut(float x, float z, float depth, float reach, float flat = 1.2f)
    {
        ForVertices(x, z, reach, (i, j, d) =>
        {
            float v = -depth * Mathf.Clamp((reach - d) / (reach - flat), 0f, 1f);
            if (v < At(LCut, i, j)) Put(LCut, i, j, v);
        });
    }

    /// <summary>Rampart: raises the vertices near (x,z) to at most height. Max-merged.</summary>
    public static void StampFill(float x, float z, float height, float reach, float flat = 0.8f)
    {
        ForVertices(x, z, reach, (i, j, d) =>
        {
            float v = height * Mathf.Clamp((reach - d) / (reach - flat), 0f, 1f);
            if (v > At(LFill, i, j)) Put(LFill, i, j, v);
        });
    }
}
