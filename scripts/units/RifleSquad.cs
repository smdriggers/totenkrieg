using Godot;

/// <summary>A squad (in the level: 200 riflemen) in line formation.</summary>
[Tool, GlobalClass]
public partial class RifleSquad : Unit
{
    public override bool CanSplit => AliveSoldiers >= 2;
    public override bool CanBound => AliveSoldiers >= 2;
    protected override Unit NewDetachment() => new RifleSquad();
}
