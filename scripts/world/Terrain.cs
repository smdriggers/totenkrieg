using System;
using Godot;

/// <summary>
/// Greybox rolling terrain inspired by eastern Belgium (Ardennes/Eifel plateau with a stream valley).
/// Everything is analytic noise + a valley carve, so it is fully editable from the inspector.
/// Terrain generation is going to be its own project later; this is a stand-in.
/// </summary>
[Tool, GlobalClass]
public partial class Terrain : Node3D
{
    public static Terrain Instance;
    public static event Action Rebuilt;

    float _mapSize = 10000f, _cell = 20f, _plateau = 380f, _hillAmp = 38f, _hillWave = 1600f, _detailAmp = 3.5f, _detailWave = 140f;
    float _valleyDepth = 42f, _valleyHalfWidth = 260f, _valleyOffsetX = -650f, _valleySwing = 450f, _tilt = 0.006f;
    float _flatRadius = 350f;
    int _seed = 7;

    [Export] public float MapSizeM { get => _mapSize; set { _mapSize = value; Queue(); } }
    [Export] public float CellM { get => _cell; set { _cell = Mathf.Max(5f, value); Queue(); } }
    [Export] public int NoiseSeed { get => _seed; set { _seed = value; Queue(); } }
    /// <summary>Base elevation (m) â€” the Ardennes plateau sits around 350-600 m.</summary>
    [Export] public float PlateauElevationM { get => _plateau; set { _plateau = value; Queue(); } }
    [Export] public float HillAmplitudeM { get => _hillAmp; set { _hillAmp = value; Queue(); } }
    [Export] public float HillWavelengthM { get => _hillWave; set { _hillWave = value; Queue(); } }
    [Export] public float DetailAmplitudeM { get => _detailAmp; set { _detailAmp = value; Queue(); } }
    [Export] public float DetailWavelengthM { get => _detailWave; set { _detailWave = value; Queue(); } }
    [Export] public float OverallTilt { get => _tilt; set { _tilt = value; Queue(); } }
    [ExportGroup("Stream valley")]
    [Export] public float ValleyDepthM { get => _valleyDepth; set { _valleyDepth = value; Queue(); } }
    [Export] public float ValleyHalfWidthM { get => _valleyHalfWidth; set { _valleyHalfWidth = value; Queue(); } }
    [Export] public float ValleyCenterX { get => _valleyOffsetX; set { _valleyOffsetX = value; Queue(); } }
    [Export] public float ValleySwingM { get => _valleySwing; set { _valleySwing = value; Queue(); } }
    [ExportGroup("Village")]
    /// <summary>Terrain is smoothed to a gentle slope inside this radius around the origin.</summary>
    [Export] public float VillageFlatRadiusM { get => _flatRadius; set { _flatRadius = value; Queue(); } }

    FastNoiseLite _hills, _detail, _patch;
    float[] _h;
    int _n;
    float _half;
    MeshInstance3D _mesh;
    bool _pending;

    public float Half => _half;
    public float Size => _mapSize;

    void Queue()
    {
        if (!IsInsideTree() || _pending) return;
        _pending = true;
        CallDeferred(nameof(Rebuild));
    }

    public override void _EnterTree()
    {
        Instance = this;
        BuildHeights();
    }

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    public override void _Ready()
    {
        BuildMesh();
    }

    void Rebuild()
    {
        _pending = false;
        BuildHeights();
        BuildMesh();
        Rebuilt?.Invoke();
    }

    float Raw(float x, float z)
    {
        float h = _plateau + _tilt * (x - z);
        h += _hills.GetNoise2D(x, z) * _hillAmp;
        float d = _detail.GetNoise2D(x, z) * _detailAmp;
        // valley carve: a stream running roughly north-south with lazy meanders
        float cx = _valleyOffsetX + _valleySwing * Mathf.Sin(z / 1900f) + 0.35f * _valleySwing * Mathf.Sin(z / 620f + 1.3f);
        float dv = (x - cx) / _valleyHalfWidth;
        h -= _valleyDepth * Mathf.Exp(-dv * dv);
        // keep the village area gentle
        float r = Mathf.Sqrt(x * x + z * z);
        float k = Mathf.Clamp((r - _flatRadius * 0.5f) / (_flatRadius), 0f, 1f);
        h += d * k;
        // fade the hill noise toward a smooth plane in the village
        if (k < 1f)
        {
            float flat = _plateau + _tilt * (x - z) - 8f - _valleyDepth * Mathf.Exp(-dv * dv);
            h = Mathf.Lerp(flat + _hills.GetNoise2D(0, 0) * _hillAmp * 0.2f, h, k);
        }
        return h;
    }

    public float StreamCenterX(float z) => _valleyOffsetX + _valleySwing * Mathf.Sin(z / 1900f) + 0.35f * _valleySwing * Mathf.Sin(z / 620f + 1.3f);

    void BuildHeights()
    {
        _hills = new FastNoiseLite { NoiseType = FastNoiseLite.NoiseTypeEnum.SimplexSmooth, Seed = _seed, Frequency = 1f / _hillWave, FractalOctaves = 3 };
        _detail = new FastNoiseLite { NoiseType = FastNoiseLite.NoiseTypeEnum.SimplexSmooth, Seed = _seed + 11, Frequency = 1f / _detailWave, FractalOctaves = 2 };
        _patch = new FastNoiseLite { NoiseType = FastNoiseLite.NoiseTypeEnum.Simplex, Seed = _seed + 31, Frequency = 1f / 260f };
        _half = _mapSize * 0.5f;
        _n = Mathf.RoundToInt(_mapSize / _cell) + 1;
        _h = new float[_n * _n];
        for (int j = 0; j < _n; j++)
            for (int i = 0; i < _n; i++)
                _h[j * _n + i] = Raw(-_half + i * _cell, -_half + j * _cell);
    }

