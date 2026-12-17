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

    // PLACEHOLDERS (not in the design doc)
    public float EyeHeightM = 1.7f;        // soldier eye height
    public float TargetHeightM = 1.0f;     // how high up a zombie must be seen to count as visible
    public float ForestHeightM = 12f;      // trees block sight at this height
    public float HedgeHeightM = 1.8f;
    public float SeeThroughNearM = 40f;    // a viewer standing in forest/houses sees this far through it

    int _n, _tn; float _half;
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
        for (int j = 0; j < _n; j++)
            for (int i = 0; i < _n; i++)
                _ground[j * _n + i] = t.HeightAt(-_half + (i + 0.5f) * Cell, -_half + (j + 0.5f) * Cell);
        Rasterize(tree);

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
            if (a is not Forest) continue;
            var g = a.GlobalTransform;
            Fill(g.Origin.X, g.Origin.Z, a.Size.X * 0.5f, a.Size.Y * 0.5f, g.Basis.GetEuler().Y, ForestHeightM);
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

    void Fill(float cx, float cz, float hx, float hz, float yaw, float height)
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
                if (Mathf.Abs(lx) <= hx + Cell * 0.5f && Mathf.Abs(lz) <= hz + Cell * 0.5f && _obs[j * _n + i] < v) _obs[j * _n + i] = v;
            }
    }

    public bool IsVisible(float x, float z)
    {
        if (!Enabled) return true;
        int i = (int)((x + _half) / Cell), j = (int)((z + _half) / Cell);
        if (i < 0 || j < 0 || i >= _n || j >= _n) return false;
        return Visible[j * _n + i] != 0;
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

    struct Viewer { public float X, Z, Range; }

    /// <summary>Start a new sweep if the last one has finished (and apply its result). Call a few times a second.</summary>
    public void Update(List<Unit> units, SoldierPool pool)
    {
        if (!Enabled) return;
        if (_task != null)
        {
            if (!_task.IsCompleted) return;
            Apply();
        }
        var viewers = Gather(units, pool);
        _task = Task.Run(() => Compute(viewers));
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
                viewers.Add(new Viewer { X = pool.X[id], Z = pool.Z[id], Range = u.Stats.VisionRangeM });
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
        _tex.Update(_img);
    }

    void Sweep(Viewer v, byte[] vis)
    {
        int vi = (int)((v.X + _half) / Cell), vj = (int)((v.Z + _half) / Cell);
        if (vi < 0 || vj < 0 || vi >= _n || vj >= _n) return;
        int vc = vj * _n + vi;
        float eye = _ground[vc] + EyeHeightM;
        int steps = (int)(v.Range / Cell);
        int rays = Mathf.Max(64, (int)(Mathf.Tau * steps * 1.4f));
        bool inside = _obs[vc] > 0;
        int ignore = inside ? (int)(SeeThroughNearM / Cell) : 0;
        vis[vc] = 1;
        for (int r = 0; r < rays; r++)
        {
            float a = r * Mathf.Tau / rays, dx = Mathf.Cos(a), dz = Mathf.Sin(a);
            float maxA = -1e9f;
            for (int s = 1; s <= steps; s++)
            {
                float d = s * Cell;
                int i = (int)((v.X + dx * d + _half) / Cell), j = (int)((v.Z + dz * d + _half) / Cell);
                if (i < 0 || j < 0 || i >= _n || j >= _n) break;
                int c = j * _n + i;
                float g = _ground[c];
                float top = g + (s <= ignore ? 0f : _obs[c] * 0.1f);
                float aT = (g + TargetHeightM - eye) / d, aTop = (top - eye) / d;
                if (aT >= maxA) vis[c] = 1;
                if (aTop > maxA) maxA = aTop;
            }
        }
    }

    public void SetEnabled(bool on)
    {
        Enabled = on;
        if (_decal != null) _decal.Visible = on;
    }
}
