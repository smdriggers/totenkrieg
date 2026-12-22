using System.Collections.Generic;
using Godot;

/// <summary>
/// The undead. Flat arrays, one MultiMesh per level of detail. Zombies wander (a slow random walk leaning toward the safe
/// edge) until they see a soldier or the combined sound field says something is audible at their cell, then shuffle
/// toward the loudest, closest source.
/// </summary>
public partial class Horde : Node3D
{
    [Export] public ZombieStats Stats { get; set; }
    [Export] public int Capacity { get; set; } = 150000;
    [Export] public float NearLodM { get; set; } = 220f;

    public int Alive;
    public int Moving, Fighting;
    public int PendingRises => _rises.Count;

    float[] X, Z, Hp, Atk, Jx, Jz, Spd, Lx, Lz;   // Lx,Lz: last sound heard (the spot to keep shambling to)
    bool[] HasLast;
    bool[] Crawler;         // shot down once: crawls on, and the next death is the last
    float[] CDx, CDz;       // which way a crawler's head points (it is drawn lying that way)
    float[] Surge;          // where in the surge cycle it is: shared by those that started near each other
    float[] PX, PZ;     // where it was before its last step: a wanderer is drawn gliding from there, not hopping every eighth step
    float[] StuckT, DetourT, DetX, DetZ, Gx, Gz, FieldT;
    bool[] Heard;
    float[] WanderT, WdX, WdZ;     // wander leg: time left, heading (0,0 = standing about)
    float[] Wake;                 // > 0: dormant until this sim time (trickle release), then marches to its stored goal
    float[] SteerT, SCos, SSin, GF; // grade-aware steering: re-evaluated every ~0.5 s. Heading deflection (cos/sin) and speed factor for the slope ahead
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
    int _tick;

    public void Init(SoundSystem sound, SoldierPool soldiers, float mapSize)
    {
        Stats ??= new ZombieStats();
        _sound = sound; _soldiers = soldiers;
        X = new float[Capacity]; Z = new float[Capacity]; Hp = new float[Capacity]; Atk = new float[Capacity];
        Jx = new float[Capacity]; Jz = new float[Capacity]; Spd = new float[Capacity]; Mode = new byte[Capacity];
        PX = new float[Capacity]; PZ = new float[Capacity];
        Surge = new float[Capacity];
        Lx = new float[Capacity]; Lz = new float[Capacity]; HasLast = new bool[Capacity];
        Crawler = new bool[Capacity]; CDx = new float[Capacity]; CDz = new float[Capacity];
        Tgt = new int[Capacity]; SeekT = new float[Capacity];
        Gx = new float[Capacity]; Gz = new float[Capacity]; FieldT = new float[Capacity];
        WanderT = new float[Capacity]; WdX = new float[Capacity]; WdZ = new float[Capacity];
        Heard = new bool[Capacity]; Wake = new float[Capacity]; SteerT = new float[Capacity]; SCos = new float[Capacity]; SSin = new float[Capacity]; GF = new float[Capacity];
        StuckT = new float[Capacity]; DetourT = new float[Capacity]; DetX = new float[Capacity]; DetZ = new float[Capacity];
        _half = mapSize * 0.5f;
        _gn = Mathf.CeilToInt(mapSize / GC);
        _head = new int[_gn * _gn]; _next = new int[Capacity];
        Rng.Seed = 12345;
        var capsule = new CapsuleMesh { Radius = 0.3f, Height = 1.7f, RadialSegments = 6, Rings = 2 };
        // a distant zombie is a few pixels: a four-sided spike (8 triangles) instead of a box (12, and twice the vertices)
        var spike = new CylinderMesh { TopRadius = 0.12f, BottomRadius = 0.45f, Height = 1.7f, RadialSegments = 4, Rings = 0, CapBottom = false };
        _near = new MmLayer(this, "ZombiesNear", capsule, 20000);
        _far = new MmLayer(this, "ZombiesFar", spike, Capacity);
    }

