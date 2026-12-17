using System.Collections.Generic;
using Godot;

/// <summary>
/// The undead. Flat arrays, one MultiMesh per level of detail. Zombies stand still until the combined sound field
/// says something is audible at their cell, then shuffle (~3 mph) toward the loudest, closest source.
/// </summary>
public partial class Horde : Node3D
{
    [Export] public ZombieStats Stats { get; set; }
    [Export] public int Capacity { get; set; } = 80000;
    [Export] public float NearLodM { get; set; } = 220f;

    public int Alive;
    public int Moving, Fighting;
    public int PendingRises => _rises.Count;

    float[] X, Z, Hp, Atk, Jx, Jz, Spd, Lx, Lz;   // Lx,Lz: last sound heard (the spot to keep shambling to)
    bool[] HasLast;
    float[] StuckT, DetourT, DetX, DetZ, Gx, Gz, FieldT;
    readonly Dictionary<long, NavField> _fields = new();   // wall-pocket escape: sidestep along the wall when blocked
    int[] Tgt;          // soldier this zombie is pursuing by sight (-1 = none)
    float[] SeekT;      // time until it next looks for a soldier to chase
    byte[] Mode; // 0 dead, 1 idle, 2 moving, 3 attacking
    int _high;
    readonly Stack<int> _free = new();
    readonly List<(double t, float x, float z)> _rises = new();
    public RandomNumberGenerator Rng = new();

    // zombie grid (for being shot at)
    const float GC = 25f;
    int _gn; float _half;
    int[] _head, _next;

    MmLayer _near, _far;
    SoundSystem _sound;
    SoldierPool _soldiers;
    double _now;

    public void Init(SoundSystem sound, SoldierPool soldiers, float mapSize)
    {
        Stats ??= new ZombieStats();
        _sound = sound; _soldiers = soldiers;
        X = new float[Capacity]; Z = new float[Capacity]; Hp = new float[Capacity]; Atk = new float[Capacity];
        Jx = new float[Capacity]; Jz = new float[Capacity]; Spd = new float[Capacity]; Mode = new byte[Capacity];
        Lx = new float[Capacity]; Lz = new float[Capacity]; HasLast = new bool[Capacity];
        Tgt = new int[Capacity]; SeekT = new float[Capacity];
        Gx = new float[Capacity]; Gz = new float[Capacity]; FieldT = new float[Capacity];
        StuckT = new float[Capacity]; DetourT = new float[Capacity]; DetX = new float[Capacity]; DetZ = new float[Capacity];
        _half = mapSize * 0.5f;
        _gn = Mathf.CeilToInt(mapSize / GC);
        _head = new int[_gn * _gn]; _next = new int[Capacity];
        Rng.Seed = 12345;
        var capsule = new CapsuleMesh { Radius = 0.3f, Height = 1.7f, RadialSegments = 6, Rings = 2 };
        var box = new BoxMesh { Size = new Vector3(0.6f, 1.7f, 0.6f) };
        _near = new MmLayer(this, "ZombiesNear", capsule, 20000);
        _far = new MmLayer(this, "ZombiesFar", box, Capacity);
    }

    public int Spawn(float x, float z)
    {
        int i;
        if (_free.Count > 0) i = _free.Pop();
        else
        {
            if (_high >= Capacity) return -1;
            i = _high++;
        }
        HasLast[i] = false; Tgt[i] = -1; SeekT[i] = Rng.Randf() * 0.5f; StuckT[i] = 0f; DetourT[i] = 0f; FieldT[i] = 0f;
        X[i] = x; Z[i] = z; Hp[i] = Stats.HitPoints; Atk[i] = Rng.Randf() * Stats.AttackIntervalS; Mode[i] = 1;
        float a = Rng.Randf() * Mathf.Tau, r = Mathf.Sqrt(Rng.Randf()) * Stats.TargetJitterM;
        Jx[i] = Mathf.Cos(a) * r; Jz[i] = Mathf.Sin(a) * r;
        Spd[i] = Stats.SpeedMps * (1f + Rng.RandfRange(-Stats.SpeedVariation, Stats.SpeedVariation));
        Alive++;
        return i;
    }

