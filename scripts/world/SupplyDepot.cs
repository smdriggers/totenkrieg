using Godot;

/// <summary>A supply dump behind the lines. Supply trucks stopped within RadiusM of it load up. It never runs out (for now).</summary>
[Tool, GlobalClass]
public partial class SupplyDepot : Node3D
{
    public const string Group = "supply_depots";

    /// <summary>PLACEHOLDER: trucks this close can load.</summary>
    [Export] public float RadiusM { get; set; } = 60f;
    /// <summary>PLACEHOLDER: supply points loaded per second, for each truck.</summary>
    [Export] public float RefillPerS { get; set; } = 2000f;
    /// <summary>Drop the depot onto the terrain when the scene loads.</summary>
    [Export] public bool SnapToGround { get; set; } = true;

    MeshInstance3D _ring;
    public Vector2 Pos => new(GlobalPosition.X, GlobalPosition.Z);

    /// <summary>The depot p is close enough to load at, or null.</summary>
    public static SupplyDepot Near(Vector2 p) { var d = Nearest(p); return d != null && (d.Pos - p).Length() <= d.RadiusM ? d : null; }
    /// <summary>The depot closest to p, or null if the level has none.</summary>
    public static SupplyDepot Nearest(Vector2 p)
    {
        SupplyDepot best = null; float bd = float.MaxValue;
        if (Battle.I == null) return null;
        foreach (var n in Battle.I.GetTree().GetNodesInGroup(Group))
            if (n is SupplyDepot d && (d.Pos - p).LengthSquared() < bd) { bd = (d.Pos - p).LengthSquared(); best = d; }
        return best;
    }

    public override void _EnterTree() { AddToGroup(Group); }

    public override void _Ready()
    {
        if (SnapToGround && Terrain.Instance != null)
            Position = new Vector3(Position.X, Terrain.Instance.HeightAt(GlobalPosition.X, GlobalPosition.Z), Position.Z);
        // greybox stacks of crates and shell boxes; they don't block movement
        var wood = new StandardMaterial3D { AlbedoColor = new Color(0.50f, 0.40f, 0.25f) };
        var canvas = new StandardMaterial3D { AlbedoColor = new Color(0.56f, 0.51f, 0.38f) };
        void Stack(Vector3 size, Vector3 at, Material m) =>
            AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size }, Position = at + new Vector3(0, size.Y * 0.5f, 0), MaterialOverride = m });
        Stack(new Vector3(6f, 2.4f, 3f), new Vector3(-5f, 0, -4f), wood);
        Stack(new Vector3(4f, 1.6f, 3f), new Vector3(1.5f, 0, -4f), wood);
        Stack(new Vector3(5f, 1.2f, 2.5f), new Vector3(5f, 0, 1f), wood);
        Stack(new Vector3(8f, 3f, 5f), new Vector3(-4f, 0, 4f), canvas);
        AddChild(new Label3D
        {
            Name = "Marker", Text = "Supply depot", Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, FixedSize = true, NoDepthTest = true,
            PixelSize = 0.0011f, FontSize = 26, OutlineSize = 8, Position = new Vector3(0, 8f, 0), Modulate = new Color(1f, 0.85f, 0.5f)
        });
        _ring = RangeRing.Make("LoadRing", RadiusM, new Color(0.9f, 0.75f, 0.3f, 0.35f));
        AddChild(_ring);
    }

    /// <summary>The ring shows while a truck is selected, so the player sees how close to park.</summary>
    public override void _Process(double delta)
    {
        if (Engine.IsEditorHint() || Battle.I == null || _ring == null) return;
        bool show = false;
        foreach (var u in Battle.I.Units) if (u is SupplyCarrier && u.Selected && u.AliveSoldiers > 0) { show = true; break; }
        _ring.Visible = show;
    }
}
