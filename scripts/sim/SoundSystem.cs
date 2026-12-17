using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;

public class SoundSource
{
    public string Name;
    public Vector3 Pos;
    public float LevelDb;           // level at 1 m (reference distance already folded in)
    public double Start;
    public double End = double.PositiveInfinity;
    public bool OneShot;
    public float[] Lvl;             // static received level per field cell (dB, -999 = below floor)
    public float[] Arr;             // arrival delay per field cell (s)
    public bool Dirty = true;
    public float MaxArr;            // latest time any audible cell hears this source (s)
}

/// <summary>
/// Doc Section 8. Inverse-square falloff, 45 dB floor, occlusion areas, 343 m/s travel delay, 1 s fade,
/// "whole activity" sources (MG / squad firing) and one-shot events (artillery).
/// Zombies read a single combined field: per cell, the index of the loudest audible source right now.
/// </summary>
public partial class SoundSystem : Node3D
{
    [Export] public SoundSettings Settings { get; set; }

    public double Now;
    readonly List<SoundSource> _all = new();
    SoundSource[] _snap = Array.Empty<SoundSource>();
    readonly Stack<float[]> _pool = new();
    int _n;
    float _cell, _half;
    short[] _best;
    float[] _bestLvl;
    double _nextField;
    bool _fieldDirty = true;
    public int ActiveCount => _snap.Length;
    public int AudibleCells;

    // debug rings
    MeshInstance3D _ringMi;
    ImmediateMesh _ring;
    public bool ShowRings = true;

