using System.Linq;
using Godot;

/// <summary>--mode=bounds: fire and advance / fire and withdraw. The level's zombies are removed; the test puts its own in the way.</summary>
public partial class Battle
{
    Unit _bSq, _bDet; Vector2 _bFrom, _bTo, _bFwd; float[] _bX, _bZ; double _bT;
    float _bCoverMoved, _bGap; int _bChanges, _bLastHalf, _bRunRounds, _bInside; double _bRunS; float _bHeading;

    void BoundStart(Vector2 to, bool withdraw)
    {
        _bFrom = _bSq.Anchor; _bTo = to; _bCoverMoved = _bGap = 0f; _bChanges = _bInside = _bRunRounds = 0; _bLastHalf = -1; _bRunS = 0; _bX = null;
        _tRounds = _bSq.RoundsFired;
        _bSq.OrderBound(to, withdraw);
        Next();
    }

    /// <summary>Follow the halves between two frames: who runs, whether the others stand, how far apart they get.</summary>
    void BoundWatch()
    {
        var u = _bSq; int h = u.MovingHalf;
        if (h >= 0 && h != _bLastHalf) { _bChanges++; _bLastHalf = h; }
        var sum = new Vector2[2]; var n = new int[2]; float moved = 0f; int still = 0;
        bool same = _bX != null && _bX.Length == u.Ids.Length && h >= 0 && h == _bSawHalf;
        for (int k = 0; k < u.Ids.Length; k++)
        {
            int id = u.Ids[k]; if (!Soldiers.Alive[id]) continue;
            int half = u.HalfIndex(k); var p = new Vector2(Soldiers.X[id], Soldiers.Z[id]);
            sum[half] += p; n[half]++;
            if (same && half != h) { moved += (p - new Vector2(_bX[k], _bZ[k])).Length(); still++; }
            if (BuildingIndex.At(p.X, p.Y) != null) _bInside++;
        }
        if (same && still > 0) { _bCoverMoved = Mathf.Max(_bCoverMoved, moved / still / (float)Mathf.Max(0.01, SimTime - _bT)); _bRunS += SimTime - _bT; _bRunRounds += u.RoundsFired - _bSawRounds; }
        if (n[0] > 0 && n[1] > 0) _bGap = Mathf.Max(_bGap, Mathf.Abs((sum[0] / n[0] - sum[1] / n[1]).Dot(_bFwd)));
        _bX = u.Ids.Select(i => Soldiers.X[i]).ToArray(); _bZ = u.Ids.Select(i => Soldiers.Z[i]).ToArray();
        if (_shotPath != null)      // pictures on the way, with the squad selected
        {
            Look(u.Anchor); GetNode<PlayerController>("Player").Choose(u);
            if (SimTime > _bShotT + 14) { _bShotT = SimTime; GetViewport().GetTexture().GetImage().SavePng($"{_shotPath}_{_bShot++}.png"); }
        }
        _bT = SimTime; _bSawHalf = h; _bSawRounds = u.RoundsFired;
    }
    int _bSawHalf, _bSawRounds, _bShot; double _bShotT;

    /// <summary>Open ground where a man can shoot lane metres along fwd from anywhere in the first 160 m.</summary>
    Vector2 OpenLane(Vector2 near, Vector2 fwd, float lane)
    {
        for (float r = 0f; r < 3000f; r += 50f)
            for (int k = 0; k < 16; k++)
            {
                var at = near + Vector2.FromAngle(k * Mathf.Tau / 16f) * r; bool ok = Mathf.Abs(at.X) < 4600f && Mathf.Abs(at.Y) < 4600f;
                var side = new Vector2(-fwd.Y, fwd.X); var end = at + fwd * lane;
                for (float d = -60f; ok && d <= 200f; d += 20f)
                    for (int x = -1; ok && x <= 1; x++)
                    {
                        var p = at + fwd * d + side * (x * 40f);
                        ok = !NavGrid.Blocked(p.X, p.Y) && Vision.ShotClear(p.X, p.Y, end.X, end.Y, out _);
                    }
                if (ok) return at;
            }
        return near;
    }

