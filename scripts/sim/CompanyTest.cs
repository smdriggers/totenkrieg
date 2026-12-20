using System.Linq;
using Godot;

/// <summary>--mode=companies (on the generated level): the four kinds of infantry company and what sets them apart.</summary>
public partial class Battle
{
    Unit[] _co; int[] _coRounds; Wire _coWire; float _coAmmo; Unit _coRecon, _coSniper; ArtilleryGun _coMortar; Vector2 _coFrom; int _coMark, _coShots, _coAlive;

    /// <summary>The farthest point up to reach metres off that can be shot at from there.</summary>
    Vector2 ClearShot(Vector2 from, float reach)
    {
        for (float d = reach; d > 300f; d -= 50f)
            for (int k = 0; k < 64; k++)
            {
                var p = from + Vector2.FromAngle(k * Mathf.Tau / 64f) * d;
                if (Mathf.Abs(p.X) < 4900f && Mathf.Abs(p.Y) < 4900f && Vision.ShotClear(from.X, from.Y, p.X, p.Y, out _)) return p;
            }
        return from + new Vector2(300f, 0f);
    }

    Vector2 _coAt; float[] _coGround;
    float[] Heights(Vector2 c)
    {
        var h = new System.Collections.Generic.List<float>();
        for (float x = -30f; x <= 30f; x += 1f)
            for (float z = -30f; z <= 30f; z += 1f) h.Add(Terrain.HeightAt(c.X + x, c.Y + z));
        return h.ToArray();
    }
    int CountNear(Vector2 p) { var l = new System.Collections.Generic.List<int>(); Horde.InRadius(p, 15f, l); return l.Count; }

