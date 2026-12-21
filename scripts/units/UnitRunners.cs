using System.Collections.Generic;
using System.Linq;
using Godot;

/// <summary>
/// Runners: a unit that has fired its last round sends some of its men to the nearest forward hub with supplies on it. Each runs there by
/// himself, takes what he can carry and runs back to wherever the unit is by then. They stay on the unit's roll and can be attacked on
/// the way; a man who falls loses his load. Numbers: SupplySettings (how many, how fast) and UnitStats.RunnerLoad.
/// </summary>
public partial class Unit
{
    class Runner
    {
        public int Id; public SupplyHub Hub; public bool Back; public float Load;       // Load in supplies
        public List<Vector2> Route; public int Leg; public Vector2 Goal; public double Look;
        public readonly ZombieAvoider Avoid = new();
    }

    readonly List<Runner> _runners = new();
    double _nextRunners;
    const float RunnerHomeM = 8f, RunnerHubM = 5f;       // this close to the unit's other men / the middle of the pile he is there

    /// <summary>Men away fetching ammunition.</summary>
    public int RunnersOut => _runners.Count;
    /// <summary>How many of them are on the way back with something.</summary>
    public int RunnersLaden => _runners.Count(r => r.Load > 0f);
    public virtual bool IsRunner(int id)
    {
        foreach (var r in _runners) if (r.Id == id) return true;
        return false;
    }

    /// <summary>How many men go: a share of the unit up to a limit, at least one, but never everybody.</summary>
    public int RunnerParty()
    {
        var s = SupplyHub.Settings;
        return Mathf.Min(Mathf.Clamp(Mathf.FloorToInt(AliveSoldiers * s.RunnerShare + 0.001f), 1, Mathf.Max(1, s.RunnerMax)), AliveSoldiers - 1);
    }

    /// <summary>The nearest hub with supplies that this unit may use, or null.</summary>
    SupplyHub RunnerHub(Vector2 from)
    {
        SupplyHub best = null; float bd = float.MaxValue;
        foreach (var h in SupplyHub.All())
        {
            float d = (h.Pos - from).LengthSquared();
            if (h.Stock >= SupplyHub.Least && h.Serves(this) && d < bd) { bd = d; best = h; }
        }
        return best;
    }

    void TickRunners(float dt, double now)
    {
        if (_runners.Count == 0)
        {
            if (!OutOfAmmo || now < _nextRunners) return;
            _nextRunners = now + 1.0;
            SendRunners(now);
            return;
        }
        var pool = Battle.I.Soldiers;
        for (int i = _runners.Count - 1; i >= 0; i--)
        {
            var r = _runners[i];
            if (!pool.Alive[r.Id]) { _runners.RemoveAt(i); continue; }
            var p = new Vector2(pool.X[r.Id], pool.Z[r.Id]);
            if (!r.Back)
            {
                // his hub was removed, ran out or is no longer for this unit: the next nearest, or home with nothing
                if (!IsInstanceValid(r.Hub) || r.Hub.IsQueuedForDeletion() || r.Hub.Stock < SupplyHub.Least || !r.Hub.Serves(this)) { r.Hub = RunnerHub(p); r.Route = null; }
                if (r.Hub == null) TurnBack(r);
                else if ((r.Hub.Pos - p).Length() <= RunnerHubM)
                {
                    // no more than the unit has room for, counting what the others already carry
                    float room = (MaxAmmo - Ammo) / Mathf.Max(0.001f, _stats.RoundsPerSupply) - _runners.Sum(o => o.Load);
                    if (room > 0f) r.Load = r.Hub.Take(Mathf.Min(_stats.RunnerLoad, room));
                    TurnBack(r);
                }
                else if (r.Route == null) { r.Goal = r.Hub.Pos; r.Route = NavPath.FindFastest(p, r.Goal, _stats.RoadSpeed); r.Leg = 0; }
            }
            else
            {
                var home = HomeFor(p);
                if ((home - p).Length() <= (InBuilding ? 2f : RunnerHomeM))
                {
                    // the rest of the way he walks like everybody else
                    Ammo = Mathf.Min(MaxAmmo, Ammo + r.Load * _stats.RoundsPerSupply);
                    _runners.RemoveAt(i);
                    continue;
                }
                if (r.Route == null || (now >= r.Look && (home - r.Goal).LengthSquared() > 25f)) { r.Goal = home; r.Route = NavPath.FindFastest(p, home, _stats.RoadSpeed); r.Leg = 0; r.Look = now + 1.0; }
            }
            if (r.Route != null)
            {
                // round any zombies near his way; home he goes even if they are at his unit's throat
                float step = SupplyHub.Settings.RunnerSpeedMps * (RoadNet.On(p) ? _stats.RoadSpeed : 1f) * River.Pace(p.X, p.Y) * Topography.Pace(p, r.Route[r.Leg] - p, false) * dt;
                var did = r.Avoid.Steer(ref p, r.Route, r.Leg, step, 150f, r.Back, now, out _);
                if (did == ZombieAvoider.Result.Replan) r.Route = null;       // planned anew next step
                else if (did == ZombieAvoider.Result.Route) Run(r, ref p, step);
            }
            pool.X[r.Id] = p.X; pool.Z[r.Id] = p.Y;
        }
    }

    static void TurnBack(Runner r) { r.Back = true; r.Route = null; r.Look = 0; r.Avoid.Reset(); }

    static void Run(Runner r, ref Vector2 p, float step)
    {
        while (r.Leg < r.Route.Count)
        {
            var d = r.Route[r.Leg] - p; float l = d.Length();
            if (l > step) { p += d / l * step; return; }
            p = r.Route[r.Leg++]; step -= l;
        }
        r.Route = null;     // as near as the route goes; look for another from here
    }

    /// <summary>Where a runner at p goes back to: the nearest man who stayed, or the door of the building the unit holds.</summary>
    Vector2 HomeFor(Vector2 p) => InBuilding && GarrisonBuilding != null ? GarrisonBuilding.DoorToward(p) : NearestSoldier(p);

    void SendRunners(double now)
    {
        int n = RunnerParty();
        var hub = n > 0 ? RunnerHub(Anchor) : null;
        if (hub == null) return;
        var pool = Battle.I.Soldiers;
        // unhurt men first, then those nearest the hub
        int Hurt(int id) => pool.Infected[id] ? 2 : pool.Hits[id] > 0 ? 1 : 0;
        foreach (var id in Ids.Where(i => pool.Alive[i]).OrderBy(Hurt).ThenBy(i => (new Vector2(pool.X[i], pool.Z[i]) - hub.Pos).LengthSquared()).Take(n).ToList())
            _runners.Add(new Runner { Id = id, Hub = hub });
        Battle.I.Notify($"{UnitName} is out of ammunition: {n} runner{(n == 1 ? "" : "s")} sent to {hub.HubName}");
    }

    /// <summary>Runners among the men who now belong to unit d (split, rejoin) go on as d's runners.</summary>
    void HandOverRunners(Unit d)
    {
        var ids = d.Ids.ToHashSet();
        d._runners.AddRange(_runners.Where(r => ids.Contains(r.Id)));
        _runners.RemoveAll(r => ids.Contains(r.Id));
    }
}
