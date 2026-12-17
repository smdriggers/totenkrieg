using Godot;

/// <summary>
/// Place these anywhere on the map. At battle start each one spawns Count zombies scattered in a disc of Radius metres.
/// Zombies stand still until they hear something.
/// </summary>
[Tool, GlobalClass]
public partial class ZombieSpawner : Node3D
{
    float _radius = 150f;
    MeshInstance3D _vis;
    [Export] public int Count { get; set; } = 2000;
    [Export] public float RadiusM { get => _radius; set { _radius = value; if (IsInsideTree()) CallDeferred(nameof(Vis)); } }
    [Export] public int Seed { get; set; } = 1;

    public override void _EnterTree() => AddToGroup("zombie_spawners");
    public override void _Ready() { Vis(); }

    void Vis()
    {
        _vis?.QueueFree();
        var mat = new StandardMaterial3D { AlbedoColor = new Color(0.8f, 0.15f, 0.15f, 0.35f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        _vis = new MeshInstance3D { Name = "SpawnerVis", Mesh = new CylinderMesh { TopRadius = _radius, BottomRadius = _radius, Height = 4f, RadialSegments = 32 }, MaterialOverride = mat, Visible = Engine.IsEditorHint(), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(_vis);
    }
}