    public override void _Ready()
    {
        Settings ??= new SoundSettings();
        float size = Terrain.Instance != null ? Terrain.Instance.Size : 10000f;
        _cell = Settings.FieldCellM;
        _n = Mathf.CeilToInt(size / _cell);
        _half = size * 0.5f;
        _best = new short[_n * _n];
        _bestLvl = new float[_n * _n];
        Array.Fill(_best, (short)-1);
        _ring = new ImmediateMesh();
        _ringMi = new MeshInstance3D
        {
            Mesh = _ring,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            CustomAabb = new Aabb(new Vector3(-6000, -200, -6000), new Vector3(12000, 3000, 12000)),
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, NoDepthTest = false }
        };
        AddChild(_ringMi);
    }

    // ---------------------------------------------------------------- API

    /// <summary>Begin a continuous activity (e.g. "MG firing"). Call End() when it stops.</summary>
    public SoundSource Begin(Vector3 pos, SoundProfile p, int count = 1)
    {
        var s = Create(pos, p, count);
        s.End = double.PositiveInfinity;
        return s;
    }

    /// <summary>A single event (artillery report / shell burst).</summary>
    public SoundSource Pulse(Vector3 pos, SoundProfile p)
    {
        var s = Create(pos, p, 1);
        s.OneShot = true;
        s.End = Now + p.DurationS;
        return s;
    }

    public void End(SoundSource s)
    {
        if (s == null || !double.IsPositiveInfinity(s.End)) return;
        s.End = Now;
        _fieldDirty = true;
    }

    public void Move(SoundSource s, Vector3 pos, int count, SoundProfile p)
    {
        if (s == null) return;
        s.Pos = pos;
        s.LevelDb = LevelFor(p, count);
        s.Dirty = true;
        Precompute(s);
        _fieldDirty = true;
    }

    float LevelFor(SoundProfile p, int count)
    {
        // convert to a 1 m reference level
        float l = p.LevelDb + 20f * Mathf.Log(Mathf.Max(p.ReferenceDistanceM, 0.01f)) / Mathf.Log(10f);
        if (p.AddCountDb && count > 1) l += 10f * Mathf.Log(count) / Mathf.Log(10f);
        return l;
    }

    SoundSource Create(Vector3 pos, SoundProfile p, int count)
    {
        var s = new SoundSource { Name = p.SourceName, Pos = pos, LevelDb = LevelFor(p, count), Start = Now };
        Precompute(s);
        _all.Add(s);
        _snap = _all.ToArray();
        _fieldDirty = true;
        return s;
    }

    void Precompute(SoundSource s)
    {
        int total = _n * _n;
        s.Lvl ??= (_pool.Count > 0 ? _pool.Pop() : new float[total]);
        s.Arr ??= (_pool.Count > 0 ? _pool.Pop() : new float[total]);
        var rowMax = new float[_n];
        var areas = new List<OcclusionArea.Snap>();
        foreach (var a in OcclusionArea.All) areas.Add(a.Capture());
        var ar = areas.ToArray();
        float floor = Settings.FloorDb, speed = Settings.SpeedMps, extra = Settings.ExtraDbPerKm;
        float px = s.Pos.X, pz = s.Pos.Z, lvl = s.LevelDb;
        var L = s.Lvl; var A = s.Arr;
        int n = _n; float cell = _cell, half = _half;
        Parallel.For(0, n, row =>
        {
            float z = -half + (row + 0.5f) * cell;
            float rm = 0f;
            for (int col = 0; col < n; col++)
            {
                float x = -half + (col + 0.5f) * cell;
                float dx = x - px, dz = z - pz;
                float d = Mathf.Sqrt(dx * dx + dz * dz);
                float dd = Mathf.Max(d, 1f);
                float l = lvl - 20f * MathF.Log10(dd) - extra * d * 0.001f;
                if (l >= floor)
                {
                    for (int k = 0; k < ar.Length; k++)
                        if (OcclusionArea.Hits(ar[k], px, pz, x, z)) l += ar[k].Db;
                }
                int c = row * n + col;
                L[c] = l >= floor ? l : -999f;
                A[c] = d / speed;
                if (l >= floor && A[c] > rm) rm = A[c];
            }
            rowMax[row] = rm;
        });
        float mx = 0f;
        foreach (var v in rowMax) if (v > mx) mx = v;
        s.MaxArr = mx;
        s.Dirty = false;
    }

    // ---------------------------------------------------------------- field

    public override void _Process(double delta)
    {
        UpdateRings();
    }

    public void Tick(double now)
    {
        Now = now;
        // retire sources that no listener on the map can still hear
        bool removed = false;
        for (int i = _all.Count - 1; i >= 0; i--)
            if (now > _all[i].End + _all[i].MaxArr + Settings.FadeS + 0.5)
            {
                _pool.Push(_all[i].Lvl); _pool.Push(_all[i].Arr);
                _all.RemoveAt(i); removed = true;
            }
        if (removed) { _snap = _all.ToArray(); _fieldDirty = true; }
        if (_fieldDirty || now >= _nextField)
        {
            RecomputeField(now);
            _fieldDirty = false;
            _nextField = now + Settings.FieldIntervalS;
        }
    }

    void RecomputeField(double now)
    {
        var snap = _snap;
        int n = _n;
        float floor = Settings.FloorDb, fade = Settings.FadeS;
        var best = _best; var bestLvl = _bestLvl;
        if (snap.Length == 0)
        {
            Array.Fill(best, (short)-1);
            AudibleCells = 0;
            return;
        }
        int cnt = snap.Length;
        var lv = new float[cnt][]; var ar = new float[cnt][];
        var st = new double[cnt]; var en = new double[cnt];
        var px = new float[cnt]; var pz = new float[cnt];
        for (int i = 0; i < cnt; i++) { lv[i] = snap[i].Lvl; ar[i] = snap[i].Arr; st[i] = snap[i].Start; en[i] = snap[i].End; px[i] = snap[i].Pos.X; pz[i] = snap[i].Pos.Z; }
        float speed = Settings.SpeedMps, half = _half, cell = _cell;
        int audible = 0;
        // Each source only affects the band of cells its wavefront has reached but whose sound has not yet fully faded:
        // an annulus around the source. Visit only that band (scatter), keeping the loudest source per cell.
        Parallel.For(0, n, () => 0, (row, state, local) =>
        {
            int baseIdx = row * n;
            for (int col = 0; col < n; col++) { best[baseIdx + col] = -1; bestLvl[baseIdx + col] = -1f; }
            float zc = -half + (row + 0.5f) * cell;
            for (int s = 0; s < cnt; s++)
            {
                double age = now - st[s];
                if (age < 0) continue;
                float rOut = (float)(age * speed) + cell;
                float dz = zc - pz[s];
                if (Mathf.Abs(dz) > rOut) continue;
                float xo = Mathf.Sqrt(rOut * rOut - dz * dz);
                int c0 = Math.Max(0, (int)Mathf.Floor((px[s] - xo + half) / cell));
                int c1 = Math.Min(n - 1, (int)Mathf.Ceil((px[s] + xo + half) / cell));
                int h0 = 1, h1 = 0; // hole (already-faded interior): columns h0..h1 skipped
                if (!double.IsPositiveInfinity(en[s]))
                {
                    float rIn = (float)((now - en[s] - fade) * speed) - cell;
                    if (rIn > 0f && Mathf.Abs(dz) < rIn)
                    {
                        float xi = Mathf.Sqrt(rIn * rIn - dz * dz);
                        h0 = (int)Mathf.Ceil((px[s] - xi + half) / cell);
                        h1 = (int)Mathf.Floor((px[s] + xi + half) / cell);
                    }
                }
                var L0 = lv[s]; var A0 = ar[s]; double sst = st[s], sen = en[s];
                for (int col = c0; col <= c1; col++)
                {
                    if (col >= h0 && col <= h1) { col = h1; continue; }
                    int c = baseIdx + col;
                    float L = L0[c];
                    if (L < floor) continue;
                    double a = A0[c];
                    if (now < sst + a) continue;
                    if (now > sen + a)
                    {
                        float f = (float)((now - sen - a) / fade);
                        if (f >= 1f) continue;
                        L = L - f * (L - floor);
                    }
                    if (L > bestLvl[c]) { bestLvl[c] = L; best[c] = (short)s; }
                }
            }
            for (int col = 0; col < n; col++) if (best[baseIdx + col] >= 0) local++;
            return local;
        }, local => System.Threading.Interlocked.Add(ref audible, local));
        AudibleCells = audible;
        _fieldSnap = snap;
    }

    SoundSource[] _fieldSnap = Array.Empty<SoundSource>();

    /// <summary>The loudest audible source at a position right now (null = nothing audible, zombie stands still).</summary>
    public SoundSource BestAt(float x, float z, out float level)
    {
        level = 0f;
        int i = (int)((x + _half) / _cell), j = (int)((z + _half) / _cell);
        if (i < 0 || j < 0 || i >= _n || j >= _n) return null;
        int c = j * _n + i;
        int b = _best[c];
        if (b < 0 || b >= _fieldSnap.Length) return null;
        level = _bestLvl[c];
        return _fieldSnap[b];
    }

    public float LevelDbAt(float x, float z)
    {
        BestAt(x, z, out float l);
        return l;
    }

    // ---------------------------------------------------------------- debug rings (wavefronts at 343 m/s)

    void UpdateRings()
    {
        _ring.ClearSurfaces();
        if (!ShowRings || _snap.Length == 0 || Terrain.Instance == null) { _ringMi.Visible = false; return; }
        _ringMi.Visible = true;
        _ring.SurfaceBegin(Mesh.PrimitiveType.Lines);
        float speed = Settings.SpeedMps, maxR = Settings.RingMaxAgeS * speed;
        // A sound is a band travelling outwards: its leading edge left when it started, its trailing edge leaves when it stops.
        // A continuous source (MG, squad) therefore stays "on" -- one leading edge and a steady marker at the source -- until it is off.
        foreach (var s in _snap)
        {
            double age = Now - s.Start;
            if (age < 0) continue;
            bool on = double.IsPositiveInfinity(s.End) || Now < s.End;
            var warm = s.OneShot ? new Color(1f, 0.6f, 0.2f) : new Color(1f, 0.95f, 0.5f);
            float rl = (float)(age * speed);
            if (rl < maxR) Circle(s.Pos, rl, new Color(warm.R, warm.G, warm.B, 0.6f * (1f - rl / maxR)));
            if (!on)
            {
                float rt = (float)((Now - s.End) * speed);
                if (rt > 1f && rt < maxR) Circle(s.Pos, rt, new Color(warm.R * 0.7f, warm.G * 0.7f, warm.B * 0.7f, 0.4f * (1f - rt / maxR)));
            }
            else if (!s.OneShot) Circle(s.Pos, 22f, new Color(1f, 0.5f, 0.15f, 0.9f));   // steady "this is making noise" marker
        }
        _ring.SurfaceSetColor(new Color(0, 0, 0, 0)); _ring.SurfaceAddVertex(Vector3.Zero);
        _ring.SurfaceSetColor(new Color(0, 0, 0, 0)); _ring.SurfaceAddVertex(Vector3.Zero);   // keeps the surface valid when no ring is visible
        _ring.SurfaceEnd();
    }

    void Circle(Vector3 c, float r, Color col)
    {
        const int segs = 96;
        Vector3 prev = default;
        for (int i = 0; i <= segs; i++)
        {
            float ang = i * Mathf.Tau / segs;
            float x = c.X + Mathf.Cos(ang) * r, z = c.Z + Mathf.Sin(ang) * r;
            var p = new Vector3(x, Terrain.Instance.HeightAt(x, z) + 1.5f, z);
            if (i > 0)
            {
                _ring.SurfaceSetColor(col); _ring.SurfaceAddVertex(prev);
                _ring.SurfaceSetColor(col); _ring.SurfaceAddVertex(p);
            }
            prev = p;
        }
    }
}