    public int Spawn(float x, float z)
    {
        var house = BuildingIndex.At(x, z);       // nobody starts inside a wall
        if (house != null) { var yard = house.PushedOut(new Vector2(x, z), 1f); x = yard.X; z = yard.Y; }
        if (River.Active) { var dry = River.Dry(new Vector2(x, z)); x = dry.X; z = dry.Y; }
        int i;
        if (_free.Count > 0) i = _free.Pop();
        else
        {
            if (_high >= Capacity) return -1;
            i = _high++;
        }
        WanderT[i] = Rng.Randf() * Stats.WanderLegMaxS; WdX[i] = 0f; WdZ[i] = 0f;
        Crawler[i] = false;
        HasLast[i] = false; Wake[i] = 0f; Heard[i] = false; SteerT[i] = Rng.Randf() * 0.5f; SCos[i] = 1f; SSin[i] = 0f; GF[i] = 1f; Tgt[i] = -1; SeekT[i] = Rng.Randf() * 0.5f; StuckT[i] = 0f; DetourT[i] = 0f; FieldT[i] = 0f;
        X[i] = x; Z[i] = z; PX[i] = x; PZ[i] = z; Surge[i] = Patch(x, z) * Mathf.Tau; Hp[i] = Stats.HitPoints; Atk[i] = Rng.Randf() * Stats.AttackIntervalS; Mode[i] = 1;
        float a = Rng.Randf() * Mathf.Tau, r = Mathf.Sqrt(Rng.Randf()) * Stats.TargetJitterM;
        Jx[i] = Mathf.Cos(a) * r; Jz[i] = Mathf.Sin(a) * r;
        Spd[i] = Stats.SpeedMps * (1f + Rng.RandfRange(-Stats.SpeedVariation, Stats.SpeedVariation));
        Alive++;
        return i;
    }

    /// <summary>A number 0..1 for the 120 m square a place is in.</summary>
    static float Patch(float x, float z)
    {
        uint h = unchecked((uint)Mathf.FloorToInt(x / 120f) * 73856093u ^ (uint)Mathf.FloorToInt(z / 120f) * 19349663u);
        return (h * 2654435761u >> 8) * (1f / 16777216f);
    }

    /// <summary>The shambling gait: veer to one side then the other, quicker and slower. strength scales it (0..1).</summary>
    void Lurch(int i, ref float dx, ref float dz, ref float len, float strength)
    {
        if (Stats.LurchPeriodS <= 0f) return;
        float vary = i * 0.6180339f; vary -= (int)vary;       // every zombie its own rhythm
        double cycles = _now / (Stats.LurchPeriodS * (0.7f + 0.6f * vary)) + i * 0.7548777;
        float phase = (float)(cycles - System.Math.Floor(cycles)) * Mathf.Tau;
        float a = Mathf.DegToRad(Stats.LurchAngleDeg) * strength * Mathf.Sin(phase), c = Mathf.Cos(a), s = Mathf.Sin(a);
        (dx, dz) = (dx * c - dz * s, dx * s + dz * c);
        len *= 1f + Stats.LurchPace * strength * Mathf.Cos(phase * 2f);
    }

    /// <summary>A zombie that stays put until sim time <paramref name="wake"/>, then marches toward (tx,tz) (until it hears something louder).</summary>
    public int SpawnDormant(float x, float z, float wake, float speedMul, float tx, float tz)
    {
        int i = Spawn(x, z);
        if (i < 0) return -1;
        Wake[i] = Mathf.Max(wake, 0.001f); Spd[i] *= speedMul;
        Lx[i] = tx + Jx[i]; Lz[i] = tz + Jz[i]; Gx[i] = tx; Gz[i] = tz;
        return i;
    }

