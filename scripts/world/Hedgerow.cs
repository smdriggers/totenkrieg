using Godot;

/// <summary>Hedgerow along a curve. Greybox: passable, purely visual for now.</summary>
[Tool, GlobalClass]
public partial class Hedgerow : DrapedPath
{
    float _w = 2.2f, _h = 1.8f;
    [Export] public float WidthM { get => _w; set { _w = value; QueueBuild(); } }
    [Export] public float HeightM { get => _h; set { _h = value; QueueBuild(); } }
    public override void _EnterTree() { base._EnterTree(); AddToGroup("hedgerows"); }
    protected override ArrayMesh BuildMesh() => Drape.Wall(this, _w, _h, 0f, new Color(0.13f, 0.30f, 0.11f));
}
