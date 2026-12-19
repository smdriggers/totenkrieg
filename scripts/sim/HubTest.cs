using System.Collections.Generic;
using System.Linq;
using Godot;

/// <summary>
/// --mode=hubs: forward supply hubs, truck loops and distribution teams. The player's side goes through simulated keys and clicks. All but
/// one zombie are removed first. Supply is counted throughout: nothing may appear or vanish except at the depot and into ammunition.
/// </summary>
public partial class Battle
{
    SupplyHub _h1, _h2; SupplyTruck _hT1, _hT2; SupplyTeam _hA, _hB; Unit _hFar, _hMg; Building _hBld;
    readonly Vector2 _hAt = new(-4500f, -100f);
    float _hSum, _hMaxCargo; double _hT0; int _hShot; bool _hBad, _hGaveMoving, _hSpread; int _hTrips;

    void Key(Key k, bool ctrl = false)
    {
        foreach (var down in new[] { true, false }) GetViewport().PushInput(new InputEventKey { Keycode = k, Pressed = down, CtrlPressed = ctrl }, true);
    }
    Vector2 ScreenOf(Vector2 p) => GetViewport().GetCamera3D().UnprojectPosition(new Vector3(p.X, Terrain.HeightAt(p.X, p.Y), p.Y));
    void Look(Vector2 p) => GetNode<RtsCamera>("CameraRig").FocusOn(new Vector3(p.X, 0f, p.Y));
    /// <summary>Supply on hubs and aboard teams, plus all ammunition at its supply cost.</summary>
    float SupplyForward() => SupplyHub.All().Sum(h => h.Stock) + Units.OfType<SupplyTeam>().Sum(t => t.Cargo) + Units.Where(u => u.Armed).Sum(u => u.Ammo * u.Stats.SupplyPerRound);
    /// <summary>True if c was moving at this look and the last one, yet its cargo changed in between. (A stop takes longer than one look.)</summary>
    bool CargoChangedMoving(SupplyCarrier c)
    {
        bool moving = c.Order == OrderKind.Move;
        bool bad = _hLook.TryGetValue(c, out var was) && was.moving && moving && was.cargo != c.Cargo;
        if (bad) GD.Print($"[H] t={SimTime:F1} {c.UnitName} cargo {was.cargo} -> {c.Cargo} while moving");
        _hLook[c] = (moving, c.Cargo);
        return bad;
    }
    readonly Dictionary<SupplyCarrier, (bool moving, float cargo)> _hLook = new();
    void Next() { _tStage++; _hT0 = SimTime; }

    Unit[] _tie;

