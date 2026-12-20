using System.Linq;
using Godot;

/// <summary>--mode=hubteams (on the generated level): a new hub brings its own distribution teams, and takes them with it.</summary>
public partial class Battle
{
    SupplyHub _htHub;

    void AutoHubTeams()
    {
        var sq = _tSquad;
        switch (_tStage)
        {
            case 0:
                Horde.SnagTestClear(); Vision.SetEnabled(false);
                Horde.Stats.SpeedMps = Horde.Stats.WanderSpeedMps = 0f;
                Check(!Units.Any(u => u is SupplyTeam), "no distribution teams at the start");
                sq.Ammo = sq.MaxAmmo * 0.5f;
                _htHub = SupplyHub.Create(sq.Anchor + new Vector2(-80f, 0f)); _htHub.Stock = 1000f;
                Next(); break;
            case 1:
                if (SimTime < _hT0 + 1) break;
                {
                    var teams = Units.OfType<SupplyTeam>().ToList();
                    Check(teams.Count == 2 && teams.All(t => t.Hub == _htHub && t.AliveSoldiers == 6 && t.Anchor.DistanceTo(_htHub.Pos) < 15f), "two teams step out of a new hub, already working for it");
                }
                Next(); break;
            case 2:
                if (sq.Ammo < sq.MaxAmmo * 0.75f && SimTime < _hT0 + 200) break;
                Check(sq.Ammo >= sq.MaxAmmo * 0.75f, $"and supply the company ({sq.StoreText} after {SimTime - _hT0:F0} s)");
                {
                    int men = Soldiers.AliveCount;
                    _htHub.Remove();
                    Check(!Units.Any(u => u is SupplyTeam) && Soldiers.AliveCount == men - 12, "removing the hub takes its teams with it");
                }
                Next(); break;
            case 3:
                if (SimTime < _hT0 + 5) break;
                Check(Result == Outcome.Running && Units.All(u => u.Ids.All(id => Soldiers.Units[Soldiers.UnitIdx[id]] == u)), "and the battle carries on");
                GD.Print($"[Check] hubteams done, failures={_tFails}");
                GetTree().Quit(); Next(); break;
        }
    }
}