    /// <summary>A zombie walking in from a map edge: its first wander leg is long and leads inward.</summary>
    public int SpawnEntering(float x, float z, Vector2 heading, float walkS)
    {
        int i = Spawn(x, z);
        if (i < 0) return -1;
        WdX[i] = heading.X; WdZ[i] = heading.Y; WanderT[i] = walkS;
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

    public bool IsCrawler(int i) => IsAlive(i) && Crawler[i];
    /// <summary>Whether anybody can see zombie i.</summary>
    public bool Seen(int i, Vision vision) => vision.IsVisible(X[i], Z[i], Crawler[i]);

    /// <summary>Apply damage; returns true if the zombie died for good. The first time it would die it falls and becomes a
    /// crawler instead (what is left over of the blow is lost).</summary>
    public bool Damage(int i, float dmg)
    {
        if (Mode[i] == 0) return false;
        Hp[i] -= dmg;
        if (Hp[i] > 0f) return false;
        if (!Crawler[i]) { Fall(i); return false; }
        Die(i);
        return true;
    }

    /// <summary>Fire kills outright, standing or crawling: no crawler is left of a burned zombie. True if there was one to burn.</summary>
    public bool Burn(int i)
    {
        if (Mode[i] == 0) return false;
        Die(i);
        return true;
    }

    void Die(int i)
    {
        Mode[i] = 0; Alive--; _free.Push(i);
        Relief.AddPile(X[i], Z[i]);
    }

    void Fall(int i)
    {
        Crawler[i] = true;
        Hp[i] = Stats.HitPoints * Stats.CrawlerHitsMul;
        Spd[i] *= Stats.CrawlerSpeedMul;
        float a = Rng.Randf() * Mathf.Tau;      // it goes down any old way, and turns as it crawls off
        CDx[i] = Mathf.Cos(a); CDz[i] = Mathf.Sin(a);
    }

    // ------------------------------------------------------------------ simulation

    public void Step(float dt0, double now)
    {
        _now = now; _tick++;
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

        var vis = Battle.I?.Vision;
        int nb = (_high + SBlock - 1) / SBlock;
        while (_blocks.Count < nb) _blocks.Add(new Block());
        int high = _high;
        // Zombies think in parallel, a block of slots each. A block writes only its own zombies' state and reads the rest; what
        // would change soldiers (bites) or needs Godot nodes (garrisoned walls) is noted down and done afterwards, in block order.
        // Each block has its own random numbers, seeded by tick and block, so a run doesn't depend on which core took what.
        FrameJobs.For(nb, b =>
        {
            var blk = _blocks[b];
            blk.Rng = new Rand(unchecked((uint)_tick * 2654435761u ^ (uint)(b + 1) * 374761393u));
            blk.Bites.Clear(); blk.AtWalls.Clear(); blk.Moving = 0; blk.Fighting = 0;
            for (int i = b * SBlock, end = System.Math.Min(high, i + SBlock); i < end; i++) StepOne(i, dt0, now, vis, blk, false);
        });
        int mv = 0, ft = 0;
        for (int b = 0; b < nb; b++)
        {
            var blk = _blocks[b];
            foreach (int s in blk.Bites)
                if (_soldiers.Alive[s] && Rng.Randf() < Stats.MeleeHitChance) _soldiers.Wound(s, Rng, this);
            foreach (int i in blk.AtWalls) StepOne(i, dt0, now, vis, blk, true);
            mv += blk.Moving; ft += blk.Fighting;
        }
        Moving = mv; Fighting = ft;
        if (Stats.BodyM > 0f) Crowd(dt0);
    }

    // ---- crowding: after everyone has moved, those too close push apart. Positions are first copied out, bucket by bucket, into
    // packed arrays; each zombie then reads only the copy and writes only itself, so it can run on all cores. A third of the
    // zombies are looked at each tick, against a copy at most two ticks old: overlaps close slowly enough for that.
    const int Buckets = 1 << 18, PerBucket = 16, CrowdEvery = 3;
    readonly int[] _bStart = new int[Buckets + 1];
    int[] _bKey, _bId; float[] _bX, _bZ;

    static int Bucket(int cx, int cz) => (int)(unchecked((uint)cx * 73856093u ^ (uint)cz * 19349663u) & (Buckets - 1));

    void Crowd(float dt0)
    {
        _bKey ??= new int[Capacity]; _bId ??= new int[Capacity]; _bX ??= new float[Capacity]; _bZ ??= new float[Capacity];
        float d = Stats.BodyM, inv = 1f / d;
        if ((_tick - 1) % CrowdEvery == 0) CopyPositions(inv);
        PushApart(d, inv, dt0);
    }

    void CopyPositions(float inv)
    {
        System.Array.Clear(_bStart);
        for (int i = 0; i < _high; i++)
        {
            if (Mode[i] == 0) continue;
            int k = Bucket((int)((X[i] + _half) * inv), (int)((Z[i] + _half) * inv));
            _bKey[i] = k; _bStart[k]++;
        }
        for (int k = 0, sum = 0; k <= Buckets; k++) { sum += _bStart[k]; _bStart[k] = sum; }     // each entry: where its bucket ends
        for (int i = 0; i < _high; i++)
        {
            if (Mode[i] == 0) continue;
            int at = --_bStart[_bKey[i]];                                                          // ...and now where it starts
            _bId[at] = i; _bX[at] = X[i]; _bZ[at] = Z[i];
        }
    }

    void PushApart(float d, float inv, float dt0)
    {
        int high = _high, tick = _tick;
        float maxPush = 3f * dt0 * CrowdEvery;
        FrameJobs.For((high + SBlock - 1) / SBlock, b =>
        {
            for (int i = b * SBlock, end = System.Math.Min(high, i + SBlock); i < end; i++)
            {
                // idle zombies are only looked at on the tick they move (see StepOne), dormant ones never
                if (Mode[i] == 0 || Wake[i] > 0f || (Mode[i] == 1 ? ((i + tick) & 7) != 0 : (i + tick) % CrowdEvery != 0)) continue;
                float x = X[i], z = Z[i], px = 0f, pz = 0f;
                int cx = (int)((x + _half) * inv), cz = (int)((z + _half) * inv);
                for (int gz = cz - 1; gz <= cz + 1; gz++)
                    for (int gx = cx - 1; gx <= cx + 1; gx++)
                    {
                        int k = Bucket(gx, gz);
                        for (int n = _bStart[k], stop = System.Math.Min(_bStart[k + 1], n + PerBucket); n < stop; n++)
                        {
                            float ax = x - _bX[n], az = z - _bZ[n], q = ax * ax + az * az;
                            if (q >= d * d || _bId[n] == i) continue;
                            if (q < 1e-6f) { ax = Mathf.Cos(i * 2.4f) * 0.01f; az = Mathf.Sin(i * 2.4f) * 0.01f; q = 1e-4f; }     // on the same spot
                            float dist = Mathf.Sqrt(q), w = (d - dist) * 0.5f / dist;
                            px += ax * w; pz += az * w;
                        }
                    }
                float len = Mathf.Sqrt(px * px + pz * pz);
                if (len < 0.002f) continue;
                if (len > maxPush) { px *= maxPush / len; pz *= maxPush / len; }
                NavGrid.Move(ref x, ref z, px, pz);
                X[i] = x; Z[i] = z;
            }
        });
    }

    const int SBlock = 1024;
    class Block { public Rand Rng; public readonly List<int> Bites = new(), AtWalls = new(); public int Moving, Fighting; }
    readonly List<Block> _blocks = new();

    /// <summary>A small random number generator a block can own (Godot's is not safe to share between threads).</summary>
    struct Rand
    {
        uint _s;
        public Rand(uint seed) { _s = seed * 2246822519u | 1u; }
        public float Randf() { _s ^= _s << 13; _s ^= _s >> 17; _s ^= _s << 5; return (_s >> 8) * (1f / 16777216f); }
        public float RandfRange(float a, float b) => a + (b - a) * Randf();
    }

    /// <summary>One zombie's step. walls: true on the serial second pass for zombies at a garrisoned building.</summary>
    void StepOne(int i, float dt0, double now, Vision vis, Block blk, bool walls)
    {
        if (Mode[i] == 0) return;
        float meleeR = Stats.MeleeRangeM, arrive2 = Stats.ArrivalRadiusM * Stats.ArrivalRadiusM;
        float sightR = Stats.SightRangeM * DayNight.ZombieSightScale, loseR2 = sightR * Stats.LoseSightFactor * sightR * Stats.LoseSightFactor;
        float dt = dt0;
        // idle/wandering zombies are updated one step in eight, with eight times the time step (there are tens of thousands of them)
        if (Mode[i] == 1 && Wake[i] <= 0f) { if (((i + _tick) & 7) != 0) return; dt = dt0 * 8f; }
        if (Wake[i] > 0f)
        {
            if (Wake[i] > now)
            {
                // dormant: waits for its pack's release time; the first time it hears something that wait shrinks (packs still stagger)
                if (!Heard[i] && _sound.BestAt(X[i], Z[i], out _) != null) { Heard[i] = true; Wake[i] = (float)now + (Wake[i] - (float)now) * Stats.SoundPullFactor; }
                if (Wake[i] > now) return;
            }
            Wake[i] = 0f; HasLast[i] = true;
        }
        float x = X[i], z = Z[i];
        PX[i] = x; PZ[i] = z;
        // melee
        int s = _soldiers.Nearest(x, z, meleeR);
        if (s >= 0)
        {
            Mode[i] = 3; blk.Fighting++;
            Turn(i, _soldiers.X[s] - x, _soldiers.Z[s] - z);
            Atk[i] -= dt;
            if (Atk[i] <= 0f) { Atk[i] = Stats.AttackIntervalS; blk.Bites.Add(s); }
            return;
        }
        // at the walls of a garrisoned building: attack the defenders through the doors and windows
        if (GarrisonMap.Any && GarrisonMap.Touches(x, z))
        {
            if (!walls) { blk.AtWalls.Add(i); return; }
            var gb = GarrisonMap.At(x, z);
            if (gb != null && gb.AnyInside)
            {
                Mode[i] = 3; blk.Fighting++;
                Atk[i] -= dt;
                if (Atk[i] <= 0f)
                {
                    Atk[i] = Stats.AttackIntervalS;
                    int v = GarrisonMap.Victim(gb, x, z);
                    if (v >= 0 && Rng.Randf() < Stats.MeleeHitChance) _soldiers.Wound(v, Rng, this);     // serial pass only
                }
                return;
            }
        }
        // SIGHT-BASED PURSUIT (higher priority than sound): chase a soldier we can see close by
        {
            int tg = Tgt[i];
            if (tg >= 0 && (!_soldiers.Alive[tg] || Dist2(x, z, _soldiers.X[tg], _soldiers.Z[tg]) > loseR2)) { tg = -1; Tgt[i] = -1; }
            SeekT[i] -= dt;
            if (tg < 0 && SeekT[i] <= 0f)
            {
                SeekT[i] = 0.4f + blk.Rng.Randf() * 0.2f;
                int c = _soldiers.NearestWide(x, z, sightR);
                if (c >= 0 && (vis == null || !vis.Obstructed(x, z, _soldiers.X[c], _soldiers.Z[c]))) { tg = c; Tgt[i] = c; }
            }
            if (tg >= 0)
            {
                float px = _soldiers.X[tg] - x, pz = _soldiers.Z[tg] - z;
                float pd = Mathf.Sqrt(px * px + pz * pz);
                if (pd > 0.05f)
                {
                    float ux = px / pd, uz = pz / pd, len = Spd[i] * dt;
                    if (pd > 4f) Lurch(i, ref ux, ref uz, ref len, 0.5f);
                    Advance(i, ux, uz, Mathf.Min(len, pd), dt, ref blk.Rng);
                }
                Mode[i] = 2; blk.Moving++;
                return;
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
        else { Mode[i] = 1; Wander(i, dt, ref blk.Rng); return; }
        float far = Mathf.Sqrt(Dist2(x, z, Gx[i], Gz[i]));
        // the river between: make for a ford or bridge
        bool viaRiver = false;
        if (River.Active) { var g = new Vector2(tx, tz); if (River.Via(new Vector2(x, z), ref g)) { tx = g.X; tz = g.Y; viaRiver = true; } }
        float dx = tx - x, dz = tz - z;
        float d2 = dx * dx + dz * dz;
        if (d2 < arrive2) { Mode[i] = 1; if (src == null) { HasLast[i] = false; Wander(i, dt, ref blk.Rng); } return; }
        float dd = Mathf.Sqrt(d2);
        float wx = dx / dd, wz = dz / dd, step = Spd[i] * dt;
        if (far > 60f && Stats.SurgePeriodS > 0f)
        {
            double cycles = now / Stats.SurgePeriodS;
            step *= 1f + Stats.SurgeStrength * Mathf.Sin((float)(cycles - System.Math.Floor(cycles)) * Mathf.Tau + Surge[i]);
        }
        if (far > 30f && !viaRiver)
        {
            float lane = i * 0.5698403f; lane -= (int)lane;
            float a = Mathf.DegToRad(Stats.FrontAngleDeg) * (lane * 2f - 1f) * Mathf.Min(1f, (far - 30f) / 200f);
            float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
            (wx, wz) = (wx * ca - wz * sa, wx * sa + wz * ca);
        }
        if (dd > 4f) Lurch(i, ref wx, ref wz, ref step, viaRiver ? 0.3f : 1f);
        // stuck behind a house on the way to a crossing, the way round to look for is the way to the crossing (to the nearest
        // 40 m, so that those making for the same one share it)
        float gx = Gx[i], gz = Gz[i];
        if (viaRiver) { Gx[i] = Mathf.Round(tx / 40f) * 40f; Gz[i] = Mathf.Round(tz / 40f) * 40f; }
        Advance(i, wx, wz, Mathf.Min(step, dd), dt, ref blk.Rng, true);
        Gx[i] = gx; Gz[i] = gz;
        Mode[i] = 2; blk.Moving++;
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

    void Turn(int i, float dx, float dz)
    {
        float l = dx * dx + dz * dz;
        if (!Crawler[i] || l < 1e-8f) return;
        l = 1f / Mathf.Sqrt(l); CDx[i] = dx * l; CDz[i] = dz * l;
    }

    /// <summary>Walk toward a goal with wall sliding. If blocked, sidestep along the wall for a while (random side) to get out of pockets between buildings.</summary>
    void Advance(int i, float dirx, float dirz, float stepLen, float dt, ref Rand rng, bool useField = false)
    {
        float x = X[i], z = Z[i], ox = x, oz = z;
        Steer(i, dirx, dirz, dt, ref rng);
        Turn(i, dirx, dirz);
        stepLen *= GF[i] * River.Pace(x, z) * Wire.Pace(x, z);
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
        float sc = SCos[i], ss = SSin[i];
        NavGrid.Move(ref x, ref z, (dirx * sc - dirz * ss) * stepLen, (dirx * ss + dirz * sc) * stepLen);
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
                float sgn = rng.Randf() < 0.5f ? -1f : 1f;
                DetX[i] = -dirz * sgn; DetZ[i] = dirx * sgn; DetourT[i] = 3f;
            }
        }
        else StuckT[i] = 0f;
        X[i] = x; Z[i] = z;
    }

    /// <summary>Idle behaviour: walk a random leg (leaning toward the safe edge), then maybe stand about, and repeat.</summary>
    void Wander(int i, float dt, ref Rand rng)
    {
        WanderT[i] -= dt;
        if (WanderT[i] <= 0f)
        {
            if (rng.Randf() < Stats.WanderPauseChance)
            {
                WdX[i] = 0f; WdZ[i] = 0f; WanderT[i] = rng.RandfRange(Stats.WanderPauseMinS, Stats.WanderPauseMaxS);
            }
            else
            {
                // draw a few candidate headings (leaning toward the safe edge) and take the one over the gentlest ground
                var T = Terrain.Instance;
                float h0 = T != null ? T.HeightAt(X[i], Z[i]) : 0f, bestF = -1f, bx = 1f, bz = 0f;
                for (int k = 0; k < 4; k++)
                {
                    float a = rng.Randf() * Mathf.Tau;
                    float ux = Mathf.Cos(a) + Stats.SafeDirection.X * Stats.WanderBias, uz = Mathf.Sin(a) + Stats.SafeDirection.Y * Stats.WanderBias;
                    float l = Mathf.Sqrt(ux * ux + uz * uz);
                    if (l < 1e-3f) { ux = 1f; uz = 0f; l = 1f; }
                    ux /= l; uz /= l;
                    float f = 1f;
                    if (T != null)
                    {
                        const float P = 25f;
                        f = GradeFactor((T.HeightAt(X[i] + ux * P, Z[i] + uz * P) - h0) / P);
                        if (NavGrid.Blocked(X[i] + ux * P, Z[i] + uz * P)) f *= 0.25f;
                    }
                    if (f > bestF) { bestF = f; bx = ux; bz = uz; }
                }
                WdX[i] = bx; WdZ[i] = bz;
                WanderT[i] = rng.RandfRange(Stats.WanderLegMinS, Stats.WanderLegMaxS);
            }
        }
        if (WdX[i] == 0f && WdZ[i] == 0f) return;
        float lim = _half - 25f;      // turn back at the map edge
        if ((X[i] < -lim && WdX[i] < 0f) || (X[i] > lim && WdX[i] > 0f)) WdX[i] = -WdX[i];
        if ((Z[i] < -lim && WdZ[i] < 0f) || (Z[i] > lim && WdZ[i] > 0f)) WdZ[i] = -WdZ[i];
        float hx = WdX[i], hz = WdZ[i], len = Stats.WanderSpeedMps * (Spd[i] / Stats.SpeedMps) * dt;
        Lurch(i, ref hx, ref hz, ref len, 0.5f);
        Advance(i, hx, hz, len, dt, ref rng);
    }

    static readonly float[] SteerAng = { 0f, 0.5236f, -0.5236f, 1.0472f, -1.0472f };

    /// <summary>Speed multiplier for walking over ground of the given grade (rise/run). Uphill is penalised, steep slopes crawl, downhill is a little quicker.</summary>
    float GradeFactor(float g)
    {
        if (g >= 0f) return Mathf.Clamp(1f - Stats.UphillPenalty * g, Stats.MinGradeSpeed, 1f);
        return Mathf.Min(1f + Stats.DownhillBonus * -g, 1.25f);
    }

    /// <summary>
    /// Grade-aware steering (every ~0.5 s per zombie): probe the ground a few metres ahead along the goal heading and
    /// 30/60 degrees either side, and pick the heading that makes the best progress once slope and obstacles slow it.
    /// Caches the heading deflection and the speed factor for that heading. Trenches, craters and corpse mounds all count as slope.
    /// </summary>
    void Steer(int i, float dx, float dz, float dt, ref Rand rng)
    {
        SteerT[i] -= dt;
        if (SteerT[i] > 0f) return;
        SteerT[i] = 0.35f + rng.Randf() * 0.3f;
        var T = Terrain.Instance;
        if (T == null || Stats.UphillPenalty <= 0f) { SCos[i] = 1f; SSin[i] = 0f; GF[i] = 1f; return; }
        float x = X[i], z = Z[i], L = Stats.SteerProbeM, h0 = T.HeightAt(x, z);
        float bestScore = -1f, bc = 1f, bs = 0f, bf = 1f;
        for (int k = 0; k < SteerAng.Length; k++)
        {
            float ca = Mathf.Cos(SteerAng[k]), sa = Mathf.Sin(SteerAng[k]);
            float rx = dx * ca - dz * sa, rz = dx * sa + dz * ca;
            float px = x + rx * L, pz = z + rz * L;
            float f = GradeFactor((T.HeightAt(px, pz) - h0) / L);
            if (NavGrid.Blocked(px, pz)) f *= 0.25f;
            float score = f * ca * (k == 0 ? 1.08f : 1f);       // mild preference for straight on, so they don't weave on flat ground
            if (score > bestScore) { bestScore = score; bc = ca; bs = sa; bf = f; }
        }
        SCos[i] = bc; SSin[i] = bs; GF[i] = bf;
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

    const int RBlock = 2048;
    const float CrawlerFarWidth = 1.3f, CrawlerFarHeight = 0.6f;
    float[][] _nearS = System.Array.Empty<float[]>(), _farS = System.Array.Empty<float[]>();
    int[] _nearN = System.Array.Empty<int>(), _farN = System.Array.Empty<int>(), _visN = System.Array.Empty<int>();

    /// <summary>Fills the two MultiMesh layers. The per-zombie work (fog test, ground height, LOD, colour) runs in parallel over blocks of slots; the blocks are then appended in order.</summary>
    public void Render(Vector3 cam, Vision vision)
    {
        if (_near == null) return;
        var T = Terrain.Instance;
        _near.Begin(); _far.Begin();
        float nFull = NearLodM * NearLodM;
        if (_nearR2 <= 0f || _nearR2 > nFull) _nearR2 = nFull;
        float n2 = _nearR2;     // shrinks automatically when too many zombies are close, so the closest always get the detailed shape
        int nb = (_high + RBlock - 1) / RBlock;
        if (_nearS.Length < nb)
        {
            int old = _nearS.Length;
            System.Array.Resize(ref _nearS, nb); System.Array.Resize(ref _farS, nb);
            System.Array.Resize(ref _nearN, nb); System.Array.Resize(ref _farN, nb); System.Array.Resize(ref _visN, nb);
            for (int b = old; b < nb; b++) { _nearS[b] = new float[RBlock * MmLayer.FloatsPerInstance]; _farS[b] = new float[RBlock * MmLayer.FloatsPerInstance]; }
        }
        int high = _high, tick = _tick;
        FrameJobs.For(nb, b =>
        {
            int i0 = b * RBlock, i1 = System.Math.Min(high, i0 + RBlock);
            var ns = _nearS[b]; var fs = _farS[b];
            int nn = 0, nf = 0, nv = 0;
            for (int i = i0; i < i1; i++)
            {
                byte m = Mode[i];
                if (m == 0) continue;
                float x = X[i], z = Z[i];
                if (vision != null && !vision.IsVisible(x, z, Crawler[i])) continue;     // in fog of war: not drawn
                nv++;
                if (m == 1)
                {
                    // idle zombies step one tick in eight (see StepOne): show each step spread over the eight
                    float f = (((i + tick) & 7) + 1) * 0.125f;
                    x = PX[i] + (x - PX[i]) * f; z = PZ[i] + (z - PZ[i]) * f;
                }
                float y = T.HeightAt(x, z);
                float dx = x - cam.X, dz = z - cam.Z, dy = y - cam.Y;
                float d2 = dx * dx + dy * dy + dz * dz;
                var c = m == 1 ? Idle : (m == 2 ? Moves : Atks);
                bool low = Crawler[i];
                if (d2 < n2)
                {
                    if (low)
                    {
                        float g = Mathf.Max(1f, Mathf.Sqrt(d2) / 90f);       // a thin shape lying down is lost sooner: it swells as the camera draws off
                        MmLayer.PutLying(ns, nn++, x, y + 0.25f * g, z, CDx[i], CDz[i], 0.9f * g, 0.8f * g, c.Darkened(0.3f));
                    }
                    else MmLayer.Put(ns, nn++, x, y + 0.85f, z, 1f, 1f, 1f, c);
                }
                else
                {
                    // far off a crawler is the same spike, lower but broader and no darker, so it shows from as high as the rest
                    float s = Mathf.Clamp(Mathf.Sqrt(d2) / 130f, 1f, 14f), w = low ? s * CrawlerFarWidth : s, h = low ? s * CrawlerFarHeight : s;
                    MmLayer.Put(fs, nf++, x, y + 0.85f * h, z, w, h, w, c);
                }
            }
            _nearN[b] = nn; _farN[b] = nf; _visN[b] = nv;
        });
        int vis = 0;
        for (int b = 0; b < nb; b++)
        {
            vis += _visN[b];
            int took = _near.AddBlock(_nearS[b], _nearN[b]);
            // the detailed layer is full: the rest of this block's close zombies are drawn as the cheap shape instead
            for (int k = took; k < _nearN[b]; k++)
            {
                int o = k * MmLayer.FloatsPerInstance; var f = _nearS[b];
                var c = new Color(f[o + 12], f[o + 13], f[o + 14], f[o + 15]);
                if (f[o + 5] == 0f) _far.Add(f[o + 3], f[o + 7], f[o + 11], CrawlerFarWidth, CrawlerFarHeight, CrawlerFarWidth, 0f, c);     // lying down
                else _far.AddRaw(f[o + 3], f[o + 7], f[o + 11], c);
            }
            _far.AddBlock(_farS[b], _farN[b]);
        }
        VisibleCount = vis;
        // adapt the detailed-LOD radius: if the capsule layer filled up, pull the radius in; if it has room, ease it back out
        if (_near.N >= _near.Cap * 0.97f) _nearR2 *= 0.75f;
        else if (_near.N < _near.Cap * 0.6f && _nearR2 < nFull) _nearR2 = Mathf.Min(nFull, _nearR2 * 1.08f);
        _near.Commit(); _far.Commit();
    }
}
