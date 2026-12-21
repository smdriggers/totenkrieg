using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;

/// <summary>
/// Line of sight and fog of war. A viewshed is swept from several viewpoints in every unit; terrain relief,
/// forests, buildings and hedgerows block it. Anything not currently seen is in fog: zombies there are hidden
/// and cannot be shot at, and the ground is darkened (darker still if it has never been seen).
/// The sweep runs on a worker thread and is applied on the main thread when finished, so it never stalls a frame.
/// </summary>
public class Vision
{
    public const float Cell = 10f;
    public bool Enabled = true;
    public int Viewers, Updates, Failures; public string LastError = "";     // shown on the HUD so a frozen fog is diagnosable

    // PLACEHOLDERS (not in the design doc)
    public float GroundEyeM = 12f;         // eye height used only to decide which ground is lit (zombies still use EyeHeightM)
    public float EyeHeightM = 1.7f;        // soldier eye height
    public float TargetHeightM = 1.0f;     // how high up a zombie must be seen to count as visible
    public float CrawlerHeightM = 0.3f;    // the same for one crawling
    public float ForestHeightM = 12f;      // trees block sight at this height
    public float HedgeHeightM = 1.8f;
    public float CloseSeeM = 30f;          // zombies this close to a soldier are always seen, even in a dip
    public float CloseGroundM = 70f;       // ground this close to a soldier is always lit
    public float SeeThroughNearM = 40f;    // a viewer standing in forest/houses sees this far through it

    int _n, _tn; float _half;
    Terrain _terrain;
    System.Action<float, float, float, float> _reliefCb;
    float[] _ground;
    byte[] _obs;                 // obstacle height in decimetres per cell
    public byte[] Visible;       // read by the main thread only; replaced when a sweep finishes
    byte[] _back, Explored;

    Decal _decal; ImageTexture _tex; Image _img; byte[] _rgba, _rgbaBack;
    Task _task;

    public void Init(Node3D parent, Terrain t, SceneTree tree)
    {
        float size = t.Size;
        _n = Mathf.CeilToInt(size / Cell); _half = size * 0.5f; _tn = _n / 2;
        _ground = new float[_n * _n]; _obs = new byte[_n * _n];
        Visible = new byte[_n * _n]; _back = new byte[_n * _n]; Explored = new byte[_n * _n];
        _terrain = t;
        for (int j = 0; j < _n; j++)
            for (int i = 0; i < _n; i++)
                _ground[j * _n + i] = t.HeightAt(-_half + (i + 0.5f) * Cell, -_half + (j + 0.5f) * Cell);
        Rasterize(tree);
        _reliefCb = (x0, z0, x1, z1) => RefreshGround(x0, z0, x1, z1);
        Relief.Edited += _reliefCb;

        _rgba = new byte[_tn * _tn * 4]; _rgbaBack = new byte[_tn * _tn * 4];
        _img = Image.CreateFromData(_tn, _tn, false, Image.Format.Rgba8, _rgba);
        _tex = ImageTexture.CreateFromImage(_img);
        _decal = new Decal
        {
            Name = "FogOfWar", Size = new Vector3(size, 1600f, size), Position = new Vector3(0, 450f, 0),
            TextureAlbedo = _tex, AlbedoMix = 1f, UpperFade = 0.01f, LowerFade = 0.01f, NormalFade = 0f,
        };
        parent.AddChild(_decal);
    }

    /// <summary>Relief changed (trench, rampart, crater, corpse pile): refresh the ground heights vision sweeps over.
    /// A cell blocks at the highest of a few samples across it, so a one-metre rampart in a 10 m cell still counts.</summary>
    void RefreshGround(float x0, float z0, float x1, float z1)
    {
        int i0 = Mathf.Max(0, (int)((x0 + _half) / Cell)), i1 = Mathf.Min(_n - 1, (int)((x1 + _half) / Cell));
        int j0 = Mathf.Max(0, (int)((z0 + _half) / Cell)), j1 = Mathf.Min(_n - 1, (int)((z1 + _half) / Cell));
        for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
            {
                float best = float.MinValue;
                for (int sj = 0; sj < 3; sj++)
                    for (int si = 0; si < 3; si++)
                        best = Mathf.Max(best, _terrain.HeightAt(-_half + (i + 0.17f + si * 0.33f) * Cell, -_half + (j + 0.17f + sj * 0.33f) * Cell));
                _ground[j * _n + i] = best;
            }
    }

