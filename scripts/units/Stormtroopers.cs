using Godot;

/// <summary>Elite shock troops in chainmail and leather, with MP18s. What sets them apart is in data/stats_stormtrooper.tres.</summary>
[Tool, GlobalClass]
public partial class Stormtroopers : RifleSquad
{
    protected override Unit NewDetachment() => new Stormtroopers();
}