    /// <summary>Click on the ground ahead metres in front of the squad.</summary>
    void BoundClick(float ahead)
    {
        var p = _bSq.Anchor + new Vector2(Mathf.Sin(_bSq.Heading), Mathf.Cos(_bSq.Heading)) * ahead;
        Click(GetViewport().GetCamera3D().UnprojectPosition(new Vector3(p.X, Terrain.HeightAt(p.X, p.Y), p.Y)));
    }

    float WorstOff(Unit u)
    {
        float off = 0f;
        for (int k = 0; k < u.Ids.Length; k++) if (Soldiers.Alive[u.Ids[k]]) off = Mathf.Max(off, (new Vector2(Soldiers.X[u.Ids[k]], Soldiers.Z[u.Ids[k]]) - u.PlaceOf(k)).Length());
        return off;
    }
    static float Turned(float a, float b) => Mathf.Abs(Mathf.AngleDifference(a, b));

    void AutoBounds()
    {
        var u = _bSq;
        switch (_tStage)
        {
            case 0:
                Horde.SnagTestClear(); Vision.SetEnabled(false);
                u = _bSq = _tSquad; _bFwd = new Vector2(Mathf.Sin(u.Heading), Mathf.Cos(u.Heading));
                Check(u.CanBound && !_tMg.CanBound && !Units.Find(x => x is ArtilleryGun).CanBound && !Units.Find(x => x is SupplyTeam).CanBound, "infantry only: not MG teams, guns or supply teams");
                u.PlaceAt(OpenLane(u.Anchor, _bFwd, 330f), u.Heading);
                GD.Print($"[B] open lane from {u.Anchor} toward {_bFwd}");
                Check(u.Fire == FireOrder.HoldFire, "starts holding fire");
                BoundStart(u.Anchor + _bFwd * 150f, false);
                Check(u.Bounding && !u.Withdrawing && u.Fire == FireOrder.AtWill && u.HalfCount(0) == 100 && u.HalfCount(1) == 100, $"fire and advance: fires at will, two halves of {u.HalfCount(0)} and {u.HalfCount(1)}");
                u.OrderFireAt(_bFrom + _bFwd * 330f, 20f);       // steady fire, whatever is there
                break;
            case 1:
                BoundWatch();
                if (u.Bounding && SimTime < _hT0 + 300) break;
                Check(!u.Bounding && (u.Anchor - _bTo).Length() < 1f && WorstOff(u) < 3f, $"150 m covered in {SimTime - _hT0:F0} s, everybody in line ({WorstOff(u):F1} m)");
                Check(_bChanges >= 5, $"the halves took turns ({_bChanges} bounds)");
                Check(_bCoverMoved < 0.3f, $"the covering half stood still (at most {_bCoverMoved:F2} m/s)");
                Check(_bGap > 20f && _bGap < 40f, $"one half got {_bGap:F0} m past the other");
                Check(_bRunRounds > 0, $"{_bRunRounds} rounds in {_bRunS:F0} s of running");
                if (_bRunRounds > 0) Check(Mathf.Abs(_bRunRounds / _bRunS / (100 * u.Stats.ShotsPerMinute / 60f) - 1.0) < 0.25, $"that is the fire of one half ({_bRunRounds / _bRunS:F1} a second, half the squad fires {100 * u.Stats.ShotsPerMinute / 60f:F1})");
                Horde.SnagTestClear(); Next(); break;
            case 2:
                if (SimTime < _hT0 + 5) break;
                Horde.SpawnDisc(new Vector3(_bFrom.X + _bFwd.X * 330f, 0, _bFrom.Y + _bFwd.Y * 330f), 15f, 150);
                _bHeading = u.Heading; u.CeaseFire();
                BoundStart(u.Anchor - _bFwd * 150f, true);
                Check(u.Bounding && u.Withdrawing && u.Fire == FireOrder.AtWill, "fire and withdraw accepted"); break;
            case 3:
                BoundWatch();
                if (u.Bounding && SimTime < _hT0 + 300) break;
                Check(!u.Bounding && (u.Anchor - _bTo).Length() < 1f && WorstOff(u) < 3f && Turned(u.Heading, _bHeading) < 0.01f, $"fell back 150 m in {SimTime - _hT0:F0} s, still facing the enemy");
                Check(_bCoverMoved < 0.3f && _bChanges >= 5 && _bRunRounds > 0, $"one half covering at a time ({_bChanges} bounds, {_bRunRounds} rounds while running, {u.AliveSoldiers} left)");
                Horde.SnagTestClear(); Next(); break;
            case 4:
                // ---- fire orders on the way
                if (SimTime < _hT0 + 5) break;
                u.PlaceAt(_bTo, u.Heading); u.Ammo = u.MaxAmmo;
                BoundStart(u.Anchor + _bFwd * 200f, false); u.OrderFireAt(_bFrom + _bFwd * 150f, 20f);
                Check(u.Bounding && u.Fire == FireOrder.AtPoint, "fire at point doesn't stop it"); break;
            case 5:
                if (SimTime < _hT0 + 25) break;
                Check(u.Bounding && u.Fire == FireOrder.AtPoint && u.RoundsFired > _tRounds, $"it keeps the point under fire as it comes on ({u.RoundsFired - _tRounds} rounds)");
                u.CeaseFire(); _tRounds = u.RoundsFired; _bRunS = u.Anchor.DistanceTo(_bTo); Next(); break;
            case 6:
                if (SimTime < _hT0 + 25) break;
                Check(u.Bounding && u.RoundsFired == _tRounds && u.Anchor.DistanceTo(_bTo) < _bRunS - 10f, "cease fire: it goes on without firing");
                u.OrderFireAt(_bFrom + _bFwd * 150f, 20f); Next(); break;
            case 7:
                if (u.Bounding && SimTime < _hT0 + 300) break;
                Check(!u.Bounding && u.Fire == FireOrder.AtWill, "past the point: back to fire at will");
                // ---- losses: a whole half, while it covers
                BoundStart(u.Anchor - _bFwd * 150f, true); break;
            case 8:
                if (u.MovingHalf < 0 || SimTime < _hT0 + 20) break;
                {
                    int cover = 1 - u.MovingHalf;
                    foreach (var id in Enumerable.Range(0, u.Ids.Length).Where(k => u.HalfIndex(k) == cover).Select(k => u.Ids[k]).ToList()) if (Soldiers.Alive[id]) Fell(id);
                }
                Next(); break;
            case 9:
                if (SimTime < _hT0 + 2) break;
                Check(u.Bounding && Mathf.Abs(u.HalfCount(0) - u.HalfCount(1)) <= 1, $"the covering half wiped out: the rest divide again ({u.HalfCount(0)} + {u.HalfCount(1)})");
                // ---- split and rejoin on the way
                _bDet = u.Split(30);
                Check(_bDet != null && u.Bounding && !_bDet.Bounding && Mathf.Abs(u.HalfCount(0) - u.HalfCount(1)) <= 1 && RollsConsistent(), $"a detachment can be split off on the way ({u.HalfCount(0)} + {u.HalfCount(1)} go on)");
                _bDet.OrderRejoin(); Next(); break;
            case 10:
                if ((u.Bounding || Units.Contains(_bDet)) && SimTime < _hT0 + 300) break;
                Check(!u.Bounding && !Units.Contains(_bDet) && (u.Anchor - _bTo).Length() < 1f && RollsConsistent(), $"and rejoins ({u.AliveSoldiers} men at the goal)");
                // ---- a plain move order ends it
                BoundStart(u.Anchor + _bFwd * 100f, false); break;
            case 11:
                if (SimTime < _hT0 + 10) break;
                u.OrderMove(u.Anchor + _bFwd * 20f);
                Check(!u.Bounding && u.Order == OrderKind.Move, "a move order ends it"); Next(); break;
            case 12:
                // ---- two men, then one
                if (SimTime < _hT0 + 20) break;
                foreach (var id in u.Ids.Where(i => Soldiers.Alive[i]).Skip(2).ToList()) Fell(id);
                Next(); break;
            case 13:
                if (SimTime < _hT0 + 2) break;
                BoundStart(u.Anchor + _bFwd * 80f, false);
                Check(u.HalfCount(0) == 1 && u.HalfCount(1) == 1, "two men take turns"); break;
            case 14:
                if (SimTime < _hT0 + 12) break;
                Fell(u.Ids.First(i => Soldiers.Alive[i])); Next(); break;
            case 15:
                if (u.Order != OrderKind.Idle && SimTime < _hT0 + 200) break;
                Check(u.AliveSoldiers == 1 && (u.Anchor - _bTo).Length() < 2f, "the last man goes on alone");
                // ---- out of a building and through the village
                u = _bSq = Units.FindAll(x => x is RifleSquad)[1];
                _tBld = NearestFitting(u);
                u.PlaceAt(_tBld.DoorToward(u.Anchor), 0f); u.OrderGarrison(_tBld); Next(); break;
            case 16:
                if ((!u.InBuilding || SoldiersInside(u, _tBld) < 200) && SimTime < _hT0 + 120) break;
                Check(u.InBuilding, $"squad inside {_tBld.DisplayName}");
                {
                    var c = new Vector2(_tBld.GlobalPosition.X, _tBld.GlobalPosition.Z); var d = (c - _tBld.DoorToward(u.Anchor + new Vector2(30f, 0f))).Normalized();
                    _bFwd = d; BoundStart(NavPath.SafeGoal(c + d * 180f), false);
                }
                break;
            case 17:
                if (SimTime > _hT0 + 40) BoundWatch();
                if (u.Bounding && SimTime < _hT0 + 400) break;
                Check(!u.Bounding && (u.Anchor - _bTo).Length() < 1f && u.GarrisonBuilding == null && _bInside == 0, $"out of the building, round it and on through the village in {SimTime - _hT0:F0} s, nobody inside a house");
                Next(); break;
            case 18:
                if (SimTime < _hT0 + 30) break;
                Check(WorstOff(u) < 3f, $"and all in their places ({WorstOff(u):F1} m)");
                // ---- the keys: an infantry squad and an MG team selected, R and V with a click on the map
                if (GetWindow().Size.X < 1600) { GetWindow().Size = new Vector2I(1600, 900); return; }
                _bSq = Units.FindAll(x => x is RifleSquad)[2];
                GetNode<RtsCamera>("CameraRig").FocusOn(_bSq.GlobalPosition); _cWait = 3; Next(); break;
            case 19:
                if (_cWait-- > 0) break;
                Key(Godot.Key.A, true); Key(Godot.Key.R); _bFrom = u.Anchor;
                BoundClick(40f); _cWait = 3; Next(); break;
            case 20:
                if (_cWait-- > 0) break;
                Check(u.Bounding && !u.Withdrawing && !_tMg.Bounding && _tMg.Order == OrderKind.Idle && _tMg.Fire == FireOrder.HoldFire, "everything selected, R and a click: infantry fire and advance, MG teams are left alone");
                Key(Godot.Key.V); Key(Godot.Key.Escape); BoundClick(40f); _cWait = 3; Next(); break;
            case 21:
                if (_cWait-- > 0) break;
                Check(u.Bounding && !u.Withdrawing, "V, Esc and a click: no order");
                GetNode<PlayerController>("Player").Choose(u); Key(Godot.Key.V); BoundClick(-30f); _cWait = 3; Next(); break;
            case 22:
                if (_cWait-- > 0) break;
                Check(u.Bounding && u.Withdrawing && GetNode<PlayerController>("Player").Card.StatusText.StartsWith("withdrawing by halves, fire at will"), $"V and a click: fire and withdraw, and the card says \"{GetNode<PlayerController>("Player").Card.StatusText}\"");
                GD.Print($"[Check] bounds done, failures={_tFails}");
                GetTree().Quit(); Next(); break;
        }
    }
}