    /// <summary>Remove forest/building obstruction (trees felled, house flattened) within r of (x,z); rubbleM stays behind.</summary>
    public void ClearObstacles(float x, float z, float r, float rubbleM = 0f, bool forestOnly = false)
    {
        int i0 = Mathf.Max(0, (int)((x - r + _half) / Cell)), i1 = Mathf.Min(_n - 1, (int)((x + r + _half) / Cell));
        int j0 = Mathf.Max(0, (int)((z - r + _half) / Cell)), j1 = Mathf.Min(_n - 1, (int)((z + r + _half) / Cell));
        byte v = (byte)(rubbleM * 10f);
        for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
            {
                float dx = -_half + (i + 0.5f) * Cell - x, dz = -_half + (j + 0.5f) * Cell - z;
                if (dx * dx + dz * dz <= r * r && _obs[j * _n + i] > v && (!forestOnly || _obs[j * _n + i] == (byte)(ForestHeightM * 10f))) _obs[j * _n + i] = v;
            }
    }

    /// <summary>Height (m) of forest/building/hedge standing on the ground at x,z.</summary>
    public float ObstacleAt(float x, float z)
    {
        int i = (int)((x + _half) / Cell), j = (int)((z + _half) / Cell);
        if (i < 0 || j < 0 || i >= _n || j >= _n) return 0f;
        return _obs[j * _n + i] * 0.1f;
    }

    // PLACEHOLDERS: heights of the firing point and of a zombie's body as seen by a shot
    public float ShooterHeightM = 1.5f, TargetBodyM = 1.0f;
    public float ParapetM = 8f;        // within this range of the shooter his own trench works don't block (he fires over the lip)
    public float ForestClearM = 15f;   // a shooter/target standing in trees shoots through the nearest few metres

    /// <summary>
    /// Direct-fire line of sight: the bullet flies from the shooter's firing point to the target's body. Ground
    /// relief (hills, craters' lips, ramparts, corpse piles), forests, buildings and hedges all block it; trenches do not.
    /// Returns false if blocked; stopDist is then how far along the line the bullet is stopped.
    /// </summary>
    public bool ShotClear(float ax, float az, float bx, float bz, out float stopDist)
    {
        stopDist = -1f;
        var T = _terrain;
        float dx = bx - ax, dz = bz - az, d = Mathf.Sqrt(dx * dx + dz * dz);
        if (d < 3f) return true;
        float eyeA = T.HeightNoWorks(ax, az) + ShooterHeightM, eyeB = T.HeightAt(bx, bz) + TargetBodyM;
        int steps = Mathf.Max(2, (int)(d / 2.5f));
        bool outRun = ObstacleAt(ax, az) >= 10f;
        float tgtRunFrom = d;      // distance from which the line is inside the stand of trees the target stands in
        if (ObstacleAt(bx, bz) >= 10f)
            for (float back = 0f; back <= SeeOutMaxM && back < d; back += 2.5f)
            {
                float tb = 1f - back / d;
                if (ObstacleAt(ax + dx * tb, az + dz * tb) < 10f) break;
                tgtRunFrom = d * tb;
            }      // shooter / target in trees: shoot through that stand of trees
        for (int s = 1; s < steps; s++)
        {
            float t = (float)s / steps, dist = d * t;
            if (d - dist < 2f) break;
            float x = ax + dx * t, z = az + dz * t;
            float line = eyeA + (eyeB - eyeA) * t;
            float ground = dist < ParapetM ? T.HeightNoWorks(x, z) : T.HeightAt(x, z);
            float top = ground;
            float ob = ObstacleAt(x, z);
            if (outRun && (ob < 10f || dist > SeeOutMaxM)) outRun = false;
            if (dist > ForestClearM && d - dist > ForestClearM && !outRun && dist < tgtRunFrom) top += ob;
            if (top > line) { stopDist = dist; return false; }
        }
        return true;
    }

