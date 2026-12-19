using System.Linq;
using Godot;

/// <summary>--mode=roads: marching by road (speed, choice of way, column) and worn ground. The level's zombies are removed.</summary>
public partial class Battle
{
    Unit _rA, _rB; Vector2 _rFrom, _rTo, _rLast; double _rLastT, _rOnS, _rOffS, _rTA, _rTB; float _rOnM, _rOffM, _rWide, _rWear1; int _rPass, _rShot; bool _rCol; float _rRunMax;

    /// <summary>A point beside the highway, side metres north (negative: south) of it.</summary>
    Vector2 ByHighway(float x, float side)
    {
        var c = GetNode<Road>("Roads/Hwy_A_EastWest"); var l = c.Curve.GetClosestPoint(new Vector3(x, 0, 60));
        return new Vector2(l.X, l.Z - side);
    }

    void RoadGo(Unit u, Vector2 from, Vector2 to)
    {
        var d = to - from;
        u.PlaceAt(from, Mathf.Atan2(d.X, d.Y)); u.OrderMove(to);
        _rFrom = from; _rTo = to; _rLast = from; _rLastT = SimTime; _rOnS = _rOffS = 0; _rOnM = _rOffM = _rWide = 0f; _rCol = false;
    }

    /// <summary>Speed on and off roads, and how far from the road the men of a column are.</summary>
    void RoadWatch(Unit u)
    {
        double dt = SimTime - _rLastT; if (dt <= 0) return;
        float m = (u.Anchor - _rLast).Length(); bool a = RoadNet.On(_rLast), b = RoadNet.On(u.Anchor);
        if (u.Order == OrderKind.Move) { if (a && b) { _rOnS += dt; _rOnM += m; } else if (!a && !b) { _rOffS += dt; _rOffM += m; } }
        _rLast = u.Anchor; _rLastT = SimTime;
        if (!u.InColumn) return;
        _rCol = true;
        if (_rOnM < 250f || u.RouteAhead.Count() < 25) return;        // formed up and not yet at the end of the road
        foreach (var id in u.Ids)
        {
            if (!Soldiers.Alive[id]) continue;
            var p = new Vector3(Soldiers.X[id], 0, Soldiers.Z[id]); var q = GetNode<Road>("Roads/Hwy_A_EastWest").Curve.GetClosestPoint(p); q.Y = 0;
            _rWide = Mathf.Max(_rWide, (p - q).Length());
        }
    }

    void RoadShot(string what)
    {
        if (_shotPath != null) GetViewport().GetTexture().GetImage().SavePng($"{_shotPath}_{_rShot++}_{what}.png");
    }

    void CheckMarch(Unit u, bool column)
    {
        float on = (float)(_rOnM / _rOnS), off = (float)(_rOffM / _rOffS), v = u.Stats.MoveSpeedMps;
        Check((u.Anchor - _rTo).Length() < 1f, $"{u.UnitName} arrived after {SimTime - _hT0:F0} s");
        Check(_rOnM > 700f && Mathf.Abs(on / (v * u.Stats.RoadSpeed) - 1f) < 0.05f && Mathf.Abs(off / v - 1f) < 0.05f, $"{u.UnitName}: {_rOnM:F0} m by road at {on:F2} m/s, {_rOffM:F0} m over open ground at {off:F2} m/s");
        Check(_rCol == column, column ? "marched in column on the road" : "kept its formation");
        if (column) Check(_rWide > 0f && _rWide < 5f, $"the whole column stayed on the road (nobody more than {_rWide:F1} m from its middle)");
    }

