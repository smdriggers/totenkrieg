using Godot;

/// <summary>--mode=load: the whole horde packed in front of the starting troops, everyone firing. A worst case for timing the sim.
/// --zombies=N tops the horde up to N first. Use with --limit=40 (and --perflog=file.csv for per-frame times).</summary>
public partial class Battle
{
    int _loadZombies;
    bool _loadSet;
    double _loadLog, _loadMs, _loadWorst;
    int _loadFrames;

    void AutoLoad()
    {
        if (!_loadSet)
        {
            _loadSet = true;
            Horde.LoadCrowd(_loadZombies, new Rect2(-4640f, -700f, 900f, 1400f));
            foreach (var u in Units)
            {
                if (u is ArtilleryGun) u.OrderFireAt(new Vector2(-4100f, u.Anchor.Y));
                else if (u is RifleSquad || u is MgTeam) u.OrderFireAtWill();
            }
            GD.Print($"[Load] {Horde.Alive} zombies in front of the troops");
            return;
        }
        _loadMs += LastStepMs; _loadWorst = Mathf.Max(_loadWorst, LastStepMs); _loadFrames++;
        if (SimTime < _loadLog) return;
        _loadLog = SimTime + 10;
        GD.Print($"[Load] t={SimTime:F0} zombies={Horde.Alive} moving={Horde.Moving} fighting={Horde.Fighting} soldiers={Soldiers.AliveCount} step avg={_loadMs / _loadFrames:F2} ms worst={_loadWorst:F2} ms fps={Engine.GetFramesPerSecond():F0}");
        _loadMs = 0; _loadWorst = 0; _loadFrames = 0;
    }
}

public partial class Horde
{
    /// <summary>--mode=load: top the horde up to <paramref name="total"/> and scatter all of it over <paramref name="area"/>.</summary>
    public void LoadCrowd(int total, Rect2 area)
    {
        while (Alive < total && Spawn(0f, 0f) >= 0) { }
        for (int i = 0; i < _high; i++)
        {
            if (Mode[i] == 0) continue;
            X[i] = area.Position.X + Rng.Randf() * area.Size.X; Z[i] = area.Position.Y + Rng.Randf() * area.Size.Y;
            PX[i] = X[i]; PZ[i] = Z[i];
        }
    }
}