    public void SpawnDisc(Vector3 c, float radius, int count)
    {
        for (int k = 0; k < count; k++)
        {
            float a = Rng.Randf() * Mathf.Tau, r = Mathf.Sqrt(Rng.Randf()) * radius;
            Spawn(c.X + Mathf.Cos(a) * r, c.Z + Mathf.Sin(a) * r);
        }
    }

    public void QueueRise(float x, float z, float delay) => _rises.Add((_now + delay, x, z));

    public bool IsAlive(int i) => i >= 0 && i < _high && Mode[i] != 0;
    public Vector2 PosOf(int i) => new(X[i], Z[i]);

    /// <summary>Apply damage; returns true if the zombie died.</summary>
    public bool Damage(int i, float dmg)
    {
        if (Mode[i] == 0) return false;
        Hp[i] -= dmg;
        if (Hp[i] > 0f) return false;
        Mode[i] = 0; Alive--; _free.Push(i);
        Relief.AddPile(X[i], Z[i]);
        return true;
    }

    // ------------------------------------------------------------------ simulation

    public void Step(float dt, double now)
    {
        _now = now;
        // rises
        for (int k = _rises.Count - 1; k >= 0; k--)
            if (_rises[k].t <= now) { Spawn(_rises[k].x, _rises[k].z); _rises.RemoveAt(k); }

        // grid for being shot at
        System.Array.Fill(_head, -1);
        for (int i = 0; i < _high; i++)
        {
            if (Mode[i] == 0) continue;
            int cx = (int)((X[i] + _half) / GC), cz = (int)((Z[i] + _half) / GC);
            if (cx < 0 || cz < 0 || cx >= _gn || cz >= _gn) continue;
            int c = cz * _gn + cx;
            _next[i] = _head[c]; _head[c] = i;
        }

        float meleeR = Stats.MeleeRangeM, arrive2 = Stats.ArrivalRadiusM * Stats.ArrivalRadiusM;
        float sightR = Stats.SightRangeM, loseR2 = sightR * Stats.LoseSightFactor * sightR * Stats.LoseSightFactor;
        var vis = Battle.I?.Vision;
        int mv = 0, ft = 0;
        for (int i = 0; i < _high; i++)
        {
            if (Mode[i] == 0) continue;
            float x = X[i], z = Z[i];
            // melee
            int s = _soldiers.Nearest(x, z, meleeR);
            if (s >= 0)
            {
                Mode[i] = 3; ft++;
                Atk[i] -= dt;
                if (Atk[i] <= 0f)
                {
                    Atk[i] = Stats.AttackIntervalS;
                    if (Rng.Randf() < Stats.MeleeHitChance) _soldiers.Wound(s, Rng, this);
                }
                continue;
            }
            // SIGHT-BASED PURSUIT (higher priority than sound): chase a soldier we can see close by
            {
                int tg = Tgt[i];
                if (tg >= 0 && (!_soldiers.Alive[tg] || Dist2(x, z, _soldiers.X[tg], _soldiers.Z[tg]) > loseR2)) { tg = -1; Tgt[i] = -1; }
                SeekT[i] -= dt;
                if (tg < 0 && SeekT[i] <= 0f)
                {
                    SeekT[i] = 0.4f + Rng.Randf() * 0.2f;
                    int c = _soldiers.NearestWide(x, z, sightR);
                    if (c >= 0 && (vis == null || !vis.Obstructed(x, z, _soldiers.X[c], _soldiers.Z[c]))) { tg = c; Tgt[i] = c; }
                }
                if (tg >= 0)
                {
                    float px = _soldiers.X[tg] - x, pz = _soldiers.Z[tg] - z;
                    float pd = Mathf.Sqrt(px * px + pz * pz);
                    if (pd > 0.05f)
                    {
                        Advance(i, px / pd, pz / pd, Mathf.Min(Spd[i] * dt, pd), dt);
                    }
                    Mode[i] = 2; mv++;
                    continue;
                }
            }
            var src = _sound.BestAt(x, z, out _);
            float tx, tz;
            if (src != null)
            {
                tx = src.Pos.X + Jx[i]; tz = src.Pos.Z + Jz[i];
                Lx[i] = tx; Lz[i] = tz; HasLast[i] = true; Gx[i] = src.Pos.X; Gz[i] = src.Pos.Z;          // remember where the last sound was
            }
            else if (HasLast[i]) { tx = Lx[i]; tz = Lz[i]; }      // nothing audible now: keep shambling to the last sound
            else { Mode[i] = 1; continue; }
            float dx = tx - x, dz = tz - z;
            float d2 = dx * dx + dz * dz;
            if (d2 < arrive2) { Mode[i] = 1; if (src == null) HasLast[i] = false; continue; }
            float dd = Mathf.Sqrt(d2);
            Advance(i, dx / dd, dz / dd, Mathf.Min(Spd[i] * dt, dd), dt, true);
            Mode[i] = 2; mv++;
        }
        Moving = mv; Fighting = ft;
    }

