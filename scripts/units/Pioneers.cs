using Godot;

/// <summary>Combat engineers who fight as riflemen and dig faster. What sets them apart is in data/stats_pioneer.tres.</summary>
[Tool, GlobalClass]
public partial class Pioneers : RifleSquad
{
    public override bool CanWire => true;
    protected override Unit NewDetachment() => new Pioneers();
}
