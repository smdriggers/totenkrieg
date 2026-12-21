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
    /// <summary>Base elevation (m) — the Ardennes plateau sits around 350-600 m.</summary>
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

    /// <summary>Settlements: each Vector3 is (x, z, radius m). Ground is eased toward a gentle slope inside the radius so houses sit level.</summary>
    [Export] public Godot.Collections.Array<Vector3> FlatSpots { get => _spots; set { _spots = value ?? new(); Queue(); } }
    Godot.Collections.Array<Vector3> _spots = new();

    FastNoiseLite _hills, _detail, _patch, _dry;
    float[] _h;
    int _n;
    float _half;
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

    /// <summary>A generated map's ground before the water has cut into it: falling the way the water runs, with hills.</summary>
    float Natural(float x, float z) =>
        _plateau - _tilt * (x * River.Fall.X + z * River.Fall.Y) + _hills.GetNoise2D(x, z) * _hillAmp * Topography.HillScale(x, z)
        + _detail.GetNoise2D(x, z) * _detailAmp + Topography.Raise(x, z) + Topography.Swell(x, z);

    float Raw(float x, float z)
    {
        if (River.Generated) return River.Carve(x, z, Natural(x, z));
        float h = _plateau + _tilt * (x - z);
        h += _hills.GetNoise2D(x, z) * _hillAmp;
        float d = _detail.GetNoise2D(x, z) * _detailAmp;
        // valley carve: a stream running roughly north-south with lazy meanders
        float dv = ValleyDistance(x, z) / _valleyHalfWidth;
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
        foreach (var sp in _spots)
        {
            float rr = Mathf.Sqrt((x - sp.X) * (x - sp.X) + (z - sp.Y) * (z - sp.Y));
            if (rr >= sp.Z) continue;
            float kk = Mathf.SmoothStep(0f, 1f, Mathf.Clamp((rr - sp.Z * 0.4f) / (sp.Z * 0.6f), 0f, 1f));
            float dvs = ValleyDistance(x, z) / _valleyHalfWidth;
            float flat = _plateau + _tilt * (x - z) + _hills.GetNoise2D(sp.X, sp.Y) * _hillAmp - _valleyDepth * Mathf.Exp(-dvs * dvs);
            h = Mathf.Lerp(flat, h, kk);
        }
        return h;
    }

    public float StreamCenterX(float z) => _valleyOffsetX + _valleySwing * Mathf.Sin(z / 1900f) + 0.35f * _valleySwing * Mathf.Sin(z / 620f + 1.3f);

    /// <summary>Sideways distance from the middle of the valley: the generated river's, or the built-in stream's.</summary>
    float ValleyDistance(float x, float z) => River.Generated ? (River.Active ? River.Off(x, z) : 1e9f) : x - StreamCenterX(z);

    void BuildHeights()
    {
        _hills = new FastNoiseLite { NoiseType = FastNoiseLite.NoiseTypeEnum.SimplexSmooth, Seed = _seed, Frequency = 1f / _hillWave, FractalOctaves = River.Generated ? 2 : 3 };       // a generated map's hills are smooth
        _detail = new FastNoiseLite { NoiseType = FastNoiseLite.NoiseTypeEnum.SimplexSmooth, Seed = _seed + 11, Frequency = 1f / _detailWave, FractalOctaves = 2 };
        _patch = new FastNoiseLite { NoiseType = FastNoiseLite.NoiseTypeEnum.Simplex, Seed = _seed + 31, Frequency = 1f / 260f };
        _dry = new FastNoiseLite { NoiseType = FastNoiseLite.NoiseTypeEnum.SimplexSmooth, Seed = _seed + 57, Frequency = 1f / 700f, FractalOctaves = 2 };
        _half = _mapSize * 0.5f;
        _n = Mathf.RoundToInt(_mapSize / _cell) + 1;
        _h = new float[_n * _n];
        if (!Relief.Ready || Relief.Half != _half) Relief.Reset(_mapSize);
        if (River.Generated) River.BuildLevels(Natural);
        for (int j = 0; j < _n; j++)
            for (int i = 0; i < _n; i++)
                _h[j * _n + i] = Raw(-_half + i * _cell, -_half + j * _cell);
    }

    /// <summary>Ground height in metres at world x,z: analytic base plus all relief layers (trenches, craters, piles).</summary>
    public float HeightAt(float x, float z) => BaseHeightAt(x, z) + Relief.Delta(x, z);

    /// <summary>Ground height without built works (trench cuts and ramparts) - what a soldier in a trench fires over.</summary>
    public float HeightNoWorks(float x, float z) => BaseHeightAt(x, z) + Relief.DeltaNoWorks(x, z);

    /// <summary>Bilinear base ground height (no relief) in metres at world x,z.</summary>
    public float BaseHeightAt(float x, float z)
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

    // ---------------------------------------------------------------- chunked mesh
    // 240 m chunks. Untouched chunks use the coarse base grid; chunks the relief has changed are rebuilt at 5 m.

    const int ChunkCells = Relief.ChunkCells;
    Node3D _chunks;
    MeshInstance3D[] _chunkMi;
    bool[] _chunkFine;
    readonly System.Collections.Generic.HashSet<int> _dirty = new();
    int _nc;
    Material _mat;
    bool _hooked;

    void OnReliefEdited(float x0, float z0, float x1, float z1)
    {
        if (_chunkMi == null) return;
        int c0 = Mathf.Clamp((int)((x0 + _half) / Relief.Cell / ChunkCells), 0, _nc - 1), c1 = Mathf.Clamp((int)((x1 + _half) / Relief.Cell / ChunkCells), 0, _nc - 1);
        int r0 = Mathf.Clamp((int)((z0 + _half) / Relief.Cell / ChunkCells), 0, _nc - 1), r1 = Mathf.Clamp((int)((z1 + _half) / Relief.Cell / ChunkCells), 0, _nc - 1);
        for (int r = r0; r <= r1; r++) for (int c = c0; c <= c1; c++) _dirty.Add(r * _nc + c);
    }

    double _meshT;
    public override void _Process(double delta)
    {
        if (Engine.IsEditorHint()) return;
        _meshT += delta;
        if (_meshT < 0.2) return;
        _meshT = 0;
        Relief.Flush();
        if (_dirty.Count == 0) return;
        int budget = 2;
        var done = new System.Collections.Generic.List<int>();
        foreach (var k in _dirty) { if (budget-- <= 0) break; done.Add(k); BuildChunk(k / _nc, k % _nc, true); }
        foreach (var k in done) _dirty.Remove(k);
    }

    void BuildMesh()
    {
        if (_h == null) BuildHeights();
        _chunks?.QueueFree();
        _chunks = new Node3D { Name = "TerrainChunks" };
        AddChild(_chunks);
        int N = Relief.N;
        _nc = (N - 1 + ChunkCells - 1) / ChunkCells;
        _chunkMi = new MeshInstance3D[_nc * _nc];
        _chunkFine = new bool[_nc * _nc];
        _dirty.Clear();
        _mat = Wear.GroundMaterial();
        for (int r = 0; r < _nc; r++) for (int c = 0; c < _nc; c++) BuildChunk(r, c, false);
        if (!_hooked) { Relief.Edited += OnReliefEdited; _hooked = true; }
    }

    public override void _Notification(int what)
    {
        if (what == NotificationPredelete && _hooked) { Relief.Edited -= OnReliefEdited; _hooked = false; }
    }

    static readonly Color DryGrass = new(0.46f, 0.45f, 0.25f);
    static readonly Color Grass = new(0.30f, 0.42f, 0.17f), Grass2 = new(0.36f, 0.46f, 0.19f), Steep = new(0.33f, 0.30f, 0.20f), Water = new(0.20f, 0.38f, 0.55f);
    static readonly Color Mud = new(0.24f, 0.18f, 0.12f), Spoil = new(0.38f, 0.29f, 0.19f), Scorch = new(0.17f, 0.14f, 0.11f), Flesh = new(0.44f, 0.40f, 0.36f);

    static readonly Color HighGround = new(0.72f, 0.60f, 0.40f);     // so that a landform can be picked out from above
    static readonly Color[] Crops = { new(0.55f, 0.55f, 0.24f), new(0.62f, 0.55f, 0.28f), new(0.40f, 0.50f, 0.20f), new(0.46f, 0.36f, 0.22f), new(0.50f, 0.52f, 0.30f), new(0.27f, 0.45f, 0.20f) };

    /// <summary>Unhedged fields on a generated map's open ground: a patchwork of strips, painted on the ground itself.</summary>
    Color OpenFields(float x, float z, Color grass)
    {
        float a = (MapGen.CurrentSeed % 628) * 0.01f, c = Mathf.Cos(a), s = Mathf.Sin(a);
        float u = x * c - z * s, v = x * s + z * c;
        int row = Mathf.FloorToInt(v / 170f);
        uint h = unchecked((uint)row * 19349663u);
        int col = Mathf.FloorToInt((u + h % 997) / 260f);      // each row of fields is shifted by its own amount
        h = unchecked(((uint)col * 73856093u ^ h ^ (uint)MapGen.CurrentSeed * 83492791u) * 2654435761u);
        return (h >> 8 & 0xff) < 140 ? grass.Lerp(Crops[(h >> 16) % (uint)Crops.Length], 0.75f) : grass;
    }

    Color VertexColor(float x, float z, Vector3 nrm, int ri, int rj)
    {
        float p = _patch.GetNoise2D(x, z) * 0.5f + 0.5f;
        var c = Grass.Lerp(Grass2, p);
        c = c.Lerp(DryGrass, Mathf.SmoothStep(0.5f, 0.85f, _dry.GetNoise2D(x, z) * 0.5f + 0.5f) * 0.75f);
        c = c.Lerp(Steep, Mathf.Clamp((0.88f - nrm.Y) * 6f, 0f, 1f));
        if (River.Generated) c = OpenFields(x, z, c).Lerp(HighGround, Mathf.Clamp(Topography.Raise(x, z) / 70f, 0f, 1f) * 0.85f);
        float dstream = River.Generated ? 1e9f : Mathf.Abs(x - StreamCenterX(z));     // a generated river has its own mesh
        if (dstream < 6f) c = Water;
        else if (dstream < 12f) c = c.Lerp(Water, 0.4f);
        float cut = Relief.At(Relief.LCut, ri, rj), fill = Relief.At(Relief.LFill, ri, rj), cr = Relief.At(Relief.LCrater, ri, rj), pile = Relief.At(Relief.LPile, ri, rj);
        if (cut < -0.1f) c = c.Lerp(Mud, Mathf.Clamp(-cut, 0f, 1f));
        if (fill > 0.05f) c = c.Lerp(Spoil, Mathf.Clamp(fill * 1.5f, 0f, 1f));
        if (cr < -0.1f) c = c.Lerp(Scorch, Mathf.Clamp(-cr, 0f, 1f));
        else if (cr > 0.05f) c = c.Lerp(Scorch, 0.6f);
        if (pile > 0.05f) c = c.Lerp(Flesh, Mathf.Clamp(pile * 1.2f, 0f, 0.9f));
        return c;
    }

    void BuildChunk(int cr, int cc, bool fine)
    {
        int N = Relief.N, key = cr * _nc + cc;
        int i0 = cc * ChunkCells, i1 = Math.Min(N - 1, i0 + ChunkCells), j0 = cr * ChunkCells, j1 = Math.Min(N - 1, j0 + ChunkCells);
        int stride = fine ? 1 : Math.Max(1, Mathf.RoundToInt(_cell / Relief.Cell));
        var xs = new System.Collections.Generic.List<int>(); for (int i = i0; i < i1; i += stride) xs.Add(i); xs.Add(i1);
        var zs = new System.Collections.Generic.List<int>(); for (int j = j0; j < j1; j += stride) zs.Add(j); zs.Add(j1);
        int nx = xs.Count, nz = zs.Count;
        var verts = new Vector3[nx * nz]; var norms = new Vector3[nx * nz]; var cols = new Color[nx * nz];
        var hs = new float[nx * nz];
        for (int b = 0; b < nz; b++)
            for (int a = 0; a < nx; a++)
                hs[b * nx + a] = HeightAt(-_half + xs[a] * Relief.Cell, -_half + zs[b] * Relief.Cell);
        for (int b = 0; b < nz; b++)
            for (int a = 0; a < nx; a++)
            {
                int ri = xs[a], rj = zs[b];
                float x = -_half + ri * Relief.Cell, z = -_half + rj * Relief.Cell;
                int a0 = Math.Max(a - 1, 0), a1 = Math.Min(a + 1, nx - 1), b0 = Math.Max(b - 1, 0), b1 = Math.Min(b + 1, nz - 1);
                float hx = (hs[b * nx + a1] - hs[b * nx + a0]) / ((xs[a1] - xs[a0]) * Relief.Cell);
                float hz = (hs[b1 * nx + a] - hs[b0 * nx + a]) / ((zs[b1] - zs[b0]) * Relief.Cell);
                var nrm = new Vector3(-hx, 1f, -hz).Normalized();
                int idx = b * nx + a;
                verts[idx] = new Vector3(x, hs[idx], z);
                norms[idx] = nrm;
                cols[idx] = VertexColor(x, z, nrm, ri, rj);
            }
        var idxs = new int[(nx - 1) * (nz - 1) * 6];
        int q = 0;
        for (int b = 0; b < nz - 1; b++)
            for (int a = 0; a < nx - 1; a++)
            {
                int v0 = b * nx + a, v1 = v0 + 1, v2 = v0 + nx, v3 = v2 + 1;
                idxs[q++] = v0; idxs[q++] = v1; idxs[q++] = v2;
                idxs[q++] = v1; idxs[q++] = v3; idxs[q++] = v2;
            }
        var arr = new Godot.Collections.Array();
        arr.Resize((int)Mesh.ArrayType.Max);
        arr[(int)Mesh.ArrayType.Vertex] = verts;
        arr[(int)Mesh.ArrayType.Normal] = norms;
        arr[(int)Mesh.ArrayType.Color] = cols;
        arr[(int)Mesh.ArrayType.Index] = idxs;
        var am = new ArrayMesh();
        am.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arr);
        am.SurfaceSetMaterial(0, _mat);
        if (_chunkMi[key] != null) _chunkMi[key].Mesh = am;
        else
        {
            _chunkMi[key] = new MeshInstance3D { Name = $"Chunk_{cr}_{cc}", Mesh = am, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            _chunks.AddChild(_chunkMi[key]);
        }
        _chunkFine[key] = fine;
    }
}
