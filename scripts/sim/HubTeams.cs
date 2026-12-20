using System.Collections.Generic;
using System.Linq;
using Godot;

/// <summary>
/// Every hub marked or started in play gets its own distribution teams, who step out beside the pile already working for it.
/// They leave with the hub when it is removed. How many: SupplySettings.TeamsPerHub.
/// </summary>
public partial class Battle
{
    const int TeamMen = 6;
    readonly List<SupplyHub> _newHubs = new();      // made while units may be stepping: manned between their turns
    int _teamsMade;
    UnitStats _teamStats;
    /// <summary>A unit has left the battle without falling in with another.</summary>
    public event System.Action<Unit> Dismissed;

    public void QueueTeams(SupplyHub h) => _newHubs.Add(h);

    void ManHubs()
    {
        if (_newHubs.Count == 0) return;
        var parent = Units.Count > 0 ? Units[0].GetParent() : this;
        foreach (var h in _newHubs)
        {
            if (!IsInstanceValid(h) || h.IsQueuedForDeletion()) continue;
            for (int k = 0; k < SupplyHub.Settings.TeamsPerHub; k++)
            {
                _teamStats ??= GD.Load<UnitStats>("res://data/stats_supply_team.tres");
                var t = new SupplyTeam { Stats = _teamStats, UnitName = $"{h.HubName} Team {k + 1}", SoldierCount = TeamMen, Home = h };
                t.Name = $"HubTeam_{++_teamsMade}";
                t.Position = new Vector3(h.Pos.X + (k % 2 == 0 ? -5f : 5f), 0f, h.Pos.Y + 4f + k / 2 * 4f);
                parent.AddChild(t);
                t.Activate();
                t.Cargo = 0f;           // they load from the pile like anyone
                Units.Add(t);
                t.Assign(h);
            }
        }
        _newHubs.Clear();
    }

    /// <summary>The hub is going: so are the teams that came with it.</summary>
    public void DismissTeams(SupplyHub h)
    {
        _newHubs.Remove(h);
        foreach (var t in Units.OfType<SupplyTeam>().Where(t => t.Home == h).ToList())
        {
            foreach (var id in t.Ids) { Soldiers.Withdraw(id); Casualties.Forget(id); }
            Units.Remove(t);
            t.Leave();
            Dismissed?.Invoke(t);
        }
    }
}
