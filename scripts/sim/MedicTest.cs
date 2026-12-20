using System.Linq;
using Godot;

/// <summary>--mode=medics (on the generated level): flamethrowers, men going down, and the ambulance as a forward hospital.</summary>
public partial class Battle
{
    Ambulance _mdAmb; Flamethrower _mdFl; Casualties.Man _mdWell, _mdSick, _mdFar, _mdLate; int _mdAlive, _mdMark; float _mdAmmo;

    Casualties.Man MdDown(Unit u, Vector2 at, bool infected)
    {
        int id = u.Ids.First(i => Soldiers.Alive[i]);
        Fell(id);                                   // off the roll, whatever chance made of him
        return Casualties.Add(id, at, infected);
    }

    void AutoMedics()
    {
        var sq = _tSquad;
        switch (_tStage)
        {
            case 0:
                Horde.SnagTestClear(); Vision.SetEnabled(false);
                Horde.Stats.SpeedMps = Horde.Stats.WanderSpeedMps = 0f;
                // ---- what becomes of 200 men who go down
                {
                    var u = Units.FindAll(x => x is RifleSquad)[1];
                    int before = Casualties.All.Count;
                    foreach (var id in u.Ids)
                        for (int t = 0; t < 400 && Soldiers.Alive[id]; t++) { Soldiers.Hits[id] = 2; Soldiers.Wound(id, Rng, Horde); }
                    var down = Casualties.All.Skip(before).ToList();
                    int saveable = down.Count, sick = down.Count(m => m.Infected);
                    Check(saveable > 95 && saveable < 145 && sick > saveable * 0.35f && sick < saveable * 0.65f, $"of 200 downed, {200 - saveable} dead outright, {saveable} to be saved, {sick} of those infected");
                    foreach (var m in down) Casualties.Forget(m.Id);
                }
                _mdFl = (Flamethrower)Units.Find(u => u is Flamethrower); _mdAmb = (Ambulance)Units.Find(u => u is Ambulance);
                Check(_mdFl != null && _mdFl.AliveSoldiers == 2 && Units.FindAll(u => u is Flamethrower).Count == 2 && Units.FindAll(u => u is Ambulance).Count == 2, "two flamethrower teams of two, two ambulances");
                // ---- flame: zombies close in front, and some beyond reach
                {
                    var f = new Vector2(Mathf.Sin(_mdFl.Heading), Mathf.Cos(_mdFl.Heading));
                    var p = _mdFl.Anchor + f * 6f;
                    Horde.SpawnDisc(new Vector3(p.X, 0, p.Y), 1f, 20);
                    var far = _mdFl.Anchor + f * 25f;
                    Horde.SpawnDisc(new Vector3(far.X, 0, far.Y), 1f, 10);
                    for (int i = 0; i < 40; i++) Relief.AddPile(p.X, p.Y);
                    _mdAmmo = _mdFl.Ammo; _mdFl.OrderFireAtWill();
                }
                Next(); break;
            case 1:
                if (SimTime < _hT0 + 5) break;
                Check(_mdFl.Burned >= 18 && _mdFl.Burned <= 20, $"the flame kills the zombies within 10 m ({_mdFl.Burned} of 20, none beyond)");
                Check(_mdFl.Ammo < _mdAmmo, $"and burns fuel ({(_mdAmmo - _mdFl.Ammo) / 60f:F0} supplies)");
                _mdFl.CeaseFire(); Horde.SnagTestClear();
                // ---- the hospital, with a well man, an infected one and two out of reach
                _mdAlive = sq.AliveSoldiers;
                _mdAmb.Deploy();
                Check(_mdAmb.Deployed, "an ambulance deploys as a forward hospital");
                _mdWell = MdDown(sq, _mdAmb.Anchor + new Vector2(40f, 0f), false);
                _mdSick = MdDown(sq, _mdAmb.Anchor + new Vector2(0f, 30f), true);
                _mdFar = MdDown(sq, _mdAmb.Anchor + new Vector2(700f, 0f), false);
                _mdLate = MdDown(sq, _mdAmb.Anchor + new Vector2(600f, 0f), true);
                _mdMark = Casualties.Turned; Next(); break;
            case 2:
                if (SimTime < _hT0 + 58) break;
                Check(_mdWell.Ward == _mdAmb, "the well man is carried in");
                Check(_mdSick.Gone && Casualties.Euthanized == 1, "the infected man is carried in and put down");
                Check(!_mdLate.Gone && Casualties.Turned == _mdMark, "an infected man nobody can reach is still lying after 58 s");
                Check(_mdAmb.Ammo == 200f - Ambulance.HealCost - Ambulance.PutDownCost, $"treating them took {200f - _mdAmb.Ammo:F0} of its 200 supplies");
                Next(); break;
            case 3:
                if (SimTime < _hT0 + 4) break;
                Check(_mdLate.Gone && Casualties.Turned == _mdMark + 1, "and at a minute he gets up a zombie");
                Next(); break;
            case 4:
                if (SimTime < _hT0 + 250) break;
                Check(Casualties.Healed == 1 && _mdWell.Gone && sq.AliveSoldiers == _mdAlive - 3 && RollsConsistent(), $"healed in four minutes and back with his company ({sq.AliveSoldiers} of {_mdAlive})");
                Check(_mdFar.Gone && Casualties.Died >= 1, "the man out of reach dies at five minutes");
                // ---- with nothing left, a man brought in waits
                _mdAmb.Ammo = 0f;
                _mdWell = MdDown(sq, _mdAmb.Anchor + new Vector2(30f, 0f), false);
                Casualties.Admit(_mdWell, _mdAmb);
                Next(); break;
            case 5:
                if (SimTime < _hT0 + 30) break;
                Check(!_mdWell.Paid && _mdWell.Left == Casualties.HealS && _mdAmb.Waiting == 1, "out of supplies, he waits untreated");
                {
                    var truck = Units.Find(u => u is SupplyTruck);
                    truck.PlaceAt(_mdAmb.Anchor + new Vector2(0f, 25f), 0f);
                }
                Next(); break;
            case 6:
                if (SimTime < _hT0 + 40) break;
                Check(_mdWell.Paid && _mdWell.Left < Casualties.HealS && _mdAmb.Ammo > 0f, $"a truck refills it and treatment starts ({_mdAmb.StoreText})");
                _mdAmb.OrderMove(_mdAmb.Anchor + new Vector2(20f, 0f));
                Check(!_mdAmb.Deployed, "a move order packs the hospital up");
                GD.Print($"[Check] medics done, failures={_tFails}");
                GetTree().Quit(); Next(); break;
        }
    }
}
