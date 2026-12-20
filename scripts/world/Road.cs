using Godot;

[Tool, GlobalClass]
public partial class Road : DrapedPath
{
    float _w = 6f;
    Color _c = new(0.60f, 0.53f, 0.40f);
    [Export] public float WidthM { get => _w; set { _w = value; QueueBuild(); } }
    [Export] public Color SurfaceColor { get => _c; set { _c = value; QueueBuild(); } }
    public override void _EnterTree() { base._EnterTree(); AddToGroup("roads"); }
    protected override ArrayMesh BuildMesh() => Drape.Ribbon(this, _w, 0.22f, _c);
}
