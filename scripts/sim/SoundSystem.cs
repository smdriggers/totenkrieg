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
    public int Version;             // bumped by every Precompute request; only the newest result is kept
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

    // The heavy per-cell work runs off the main thread: the combined best-source field on the thread pool, and each source's static
    // level/delay maps on one low-priority thread of their own. The maps must not go on the pool: a battery's volley asks for eight at
    // once, and the frame's own Parallel.For (Horde.Render) then waits in the pool's queue until they are all done.
    // Zombies keep reading the previous finished field until the new one is swapped in at the start of a Tick.
    readonly System.Collections.Concurrent.ConcurrentQueue<(SoundSource s, int ver, float[] L, float[] A, float maxArr)> _done = new();
    readonly System.Collections.Concurrent.BlockingCollection<MapJob> _mapJobs = new();
    class MapJob { public SoundSource S; public int Ver; public float X, Z, Lvl, Floor, Speed, Extra; public float[] L, A; public OcclusionArea.Snap[] Areas; }
    System.Threading.Tasks.Task _fieldJob;
    short[] _bestBack; float[] _bestLvlBack; SoundSource[] _jobSnap; int _jobAudible;
    readonly List<float[]> _deferred = new();     // arrays released while a field job may still be reading them

    // debug rings
    MeshInstance3D _ringMi;
    ImmediateMesh _ring;
    public bool ShowRings = false;   // sound-wave debug rings: off by default, F4 toggles

    public override void _Ready()
    {
        Settings ??= new SoundSettings();
        float size = Terrain.Instance != null ? Terrain.Instance.Size : 10000f;
        _cell = Settings.FieldCellM;
        _n = Mathf.CeilToInt(size / _cell);
        _half = size * 0.5f;
        _best = new short[_n * _n];
        _bestLvl = new float[_n * _n];
        _bestBack = new short[_n * _n]; _bestLvlBack = new float[_n * _n];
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
        new System.Threading.Thread(MapWorker) { IsBackground = true, Name = "SoundMaps", Priority = System.Threading.ThreadPriority.BelowNormal }.Start();
    }

    public override void _ExitTree() => _mapJobs.CompleteAdding();      // lets the map thread finish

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
        int ver = ++s.Version;
        if (_mapJobs.IsAddingCompleted) return;
        var areas = new OcclusionArea.Snap[OcclusionArea.All.Count];
        for (int k = 0; k < areas.Length; k++) areas[k] = OcclusionArea.All[k].Capture();
        _mapJobs.Add(new MapJob
        {
            S = s, Ver = ver, X = s.Pos.X, Z = s.Pos.Z, Lvl = s.LevelDb + Topography.SourceDb(s.Pos.X, s.Pos.Z), Areas = areas,
            Floor = Settings.FloorDb, Speed = Settings.SpeedMps, Extra = Settings.ExtraDbPerKm,
            L = _pool.Count > 0 ? _pool.Pop() : null, A = _pool.Count > 0 ? _pool.Pop() : null,
        });
    }

    void MapWorker()
    {
        foreach (var j in _mapJobs.GetConsumingEnumerable())
        {
            float mx = 0f;
            try
            {
                long pt = PerfLog.Now;
                j.L ??= GC.AllocateUninitializedArray<float>(_n * _n);
                j.A ??= GC.AllocateUninitializedArray<float>(_n * _n);
                if (System.Threading.Volatile.Read(ref j.S.Version) == j.Ver) mx = ComputeMaps(j);     // else superseded while it waited
                PerfLog.PreJob(pt);
            }
            catch (Exception e) { GD.PrintErr("[Sound] map job failed: " + e); continue; }
            _done.Enqueue((j.S, j.Ver, j.L, j.A, mx));
        }
    }

    /// <summary>Fill a source's received level and arrival delay for every cell. Returns the latest arrival at any audible cell.</summary>
    float ComputeMaps(MapJob j)
    {
        int n = _n; float cell = _cell, half = _half;
        float px = j.X, pz = j.Z, floor = j.Floor, mx = 0f;
        var L = j.L; var A = j.A;
        var lie = new TerrainShadow(px, pz, Mathf.Min(MathF.Pow(10f, (j.Lvl - floor) / 20f), 2f * half));
        var shadows = new Shadow[j.Areas.Length];
        for (int k = 0; k < shadows.Length; k++) shadows[k] = new Shadow(j.Areas[k], px, pz);
        for (int row = 0; row < n; row++)
        {
            int b = row * n;
            float z = -half + (row + 0.5f) * cell, dz = z - pz;
            for (int col = 0; col < n; col++)
            {
                float dx = -half + (col + 0.5f) * cell - px;
                float d = Mathf.Sqrt(dx * dx + dz * dz);
                float l = j.Lvl - 20f * MathF.Log10(Mathf.Max(d, 1f)) - j.Extra * d * 0.001f;
                L[b + col] = l >= floor ? l : float.NegativeInfinity;       // too quiet even in the open: occlusion can be skipped
                A[b + col] = d / j.Speed;
            }
            for (int k = 0; k < shadows.Length; k++)
            {
                if (!shadows[k].Row(dz, cell, out float x0, out float x1)) continue;
                int c0 = (int)Mathf.Clamp((x0 + px + half) / cell - 1.5f, 0f, n), c1 = (int)Mathf.Clamp((x1 + px + half) / cell + 1.5f, -1f, n - 1);
                for (int col = c0; col <= c1; col++)
                    if (OcclusionArea.Hits(j.Areas[k], px, pz, -half + (col + 0.5f) * cell, z)) L[b + col] += j.Areas[k].Db;
            }
            for (int col = 0; col < n; col++)
                if (L[b + col] >= floor) L[b + col] -= lie.Db(-half + (col + 0.5f) * cell - px, dz);
            for (int c = b; c < b + n; c++)
            {
                if (!(L[c] >= floor)) L[c] = -999f;
                else if (A[c] > mx) mx = A[c];
            }
        }
        return mx;
    }

    /// <summary>What the lie of the land takes off a source's sound: the deeper a place lies under the line from the source over the
    /// highest ground between, the more. Worked out along rays from the source and looked up by bearing and distance.</summary>
    readonly struct TerrainShadow
    {
        const int Rays = 360;
        const float StepM = 50f, EarM = 2f, DbPerM = 0.4f, MostDb = 12f;     // PLACEHOLDER
        readonly float[] _db; readonly int _steps;

        public TerrainShadow(float px, float pz, float reach)
        {
            _steps = (int)(reach / StepM) + 2; _db = new float[Rays * _steps];
            var t = Terrain.Instance;
            if (t == null) return;
            float from = t.BaseHeightAt(px, pz) + EarM;
            for (int a = 0; a < Rays; a++)
            {
                float dx = MathF.Cos(a * Mathf.Tau / Rays), dz = MathF.Sin(a * Mathf.Tau / Rays), rise = float.NegativeInfinity;
                for (int k = 1; k < _steps; k++)
                {
                    float r = k * StepM, h = t.BaseHeightAt(px + dx * r, pz + dz * r);
                    float under = from + rise * r - (h + EarM);
                    _db[a * _steps + k] = under > 0f ? Mathf.Min(under * DbPerM, MostDb) : 0f;
                    rise = MathF.Max(rise, (h - from) / r);
                }
            }
        }

        public float Db(float dx, float dz)
        {
            int a = (int)MathF.Round(MathF.Atan2(dz, dx) * Rays / Mathf.Tau);
            if (a < 0) a += Rays;
            int k = (int)MathF.Round(MathF.Sqrt(dx * dx + dz * dz) / StepM);
            return _db[(a % Rays) * _steps + Math.Min(k, _steps - 1)];
        }
    }

    /// <summary>Which cells of a map row could lie behind an occlusion area as seen from the source: a cheap, generous bound, so the exact
    /// segment test (OcclusionArea.Hits) is only run on those cells instead of on the whole map for every forest.</summary>
    readonly struct Shadow
    {
        readonly float _nearUp, _nearDn;                 // least |dz| the area reaches above (+z) and below (-z) the source
        readonly float _up0, _up1, _dn0, _dn1;           // range of dx per unit |dz| across the area, on each side

        public Shadow(in OcclusionArea.Snap a, float px, float pz)
        {
            float zMin = float.MaxValue, zMax = float.MinValue, xMin = float.MaxValue, xMax = float.MinValue;
            _up0 = _dn0 = float.MaxValue; _up1 = _dn1 = float.MinValue;
            for (int c = 0; c < 4; c++)
            {
                float lx = (c & 1) == 0 ? -a.Hx : a.Hx, lz = (c & 2) == 0 ? -a.Hz : a.Hz;
                float x = a.Ox + a.C * lx + a.S * lz - px, z = a.Oz - a.S * lx + a.C * lz - pz;     // inverse of the rotation in Hits
                zMin = Mathf.Min(zMin, z); zMax = Mathf.Max(zMax, z); xMin = Mathf.Min(xMin, x); xMax = Mathf.Max(xMax, x);
                if (z > 0f) { _up0 = Mathf.Min(_up0, x / z); _up1 = Mathf.Max(_up1, x / z); }
                if (z < 0f) { _dn0 = Mathf.Min(_dn0, x / -z); _dn1 = Mathf.Max(_dn1, x / -z); }
            }
            if (zMin <= 0f && zMax >= 0f)
            {
                // level with the source: the shadow runs out sideways without limit
                if (xMin < 0f) _up0 = _dn0 = float.NegativeInfinity;
                if (xMax > 0f) _up1 = _dn1 = float.PositiveInfinity;
            }
            _nearUp = zMax < 0f ? float.MaxValue : Mathf.Max(zMin, 0f);
            _nearDn = zMin > 0f ? float.MaxValue : Mathf.Max(-zMax, 0f);
        }

        /// <summary>Range of dx (from the source) in the row at dz that may be shadowed; false if none.</summary>
        public bool Row(float dz, float cell, out float x0, out float x1)
        {
            x0 = x1 = 0f;
            float ad = Mathf.Abs(dz);
            if ((dz >= 0f ? _nearUp : _nearDn) > ad + cell) return false;
            float r = Mathf.Max(ad, 1e-3f);
            x0 = (dz >= 0f ? _up0 : _dn0) * r; x1 = (dz >= 0f ? _up1 : _dn1) * r;
            return true;
        }
    }

    /// <summary>Main thread: adopt finished per-source maps.</summary>
    void CollectPrecomputed()
    {
        while (_done.TryDequeue(out var r))
        {
            if (r.ver != r.s.Version || !_all.Contains(r.s)) { Release(r.L); Release(r.A); continue; }   // superseded or retired meanwhile
            if (r.s.Lvl != null) Release(r.s.Lvl);
            if (r.s.Arr != null) Release(r.s.Arr);
            r.s.Lvl = r.L; r.s.Arr = r.A; r.s.MaxArr = r.maxArr; r.s.Dirty = false;
            _fieldDirty = true;
        }
    }

    void Release(float[] a) { if (a != null) _deferred.Add(a); }

    // ---------------------------------------------------------------- field

    public override void _Process(double delta)
    {
        UpdateRings();
    }

    public void Tick(double now)
    {
        Now = now;
        CollectPrecomputed();
        // adopt a finished field
        if (_fieldJob != null && _fieldJob.IsCompleted)
        {
            _fieldJob = null;
            (_best, _bestBack) = (_bestBack, _best);
            (_bestLvl, _bestLvlBack) = (_bestLvlBack, _bestLvl);
            _fieldSnap = _jobSnap; AudibleCells = _jobAudible;
        }
        // retire sources that no listener on the map can still hear
        bool removed = false;
        for (int i = _all.Count - 1; i >= 0; i--)
            if (now > _all[i].End + _all[i].MaxArr + Settings.FadeS + 0.5 && (_all[i].Lvl != null || _all[i].Version == 0))
            {
                Release(_all[i].Lvl); Release(_all[i].Arr);
                _all[i].Version++;       // discards any result still being computed
                _all.RemoveAt(i); removed = true;
            }
        if (removed) { _snap = _all.ToArray(); _fieldDirty = true; }
        if (_fieldJob == null)
        {
            // nothing reads the released arrays any more
            foreach (var a in _deferred) _pool.Push(a);
            _deferred.Clear();
            if (_fieldDirty || now >= _nextField)
            {
                StartField(now);
                _fieldDirty = false;
                _nextField = now + Settings.FieldIntervalS;
            }
        }
    }

    void StartField(double now)
    {
        var snap = _snap;
        _jobSnap = snap;
        var best = _bestBack; var bestLvl = _bestLvlBack;
        int n = _n;
        float floor = Settings.FloorDb, fade = Settings.FadeS, speed = Settings.SpeedMps, half = _half, cell = _cell;
        int cnt = snap.Length;
        var lv = new float[cnt][]; var ar = new float[cnt][];
        var st = new double[cnt]; var en = new double[cnt];
        var px = new float[cnt]; var pz = new float[cnt]; var far = new float[cnt];
        for (int i = 0; i < cnt; i++) { lv[i] = snap[i].Lvl; ar[i] = snap[i].Arr; st[i] = snap[i].Start; en[i] = snap[i].End; px[i] = snap[i].Pos.X; pz[i] = snap[i].Pos.Z; far[i] = snap[i].MaxArr * speed; }
        _fieldJob = System.Threading.Tasks.Task.Run(() =>
        {
            long pt = PerfLog.Now;
            int audible = 0;
            if (cnt == 0) { Array.Fill(best, (short)-1); _jobAudible = 0; return; }
            // Each source only affects the band of cells its wavefront has reached but whose sound has not yet fully faded:
            // an annulus around the source. Visit only that band (scatter), keeping the loudest source per cell.
            Parallel.For(0, n, () => 0, (row, state, local) =>
            {
                int baseIdx = row * n;
                for (int col = 0; col < n; col++) { best[baseIdx + col] = -1; bestLvl[baseIdx + col] = -1f; }
                float zc = -half + (row + 0.5f) * cell;
                for (int s = 0; s < cnt; s++)
                {
                    var L0 = lv[s]; var A0 = ar[s];
                    if (L0 == null || A0 == null) continue;      // its maps are still being computed
                    double age = now - st[s];
                    if (age < 0) continue;
                    float rOut = Mathf.Min((float)(age * speed), far[s]) + cell;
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
                    double sst = st[s], sen = en[s];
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
            PerfLog.FieldJob(pt);
            _jobAudible = audible;
        });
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