    void AutoHubs()
    {
        var ui = GetNode<PlayerController>("Player");
        if (GetWindow().Size.X < 1600) { GetWindow().Size = new Vector2I(1600, 900); return; }
        switch (_tStage)
        {
            case 0:
            {
                Horde.SnagTestClear();
                var trucks = Units.OfType<SupplyTruck>().ToList(); var teams = Units.OfType<SupplyTeam>().ToList();
                Check(trucks.Count == 6 && teams.Count == 6, $"the level has {trucks.Count} trucks and {teams.Count} distribution teams");
                Check(trucks.TrueForAll(t => t.AtDepot() != null && t.Cargo == 20000f), "every truck starts full, at the depot");
                _hT1 = trucks[0]; _hT2 = trucks[1]; _hA = teams[0]; _hB = teams[1];
                _hA.OrderFireAtWill(); _hA.OrderDigIn();
                Check(_hA.Cargo == 3000f && _hA.Order == OrderKind.Idle && _hA.Fire == FireOrder.HoldFire && !_hA.CanSplit, "a team carries 3,000 and can't fire or dig");
                Check(SupplyHub.Problem(new Vector2(-4930f, 10f)) != null, "no hub beside the depot");
                var b = GetTree().GetNodesInGroup("buildings").Cast<Building>().First();
                Check(SupplyHub.Problem(new Vector2(b.GlobalPosition.X, b.GlobalPosition.Z)) != null, "no hub inside a building");
                Look(_hAt); Next(); break;
            }
            case 1: Key(Godot.Key.B); Click(ScreenOf(_hAt)); Next(); break;
            case 2:
                _h1 = SupplyHub.Near(_hAt, 5f);
                Check(_h1 != null && _h1.Stock == 0f && SupplyHub.All().Count() == 1, $"B and a click mark an empty hub there ({_h1?.HubName})");
                if (_h1 == null) { GetTree().Quit(); return; }
                Look(_hT1.Anchor); Next(); break;
            case 3: Click(ScreenOf(_hT1.Anchor)); Key(Godot.Key.L); Look(_hAt); Next(); break;
            case 4: Check(ui.Selection.Count == 1 && ui.Selection[0] == _hT1, "truck selected"); Click(ScreenOf(_hAt)); Next(); break;
            case 5:
                Check(_hT1.Hub == _h1 && ui.Selection.Count == 1 && SupplyHub.All().Count() == 1, "L and a click on the hub start the truck's loop");
                _hT2.Assign(_h1);
                Key(Godot.Key.A, true);
                Check(ui.Selection.Count == Units.Count - 2 && !ui.Selection.Contains(_hT1), "Ctrl+A leaves out the trucks that are working");
                _hSum = SupplyForward(); Next(); break;
            case 6:     // two trucks, two trips each
                if (CargoChangedMoving(_hT1) || CargoChangedMoving(_hT2)) _hBad = true;
                if ((_hT1.Trips < 2 || _hT2.Trips < 2) && SimTime < _hT0 + 900) break;
                Check(_hT1.Trips >= 2 && _hT2.Trips >= 2, $"two trucks made two trips each on their own in {SimTime - _hT0:F0} s");
                Check(!_hBad, "nothing loaded or unloaded on the move");
                _hSum = _h1.Stock; Next(); break;
            case 7:
                // stop them wherever they are; only whole steps of unloading may have been added since
                _hT1.OrderMove(new Vector2(-4600f, 40f)); _hT2.OrderMove(new Vector2(-4600f, 60f));
                Check(!_hT1.Working && !_hT2.Working, "a move order ends the loop");
                Check(Mathf.Abs(_h1.Stock - 80000f) < 1f, $"four truckloads on the pile ({_h1.Stock:F0})");
                Next(); break;
            case 8:     // dropping a load somewhere starts a new pile there
                if ((!_hT1.Stopped || !_hT2.Stopped) && SimTime < _hT0 + 200) break;
                _hT1.Cargo = 20000f; _hT2.Cargo = 5000f; _hSum = SupplyForward();
                Check(_hT1.OrderUnloadHere() == null, "unload here accepted");
                _h2 = SupplyHub.Near(_hT1.Anchor, 1f);
                Check(_h2 != null && _h2 != _h1 && _hT2.OrderUnloadHere() == null && SupplyHub.All().Count() == 2, "it starts a second hub; a truck 20 m away uses the same one");
                Next(); break;
            case 9:
                if ((_hT1.Cargo > 0f || _hT2.Cargo > 0f) && SimTime < _hT0 + 60) break;
                Check(Mathf.Abs(_h2.Stock - 25000f) < 1f && Mathf.Abs(SupplyForward() - _hSum - 25000f) < 4f, $"both loads are on the new pile ({_h2.Stock:F0}) after {SimTime - _hT0:F0} s");
                Check(_hT1.OrderUnloadHere() != null, "an empty truck has nothing to unload");
                // ---- distribution
                _tSquad.Ammo = _tSquad.MaxAmmo * 0.1f; _hMg = Units.FindAll(u => u is MgTeam)[1]; _hMg.Ammo = 200f;
                _hFar = Units.Find(u => u is ArtilleryGun); _hFar.Ammo = 5f;
                Check(_hFar.DistanceToSoldiers(_h1.Pos) > 400f, "gun A1 is outside the hub's area");
                _hA.Cargo = 0f; _hB.Cargo = 0f;
                _hSum = SupplyForward(); _hA.Assign(_h1); _hB.Assign(_h1);
                _hSpread = false; _hBad = false; _hLook.Clear(); Next(); break;
            case 10:
                // with --shot=path (needs a window): pictures of a working team and of placing a hub
                if (_shotPath != null && _hShot < 6 && SimTime > _hT0 + 40 + _hShot * 2)
                {
                    if (_hShot == 0) Look(_hA.Anchor); else if (_hShot == 1) Click(ScreenOf(_hA.Anchor));
                    else if (_hShot == 3) GetViewport().GetTexture().GetImage().SavePng($"{_shotPath}_team.png");
                    else if (_hShot == 4) { Look(_hAt + new Vector2(20f, 0f)); Key(Godot.Key.B); }
                    else if (_hShot == 5) { GetViewport().GetTexture().GetImage().SavePng($"{_shotPath}_place.png"); Key(Godot.Key.Escape); }
                    _hShot++;
                }
                foreach (var t in new[] { _hA, _hB })
                {
                    if (CargoChangedMoving(t)) _hGaveMoving = true;
                    _hMaxCargo = Mathf.Max(_hMaxCargo, t.Cargo);
                }
                if (_hA.Delivering != null && _hB.Delivering != null && _hA.Delivering != _hB.Delivering) _hSpread = true;
                if (Mathf.Abs(SupplyForward() - _hSum) > 20f) _hBad = true;
                if ((_tSquad.StoreLeft < 0.8f || _hMg.StoreLeft < 0.8f) && SimTime < _hT0 + 1500) break;
                _hTrips = _hA.Trips + _hB.Trips;
                Check(_tSquad.StoreLeft >= 0.8f && _hMg.StoreLeft >= 0.8f, $"two teams filled Squad 1 to {_tSquad.StoreLeft:P0} and {_hMg.UnitName} to {_hMg.StoreLeft:P0} in {SimTime - _hT0:F0} s");
                Check(_hTrips >= 5, $"going back and forth ({_hTrips} trips)");
                Check(_hSpread, "they split up between the two units");
                Check(_hMaxCargo <= 3000f && !_hGaveMoving, "never more than a full cart, nothing handed out on the move");
                Check(!_hBad, $"supply adds up: hub, carts and ammunition ({SupplyForward() - _hSum:F1} off)");
                Check(_hFar.Ammo == 5f, "the gun outside the area got nothing");
                Next(); break;
            case 11:    // nobody short any more: they wait at the hub, loaded
                if (SimTime < _hT0 + 200) break;
                Check(_hA.Stopped && _hB.Stopped && _hA.Cargo == 3000f && (_hA.Anchor - _h1.Pos).Length() < 30f && (_hB.Anchor - _h1.Pos).Length() < 30f, $"with nobody in need they wait at the hub, loaded ({_hA.WorkText()})");
                // a unit on the march
                _hMg.Ammo = 3000f; _hMg.OrderMove(_hMg.Anchor + new Vector2(60f, -160f)); Next(); break;
            case 12:
                if (_hMg.StoreLeft < 0.95f && SimTime < _hT0 + 400) break;
                Check(_hMg.StoreLeft >= 0.95f, $"a team caught up with {_hMg.UnitName} on the move ({_hMg.StoreText}, {SimTime - _hT0:F0} s)");
                // one that can't be caught for long: it leaves the area, so the team gives up and goes home
                _hMg.Ammo = 100f; _hMg.PlaceAt(new Vector2(-4300f, -100f), 0f); Next(); break;
            case 13:
                if (_hA.Delivering != _hMg && _hB.Delivering != _hMg && SimTime < _hT0 + 60) break;
                _hMg.PlaceAt(new Vector2(-3800f, -100f), 0f); _hSum = _hMg.Ammo; Next(); break;
            case 14:
                if (SimTime < _hT0 + 250) break;
                Check(_hA.Stopped && _hB.Stopped && (_hA.Anchor - _h1.Pos).Length() < 30f && (_hB.Anchor - _h1.Pos).Length() < 30f, "a unit that leaves the area isn't chased");
                // the pile runs out
                _h1.Stock = 100f; _hA.Cargo = _hB.Cargo = 0f; _tSquad.Ammo = 0f; Next(); break;
            case 15:
                if (SimTime < _hT0 + 250) break;
                Check(_h1.Stock < 1f && Mathf.Abs(_tSquad.Ammo - 100f) < 1f, $"they bring the last of it ({_tSquad.Ammo:F0} rounds)");
                Check(_hA.Working && _hA.Stopped && _hB.Stopped && _hA.HandingOut == 0f, $"then wait for trucks ({_hA.WorkText()})");
                Look(_hAt); Next(); break;
            case 16: Key(Godot.Key.B); Click(ScreenOf(_hAt)); Next(); break;
            case 17:
                Check(!SupplyHub.All().Contains(_h1) && SupplyHub.All().Count() == 1 && !_hA.Working && !_hB.Working, "B on an empty hub takes it away and its teams stop");
                Key(Godot.Key.B); Look(_h2.Pos); Next(); break;
            case 18:
                Click(ScreenOf(_h2.Pos)); Next(); break;
            case 19:
            {
                Check(SupplyHub.All().Contains(_h2), "a hub with supplies on it isn't removed");
                // ---- a garrison, far from any start position
                _hBld = NearestFitting(_hMg);
                var c = new Vector2(_hBld.GlobalPosition.X, _hBld.GlobalPosition.Z);
                _hMg.PlaceAt(_hBld.DoorToward(_hMg.Anchor), 0f); _hMg.OrderGarrison(_hBld); _hMg.Ammo = 100f;
                Vector2 at = default;
                for (int k = 0; k < 16; k++) { at = c + Vector2.FromAngle(k * 0.4f) * 120f; if (SupplyHub.Problem(at) == null) break; }
                _h1 = SupplyHub.Create(at); _h1.Stock = 50000f;
                _hA.PlaceAt(at + new Vector2(5f, 5f), 0f); _hA.Assign(_h1); Next(); break;
            }
            case 20:
                if ((!_hMg.InBuilding || _hMg.StoreLeft < 0.8f) && SimTime < _hT0 + 900) break;
                Check(_hMg.InBuilding && _hMg.StoreLeft >= 0.8f, $"{_hMg.UnitName} inside {_hBld.DisplayName} was supplied ({_hMg.StoreText}, {SimTime - _hT0:F0} s)");
                Check(SoldiersInside(_hA, _hBld) == 0, "the team stayed outside the building");
                // ---- a truck that is lost, and a target that is wiped out, don't break anything
                _hT1.Assign(_h1); foreach (var id in _hT1.Ids) Fell(id);
                _hMg.Ammo = 0f; _hTrips = _hA.Trips; Next(); break;
            case 21:
                if (_hA.Delivering != _hMg && SimTime < _hT0 + 200) break;
                foreach (var id in _hMg.Ids) Fell(id);
                Next(); break;
            case 22:
                if (SimTime < _hT0 + 200) break;
                Check(_hA.Working && _hA.Delivering == null && _hA.Stopped && (_hA.Anchor - _h1.Pos).Length() < 30f, "the team comes back when the unit it was going to is wiped out");
                Check(_h1.Workers<SupplyTruck>() == 0 && _h1.Workers<SupplyTeam>() == 1, "a lost truck no longer counts at the hub");
                // ---- a hub reserved for two squads
                _tie = Units.FindAll(u => u is RifleSquad && !u.IsDetachment).Skip(1).Take(3).ToArray();
                foreach (var u in Units) u.Ammo = u.MaxAmmo;
                _h1 = SupplyHub.Create(_hAt); _h1.Stock = 100000f;
                _hA.PlaceAt(_hAt + new Vector2(8f, 0f), 0f); _hB.PlaceAt(_hAt + new Vector2(-8f, 0f), 0f);
                for (int i = 0; i < 3; i++) _tie[i].PlaceAt(_hAt + new Vector2(-100f, -90f + i * 90f), 0f);
                Look(_hAt); Next(); break;
            case 23:
                Click(ScreenOf(_tie[0].Anchor)); Key(Godot.Key.K); Click(ScreenOf(_hAt)); Next(); break;
            case 24:
                Check(_h1.Restricted && _h1.IsTied(_tie[0]) && !_h1.Serves(_tie[1]), $"K and a click reserve the hub for the selected squad ({_h1.TiedText()})");
                Click(ScreenOf(_tie[1].Anchor)); Key(Godot.Key.K); Click(ScreenOf(_hAt)); Next(); break;
            case 25:
                Check(_h1.IsTied(_tie[0]) && _h1.IsTied(_tie[1]) && !_h1.IsTied(_tie[2]), $"a second squad is added to it ({_h1.TiedText()})");
                // the squad that isn't on the list is the emptiest, and stands right against one that is
                _tie[2].PlaceAt(_tie[1].Anchor + new Vector2(0f, 12f), 0f);
                _tie[0].Ammo = _tie[1].Ammo = 6000f; _tie[2].Ammo = 10f;
                _hA.Assign(_h1); _hB.Assign(_h1); Next(); break;
            case 26:
                if ((_tie[0].StoreLeft < 0.8f || _tie[1].StoreLeft < 0.8f) && SimTime < _hT0 + 900) break;
                Check(_tie[0].StoreLeft >= 0.8f && _tie[1].StoreLeft >= 0.8f, $"the two reserved squads were supplied in {SimTime - _hT0:F0} s");
                Check(_tie[2].Ammo == 10f, $"the third got nothing, even standing beside one of them ({_tie[2].StoreText})");
                Next(); break;
            case 27:
                if (SimTime < _hT0 + 150) break;
                Check(_tie[2].Ammo == 10f && _hA.Stopped && _hB.Stopped, $"the teams wait rather than go to it ({_hA.WorkText()})");
                _h1.Tie(_tie[2]); Next(); break;
            case 28:
                if (_tie[2].Ammo < 1000f && SimTime < _hT0 + 300) break;
                Check(_tie[2].Ammo >= 1000f, $"specified later, it is supplied too ({_tie[2].StoreText})");
                // ---- splitting, rejoining, untying
                _h1.Untie(_tie[2]); _h1.Untie(_tie[1]);
                _tDet = _tie[0].Split(50);
                Check(_h1.IsTied(_tDet) && _h1.Serves(_tDet) && !_h1.Serves(_tie[1]), "a detachment stays on its company's hub");
                _h1.Untie(_tie[0]);
                Check(_h1.Restricted && !_h1.Serves(_tie[0]), "the company can be taken off and the detachment left on");
                _tDet.OrderRejoin(); Next(); break;
            case 29:
                if (Units.Contains(_tDet) && SimTime < _hT0 + 60) break;
                Check(_h1.Restricted && _h1.IsTied(_tie[0]) && !_h1.Serves(_tie[1]), "when it rejoins, the company takes its place; the hub isn't opened to all");
                Look(_tie[0].Anchor); Next(); break;
            case 30: Click(ScreenOf(_tie[0].Anchor)); Key(Godot.Key.K); Look(_hAt); Next(); break;
            case 31: Click(ScreenOf(_hAt)); Next(); break;
            case 32:
                Check(!_h1.Restricted && _h1.Serves(_tie[2]), "K again takes the last squad off, and the hub is for everyone");
                _h1.Tie(_tie[1]); foreach (var id in _tie[1].Ids) Fell(id); Next(); break;
            case 33:
                if (SimTime < _hT0 + 2) break;
                Check(_h1.Restricted && !_h1.Serves(_tie[0]) && !_h1.Tied.Any(), $"a wiped-out squad doesn't open the hub to others ({_h1.TiedText()})");
                _h1.Tie(_tie[0]); _h1.Untie(_tie[0]);
                Check(!_h1.Restricted, "tying and untying another squad opens it again");
                GD.Print($"[Check] hubs done, failures={_tFails}");
                GetTree().Quit(); Next(); break;
        }
    }
}
