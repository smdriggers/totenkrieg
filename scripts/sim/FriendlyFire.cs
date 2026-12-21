using System.Collections.Generic;
using Godot;

/// <summary>Shells and mortar bombs don't care whose side they land on.</summary>
public partial class Battle
{
    const float HubLossShell = 0.25f, HubLossBomb = 0.1f;      // PLACEHOLDER: share of a pile a hit destroys
    const float HubSizeM = 4f;                                  // how far the pile reaches from its middle
    const double WarnEveryS = 8.0;
    readonly Dictionary<Unit, double> _warned = new();

    /// <summary>Your own side under a burst at p: men on their feet (in the open, or less likely in a trench or building),
    /// men lying wounded, patients in a forward hospital and supplies piled on a hub.</summary>
    public void ShellOwnSide(Vector2 p, UnitStats gun)
    {
        float r = gun.BlastRadiusM, r2 = r * r, chance = gun.BlastKillChance;
        var hurt = new HashSet<Unit>();
        for (int i = 0; i < Soldiers.Count; i++)
        {
            if (!Soldiers.Alive[i]) continue;
            float dx = Soldiers.X[i] - p.X, dz = Soldiers.Z[i] - p.Y;
            if (dx * dx + dz * dz <= r2 && Soldiers.Shell(i, chance, Rng)) hurt.Add(Soldiers.Units[Soldiers.UnitIdx[i]]);
        }
        Casualties.Shell(p, r, chance, Rng);
        foreach (var h in SupplyHub.All())
        {
            if (h.Stock < SupplyHub.Least || (h.Pos - p).Length() > r + HubSizeM) continue;
            float lost = h.Take(h.Stock * (gun.BlastWrecks ? HubLossShell : HubLossBomb));
            Notify($"{h.HubName} shelled: {lost:N0} supplies lost");
        }
        foreach (var u in hurt)
        {
            if (_warned.TryGetValue(u, out var at) && SimTime < at + WarnEveryS) continue;
            _warned[u] = SimTime;
            Notify($"Friendly fire on {u.UnitName}");
        }
    }
}
