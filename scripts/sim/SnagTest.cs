using System.Collections.Generic;
using System.Linq;
using Godot;

/// <summary>
/// --mode=snag: units of every kind march past and through buildings from 8 directions, through the middle and grazing
/// the corners, and the test counts the ones that stop making progress. A unit fails a run if its anchor doesn't reach
/// the destination in time, or if any of its soldiers stalls: stays more than 4 m from his place in the formation for
/// 15 s without getting any closer. Soldiers not sent into a building must never stand inside one.
/// </summary>
public partial class Battle
{
    class SnagRun
    {
        public Unit U; public Building B; public Vector2 To; public string Kind;
        public double T0, Limit, ArriveT = -1;
        public Vector2[] WinP; public double[] WinT; public bool[] Stalled;
        public bool Done; public int Far, Alive0;
    }

    readonly List<SnagRun> _snagRuns = new();
    readonly List<(Unit u, string kind)> _snagUnits = new();
    List<Building> _snagBlds;
    int _snagWave = -1, _snagInside, _snagLost;
    readonly Dictionary<string, (int runs, int anchorFail, int stallRuns, int stalledMen, int men, int behindRuns, int behindMen)> _snagStats = new();
    readonly List<string> _snagFailLog = new();

    const float SnagStallM = 4f, SnagStallS = 10f, SnagPinM = 2f, SnagCatchUpS = 60f;
    static readonly float[] SnagOffsets = { 0f, 0.6f, -0.6f, 1.1f };   // sideways offset of the line of march, in half-diagonals of the building
    const int SnagAngles = 8;

    static string SnagKind(Unit u) => u is SupplyTruck ? "truck" : u is SupplyTeam ? "team" : u is MgTeam ? "mg" : u.AliveSoldiers <= 5 ? "few men" : u.AliveSoldiers < 100 ? "det" : "squad";