    void Rasterize(SceneTree tree)
    {
        foreach (var n in tree.GetNodesInGroup("buildings"))
        {
            var b = (Building)n;
            var g = b.GlobalTransform;
            Fill(g.Origin.X, g.Origin.Z, b.SizeM.X * 0.5f, b.SizeM.Z * 0.5f, g.Basis.GetEuler().Y, b.SizeM.Y + b.RoofHeightM * 0.5f);
        }
        foreach (var a in OcclusionArea.All)
        {
            if (a is not Forest { Orchard: false }) continue;      // an orchard is too open and low to hide much
            var g = a.GlobalTransform;
            var f = (Forest)a;
            Fill(g.Origin.X, g.Origin.Z, a.Size.X * 0.5f, a.Size.Y * 0.5f, g.Basis.GetEuler().Y, ForestHeightM, f.Ragged ? f : null);
        }
        foreach (var n in tree.GetNodesInGroup("hedgerows"))
        {
            var h = (DrapedPath)n;
            foreach (var p in Drape.SampleWorld(h, 3f))
            {
                int i = (int)((p.X + _half) / Cell), j = (int)((p.Z + _half) / Cell);
                if (i < 0 || j < 0 || i >= _n || j >= _n) continue;
                byte v = (byte)(HedgeHeightM * 10f);
                if (_obs[j * _n + i] < v) _obs[j * _n + i] = v;
            }
        }
    }

    void Fill(float cx, float cz, float hx, float hz, float yaw, float height, Forest ragged = null)
    {
        float c = Mathf.Cos(yaw), s = Mathf.Sin(yaw), r = Mathf.Sqrt(hx * hx + hz * hz);
        int i0 = Mathf.Max(0, (int)((cx - r + _half) / Cell)), i1 = Mathf.Min(_n - 1, (int)((cx + r + _half) / Cell));
        int j0 = Mathf.Max(0, (int)((cz - r + _half) / Cell)), j1 = Mathf.Min(_n - 1, (int)((cz + r + _half) / Cell));
        byte v = (byte)Mathf.Min(255f, height * 10f);
        for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
            {
                float wx = -_half + (i + 0.5f) * Cell - cx, wz = -_half + (j + 0.5f) * Cell - cz;
                float lx = c * wx - s * wz, lz = s * wx + c * wz;
                if (ragged != null && !Woods.Inside(lx, lz, ragged.Size, ragged.Seed)) continue;
                if (Mathf.Abs(lx) <= hx + Cell * 0.5f && Mathf.Abs(lz) <= hz + Cell * 0.5f && _obs[j * _n + i] < v) _obs[j * _n + i] = v;
            }
    }

    /// <summary>Whether a zombie at (x,z) can be seen; low: a crawler, which more easily lies out of sight.</summary>
    public bool IsVisible(float x, float z, bool low = false)
    {
        if (!Enabled) return true;
        int i = (int)((x + _half) / Cell), j = (int)((z + _half) / Cell);
        if (i < 0 || j < 0 || i >= _n || j >= _n) return false;
        // bit 1: a zombie standing there could be seen, bit 4: one crawling there too (bit 2 alone: only the bare ground)
        return (Visible[j * _n + i] & (low ? 4 : 1)) != 0;
    }

    /// <summary>True if a forest/building (>= 2 m) lies between two nearby points. Hedges (1.8 m) don't stop a zombie seeing.</summary>
    public bool Obstructed(float ax, float az, float bx, float bz)
    {
        float dx = bx - ax, dz = bz - az, d = Mathf.Sqrt(dx * dx + dz * dz);
        int steps = (int)(d / 5f);
        for (int s = 1; s < steps; s++)
        {
            float t = (float)s / steps;
            int i = (int)((ax + dx * t + _half) / Cell), j = (int)((az + dz * t + _half) / Cell);
            if (i < 0 || j < 0 || i >= _n || j >= _n) return true;
            if (_obs[j * _n + i] >= 20) return true;
        }
        return false;
    }

    public float SeeOutMaxM = 120f;    // a viewer in a forest sees out through up to this much continuous forest

    bool NearObstacle(int i, int j)
    {
        for (int dj = -1; dj <= 1; dj++)
            for (int di = -1; di <= 1; di++)
            {
                int a = i + di, b = j + dj;
                if (a >= 0 && b >= 0 && a < _n && b < _n && _obs[b * _n + a] >= 100) return true;     // forest or building, not hedges
            }
        return false;
    }

    struct Viewer { public float X, Z, Range; }

    /// <summary>Start a new sweep if the last one has finished (and apply its result). Call a few times a second.</summary>
    public void Update(List<Unit> units, SoldierPool pool)
    {
        if (!Enabled || Frozen) return;
        if (_task != null)
        {
            if (!_task.IsCompleted) return;
            if (_task.IsFaulted) GD.PrintErr("[Vision] sweep failed: " + _task.Exception?.GetBaseException());
            Apply();
        }
        var viewers = Gather(units, pool);
        Viewers = viewers.Length; Updates++;
        _task = Task.Run(() => { try { Compute(viewers); } catch (System.Exception e) { LastError = e.GetBaseException().GetType().Name + ": " + e.GetBaseException().Message; Failures++; throw; } });
    }

