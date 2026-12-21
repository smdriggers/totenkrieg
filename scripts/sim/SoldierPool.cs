using System.Collections.Generic;
using Godot;

/// <summary>Every individual soldier on the map (positions, wounds, infection) in flat arrays, plus a spatial grid for zombie melee.</summary>
public class SoldierPool
{
    public int Count;
    public float[] X, Z;
    public byte[] Hits;
    public bool[] Alive, Infected;
    public float[] TurnT;
    public int[] UnitIdx;
    public List<Unit> Units = new();

    public int AliveCount, InfectedAlive, TurnedTotal, DownedTotal, Withdrawn;

    // fine grid for melee, coarse flag grid to skip far-away zombies cheaply
    const float G = 8f, GC = 25f;
    int _gn, _gcn; float _half;
    int[] _head, _next;
    byte[] _flag;
    readonly List<int> _usedCells = new(), _usedFlags = new();

    public SoldierPool(int capacity, float mapSize)
    {
        X = new float[capacity]; Z = new float[capacity]; Hits = new byte[capacity];
        Alive = new bool[capacity]; Infected = new bool[capacity]; TurnT = new float[capacity]; UnitIdx = new int[capacity];
        _half = mapSize * 0.5f;
        _gn = Mathf.CeilToInt(mapSize / G); _gcn = Mathf.CeilToInt(mapSize / GC);
        _head = new int[_gn * _gn]; System.Array.Fill(_head, -1);
        _next = new int[capacity];
        _flag = new byte[_gcn * _gcn];
    }

    public int Add(Unit u, float x, float z)
    {
        int i = Count++;
        X[i] = x; Z[i] = z; Alive[i] = true; UnitIdx[i] = IndexOf(u);
        AliveCount++;
        return i;
    }

    int IndexOf(Unit u)
    {
        int ui = Units.IndexOf(u);
        if (ui < 0) { Units.Add(u); ui = Units.Count - 1; }
        return ui;
    }

    /// <summary>Soldier i now belongs to unit u (company split). Position, wounds and infection go with him.</summary>
    public void Transfer(int i, Unit u) { UnitIdx[i] = IndexOf(u); }

    public void Step(float dt, Horde horde)
    {
        for (int i = 0; i < Count; i++)
        {
            if (!Alive[i] || !Infected[i]) continue;
            TurnT[i] -= dt;
            if (TurnT[i] <= 0f)
            {
                Remove(i);
                horde.Spawn(X[i], Z[i]);
                TurnedTotal++;
            }
        }
        RebuildGrid();
    }

    /// <summary>He leaves the battle alive.</summary>
    public void Withdraw(int i) { Remove(i, false); Withdrawn++; }    // fallen or not, he is off the count

    void Remove(int i, bool corpse = true)
    {
        if (!Alive[i]) return;
        Alive[i] = false; AliveCount--;
        if (Infected[i]) InfectedAlive--;
        if (corpse) Relief.AddPile(X[i], Z[i]);
    }

    void RebuildGrid()
    {
        foreach (var c in _usedCells) _head[c] = -1;
        _usedCells.Clear();
        foreach (var c in _usedFlags) _flag[c] = 0;
        _usedFlags.Clear();
        for (int i = 0; i < Count; i++)
        {
            if (!Alive[i]) continue;
            int gx = (int)((X[i] + _half) / G), gz = (int)((Z[i] + _half) / G);
            if (gx < 0 || gz < 0 || gx >= _gn || gz >= _gn) continue;
            int c = gz * _gn + gx;
            if (_head[c] < 0) _usedCells.Add(c);
            _next[i] = _head[c]; _head[c] = i;
            int fx = (int)((X[i] + _half) / GC), fz = (int)((Z[i] + _half) / GC);
            for (int dz = -2; dz <= 2; dz++)
                for (int dx = -2; dx <= 2; dx++)
                {
                    int cx = fx + dx, cz = fz + dz;
                    if (cx < 0 || cz < 0 || cx >= _gcn || cz >= _gcn) continue;
                    int fc = cz * _gcn + cx;
                    if (_flag[fc] == 0) { _flag[fc] = 1; _usedFlags.Add(fc); }
                }
        }
    }