    void AutoRoads()
    {
        var sq = _tSquad;
        switch (_tStage)
        {
            case 0:
            {
                Horde.SnagTestClear(); Vision.SetEnabled(false);
                RoadNet.On(0, 0);
                // ---- planning: never slower than going straight, and how long it takes
                var rng = new RandomNumberGenerator { Seed = 5 }; double worst = 0, sum = 0; int by = 0, bad = 0, wall = 0; int n = 0;
                for (int i = 0; i < 300; i++)
                {
                    Vector2 R() => NavPath.SafeGoal(new Vector2(rng.RandfRange(-4800, 4800), rng.RandfRange(-4800, 4800)));
                    Vector2 a = R(), b = i % 2 == 0 ? R() : a + Vector2.FromAngle(rng.Randf() * Mathf.Tau) * rng.RandfRange(20f, 600f);
                    if (Mathf.Abs(b.X) > 4800 || Mathf.Abs(b.Y) > 4800 || NavGrid.Blocked(a.X, a.Y) || NavGrid.Blocked(b.X, b.Y)) continue;
                    var sw = System.Diagnostics.Stopwatch.StartNew(); var fast = NavPath.FindFastest(a, b, 1.4f); double ms = sw.Elapsed.TotalMilliseconds;
                    if (n++ > 0) worst = Mathf.Max(worst, ms); sum += ms;       // the first one also compiles the code
                    float cf = RoadNet.Cost(a, fast, 1.4f), cs = RoadNet.Cost(a, NavPath.Find(a, b), 1.4f);
                    if (cf < cs - 1f) by++;
                    if (cf > cs * 1.02f + 5f) { bad++; GD.Print($"[R] slower: {a} -> {b}: {cf:F0} against {cs:F0}"); }
                    var p = a; foreach (var w in fast) { if (!Walls.Clear(p, w)) wall++; p = w; }
                }
                GD.Print($"[R] {RoadNet.Nodes} road nodes; {n} routes: {sum / n:F2} ms each, worst {worst:F1} ms");
                Check(bad == 0, $"no route is slower than the one without roads ({by} of {n} are faster, {bad} slower)");
                Check(wall == 0, $"no route goes through a wall ({wall})");
                Check(worst < 60, $"planning is quick enough (worst {worst:F1} ms)");
                var o = OpenLane(sq.Anchor, new Vector2(1, 0), 100f);
                Check(NavPath.FindFastest(o, o + new Vector2(30f, 10f), 1.4f).Count == 1, "a short move is still a straight line");

                // ---- two trucks to the same place, one that gets nothing out of roads
                var tr = Units.FindAll(u => u is SupplyTruck); _rA = tr[0]; _rB = tr[1];
                _rB.Stats = (UnitStats)_rB.Stats.Duplicate(); _rB.Stats.RoadSpeed = 1f;
                RoadGo(_rB, ByHighway(-3300, 150), ByHighway(-900, 150)); RoadGo(_rA, _rFrom, _rTo); _rTA = _rTB = 0; Next(); break;
            }
            case 1:
                RoadWatch(_rA);
                if (_rTA == 0 && Halted(_rA)) _rTA = SimTime - _hT0;
                if (_rTB == 0 && Halted(_rB)) _rTB = SimTime - _hT0;
                if ((_rTA == 0 || _rTB == 0) && SimTime < _hT0 + 900) break;
                CheckMarch(_rA, false);
                Check(_rTA > 0 && _rTA < _rTB * 0.85, $"the truck using the road took {_rTA:F0} s, the one going straight {_rTB:F0} s");
                _rA = Units.Find(u => u is ArtilleryGun); RoadGo(_rA, ByHighway(-2300, 40), ByHighway(-1200, 40)); Next(); break;
            case 2:
                RoadWatch(_rA); if (!Halted(_rA) && SimTime < _hT0 + 1500) break;
                CheckMarch(_rA, false); _rA = _tMg; RoadGo(_rA, ByHighway(-2300, 40), ByHighway(-1200, 40)); Next(); break;
            case 3:
                RoadWatch(_rA); if (!Halted(_rA) && SimTime < _hT0 + 1500) break;
                CheckMarch(_rA, false); _rA = Units.Find(u => u is SupplyTeam); RoadGo(_rA, ByHighway(-2300, 40), ByHighway(-1200, 40)); Next(); break;
            case 4:
                RoadWatch(_rA); if (!Halted(_rA) && SimTime < _hT0 + 1500) break;
                CheckMarch(_rA, false); RoadGo(sq, ByHighway(-2300, 60), ByHighway(-1000, 60)); Next(); break;
            case 5:
                RoadWatch(sq);
                if (_shotPath != null) { Look(sq.Anchor); if (_rShot == 0 && _rOnM > 400f) RoadShot("column"); }
                if (!Halted(sq) && SimTime < _hT0 + 1500) break;
                CheckMarch(sq, true); Next(); break;
            case 6:
                if (SimTime < _hT0 + 45) break;
                Check(WorstOff(sq) < 3f, $"back in line at the end (worst {WorstOff(sq):F1} m off)");
                // ---- orders on the march: on, then back the way it came
                RoadGo(sq, ByHighway(-2300, 60), ByHighway(-1000, 60)); Next(); break;
            case 7:
                if (SimTime < _hT0 + 200) break;
                Check(sq.InColumn, "on the road again"); _rOnM = sq.Anchor.X; sq.OrderMove(ByHighway(-2300, 60)); Next(); break;
            case 8:
                if (!Halted(sq) && SimTime < _hT0 + 900) break;
                Check((sq.Anchor - ByHighway(-2300, 60)).Length() < 1f, "turned back on the road and got there"); Next(); break;
            case 9:
                if (SimTime < _hT0 + 45) break;
                Check(WorstOff(sq) < 3f, $"and in line (worst {WorstOff(sq):F1} m off)");
                // ---- a trench and a building far down the road
                {
                    sq.PlaceAt(ByHighway(-2300, 60), Mathf.Pi * 0.5f);
                    var o = ByHighway(-1000, 120);
                    sq.OrderOccupy(TrenchNet.Create("RoadTrench", new[] { o + new Vector2(0, -60), o, o + new Vector2(0, 60) }, 0.6f), 60f);
                    _rB = Units.FindAll(u => u is RifleSquad)[1]; _tDet = _rB.Split(40);
                    _tDet.PlaceAt(ByHighway(-1700, 60), Mathf.Pi * 0.5f); _tBld = null; float bd = float.MaxValue;
                    foreach (var nb in GetTree().GetNodesInGroup("buildings"))
                    {
                        var b = (Building)nb; float d = Mathf.Abs((new Vector2(b.GlobalPosition.X, b.GlobalPosition.Z) - _tDet.Anchor).Length() - 900f);
                        if (Mathf.Abs(b.GlobalPosition.Z - 60f) < 150f && _tDet.CanGarrison(b) && d < bd) { bd = d; _tBld = b; }
                    }
                    Check(_tBld != null && _tDet.OrderGarrison(_tBld), $"garrison order for {_tBld?.DisplayName}"); _rCol = false; _rPass = 0;
                }
                Next(); break;
            case 10:
                if (sq.InColumn) _rCol = true; if (_tDet.InColumn) _rPass = 1;
                if ((!sq.InTrench || !_tDet.InBuilding) && SimTime < _hT0 + 1500) break;
                Check(_rCol && sq.InTrench, $"a squad marched by road to a trench and is in it ({SimTime - _hT0:F0} s)");
                Check(_rPass == 1 && _tDet.InBuilding, "a detachment marched by road to a building and is in it");
                Next(); break;
            case 11:
                if (SimTime < _hT0 + 45) break;
                Check(WorstOff(sq) < 3f && SoldiersInside(_tDet, _tBld) == 40, $"everybody in the trench ({WorstOff(sq):F1} m off) and the building ({SoldiersInside(_tDet, _tBld)}/40)");
                // ---- runners by road
                _rB = Units.FindAll(u => u is RifleSquad)[2]; _rB.PlaceAt(ByHighway(-2300, 0), 0f); _rB.Ammo = 0f;
                { var h = SupplyHub.Create(ByHighway(-1700, 0)); h.Stock = 500f; }
                _rRunMax = 0f; _bX = null; Next(); break;
            case 12:
                if (_bX != null && SimTime > _bT) foreach (var id in _rB.Ids) if (_rB.IsRunner(id)) _rRunMax = Mathf.Max(_rRunMax, new Vector2(Soldiers.X[id] - _bX[id], Soldiers.Z[id] - _bZ[id]).Length() / (float)(SimTime - _bT));
                _bX = (float[])Soldiers.X.Clone(); _bZ = (float[])Soldiers.Z.Clone(); _bT = SimTime;
                if (_rB.Ammo < 1000f && SimTime < _hT0 + 500) break;
                Check(_rB.Ammo >= 1000f && Mathf.Abs(_rRunMax / (SupplyHub.Settings.RunnerSpeedMps * _rB.Stats.RoadSpeed) - 1f) < 0.05f, $"runners are faster on the road too ({_rRunMax:F1} m/s, back after {SimTime - _hT0:F0} s)");
                // ---- worn ground: a truck to and fro over open ground
                _rA = Units.FindAll(u => u is SupplyTruck)[1];
                _rFrom = OpenLane(new Vector2(-2000, -500), new Vector2(1, 0), 150f); _rTo = _rFrom + new Vector2(120f, 30f);
                _rA.PlaceAt(_rFrom, 0f); _rA.OrderMove(_rTo); _rPass = 0; Next(); break;
            case 13:
            {
                if (!Halted(_rA)) break;
                _rPass++; float w = WornNear((_rFrom + _rTo) * 0.5f);
                if (_rPass == 1) { _rWear1 = w; Check(w > 0.01f && w < 0.1f, $"one truck passing leaves hardly a mark ({w:P0})"); }
                if (_rPass == 10) Check(w > _rWear1 * 5f && w < 0.9f, $"ten passes show ({w:P0})");
                if (_rPass == 40)
                {
                    Check(w > 0.8f, $"forty passes wear it right down ({w:P0})");
                    Check(Wear.At(_rFrom.X + 60f, _rFrom.Y + 60f) == 0f, "ground beside it is untouched");
                    Check(WornNear(ByHighway(-1700, 0), 1) < 0.001f, "the road doesn't wear");
                    Next(); break;
                }
                _rA.OrderMove(_rPass % 2 == 0 ? _rTo : _rFrom); break;
            }
            case 14:
                if (_shotPath != null)
                {
                    Look((_rFrom + _rTo) * 0.5f);
                    if (SimTime < _hT0 + 30 * Mathf.Max(1f, TimeScale / 8f)) break;
                    RoadShot("worn");
                }
                GD.Print($"[Check] roads done, failures={_tFails}");
                GetTree().Quit(); Next(); break;
        }
    }

    static bool Halted(Unit u) => u.Order == OrderKind.Idle;

    static float WornNear(Vector2 p, int r = 2)
    {
        float m = 0f;
        for (int j = -r; j <= r; j++) for (int i = -r; i <= r; i++) m = Mathf.Max(m, Wear.At(p.X + i * 2f, p.Y + j * 2f));
        return m;
    }
}
