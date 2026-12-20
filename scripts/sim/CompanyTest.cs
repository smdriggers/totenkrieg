using System.Linq;
using Godot;

/// <summary>--mode=companies (on the generated level): the four kinds of infantry company and what sets them apart.</summary>
public partial class Battle
{
    Unit[] _co; int[] _coRounds; Wire _coWire; float _coAmmo;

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
                GD.Print($"[Check] companies done, failures={_tFails}");
                GetTree().Quit(); Next(); break;
        }
    }
}
