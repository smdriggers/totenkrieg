using Godot;

/// <summary>
/// Which ground of a generated map is under trees, for slowing whoever goes through: a 10 m grid, filled while the map is
/// made and only read after, so safe from any thread.
/// </summary>
public static class Woods
{
    public const float FootPace = 0.7f, WheelPace = 0.4f, OrchardPace = 0.85f;      // PLACEHOLDER: share of speed kept among trees
    const float Cell = 10f, Half = 5000f;
    const int N = 1000;
    static byte[] _g;      // 1 wood, 2 orchard

    static bool[] _open;      // roads, village ground and yards: no trees or fields, whatever grows round them

    public static void Reset() { _g = null; _open = null; }

    public static void Clear(Vector2 centre, float radius)
    {
        _open ??= new bool[N * N];
        int i0 = Mathf.Max(0, (int)((centre.X - radius + Half) / Cell)), i1 = Mathf.Min(N - 1, (int)((centre.X + radius + Half) / Cell));
        int j0 = Mathf.Max(0, (int)((centre.Y - radius + Half) / Cell)), j1 = Mathf.Min(N - 1, (int)((centre.Y + radius + Half) / Cell));
        for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
                if (new Vector2(-Half + (i + 0.5f) * Cell - centre.X, -Half + (j + 0.5f) * Cell - centre.Y).Length() <= radius) _open[j * N + i] = true;
    }

    public static bool Cleared(float x, float z)
    {
        if (_open == null) return false;
        int i = (int)((x + Half) / Cell), j = (int)((z + Half) / Cell);
        return i >= 0 && j >= 0 && i < N && j < N && _open[j * N + i];
    }

    /// <summary>How far a wood reaches in one direction, 0.6 to 1 of the way to the edge of the oval in its rectangle.</summary>
    public static float Edge(float angle, int seed) =>
        0.8f + 0.13f * Mathf.Sin(3f * angle + seed % 628 * 0.01f) + 0.07f * Mathf.Sin(5f * angle + seed / 7 % 628 * 0.01f);

    /// <summary>Whether a place, measured from a wood's middle along its own axes, is inside its ragged outline.</summary>
    public static bool Inside(float lx, float lz, Vector2 size, int seed)
    {
        float u = lx / (size.X * 0.5f), v = lz / (size.Y * 0.5f), e = Edge(Mathf.Atan2(v, u), seed);
        return u * u + v * v <= e * e;
    }

    public static void Add(Vector2 centre, Vector2 size, float yaw, bool orchard, int seed)
    {
        _g ??= new byte[N * N];
        float c = Mathf.Cos(yaw), s = Mathf.Sin(yaw), r = size.Length() * 0.5f;
        int i0 = Mathf.Max(0, (int)((centre.X - r + Half) / Cell)), i1 = Mathf.Min(N - 1, (int)((centre.X + r + Half) / Cell));
        int j0 = Mathf.Max(0, (int)((centre.Y - r + Half) / Cell)), j1 = Mathf.Min(N - 1, (int)((centre.Y + r + Half) / Cell));
        for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
            {
                float wx = -Half + (i + 0.5f) * Cell - centre.X, wz = -Half + (j + 0.5f) * Cell - centre.Y;
                float lx = c * wx - s * wz, lz = s * wx + c * wz;
                if (_open != null && _open[j * N + i]) continue;
                if (orchard ? Mathf.Abs(lx) <= size.X * 0.5f && Mathf.Abs(lz) <= size.Y * 0.5f : Inside(lx, lz, size, seed)) _g[j * N + i] = (byte)(orchard ? 2 : 1);
            }
    }

    /// <summary>Square kilometres under woods (not orchards).</summary>
    public static float WoodedKm2()
    {
        int n = 0;
        if (_g != null) foreach (var b in _g) if (b == 1) n++;
        return n * Cell * Cell / 1e6f;
    }

    public static float Pace(float x, float z, bool wheels)
    {
        if (_g == null) return 1f;
        int i = (int)((x + Half) / Cell), j = (int)((z + Half) / Cell);
        if (i < 0 || j < 0 || i >= N || j >= N) return 1f;
        return _g[j * N + i] switch { 1 => wheels ? WheelPace : FootPace, 2 => OrchardPace, _ => 1f };
    }
}
