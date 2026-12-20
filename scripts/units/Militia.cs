using Godot;

/// <summary>Raw levies with old rifles. What sets them apart is in data/stats_militia.tres.</summary>
[Tool, GlobalClass]
public partial class Militia : RifleSquad
{
    protected override Unit NewDetachment() => new Militia();
}
