using System.Linq;
using Godot;

/// <summary>--mode=bounds: fire and advance / fire and withdraw as a skirmish line. The level's zombies are removed; the test puts
/// its own in the way, frozen and unhurt so what the line does about them can be measured.</summary>
public partial class Battle
{
    Unit _bSq, _bDet; Vector2 _bFrom, _bTo, _bFwd; float _bHeading, _bInside; int _bMark; Vector2 _bAt;
    float[] _bX, _bZ; double _bT;          // (RoadTest)

    void BoundStart(Vector2 to, bool withdraw)
    {
        _bFrom = _bSq.Anchor; _bTo = to; _bInside = 0; _tRounds = _bSq.RoundsFired;
        _bSq.OrderBound(to, withdraw);
        Next();
    }

    /// <summary>A band of zombies across the whole line, this far ahead of it.</summary>
    void BoundZombies(float ahead)
    {
        var side = new Vector2(-_bFwd.Y, _bFwd.X);
        for (float x = -160f; x <= 160f; x += 20f)
        {
            var p = _bSq.Anchor + _bFwd * ahead + side * x;
            Horde.SpawnDisc(new Vector3(p.X, 0, p.Y), 4f, 8);
        }
    }

    float Nearest(Unit u)
    {
        var near = new System.Collections.Generic.List<int>(); float best = float.MaxValue;
        foreach (var id in u.Ids.Where(i => Soldiers.Alive[i]))
        {
            var p = new Vector2(Soldiers.X[id], Soldiers.Z[id]);
            Horde.InRadius(p, 80f, near);
            foreach (var z in near) best = Mathf.Min(best, p.DistanceTo(Horde.PosOf(z)));
        }
        return best;
    }