    /// <summary>Collect up to max zombie slots nearest to c within range (ring-by-ring over the grid).</summary>
    public void GatherNear(Vector2 c, float range, int max, List<int> output)
    {
        output.Clear();
        int cx = (int)((c.X + _half) / GC), cz = (int)((c.Y + _half) / GC);
        int rc = Mathf.CeilToInt(range / GC);
        float r2 = range * range;
        for (int r = 0; r <= rc; r++)
        {
            for (int dz = -r; dz <= r; dz++)
            {
                bool edgeRow = (dz == -r || dz == r);
                int step = edgeRow ? 1 : Mathf.Max(2 * r, 1);
                for (int dx = -r; dx <= r; dx += step)
                {
                    int x = cx + dx, z = cz + dz;
                    if (x < 0 || z < 0 || x >= _gn || z >= _gn) continue;
                    for (int i = _head[z * _gn + x]; i >= 0; i = _next[i])
                    {
                        float ddx = X[i] - c.X, ddz = Z[i] - c.Y;
                        if (ddx * ddx + ddz * ddz <= r2) output.Add(i);
                    }
                }
            }
            if (output.Count >= max) return;
        }
    }

    /// <summary>All zombie slots within radius of a point (for blasts).</summary>
    public void InRadius(Vector2 c, float radius, List<int> output) => GatherNear(c, radius, int.MaxValue, output);

    // ------------------------------------------------------------------ rendering

    static readonly Color Idle = new(0.42f, 0.50f, 0.38f), Moves = new(0.66f, 0.36f, 0.28f), Atks = new(0.85f, 0.12f, 0.10f);

    /// <summary>Walk toward a goal with wall sliding. If blocked, sidestep along the wall for a while (random side) to get out of pockets between buildings.</summary>
    void Advance(int i, float dirx, float dirz, float stepLen, float dt, bool useField = false)
    {
        float x = X[i], z = Z[i], ox = x, oz = z;
        // stuck behind a building: follow the obstacle-aware flow field toward the goal for a while
        if (useField && FieldT[i] > 0f)
        {
            FieldT[i] -= dt;
            var nf = FieldFor(Gx[i], Gz[i]);
            if (nf != null && nf.TryStep(x, z, out float fx, out float fz))
            {
                float ddx = fx - x, ddz = fz - z, dl = Mathf.Sqrt(ddx * ddx + ddz * ddz);
                if (dl > 0.01f) NavGrid.Move(ref x, ref z, ddx / dl * stepLen, ddz / dl * stepLen);
                X[i] = x; Z[i] = z;
                return;
            }
            FieldT[i] = 0f;
        }
        if (DetourT[i] > 0f)
        {
            DetourT[i] -= dt;
            NavGrid.Move(ref x, ref z, DetX[i] * stepLen, DetZ[i] * stepLen);
            if ((x - ox) * (x - ox) + (z - oz) * (z - oz) < 0.04f * stepLen * stepLen) { DetX[i] = -DetX[i]; DetZ[i] = -DetZ[i]; }
            X[i] = x; Z[i] = z;
            return;
        }
        NavGrid.Move(ref x, ref z, dirx * stepLen, dirz * stepLen);
        float moved2 = (x - ox) * (x - ox) + (z - oz) * (z - oz);
        if (moved2 < 0.06f * stepLen * stepLen)
        {
            StuckT[i] += dt;
            if (StuckT[i] > 0.3f && useField && FieldFor(Gx[i], Gz[i]) is NavField sf && sf.TryStep(ox, oz, out _, out _))
            {
                StuckT[i] = 0f; FieldT[i] = 14f;
            }
            else if (StuckT[i] > 0.4f)
            {
                StuckT[i] = 0f;
                float sgn = Rng.Randf() < 0.5f ? -1f : 1f;
                DetX[i] = -dirz * sgn; DetZ[i] = dirx * sgn; DetourT[i] = 3f;
            }
        }
        else StuckT[i] = 0f;
        X[i] = x; Z[i] = z;
    }