    void AutoSnag()
    {
        if (_snagWave < 0)
        {
            _snagWave = 0;
            Horde.SnagTestClear();      // pathing only: zombies would kill crews and stop runs for reasons that aren't pathing
            _snagBlds = GetTree().GetNodesInGroup("buildings").Cast<Building>().Where(b => !b.Destroyed).ToList();
            var squads = Units.FindAll(u => u is RifleSquad);
            // small groups and individuals: detachments from the last squad
            var src = squads[^1];
            var dets = new List<Unit>();
            foreach (int n in new[] { 1, 3, 5, 40 }) { var d = src.Split(n); if (d != null) dets.Add(d); }
            foreach (var u in squads.Take(squads.Count - 1)) _snagUnits.Add((u, "squad"));
            foreach (var d in dets) _snagUnits.Add((d, SnagKind(d)));
            foreach (var u in Units.FindAll(u => u is MgTeam)) _snagUnits.Add((u, "mg"));
            foreach (var u in Units.FindAll(u => u is SupplyCarrier)) _snagUnits.Add((u, SnagKind(u)));
            GD.Print($"[Snag] {_snagBlds.Count} buildings, {_snagUnits.Count} units: " + string.Join(", ", _snagUnits.Select(p => $"{p.u.UnitName}({p.kind},{p.u.AliveSoldiers})")));
            StartSnagWave();
            return;
        }

        bool allDone = true;
        foreach (var r in _snagRuns)
        {
            if (r.Done) continue;
            allDone = false;
            var u = r.U; var pool = Soldiers;
            if (r.ArriveT < 0 && u.Order == OrderKind.Idle && (u.Anchor - r.To).Length() < 3f) r.ArriveT = SimTime;
            int far = 0;
            for (int k = 0; k < u.Ids.Length; k++)
            {
                int id = u.Ids[k];
                if (!pool.Alive[id]) continue;
                var p = new Vector2(pool.X[id], pool.Z[id]);
                if (SimTime > r.T0 + 5 && BuildingIndex.At(p.X, p.Y) is { } inb && _snagInside++ < 20)
                    _snagFailLog.Add($"t={SimTime:F0} {u.UnitName}({r.Kind}) soldier {k} inside {inb.DisplayName} at ({p.X:F1},{p.Y:F1}), anchor {u.Anchor}, column {u.InColumn}, order {u.Order}");
                float d = (p - u.PlaceOf(k)).Length();
                if (d > SnagStallM) far++;
                // pinned: away from his place but not getting anywhere (under 2 m in 10 s)
                if (d <= SnagStallM || (p - r.WinP[k]).Length() >= SnagPinM) { r.WinP[k] = p; r.WinT[k] = SimTime; }
                else if (SimTime - r.WinT[k] > SnagStallS && !r.Stalled[k])
                {
                    r.Stalled[k] = true;
                    if (_snagFailLog.Count < 60) _snagFailLog.Add($"t={SimTime:F0} {u.UnitName}({r.Kind}) soldier {k} pinned at ({p.X:F1},{p.Y:F1}) {d:F1} m from his place, near {r.B.DisplayName}, order {u.Order}" + (_snagFailLog.Count < 4 ? " " + u.SoldierDebug(k) + SnagNear(p) : ""));
                }
            }
            bool settled = r.ArriveT >= 0 && far == 0;
            r.Far = far;
            if (settled || SimTime > r.T0 + r.Limit || (r.ArriveT >= 0 && SimTime > r.ArriveT + SnagCatchUpS)) FinishSnagRun(r);
        }
        if (allDone)
        {
            _snagWave++;
            if (_snagWave < SnagAngles * SnagOffsets.Length) StartSnagWave();
            else
            {
                foreach (var kv in _snagStats.OrderBy(k => k.Key))
                    GD.Print($"[Snag] {kv.Key,-8} runs={kv.Value.runs} anchorStuck={kv.Value.anchorFail} runsWithPinnedSoldiers={kv.Value.stallRuns} pinnedSoldiers={kv.Value.stalledMen}/{kv.Value.men} runsLeavingSoldiersBehind={kv.Value.behindRuns} leftBehind={kv.Value.behindMen}");
                foreach (var l in _snagFailLog) GD.Print("[Snag] " + l);
                int anchorFails = _snagStats.Values.Sum(v => v.anchorFail), stallRuns = _snagStats.Values.Sum(v => v.stallRuns), runs = _snagStats.Values.Sum(v => v.runs);
                GD.Print($"[Snag] {_snagLost} runs not counted (the unit took losses from zombies)");
                Check(anchorFails == 0, $"every unit reached its destination past the building ({anchorFails} of {runs} runs stuck)");
                int behindRuns = _snagStats.Values.Sum(v => v.behindRuns);
                Check(stallRuns == 0, $"no soldier got pinned against a building ({stallRuns} of {runs} runs had a soldier move under {SnagPinM} m in {SnagStallS} s while away from his place)");
                Check(behindRuns == 0, $"every soldier caught up with his unit within {SnagCatchUpS} s of it arriving ({behindRuns} of {runs} runs left soldiers behind)");
                Check(_snagInside == 0, $"no soldier who wasn't sent into a building stood inside one ({_snagInside} soldier-frames)");
                GD.Print($"[Check] snag done, failures={_tFails}");
                GetTree().Quit();
            }
        }
    }

    void StartSnagWave()
    {
        _snagRuns.Clear();
        int ai = _snagWave % SnagAngles; float off = SnagOffsets[_snagWave / SnagAngles];
        float ang = ai * Mathf.Tau / SnagAngles + 0.13f;     // not quite axis-aligned
        var dir = new Vector2(Mathf.Sin(ang), Mathf.Cos(ang)); var perp = new Vector2(dir.Y, -dir.X);
        var used = new HashSet<Building>();
        for (int i = 0; i < _snagUnits.Count; i++)
        {
            var (u, kind) = _snagUnits[i];
            if (!IsInstanceValid(u) || u.AliveSoldiers == 0) continue;
            // a different building for each unit and wave, spread over the map
            Building b = null;
            for (int t = 0; t < _snagBlds.Count && b == null; t++)
            {
                var c = _snagBlds[(i * 37 + _snagWave * 11 + t * 5) % _snagBlds.Count];
                if (!used.Contains(c) && !c.Destroyed) b = c;
            }
            if (b == null) continue;
            used.Add(b);
            var bp = new Vector2(b.GlobalPosition.X, b.GlobalPosition.Z);
            float R = 0.5f * Mathf.Sqrt(b.SizeM.X * b.SizeM.X + b.SizeM.Z * b.SizeM.Z);
            float L = R + 30f + u.FrontageM * 0.3f;
            Vector2 from = bp - dir * L + perp * off * R, to = bp + dir * L + perp * off * R;
            for (int t = 0; t < 12 && !SnagClear(from); t++) from -= dir * 8f;
            for (int t = 0; t < 12 && !SnagClear(to); t++) to += dir * 8f;
            if (!SnagClear(from) || !SnagClear(to)) continue;
            u.PlaceAt(from, Mathf.Atan2(dir.X, dir.Y));
            u.OrderMove(to);
            float speed = u.Stats.MoveSpeedMps;
            var r = new SnagRun { U = u, B = b, To = to, Kind = kind, T0 = SimTime, Alive0 = u.AliveSoldiers, Limit = (to - from).Length() / speed * 1.6f + 60f };
            int n = u.Ids.Length;
            r.WinP = u.Ids.Select(id => new Vector2(Soldiers.X[id], Soldiers.Z[id])).ToArray(); r.WinT = Enumerable.Repeat(SimTime, n).ToArray(); r.Stalled = new bool[n];
            _snagRuns.Add(r);
        }
        GD.Print($"[Snag] wave {_snagWave + 1}/{SnagAngles * SnagOffsets.Length}: heading {Mathf.RadToDeg(ang):F0} deg, offset {off} -> {_snagRuns.Count} runs");
    }

