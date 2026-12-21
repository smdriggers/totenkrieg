using System.Linq;
using Godot;

/// <summary>--mode=combat (on the generated level): shots from many men with kills counted, shells knocking zombies down, a team
/// handing out until empty, a hub being moved and a unit on foot leaving a track.</summary>
public partial class Battle
{
    int _cbZombies;
    SupplyHub _cbHub; Unit _cbSq2; Vector2 _cbAt, _cbFrom;

    void AutoCombat()
    {
        var sq = _tSquad;
        switch (_tStage)
        {
            case 0:
                foreach (var n in GetTree().GetNodesInGroup("zombie_spawners")) n.RemoveFromGroup("zombie_spawners");     // nobody new walks in
                Horde.SnagTestClear(); Vision.SetEnabled(false);
                Horde.Stats.SpeedMps = Horde.Stats.WanderSpeedMps = 0f;
                foreach (var o in Units) o.CeaseFire();
                _cbAt = sq.Anchor + ClearWay(sq.Anchor) * 100f;
                for (int k = 0; k < 40; k++) Horde.SpawnDisc(new Vector3(_cbAt.X, 0, _cbAt.Y), 15f, 1);
                _cbZombies = Horde.Alive;
                sq.OrderFireAtWill();
                Next(); break;
            case 1:
                if (SimTime < _hT0 + 40 && Horde.Alive > 0) break;
                Check(sq.Kills > 0 && sq.Kills == _cbZombies - Horde.Alive, $"the squad's kills are counted ({sq.Kills} of {_cbZombies}, {Horde.Alive} left)");
                Check(sq.RoundsFired > 0, $"{sq.RoundsFired} rounds fired");
                sq.CeaseFire(); Horde.SnagTestClear();
                {
                    // shells on a clump: whatever they hit goes down to crawl rather than dying
                    var gun = Units.First(u => u is ArtilleryGun);
                    _cbAt = gun.Anchor + new Vector2(600f, 0f);
                    for (int k = 0; k < 300; k++) Horde.SpawnDisc(new Vector3(_cbAt.X, 0, _cbAt.Y), 20f, 1);
                    gun.OrderFireAt(_cbAt);
                }
                Next(); break;
            case 2:
                if (SimTime < _hT0 + 25) break;
                {
                    var hit = new System.Collections.Generic.List<int>(); Horde.InRadius(_cbAt, 80f, hit);
                    int down = hit.Count(Horde.IsCrawler), shellKills = Units.Where(u => u is ArtilleryGun).Sum(u => u.Kills);
                    Check(down > 0, $"shells leave crawlers ({down} crawling, {hit.Count - down} standing, {300 - Horde.Alive} dead, {shellKills} of them credited to guns)");
                }
                foreach (var o in Units) o.CeaseFire();
                Horde.SnagTestClear();
                // one squad nearly empty, its neighbour only a little short
                _cbSq2 = Units.Where(u => u is RifleSquad).ElementAt(1);
                _cbHub = SupplyHub.Create(sq.Anchor + new Vector2(-80f, 0f)); _cbHub.Stock = 1000f;
                _cbSq2.PlaceAt(sq.Anchor + new Vector2(0f, 120f), 0f);
                foreach (var u in Units) if (u.UsesSupplies && u != sq) u.Ammo = u.MaxAmmo;
                sq.Ammo = sq.MaxAmmo - 85f * sq.Stats.RoundsPerSupply;       // one load covers it, with some over
                _cbSq2.Ammo = _cbSq2.MaxAmmo * 0.9f;
                Next(); break;
            case 3:
                if (_cbSq2.Ammo < _cbSq2.MaxAmmo * 0.9f + 1f && SimTime < _hT0 + 400) break;
                Check(_cbSq2.Ammo >= _cbSq2.MaxAmmo * 0.9f + 1f, $"with supplies left over, a squad that was only 10% short is given some ({_cbSq2.StoreText} after {SimTime - _hT0:F0} s)");
                {
                    _cbFrom = _cbHub.Pos;
                    var to = _cbFrom + new Vector2(-60f, 30f);
                    Check(_cbHub.MoveProblem(to) == null, $"the hub can move there ({_cbHub.MoveProblem(to)})");
                    _cbHub.MoveTo(to); _cbAt = to;
                }
                Next(); break;
            case 4:
            {
                var teams = Units.OfType<SupplyTeam>().Where(t => t.Hub == _cbHub).ToList();
                if (SimTime < _hT0 + 200 && !teams.All(t => t.Anchor.DistanceTo(_cbAt) < 35f)) break;
                Check(_cbHub.Pos.DistanceTo(_cbAt) < 0.1f && teams.Count == 2 && teams.All(t => t.Anchor.DistanceTo(_cbAt) < 35f), $"its teams follow it to the new place ({string.Join("; ", teams.Select(t => $"{t.Anchor.DistanceTo(_cbAt):F0} m off, {t.WorkText()}"))})");
                _cbFrom = sq.Anchor; _cbAt = sq.Anchor + new Vector2(-60f, -60f);
                sq.OrderMove(_cbAt);
                Next(); break;
            }
            case 5:
            {
                if (SimTime < _hT0 + 120 && sq.Order == OrderKind.Move) break;
                var mid = (_cbFrom + _cbAt) * 0.5f; float most = 0f;
                for (int j = -10; j <= 10; j++) for (int i = -10; i <= 10; i++) most = Mathf.Max(most, Wear.At(mid.X + i * 2f, mid.Y + j * 2f));
                Check(most > 0.02f, $"a squad marching across leaves a track (wear {most:P1})");
                {
                    // where the ground folds there are places a standing zombie would be seen and a crawling one not
                    Vision.SetEnabled(true); Vision.UpdateNow(Units, Soldiers);
                    int stand = 0, hidden = 0;
                    foreach (var u in Units)
                        for (float z = -600f; z <= 600f; z += 10f)
                            for (float x = -600f; x <= 600f; x += 10f)
                                if (Vision.IsVisible(u.Anchor.X + x, u.Anchor.Y + z)) { stand++; if (!Vision.IsVisible(u.Anchor.X + x, u.Anchor.Y + z, true)) hidden++; }
                    Check(stand > 0 && hidden > 0, $"crawlers are harder to spot ({hidden} of {stand} places seen for a standing zombie hide a crawling one)");
                    var amb = (Ambulance)Units.First(u => u is Ambulance);
                    amb.Deploy();
                    Check(amb.Deployed && amb.SoldierCount == 14, $"a forward hospital with {(amb.SoldierCount - 2) / 2} stretcher parties");
                    // our own shell on a squad, on a man already down and on a hub
                    var gs = Units.First(u => u is ArtilleryGun).Stats;
                    var at = sq.NearestSoldier(sq.Anchor);
                    int up = sq.Ids.Count(i => Soldiers.Alive[i]);
                    ShellOwnSide(at, gs);
                    int left = sq.Ids.Count(i => Soldiers.Alive[i]);
                    Check(left < up, $"a shell among a squad puts {up - left} of its men down");
                    int lying = Casualties.All.Count, died = Casualties.Died;
                    for (int k = 0; k < 5; k++) ShellOwnSide(at, gs);
                    Check(lying == 0 || Casualties.Died > died, $"and kills men already lying there ({Casualties.Died - died} of them)");
                    float stock = _cbHub.Stock = 1000f;
                    ShellOwnSide(_cbHub.Pos, gs);
                    Check(_cbHub.Stock < stock, $"a shell on a hub destroys some of its pile ({stock - _cbHub.Stock:F0} of {stock:F0})");
                }
                GD.Print($"[Check] combat done, failures={_tFails}");
                GetTree().Quit(); Next(); break;
            }
        }
    }
}