    NavField FieldFor(float gx, float gz)
    {
        return NavFields.Get(gx, gz);
    }

    static float Dist2(float ax, float az, float bx, float bz) { float dx = ax - bx, dz = az - bz; return dx * dx + dz * dz; }

    public string DebugSample()
    {
        var sb = new System.Text.StringBuilder(); int shown = 0, blockedHere = 0;
        for (int i = 0; i < _high && shown < 6; i += 997)
            for (int k = i; k < _high && k < i + 997; k++)
                if (Mode[k] == 2) { sb.Append($" [{k}: pos=({X[k]:F0},{Z[k]:F0}) tgt={Tgt[k]} last={HasLast[k]}({Lx[k]:F0},{Lz[k]:F0}) blocked={NavGrid.Blocked(X[k], Z[k])}]"); shown++; break; }
        int nStuck = 0, nDet = 0, nField = 0, nNoField = 0;
        for (int k = 0; k < _high; k++)
        {
            if (Mode[k] != 2) continue;
            if (DetourT[k] > 0f) nDet++;
            if (FieldT[k] > 0f) nField++;
            if (StuckT[k] > 0f) nStuck++;
        }
        sb.Append($" | stuckT>0:{nStuck} detour:{nDet} onField:{nField}");
        for (int k = 0; k < _high; k++)
            if (Mode[k] == 2 && (DetourT[k] > 0f || FieldT[k] > 0f || StuckT[k] > 0f))
            {
                var f = FieldFor(Gx[k], Gz[k]); bool ok = f != null && f.TryStep(X[k], Z[k], out _, out _);
                sb.Append($" || STUCK-SAMPLE pos=({X[k]:F0},{Z[k]:F0}) goal=({Gx[k]:F0},{Gz[k]:F0}) fieldStep={ok} detour={DetourT[k]:F1} fieldT={FieldT[k]:F1}");
                sb.Append(NavGrid.Dump(X[k], Z[k], 8)); break;
            }
        return sb.ToString();
    }

    float _nearR2;
    public int VisibleCount;
    public float MeanX() { double s = 0; int n = 0; for (int i = 0; i < _high; i++) if (Mode[i] != 0) { s += X[i]; n++; } return n > 0 ? (float)(s / n) : 0f; }

    public void Render(Vector3 cam, Vision vision)
    {
        if (_near == null) return;
        var T = Terrain.Instance;
        VisibleCount = 0;
        _near.Begin(); _far.Begin();
        float nFull = NearLodM * NearLodM;
        if (_nearR2 <= 0f || _nearR2 > nFull) _nearR2 = nFull;
        float n2 = _nearR2;     // shrinks automatically when too many zombies are close, so the closest always get the detailed shape
        for (int i = 0; i < _high; i++)
        {
            byte m = Mode[i];
            if (m == 0) continue;
            float x = X[i], z = Z[i];
            if (vision != null && !vision.IsVisible(x, z)) continue;     // in fog of war: not drawn
            VisibleCount++;
            float y = T.HeightAt(x, z);
            float dx = x - cam.X, dz = z - cam.Z, dy = y - cam.Y;
            float d2 = dx * dx + dy * dy + dz * dz;
            var c = m == 1 ? Idle : (m == 2 ? Moves : Atks);
            if (d2 < n2 && _near.N < _near.Cap) _near.Add(x, y + 0.85f, z, 1f, 1f, 1f, 0f, c);
            else
            {
                float s = Mathf.Clamp(Mathf.Sqrt(d2) / 130f, 1f, 14f);
                _far.Add(x, y + 0.85f * s, z, s, s, s, 0f, c);
            }
        }
        // adapt the detailed-LOD radius: if the capsule layer filled up, pull the radius in; if it has room, ease it back out
        if (_near.N >= _near.Cap * 0.97f) _nearR2 *= 0.75f;
        else if (_near.N < _near.Cap * 0.6f && _nearR2 < nFull) _nearR2 = Mathf.Min(nFull, _nearR2 * 1.08f);
        _near.Commit(); _far.Commit();
    }
}