    /// <summary>How wide and how deep the living men stand, across and along the line's front.</summary>
    (float wide, float deep) Footprint(Unit u)
    {
        var fwd = new Vector2(Mathf.Sin(u.Heading), Mathf.Cos(u.Heading)); var side = new Vector2(-fwd.Y, fwd.X);
        var at = u.Ids.Where(i => Soldiers.Alive[i]).Select(i => new Vector2(Soldiers.X[i], Soldiers.Z[i])).ToList();
        return (at.Max(p => p.Dot(side)) - at.Min(p => p.Dot(side)), at.Max(p => p.Dot(fwd)) - at.Min(p => p.Dot(fwd)));
    }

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
                Horde.Stats.SpeedMps = Horde.Stats.WanderSpeedMps = 0f;
                u = _bSq = _tSquad; u.Stats.Damage = 0f; _bFwd = new Vector2(Mathf.Sin(u.Heading), Mathf.Cos(u.Heading));
                Check(u.CanBound && !_tMg.CanBound && !Units.Find(x => x is ArtilleryGun).CanBound && !Units.Find(x => x is SupplyTeam).CanBound, "infantry only: not MG teams, guns or supply teams");
                u.PlaceAt(OpenLane(u.Anchor, _bFwd, 500f), u.Heading);
                Check(u.Fire == FireOrder.HoldFire, "starts holding fire");
                BoundStart(u.Anchor + _bFwd * 120f, false);
                Check(u.Bounding && u.Spread && !u.Withdrawing && u.Fire == FireOrder.AtWill, "fire and advance: spreads out, fires at will");
                break;
            case 1:
                if (u.Bounding && SimTime < _hT0 + 200) break;
                Check(!u.Bounding && (u.Anchor - _bTo).Length() < 1f, $"nothing in the way: 120 m in {SimTime - _hT0:F0} s");
                Check(SimTime - _hT0 < 80, "at about 2 m/s"); Next(); break;
            case 2:
                if (SimTime < _hT0 + 25) break;
                {
                    var (wide, deep) = Footprint(u);
                    Check(wide > 240f && wide < 290f && deep > 6f && deep < 14f && WorstOff(u) < 3f, $"three staggered rows, {wide:F0} m wide and {deep:F0} m deep");
                }
                // ---- zombies across the way
                BoundZombies(200f); BoundStart(u.Anchor + _bFwd * 300f, false); break;
            case 3:
                if (SimTime < _hT0 + 140) break;
                _bAt = u.Anchor; _bMark = u.RoundsFired; Next(); break;
            case 4:
                if (SimTime < _hT0 + 30) break;
                Check(u.Bounding && u.Anchor.DistanceTo(_bAt) < 3f, $"the line halts short of the zombies (moved {u.Anchor.DistanceTo(_bAt):F1} m in 30 s)");
                Check(Nearest(u) > 43f && Nearest(u) < 52f, $"nearest man to zombie {Nearest(u):F1} m");
                {
                    float rate = (u.RoundsFired - _bMark) / (float)(SimTime - _hT0), want = u.AliveSoldiers * u.Stats.ShotsPerMinute / 60f;
                    Check(Mathf.Abs(rate / want - 1f) < 0.25f, $"each man shoots for himself: {rate:F1} rounds a second, rated {want:F1}");
                }
                Horde.SnagTestClear(); Next(); break;
            case 5:
                if (u.Bounding && SimTime < _hT0 + 200) break;
                Check(!u.Bounding && (u.Anchor - _bTo).Length() < 1f, "zombies gone: it goes on to the goal");
                // ---- withdraw
                BoundZombies(120f); _bHeading = u.Heading; u.CeaseFire();
                BoundStart(u.Anchor - _bFwd * 150f, true);
                Check(u.Bounding && u.Withdrawing && u.Fire == FireOrder.AtWill, "fire and withdraw accepted"); break;
            case 6:
                if (u.Bounding && SimTime < _hT0 + 300) break;
                Check(!u.Bounding && (u.Anchor - _bTo).Length() < 1f && Turned(u.Heading, _bHeading) < 0.01f, $"fell back 150 m in {SimTime - _hT0:F0} s, still facing the enemy");
                Check(u.RoundsFired - _tRounds > 200, $"shooting as it went ({u.RoundsFired - _tRounds} rounds)");
                Horde.SnagTestClear(); Next(); break;
            case 7:
                // ---- fire orders on the way
                if (SimTime < _hT0 + 5) break;
                u.PlaceAt(_bTo, u.Heading); u.Ammo = u.MaxAmmo;
                BoundStart(u.Anchor + _bFwd * 250f, false); u.OrderFireAt(_bFrom + _bFwd * 300f, 20f);
                Check(u.Bounding && u.Fire == FireOrder.AtPoint, "fire at point doesn't stop it"); break;
            case 8:
                if (SimTime < _hT0 + 30) break;
                Check(u.Bounding && u.RoundsFired > _tRounds, $"it keeps the point under fire as it comes on ({u.RoundsFired - _tRounds} rounds)");
                u.CeaseFire(); _tRounds = u.RoundsFired; _bAt = u.Anchor; Next(); break;
            case 9:
                if (SimTime < _hT0 + 25) break;
                Check(u.Bounding && u.RoundsFired == _tRounds && u.Anchor.DistanceTo(_bAt) > 30f, $"cease fire: it walks on without firing ({u.Anchor.DistanceTo(_bAt):F0} m in 25 s)");
                // ---- split and rejoin on the way
                _bDet = u.Split(30);
                Check(_bDet != null && u.Bounding && u.Spread && !_bDet.Bounding && !_bDet.Spread && RollsConsistent(), "a detachment can be split off on the way");
                _bDet.OrderRejoin(); Next(); break;
            case 10:
                if ((u.Bounding || Units.Contains(_bDet)) && SimTime < _hT0 + 400) break;
                Check(!u.Bounding && !Units.Contains(_bDet) && (u.Anchor - _bTo).Length() < 1f && RollsConsistent(), $"and rejoins ({u.AliveSoldiers} men at the goal)");
                // ---- a plain move order ends it
                BoundStart(u.Anchor + _bFwd * 100f, false); break;
            case 11:
                if (SimTime < _hT0 + 10) break;
                u.OrderMove(u.Anchor + _bFwd * 20f);
                Check(!u.Bounding && !u.Spread && u.Order == OrderKind.Move, "a move order ends it"); Next(); break;
            case 12:
                if (SimTime < _hT0 + 90) break;
                {
                    var (wide, _) = Footprint(u);
                    Check(wide < 170f, $"and the men close up again ({wide:F0} m wide)");
                }
                Next(); break;
            case 13: case 14: case 15:
                // ---- out of a building and through the village
                u = _bSq = Units.FindAll(x => x is RifleSquad)[1];
                _tBld = NearestFitting(u);
                u.PlaceAt(_tBld.DoorToward(u.Anchor), 0f); u.OrderGarrison(_tBld); _tStage = 15; Next(); break;
            case 16:
                if ((!u.InBuilding || SoldiersInside(u, _tBld) < 200) && SimTime < _hT0 + 120) break;
                Check(u.InBuilding, $"squad inside {_tBld.DisplayName}");
                {
                    var c = new Vector2(_tBld.GlobalPosition.X, _tBld.GlobalPosition.Z); var d = (c - _tBld.DoorToward(u.Anchor + new Vector2(30f, 0f))).Normalized();
                    _bFwd = d; BoundStart(NavPath.SafeGoal(c + d * 180f), false);
                }
                break;
            case 17:
                if (SimTime > _hT0 + 40) foreach (var id in u.Ids) if (Soldiers.Alive[id] && BuildingIndex.At(Soldiers.X[id], Soldiers.Z[id]) != null) _bInside++;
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
                Check(u.Bounding && u.Withdrawing && GetNode<PlayerController>("Player").Card.StatusText.StartsWith("withdrawing in skirmish line, fire at will"), $"V and a click: fire and withdraw, and the card says \"{GetNode<PlayerController>("Player").Card.StatusText}\"");
                // ---- drag a line with R: two squads share it, deeper than three rows when it is narrow
                _bSq = Units.FindAll(x => x is RifleSquad)[3]; _bDet = Units.FindAll(x => x is RifleSquad)[4];
                GetNode<RtsCamera>("CameraRig").FocusOn(_bSq.GlobalPosition); _cWait = 3; Next(); break;
            case 23:
                if (_cWait-- > 0) break;
                {
                    var ui = GetNode<PlayerController>("Player"); ui.Choose(_bSq); ui.ChooseAlso(_bDet);
                    var size = GetWindow().GetVisibleRect().Size;
                    Key(Godot.Key.R); Drag(new Vector2(size.X * 0.42f, size.Y * 0.4f), new Vector2(size.X * 0.58f, size.Y * 0.4f));
                }
                _cWait = 3; Next(); break;
            case 24:
                if (_cWait-- > 0) break;
                Check(_bSq.Bounding && _bDet.Bounding && _bSq.OrderPos.DistanceTo(_bDet.OrderPos) > 5f, $"R and a drag: both squads skirmish, to places {_bSq.OrderPos.DistanceTo(_bDet.OrderPos):F0} m apart");
                GD.Print($"[B] frontage {_bSq.FrontageM:F0} + {_bDet.FrontageM:F0} m");
                _hT0 = SimTime; Next(); break;
            case 25:
                if ((_bSq.Bounding || _bDet.Bounding) && SimTime < _hT0 + 600) break;
                Next(); break;
            case 26:
                if (SimTime < _hT0 + 40) break;
                foreach (var s in new[] { _bSq, _bDet })
                {
                    var (wide, deep) = Footprint(s);
                    Check(!s.Bounding && wide < s.FrontageM + 6f && deep > 14f && WorstOff(s) < 6f, $"{s.UnitName} formed up {wide:F0} m wide, {deep:F0} m deep");
                }
                GD.Print($"[Check] bounds done, failures={_tFails}");
                GetTree().Quit(); Next(); break;
        }
    }
}