    void AutoCompanies()
    {
        switch (_tStage)
        {
            case 0:
                Horde.SnagTestClear(); Vision.SetEnabled(false);
                Horde.Stats.SpeedMps = Horde.Stats.WanderSpeedMps = 0f;
                _co = new[] { Units.Find(u => u.GetType() == typeof(RifleSquad)), Units.Find(u => u is Stormtroopers), Units.Find(u => u is Pioneers), Units.Find(u => u is Militia) };
                Check(_co.All(u => u != null) && _co.Select(u => u.AliveSoldiers).SequenceEqual(new[] { 200, 120, 150, 200 }), "rifle 200, stormtroopers 120, pioneers 150, militia 200");
                Check(_co[2].Stats.DigTimeS < _co[0].Stats.DigTimeS && _co[2].Stats.ShotsPerMinute == _co[0].Stats.ShotsPerMinute, "pioneers shoot like riflemen and dig faster");
                // ---- the same number of zombie attacks on riflemen and stormtroopers
                {
                    var wounds = _co.Take(2).Select(u => { int n = 0; foreach (var id in u.Ids.Take(100)) if (Soldiers.Alive[id] && Soldiers.Wound(id, Rng, Horde)) n++; return n; }).ToArray();
                    Check(wounds[0] == 100 && wounds[1] > 18 && wounds[1] < 50, $"of 100 attacks {wounds[0]} wound riflemen, {wounds[1]} stormtroopers");
                }
                // ---- each fires from a line at frozen, unhurt zombies 80 m ahead
                foreach (var u in _co)
                {
                    u.Stats.Damage = 0f;
                    var f = new Vector2(Mathf.Sin(u.Heading), Mathf.Cos(u.Heading));
                    var p = u.Anchor + f * 80f;
                    Horde.SpawnDisc(new Vector3(p.X, 0, p.Y), 8f, 40);
                    u.OrderBound(u.Anchor + f * 5f, false);
                }
                Next(); break;
            case 1:
                if (SimTime < _hT0 + 40) break;
                _coRounds = _co.Select(u => u.RoundsFired).ToArray(); Next(); break;
            case 2:
                if (SimTime < _hT0 + 30) break;
                for (int i = 0; i < _co.Length; i++)
                {
                    var u = _co[i];
                    float rate = (u.RoundsFired - _coRounds[i]) / (float)(SimTime - _hT0) / u.AliveSoldiers * 60f;
                    Check(rate > 0.6f * u.Stats.ShotsPerMinute && rate < 1.25f * u.Stats.ShotsPerMinute, $"{u.UnitName}: {rate:F1} rounds a man a minute, rated {u.Stats.ShotsPerMinute:F0}");
                }
                {
                    var d = _co[1].Split(30);
                    Check(d is Stormtroopers && d.Stats == _co[1].Stats, "a stormtrooper detachment is stormtroopers");
                }
                // ---- barbed wire: a stretch in front of the pioneers
                {
                    var u = _co[2]; u.CeaseFire(); Horde.SnagTestClear();
                    var f = new Vector2(Mathf.Sin(u.Heading), Mathf.Cos(u.Heading)); var side = new Vector2(-f.Y, f.X);
                    var mid = u.Anchor + f * 40f;
                    _coWire = Wire.Lay(this, mid - side * 30f, mid + side * 30f);
                    _coAmmo = u.Ammo;
                    Check(!_co[0].CanWire && u.CanWire && Wire.Pace(mid.X, mid.Y) == 1f, "only pioneers lay wire, and there is none yet");
                    u.OrderWire(_coWire);
                }
                Next(); break;
            case 3:
                if (!_coWire.Done && SimTime < _hT0 + 300) break;
                {
                    var u = _co[2]; var mid = (_coWire.A + _coWire.B) * 0.5f;
                    float spent = (_coAmmo - u.Ammo) / u.Stats.RoundsPerSupply;
                    Check(_coWire.Done && u.WireJob == null, $"60 m of wire laid in {SimTime - _hT0:F0} s");
                    Check(Mathf.Abs(spent - 60f * Wire.SuppliesPerM) < 1f, $"it cost {spent:F1} supplies");
                    Check(Wire.Pace(mid.X, mid.Y) < 0.5f && Wire.Pace(u.Anchor.X, u.Anchor.Y) == 1f, "zombies crawl in it; the men stand clear");
                }
                // ---- mounted recon
                {
                    var r = _coRecon = Units.Find(u => u is Recon);
                    Check(r != null && r.AliveSoldiers == 16 && !r.OnFoot && !r.CanBound && !r.CanSplit && r.Stats.VisionRangeM > 2f * _co[0].Stats.VisionRangeM, "recon: 16 riders, mounted, sees much farther");
                    _coFrom = r.Anchor; r.OrderMove(r.Anchor + new Vector2(150f, 0f));
                }
                Next(); break;
            case 4:
                if (_coRecon.Order != OrderKind.Idle && SimTime < _hT0 + 200) break;
                {
                    var r = _coRecon; float speed = r.Anchor.DistanceTo(_coFrom) / (float)(SimTime - _hT0);
                    Check(speed > 2f * _co[0].Stats.MoveSpeedMps, $"rides at {speed:F1} m/s");
                    Horde.SnagTestClear(); r.Stats.Damage = 0f;
                    var p = r.Anchor + new Vector2(520f, 0f);
                    Horde.SpawnDisc(new Vector3(p.X, 0, p.Y), 10f, 40);
                    _coMark = r.RoundsFired; r.OrderFireAt(p, 10f);
                }
                Next(); break;
            case 5:
                if (SimTime < _hT0 + 30) break;
                Check(_coRecon.RoundsFired > _coMark, $"and shoots out to 520 m ({_coRecon.RoundsFired - _coMark} rounds)");
                // ---- snipers and mortars
                {
                    Horde.SnagTestClear();
                    var sn = _coSniper = Units.Find(u => u is Sniper); var mo = _coMortar = (ArtilleryGun)Units.Find(u => u is Mortar);
                    Check(sn.AliveSoldiers == 2 && mo.AliveSoldiers == 6 && Units.FindAll(u => u is Sniper).Count == 2 && Units.FindAll(u => u is Mortar).Count == 2, "two sniper teams and two mortar teams");
                    Check(sn.Stats.VisionRangeM > _coRecon.Stats.VisionRangeM && sn.Stats.RangeM == 1200f && sn.Stats.FireSound.LevelDb < _co[0].Stats.FireSound.LevelDb - 40f, "snipers see farthest, reach 1,200 m and are quiet");
                    var p = ClearShot(sn.Anchor, 1000f);
                    GD.Print($"[C] clear shot to {sn.Anchor.DistanceTo(p):F0} m");
                    Horde.SpawnDisc(new Vector3(p.X, 0, p.Y), 10f, 40);
                    _coMark = sn.RoundsFired; _coAt = p; sn.OrderFireAt(p, 10f);
                    mo.OrderMove(mo.Anchor + new Vector2(30f, 0f));
                }
                Next(); break;
            case 6:
                if (SimTime < _hT0 + 3) break;
                _coMortar.OrderFireAt(_coMortar.Anchor + new Vector2(500f, 0f), 20f);       // halts the march
                _coAlive = CountNear(_coAt);
                _coGround = Heights(_coMortar.Anchor + new Vector2(500f, 0f));
                Next(); break;
            case 7:
                if (_coMortar.ShotsFired == 0 && SimTime < _hT0 + 100) break;
                Check(SimTime - _hT0 > Mortar.SetUpS - 1f && _coMortar.ShotsFired > 0, $"mortars set up before firing ({SimTime - _hT0:F0} s)");
                _coShots = _coMortar.ShotsFired; Next(); break;
            case 8:
                if (SimTime < _hT0 + 60) break;
                {
                    int bombs = _coMortar.ShotsFired - _coShots, shots = _coSniper.RoundsFired - _coMark, killed = _coAlive - CountNear(_coAt);
                    {
                        var now = Heights(_coMortar.Anchor + new Vector2(500f, 0f));
                        float dug = 0f; for (int i = 0; i < now.Length; i++) dug = Mathf.Max(dug, _coGround[i] - now[i]);
                        Check(dug > 0.3f && dug < 3f, $"the bombs leave little craters (deepest {dug:F1} m)");
                    }
                    Check(bombs >= 11 && bombs <= 13, $"a team of two mortars: {bombs} bombs in a minute");
                    Check(shots >= 4 && shots <= 7 && killed >= shots - 2, $"snipers at 1,000 m: {shots} shots, {killed} killed");
                }
                // ---- snipers go into buildings
                _tBld = NearestFitting(_coSniper);
                _coSniper.CeaseFire(); _coSniper.PlaceAt(_tBld.DoorToward(_coSniper.Anchor), 0f);
                Check(_coSniper.OrderGarrison(_tBld), $"a sniper team can garrison {_tBld.DisplayName}");
                Next(); break;
            case 9:
                if (!_coSniper.InBuilding && SimTime < _hT0 + 60) break;
                Check(_coSniper.InBuilding, "and gets inside");
                _coMark = _coSniper.RoundsFired; _coSniper.OrderFireAt(_coSniper.Anchor + new Vector2(300f, 0f), 10f);
                Next(); break;
            case 10:
                if (SimTime < _hT0 + 40) break;
                Check(_coSniper.InBuilding && _coSniper.RoundsFired > _coMark, $"and shoots from the windows ({_coSniper.RoundsFired - _coMark} shots)");
                GD.Print($"[Check] companies done, failures={_tFails}");
                GetTree().Quit(); Next(); break;
        }
    }
}