    string SnagNear(Vector2 p)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var b in _snagBlds)
        {
            var c = new Vector2(b.GlobalPosition.X, b.GlobalPosition.Z);
            if ((c - p).Length() < 60f) sb.Append($" [{b.DisplayName} c=({c.X:F1},{c.Y:F1}) size=({b.SizeM.X:F1}x{b.SizeM.Z:F1}) yaw={Mathf.RadToDeg(b.GlobalTransform.Basis.GetEuler().Y):F0}]");
        }
        return sb.ToString();
    }

    static bool SnagClear(Vector2 p) => !NavGrid.Blocked(p.X, p.Y) && BuildingIndex.At(p.X, p.Y) == null;

    void FinishSnagRun(SnagRun r)
    {
        r.Done = true;
        if (r.U.AliveSoldiers < r.Alive0)
        {
            // zombies got at it: losses, not pathing, may have stopped it, so the run doesn't count
            _snagLost++;
            GD.Print($"[Snag] t={SimTime:F0} {r.U.UnitName} lost {r.Alive0 - r.U.AliveSoldiers} men to zombies near {r.B.DisplayName}: run not counted");
            r.U.OrderMove(r.U.Anchor);
            return;
        }
        bool stuck = r.ArriveT < 0;
        int stalled = r.Stalled.Count(s => s);
        if (stuck && _snagFailLog.Count < 60) _snagFailLog.Add($"t={SimTime:F0} {r.U.UnitName}({r.Kind}) anchor stuck at {r.U.Anchor} ({(r.U.Anchor - r.To).Length():F0} m short) near {r.B.DisplayName}, to={r.To} " + SnagNear(r.U.Anchor));
        _snagStats.TryGetValue(r.Kind, out var s0);
        int behind = stuck ? 0 : r.Far;
        if (behind > 0 && _snagFailLog.Count < 60) _snagFailLog.Add($"t={SimTime:F0} {r.U.UnitName}({r.Kind}) {behind} soldiers still more than {SnagStallM} m from their places {SnagCatchUpS} s after arriving, near {r.B.DisplayName}");
        _snagStats[r.Kind] = (s0.runs + 1, s0.anchorFail + (stuck ? 1 : 0), s0.stallRuns + (stalled > 0 ? 1 : 0), s0.stalledMen + stalled, s0.men + r.U.AliveSoldiers, s0.behindRuns + (behind > 0 ? 1 : 0), s0.behindMen + behind);
        // leave it standing where it is, out of the way of the next wave
        r.U.OrderMove(r.U.Anchor);
    }
}

public partial class Horde
{
    /// <summary>--mode=snag: remove every zombie but one, parked far off in a corner (so the battle isn't won and stopped).</summary>
    public void SnagTestClear()
    {
        bool kept = false;
        for (int i = 0; i < _high; i++)
        {
            if (Mode[i] == 0) continue;
            if (!kept) { kept = true; X[i] = 4900f; Z[i] = 4900f; Mode[i] = 1; continue; }
            Mode[i] = 0; Alive--; _free.Push(i);
        }
    }
}