    /// <summary>Nearest living soldier within r of (x,z), or -1.</summary>
    public int Nearest(float x, float z, float r)
    {
        int fx = (int)((x + _half) / GC), fz = (int)((z + _half) / GC);
        if (fx < 0 || fz < 0 || fx >= _gcn || fz >= _gcn || _flag[fz * _gcn + fx] == 0) return -1;
        int gx = (int)((x + _half) / G), gz = (int)((z + _half) / G);
        int best = -1; float bd = r * r;
        for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int cx = gx + dx, cz = gz + dz;
                if (cx < 0 || cz < 0 || cx >= _gn || cz >= _gn) continue;
                for (int i = _head[cz * _gn + cx]; i >= 0; i = _next[i])
                {
                    float ddx = X[i] - x, ddz = Z[i] - z;
                    float d = ddx * ddx + ddz * ddz;
                    if (d <= bd) { bd = d; best = i; }
                }
            }
        return best;
    }

    /// <summary>Nearest living soldier within r (up to ~50 m) of (x,z), or -1. Used for sight-based pursuit.</summary>
    public int NearestWide(float x, float z, float r)
    {
        int fx = (int)((x + _half) / GC), fz = (int)((z + _half) / GC);
        if (fx < 0 || fz < 0 || fx >= _gcn || fz >= _gcn || _flag[fz * _gcn + fx] == 0) return -1;
        int gx = (int)((x + _half) / G), gz = (int)((z + _half) / G);
        int k = Mathf.CeilToInt(r / G);
        int best = -1; float bd = r * r;
        for (int dz = -k; dz <= k; dz++)
            for (int dx = -k; dx <= k; dx++)
            {
                int cx = gx + dx, cz = gz + dz;
                if (cx < 0 || cz < 0 || cx >= _gn || cz >= _gn) continue;
                for (int i = _head[cz * _gn + cx]; i >= 0; i = _next[i])
                {
                    float ddx = X[i] - x, ddz = Z[i] - z;
                    float d = ddx * ddx + ddz * ddz;
                    if (d <= bd) { bd = d; best = i; }
                }
            }
        return best;
    }

    /// <summary>A zombie attack lands on soldier i. Returns true if it wounded.</summary>
    public bool Wound(int i, RandomNumberGenerator rng, Horde horde)
    {
        var u = Units[UnitIdx[i]];
        if (rng.Randf() < u.ProtectionFor(i)) return false;
        var s = u.Stats;
        if (s.ZombieDamageTaken < 1f && rng.Randf() >= s.ZombieDamageTaken) return false;
        Hits[i]++;
        if (Hits[i] == 1 && !Infected[i] && rng.Randf() < s.TurnChanceOnWound)
        {
            Infected[i] = true; TurnT[i] = s.TurnDelayS; InfectedAlive++;
        }
        if (Hits[i] >= s.WoundsToDown) Down(i, rng);
        return true;
    }

    /// <summary>A shell bursts beside soldier i: with this chance it puts him down, less often behind cover. True if it did.</summary>
    public bool Shell(int i, float chance, RandomNumberGenerator rng)
    {
        if (!Alive[i] || rng.Randf() >= chance || rng.Randf() < Units[UnitIdx[i]].ProtectionFor(i)) return false;
        Down(i, rng, Infected[i]);      // a shell infects nobody
        return true;
    }

    /// <summary>He goes down: dead outright, or lying there to be saved, infected or not (Casualties).
    /// Without infected given, it's zombies that got him and it's a toss-up.</summary>
    void Down(int i, RandomNumberGenerator rng, bool? infected = null)
    {
        bool outright = rng.Randf() < Casualties.OutrightShare;
        Remove(i, outright);
        DownedTotal++;
        if (!outright) Battle.I.Casualties.Add(i, new Vector2(X[i], Z[i]), infected ?? rng.Randf() < Casualties.InfectedShare);
    }

    /// <summary>A healed man, back on his unit's roll at p.</summary>
    public void Revive(int i, Vector2 p)
    {
        if (Alive[i]) return;
        Alive[i] = true; AliveCount++;
        Hits[i] = 0; Infected[i] = false; X[i] = p.X; Z[i] = p.Y;
        Units[UnitIdx[i]].ManBack();
    }

    public void KillAll() { for (int i = 0; i < Count; i++) Remove(i); }
}
