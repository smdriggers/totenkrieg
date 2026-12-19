using System.Linq;
using Godot;

/// <summary>--mode=runners: units that run dry fetch ammunition from the nearest hub. All but one zombie are removed first.</summary>
public partial class Battle
{
    Unit _rSq, _rMg, _rGun, _rDet; SupplyHub _rNear, _rFar; float _rStock; int _rMax, _rN;
    float _rHome;       // how far the men who stayed got from their places

    /// <summary>A spot r metres from b where a hub can go.</summary>
    static Vector2 OpenGround(Building b, float r)
    {
        var c = new Vector2(b.GlobalPosition.X, b.GlobalPosition.Z); Vector2 at = default;
        for (int k = 0; k < 16; k++) { at = c + Vector2.FromAngle(k * 0.4f) * r; if (SupplyHub.Problem(at) == null) break; }
        return at;
    }

    void AutoRunners()
    {
        switch (_tStage)
        {
            case 0:
                Horde.SnagTestClear();
                _rSq = _tSquad; _rMg = _tMg; _rGun = Units.Find(u => u is ArtilleryGun);
                _rSq.Ammo = _rMg.Ammo = _rGun.Ammo = 0f; Next(); break;
            case 1:
                if (SimTime < _hT0 + 5) break;
                Check(_rSq.RunnersOut + _rMg.RunnersOut + _rGun.RunnersOut == 0, "no hub: nobody goes");
                _rNear = SupplyHub.Create(_rSq.Anchor + new Vector2(120f, 0f)); _rFar = SupplyHub.Create(_rSq.Anchor + new Vector2(400f, 0f));
                Next(); break;
            case 2:
                if (SimTime < _hT0 + 5) break;
                Check(_rSq.RunnersOut == 0, "empty hubs: nobody goes");
                _rFar.Stock = 50000f; _rNear.Stock = 50000f; _rNear.Tie(_rGun); Next(); break;
            case 3:
                if (SimTime < _hT0 + 3) break;
                Check(_rSq.RunnersOut == 12 && _rMg.RunnersOut == 1 && _rGun.RunnersOut == 2, $"a third of each, at most 12: squad of 200 sends {_rSq.RunnersOut}, MG team of 4 {_rMg.RunnersOut}, gun crew of 6 {_rGun.RunnersOut}");
                Check(_rSq.AliveSoldiers == 200, "they stay on the squad's roll"); Next(); break;
            case 4:
                _rMax = Mathf.Max(_rMax, _rSq.RunnersOut);
                for (int k = 0; k < _rSq.Ids.Length; k++)
                    if (!_rSq.IsRunner(_rSq.Ids[k]) && _rSq.RunnersOut == 12) _rHome = Mathf.Max(_rHome, (new Vector2(Soldiers.X[_rSq.Ids[k]], Soldiers.Z[_rSq.Ids[k]]) - _rSq.PlaceOf(k)).Length());
                if (_rSq.RunnersOut + _rMg.RunnersOut + _rGun.RunnersOut > 0 && SimTime < _hT0 + 600) break;
                Check(_rSq.Ammo == 3600f && _rMg.Ammo == 500f && _rGun.Ammo == 8f, $"back with 300 rounds a man, 500 for the MG, 4 shells each for the gun (squad {_rSq.Ammo}, MG {_rMg.Ammo}, gun {_rGun.Ammo}) after {SimTime - _hT0:F0} s");
                Check(_rNear.Stock == 50000f - 200f && _rFar.Stock == 50000f - 4100f, $"the gun's came from the nearer hub, tied to it, the others' from the next ({_rNear.Stock:F0}, {_rFar.Stock:F0})");
                Check(_rHome < 2f, $"the other 188 stood still ({_rHome:F1} m)");
                Next(); break;
            case 5:
                if (SimTime < _hT0 + 20) break;
                {
                    float off = 0f; for (int k = 0; k < _rSq.Ids.Length; k++) off = Mathf.Max(off, (new Vector2(Soldiers.X[_rSq.Ids[k]], Soldiers.Z[_rSq.Ids[k]]) - _rSq.PlaceOf(k)).Length());
                    Check(off < 2f && _rSq.RunnersOut == 0, $"the runners are back in their places ({off:F1} m) and none go while there is ammunition");
                }
                // ---- losses, a march and a split while they are out
                _rNear.Untie(_rGun); _rSq.Ammo = 0f; Next(); break;
            case 6:
                if (_rSq.RunnersOut == 0) break;
                foreach (var id in _rSq.Ids.Where(_rSq.IsRunner).Take(4).ToList()) Fell(id);
                _rSq.OrderMove(_rSq.Anchor + new Vector2(-60f, -120f));
                _rDet = _rSq.Split(190);        // 196 left, 8 of them out: two of those have to change units
                _rN = 0; Next(); break;
            case 7:
                if (_rN == 0)       // a step later: the fallen are off the list
                {
                    _rN = 1;
                    Check(_rDet != null && _rSq.RunnersOut == 6 && _rDet.RunnersOut == 2, $"4 lost; after a split the others run on, each for his own unit ({_rSq.RunnersOut} + {_rDet?.RunnersOut})");
                }
                if (_rSq.RunnersOut + _rDet.RunnersOut > 0 && SimTime < _hT0 + 400) break;
                Check(_rSq.Ammo > 0f && _rDet.Ammo > 0f && RollsConsistent(), $"both got their ammunition ({_rSq.StoreText}, {_rDet.StoreText})");
                Check(_rDet.Ammo == 600f && _rSq.Ammo == _rSq.MaxAmmo, "two loads for the one, no more than it can hold for the other, nothing from the fallen");
                // ---- rejoining while out
                _rDet.OrderMove(_rDet.Anchor + new Vector2(0f, 60f)); _rDet.Ammo = 0f; Next(); break;
            case 8:
                if (_rDet.RunnersOut == 0) break;
                _rN = _rDet.RunnersOut; _rDet.OrderRejoin(); Next(); break;
            case 9:
                if (Units.Contains(_rDet) && SimTime < _hT0 + 200) break;
                Check(!Units.Contains(_rDet) && _rSq.AliveSoldiers == 196 && RollsConsistent(), $"a detachment can rejoin with {_rN} runners out ({_rSq.RunnersOut} still on the way)");
                Next(); break;
            case 10:
                if (_rSq.RunnersOut > 0 && SimTime < _hT0 + 300) break;
                Check(_rSq.RunnersOut == 0 && _rSq.Ammo > 0f, $"and they all come home to the company ({_rSq.StoreText})");
                // ---- a garrison
                _tBldMg = NearestFitting(_rMg);
                _rMg.PlaceAt(_tBldMg.DoorToward(_rMg.Anchor), 0f); _rMg.OrderGarrison(_tBldMg); Next(); break;
            case 11:
                if (!_rMg.InBuilding && SimTime < _hT0 + 100) break;
                foreach (var h in SupplyHub.All().ToList()) h.Remove();
                _rNear = SupplyHub.Create(OpenGround(_tBldMg, 120f)); _rNear.Stock = 300f;
                _rMg.Ammo = 0f; Next(); break;
            case 12:
                if ((_rMg.Ammo == 0f || _rMg.RunnersOut > 0) && SimTime < _hT0 + 200) break;
                Check(_rMg.Ammo == 300f && _rNear.Stock == 0f, $"a garrison's runner brings what is left on the pile ({_rMg.StoreText})");
                Next(); break;
            case 13:
                if (SimTime < _hT0 + 30) break;
                Check(_rMg.InBuilding && SoldiersInside(_rMg, _tBldMg) == 4, $"and goes back in ({SoldiersInside(_rMg, _tBldMg)}/4 inside)");
                // ---- the last man stays, and a hub taken away under way sends them home
                _rFar = SupplyHub.Create(OpenGround(_tBldMg, 250f)); _rFar.Stock = 5000f;
                foreach (var id in _rGun.Ids.Take(5)) Fell(id);
                _rGun.Ammo = 0f; _rMg.Ammo = 0f; _rSq.Ammo = 1f;
                Next(); break;
            case 14:
                if (_rMg.RunnersOut == 0 && SimTime < _hT0 + 10) break;
                Check(_rMg.RunnersOut == 1, "with the near pile empty he goes to the next hub"); _tRounds = 0;
                foreach (var h in SupplyHub.All().ToList()) h.Remove();
                Next(); break;
            case 15:
                if (SimTime < _hT0 + 60) break;
                Check(_rGun.AliveSoldiers == 1 && _rGun.RunnersOut == 0, "a lone survivor stays with the gun");
                Check(_rMg.RunnersOut == 0 && _rMg.Ammo == 0f && SoldiersInside(_rMg, _tBldMg) == 4, "every hub taken away: the runner comes home with nothing");
                GD.Print($"[Check] runners done, failures={_tFails}");
                GetTree().Quit(); Next(); break;
        }
    }
}