    /// <summary>Synchronous version for scene start.</summary>
    public void UpdateNow(List<Unit> units, SoldierPool pool)
    {
        _task?.Wait();
        if (_task != null) Apply();
        _task = null;
        Compute(Gather(units, pool));
        _task = Task.CompletedTask;
        Apply();
        _task = null;
    }

    Viewer[] Gather(List<Unit> units, SoldierPool pool)
    {
        var viewers = new List<Viewer>();
        foreach (var u in units)
        {
            if (u.AliveSoldiers == 0) continue;
            int want = u.SoldierCount > 20 ? 6 : 2;
            var alive = new List<int>();
            foreach (var id in u.Ids) if (pool.Alive[id]) alive.Add(id);
            if (alive.Count == 0) continue;
            for (int k = 0; k < want; k++)
            {
                int id = alive[Mathf.Min(alive.Count - 1, (int)((k + 0.5f) / want * alive.Count))];
                viewers.Add(new Viewer { X = pool.X[id], Z = pool.Z[id], Range = u.Stats.VisionRangeM * Topography.SightScale(pool.X[id], pool.Z[id]) });
            }
        }
        return viewers.ToArray();
    }

    void Compute(Viewer[] vs)
    {
        System.Array.Clear(_back, 0, _back.Length);
        var back = _back;
        Parallel.For(0, vs.Length, k => Sweep(vs[k], back));
        int tn = _tn, n = _n;
        var rgba = _rgbaBack; var expl = Explored;
        Parallel.For(0, tn, tj =>
        {
            for (int ti = 0; ti < tn; ti++)
            {
                bool vis = false, ex = false;
                for (int dj = 0; dj < 2; dj++)
                    for (int di = 0; di < 2; di++)
                    {
                        int c = (tj * 2 + dj) * n + ti * 2 + di;
                        if (back[c] != 0) { vis = true; expl[c] = 1; }
                        if (expl[c] != 0) ex = true;
                    }
                int o = (tj * tn + ti) * 4;
                rgba[o] = 0; rgba[o + 1] = 0; rgba[o + 2] = 10;
                rgba[o + 3] = vis ? (byte)0 : (ex ? (byte)105 : (byte)185);
            }
        });
    }

    void Apply()
    {
        (Visible, _back) = (_back, Visible);
        (_rgba, _rgbaBack) = (_rgbaBack, _rgba);
        _img.SetData(_tn, _tn, false, Image.Format.Rgba8, _rgba);
        PushTexture();
    }

    void Sweep(Viewer v, byte[] vis)
    {
        int vi = (int)((v.X + _half) / Cell), vj = (int)((v.Z + _half) / Cell);
        if (vi < 0 || vj < 0 || vi >= _n || vj >= _n) return;
        int vc = vj * _n + vi;
        float eye = _ground[vc] + EyeHeightM, eyeG = _ground[vc] + GroundEyeM;
        int steps = (int)(v.Range / Cell);
        int rays = Mathf.Max(64, (int)(Mathf.Tau * steps * 1.4f));
        bool inside = NearObstacle(vi, vj);     // in, or right beside, trees/buildings: can look out through them
        int ignore = inside ? (int)(SeeThroughNearM / Cell) : 0;
        int exitMax = inside ? (int)(SeeOutMaxM / Cell) : 0;
        // close in, a soldier sees everything around him whatever the ground does: zombies out to CloseSeeM, bare ground to CloseGroundM
        int rg = (int)(CloseGroundM / Cell);
        for (int dj = -rg; dj <= rg; dj++)
            for (int di = -rg; di <= rg; di++)
            {
                int ci = vi + di, cj = vj + dj;
                if (ci < 0 || cj < 0 || ci >= _n || cj >= _n) continue;
                float dd = Mathf.Sqrt(di * di + dj * dj) * Cell;
                byte cv = dd <= CloseSeeM ? (byte)7 : (dd <= CloseGroundM ? (byte)2 : (byte)0);
                if (cv > vis[cj * _n + ci]) vis[cj * _n + ci] = cv;
            }
        vis[vc] = 7;
        for (int r = 0; r < rays; r++)
        {
            float a = r * Mathf.Tau / rays, dx = Mathf.Cos(a), dz = Mathf.Sin(a);
            float maxA = -1e9f, maxG = -1e9f;
            bool run = inside;       // still inside the obstacle the viewer stands in: transparent until the ray leaves it
            for (int s = 1; s <= steps; s++)
            {
                float d = s * Cell;
                int i = (int)((v.X + dx * d + _half) / Cell), j = (int)((v.Z + dz * d + _half) / Cell);
                if (i < 0 || j < 0 || i >= _n || j >= _n) break;
                int c = j * _n + i;
                float g = _ground[c];
                if (run && (_obs[c] == 0 || s > exitMax)) run = false;
                float top = g + (s <= ignore || run ? 0f : _obs[c] * 0.1f);
                float aT = (g + TargetHeightM - eye) / d, aTop = (top - eye) / d;
                // the ground is lit wherever its surface can be seen (so dips look right); a zombie needs its body (TargetHeightM) in view too
                // (bit 2, the lit ground, is judged from an elevated eye so hollows read as seen, as they would from a rise or a hat brim)
                float aGr = (g - eyeG) / d;
                byte vv = (g + CrawlerHeightM - eye) / d >= maxA ? (byte)7 : aT >= maxA ? (byte)3 : (aGr >= maxG ? (byte)2 : (byte)0);
                if (vv > vis[c]) vis[c] = vv;
                float aTopG = (top - eyeG) / d;
                if (aTopG > maxG) maxG = aTopG;
                if (aTop > maxA) maxA = aTop;
            }
        }
    }

