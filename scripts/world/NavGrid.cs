using Godot;

/// <summary>Static 5 m obstacle grid (doc: 5 m cells -> 2000x2000 for a 10 km section). Buildings block movement.</summary>
public static class NavGrid
{
    public const float Cell = 5f;
    static int _n;
    static float _half;
    static byte[] _b;
    static bool[] _steep;       // too steep for wheels; null on a map where that was never worked out

    public static void Reset(float mapSize = 10000f)
    {
        _n = Mathf.CeilToInt(mapSize / Cell);
        _half = mapSize * 0.5f;
        _b = new byte[_n * _n];
        _steep = null;
    }

    static void Ensure() { if (_b == null) Reset(); }

    public static void AddBox(Vector3 center, Vector2 halfExt, float yaw)
    {
        Ensure();
        float c = Mathf.Cos(yaw), s = Mathf.Sin(yaw);
        float r = Mathf.Sqrt(halfExt.X * halfExt.X + halfExt.Y * halfExt.Y);
        int i0 = Mathf.Max(0, Mathf.FloorToInt((center.X - r + _half) / Cell)), i1 = Mathf.Min(_n - 1, Mathf.FloorToInt((center.X + r + _half) / Cell));
        int j0 = Mathf.Max(0, Mathf.FloorToInt((center.Z - r + _half) / Cell)), j1 = Mathf.Min(_n - 1, Mathf.FloorToInt((center.Z + r + _half) / Cell));
        for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
            {
                float wx = -_half + (i + 0.5f) * Cell - center.X, wz = -_half + (j + 0.5f) * Cell - center.Z;
                float lx = c * wx - s * wz, lz = s * wx + c * wz;
                if (Mathf.Abs(lx) <= halfExt.X + Cell * 0.4f && Mathf.Abs(lz) <= halfExt.Y + Cell * 0.4f) _b[j * _n + i] = 1;
            }
    }

    /// <summary>Block every cell whose centre the test picks out (deep water).</summary>
    public static void BlockWhere(System.Func<float, float, bool> blocked)
    {
        Ensure();
        for (int j = 0; j < _n; j++)
            for (int i = 0; i < _n; i++)
                if (blocked(CenterOf(i), CenterOf(j))) _b[j * _n + i] = 1;
    }

    /// <summary>Note the cells that wheels can't cross.</summary>
    public static void MarkSteep(System.Func<float, float, bool> steep)
    {
        Ensure();
        _steep = new bool[_n * _n];
        System.Threading.Tasks.Parallel.For(0, _n, j => { for (int i = 0; i < _n; i++) _steep[j * _n + i] = steep(CenterOf(i), CenterOf(j)); });
    }

    public static bool SteepCell(int i, int j) => _steep != null && i >= 0 && j >= 0 && i < _n && j < _n && _steep[j * _n + i];
    public static bool Steep(float x, float z) => SteepCell(ToCell(x), ToCell(z));
    /// <summary>Blocked, or (for somebody on wheels, or who would rather go round) too steep.</summary>
    public static bool BlockedCell(int i, int j, bool noSteep) => BlockedCell(i, j) || (noSteep && SteepCell(i, j));

    public static string Dump(float x, float z, int rc)
    {
        var sb = new System.Text.StringBuilder("\n");
        int ci = (int)((x + _half) / Cell), cj = (int)((z + _half) / Cell);
        for (int j = cj - rc; j <= cj + rc; j++)
        {
            for (int i = ci - rc; i <= ci + rc; i++) sb.Append(i == ci && j == cj ? 'Z' : (BlockedCell(i, j) ? '#' : '.'));
            sb.Append('\n');
        }
        return sb.ToString();
    }

    public static int N { get { Ensure(); return _n; } }
    public static int ToCell(float v) => (int)((v + _half) / Cell);
    public static float CenterOf(int cell) => -_half + (cell + 0.5f) * Cell;
    public static bool BlockedCell(int i, int j) => _b == null || i < 0 || j < 0 || i >= _n || j >= _n || _b[j * _n + i] != 0;

    public static bool Blocked(float x, float z)
    {
        if (_b == null) return false;
        int i = (int)((x + _half) / Cell), j = (int)((z + _half) / Cell);
        if (i < 0 || j < 0 || i >= _n || j >= _n) return true;
        return _b[j * _n + i] != 0;
    }

    /// <summary>Move with simple wall sliding.</summary>
    public static void Move(ref float x, ref float z, float dx, float dz)
    {
        if (!Blocked(x + dx, z + dz)) { x += dx; z += dz; return; }
        if (!Blocked(x + dx, z)) { x += dx; return; }
        if (!Blocked(x, z + dz)) { z += dz; return; }
    }
}