    /// <summary>Bilinear ground height in metres at world x,z.</summary>
    public float HeightAt(float x, float z)
    {
        if (_h == null) return 0f;
        float fx = (x + _half) / _cell, fz = (z + _half) / _cell;
        int i = (int)Mathf.Floor(fx), j = (int)Mathf.Floor(fz);
        if (i < 0) { i = 0; fx = 0; }
        if (j < 0) { j = 0; fz = 0; }
        if (i >= _n - 1) { i = _n - 2; fx = _n - 1; }
        if (j >= _n - 1) { j = _n - 2; fz = _n - 1; }
        float tx = fx - i, tz = fz - j;
        float h00 = _h[j * _n + i], h10 = _h[j * _n + i + 1], h01 = _h[(j + 1) * _n + i], h11 = _h[(j + 1) * _n + i + 1];
        return Mathf.Lerp(Mathf.Lerp(h00, h10, tx), Mathf.Lerp(h01, h11, tx), tz);
    }

    public bool InMap(float x, float z) => Mathf.Abs(x) < _half && Mathf.Abs(z) < _half;

    /// <summary>March a ray against the terrain; returns the world hit point.</summary>
    public bool Raycast(Vector3 origin, Vector3 dir, out Vector3 hit)
    {
        hit = Vector3.Zero;
        if (_h == null) return false;
        float t = 0f, prevT = 0f;
        float prevAbove = origin.Y - HeightAt(origin.X, origin.Z);
        for (int it = 0; it < 4000 && t < 60000f; it++)
        {
            float step = Mathf.Clamp(t * 0.01f, 3f, 40f);
            prevT = t;
            t += step;
            var p = origin + dir * t;
            if (!InMap(p.X, p.Z) && t > 20000f) break;
            float above = p.Y - HeightAt(p.X, p.Z);
            if (above <= 0f && prevAbove > 0f)
            {
                float lo = prevT, hi = t;
                for (int k = 0; k < 14; k++)
                {
                    float mid = (lo + hi) * 0.5f;
                    var q = origin + dir * mid;
                    if (q.Y - HeightAt(q.X, q.Z) > 0f) lo = mid; else hi = mid;
                }
                hit = origin + dir * hi;
                return InMap(hit.X, hit.Z);
            }
            prevAbove = above;
        }
        return false;
    }

    Vector3 NormalAt(int i, int j)
    {
        int i0 = Math.Max(i - 1, 0), i1 = Math.Min(i + 1, _n - 1), j0 = Math.Max(j - 1, 0), j1 = Math.Min(j + 1, _n - 1);
        float dx = (_h[j * _n + i1] - _h[j * _n + i0]) / ((i1 - i0) * _cell);
        float dz = (_h[j1 * _n + i] - _h[j0 * _n + i]) / ((j1 - j0) * _cell);
        return new Vector3(-dx, 1f, -dz).Normalized();
    }

    void BuildMesh()
    {
        if (_h == null) BuildHeights();
        _mesh?.QueueFree();
        int n = _n;
        var verts = new Vector3[n * n];
        var norms = new Vector3[n * n];
        var cols = new Color[n * n];
        var grass = new Color(0.30f, 0.42f, 0.17f);
        var grass2 = new Color(0.36f, 0.46f, 0.19f);
        var steep = new Color(0.33f, 0.30f, 0.20f);
        var water = new Color(0.20f, 0.38f, 0.55f);
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                int idx = j * n + i;
                float x = -_half + i * _cell, z = -_half + j * _cell;
                verts[idx] = new Vector3(x, _h[idx], z);
                var nrm = NormalAt(i, j);
                norms[idx] = nrm;
                float p = _patch.GetNoise2D(x, z) * 0.5f + 0.5f;
                var c = grass.Lerp(grass2, p);
                c = c.Lerp(steep, Mathf.Clamp((0.88f - nrm.Y) * 6f, 0f, 1f));
                float dstream = Mathf.Abs(x - StreamCenterX(z));
                if (dstream < 6f) c = water;
                else if (dstream < 12f) c = c.Lerp(water, 0.4f);
                cols[idx] = c;
            }
        var idxs = new int[(n - 1) * (n - 1) * 6];
        int k2 = 0;
        for (int j = 0; j < n - 1; j++)
            for (int i = 0; i < n - 1; i++)
            {
                int a = j * n + i, b = a + 1, c2 = a + n, d = c2 + 1;
                idxs[k2++] = a; idxs[k2++] = b; idxs[k2++] = c2;
                idxs[k2++] = b; idxs[k2++] = d; idxs[k2++] = c2;
            }
        var arr = new Godot.Collections.Array();
        arr.Resize((int)Mesh.ArrayType.Max);
        arr[(int)Mesh.ArrayType.Vertex] = verts;
        arr[(int)Mesh.ArrayType.Normal] = norms;
        arr[(int)Mesh.ArrayType.Color] = cols;
        arr[(int)Mesh.ArrayType.Index] = idxs;
        var am = new ArrayMesh();
        am.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arr);
        am.SurfaceSetMaterial(0, new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 1f });
        _mesh = new MeshInstance3D { Name = "TerrainMesh", Mesh = am, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(_mesh);
    }
}