    public int DebugAlpha(float x, float z) { int ti = (int)((x + _half) / (Cell * 2f)), tj = (int)((z + _half) / (Cell * 2f)); return _rgba[(tj * _tn + ti) * 4 + 3]; }

    public string DebugAt(float x, float z)
    {
        int lit = 0; for (int k = 3; k < _rgba.Length; k += 4) if (_rgba[k] == 0) lit++;
        int i = (int)((x + _half) / Cell), j = (int)((z + _half) / Cell);
        bool ok = i >= 0 && j >= 0 && i < _n && j < _n;
        return $"at selected: vis={(ok ? Visible[j * _n + i] : -1)} alpha={(ok ? DebugAlpha(x, z) : -1)}, lit texels {lit}";
    }

    public bool Frozen;

    /// <summary>Hand the current image to the decal. A Decal keeps its own copy of its texture and ignores ImageTexture.Update(), so the fog never moved on screen: give it a fresh texture each time.</summary>
    void PushTexture()
    {
        _tex = ImageTexture.CreateFromImage(_img);
        if (_decal != null) _decal.TextureAlbedo = _tex;
    }
    public void DebugLightAll()
    {
        var all = new byte[_tn * _tn * 4]; for (int k = 3; k < all.Length; k += 4) all[k] = 0;
        Frozen = true; _img.SetData(_tn, _tn, false, Image.Format.Rgba8, all); PushTexture();
    }

    public void DebugSave(string path) { _img.SavePng(path); }

    public string DebugNear(float x, float z, float r)
    {
        var sb = new System.Text.StringBuilder(); int hidden = 0, tot = 0;
        for (float dz = -r; dz <= r; dz += Cell) for (float dx = -r; dx <= r; dx += Cell)
        {
            int i = (int)((x + dx + _half) / Cell), j = (int)((z + dz + _half) / Cell); int c = j * _n + i; tot++;
            if (Visible[c] == 0) { hidden++; if (hidden % 15 == 1) sb.Append($" ({x + dx:F0},{z + dz:F0}) g={_ground[c]:F1} obs={_obs[c]}"); }
        }
        sb.Append(" || profile:");
        for (int k = 0; k <= 16; k++) { float px = x + 10f * k * 0.945f, pz = z + 10f * k * 0.33f; int c = (int)((pz + _half) / Cell) * _n + (int)((px + _half) / Cell); sb.Append($" {_ground[c]:F1}{(Visible[c] == 0 ? "H" : "")}"); }
        return $"near ({x:F0},{z:F0}) r={r}: hidden {hidden}/{tot}; own ground={_ground[(int)((z + _half) / Cell) * _n + (int)((x + _half) / Cell)]:F1};{sb}";
    }

    public void Dispose() { if (_reliefCb != null) Relief.Edited -= _reliefCb; _reliefCb = null; }

    public void SetEnabled(bool on)
    {
        Enabled = on;
        if (_decal != null) _decal.Visible = on;
    }
}
