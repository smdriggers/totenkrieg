using System.Collections.Generic;
using Godot;

/// <summary>
/// A forward supply hub: a pile of supplies on open ground. The player marks one anywhere, or a truck starts one by unloading.
/// Trucks add to it, distribution teams take from it, and it holds any amount. It can also be placed in the level with StartStock.
/// Its distances and rates are shared by all hubs: see SupplySettings.
/// </summary>
[Tool, GlobalClass]
public partial class SupplyHub : Node3D
{
    public const string Group = "supply_hubs";

    [Export] public string HubName { get; set; } = "Hub";
    /// <summary>Supply points on the pile when the battle starts.</summary>
    [Export] public float StartStock { get; set; } = 0f;

    /// <summary>Supply points on the pile.</summary>
    public float Stock;
    public Vector2 Pos => new(GlobalPosition.X, GlobalPosition.Z);

    const int MaxCrates = 24;
    readonly List<MeshInstance3D> _crates = new();
    Label3D _label;

    public override void _EnterTree() { AddToGroup(Group); }

    public override void _Ready()
    {
        Stock = StartStock;
        if (Terrain.Instance != null) Position = new Vector3(Position.X, Terrain.Instance.HeightAt(GlobalPosition.X, GlobalPosition.Z), Position.Z);
        // greybox: a marker post, and crates that pile up with the stock (they don't block movement)
        var wood = new StandardMaterial3D { AlbedoColor = new Color(0.50f, 0.40f, 0.25f) };
        var cloth = new StandardMaterial3D { AlbedoColor = new Color(0.85f, 0.65f, 0.2f) };
        AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.15f, 4f, 0.15f) }, Position = new Vector3(-4f, 2f, 0f), MaterialOverride = wood });
        AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(1.4f, 0.9f, 0.06f) }, Position = new Vector3(-3.3f, 3.5f, 0f), MaterialOverride = cloth });
        var crate = new BoxMesh { Size = new Vector3(1.5f, 0.9f, 1.1f) };
        for (int k = 0; k < MaxCrates; k++)
        {
            int layer = k / 12, col = k % 4, row = k % 12 / 4;
            var m = new MeshInstance3D { Mesh = crate, Visible = false, MaterialOverride = wood, Position = new Vector3((col - 1.5f) * 1.6f, 0.45f + layer * 0.9f, (row - 1f) * 1.25f) };
            AddChild(m); _crates.Add(m);
        }
        _label = new Label3D
        {
            Name = "Marker", Text = HubName, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, FixedSize = true, NoDepthTest = true,
            PixelSize = 0.0011f, FontSize = 26, OutlineSize = 8, Position = new Vector3(0, 8f, 0), Modulate = new Color(1f, 0.85f, 0.5f)
        };
        AddChild(_label);
    }

    public override void _Process(double delta)
    {
        if (Engine.IsEditorHint() || Battle.I == null || _label == null) return;
        int show = Mathf.Min(MaxCrates, Mathf.CeilToInt(Stock / Mathf.Max(1f, Settings.PointsPerCrate)));
        for (int k = 0; k < _crates.Count; k++) _crates[k].Visible = k < show;
        _label.Text = $"{HubName}  {(Stock < 1f ? "empty" : $"{Stock:N0}")}\n{Workers<SupplyTruck>()} truck(s)  {Workers<SupplyTeam>()} team(s)";
    }

    // ---------------------------------------------------------------- stock

    /// <summary>Take up to want points off the pile; returns what there was.</summary>
    public float Take(float want) { float got = Mathf.Clamp(want, 0f, Stock); Stock -= got; return got; }

    /// <summary>How many living trucks or teams are assigned here.</summary>
    public int Workers<T>() where T : SupplyCarrier
    {
        int n = 0;
        foreach (var u in Battle.I.Units) if (u is T c && c.Hub == this && c.AliveSoldiers > 0) n++;
        return n;
    }

    // ---------------------------------------------------------------- finding, making and removing hubs

    static SupplySettings _defaults;
    public static SupplySettings Settings => Battle.I?.SupplySettingsRes ?? (_defaults ??= new SupplySettings());

    public static IEnumerable<SupplyHub> All()
    {
        if (Battle.I == null) yield break;
        foreach (var n in Battle.I.GetTree().GetNodesInGroup(Group)) if (n is SupplyHub h && !h.IsQueuedForDeletion()) yield return h;
    }

    /// <summary>The hub nearest p within r metres, or null.</summary>
    public static SupplyHub Near(Vector2 p, float r)
    {
        SupplyHub best = null; float bd = r;
        foreach (var h in All()) { float d = (h.Pos - p).Length(); if (d <= bd) { bd = d; best = h; } }
        return best;
    }

    /// <summary>Why a new hub can't be put at p (null: it can).</summary>
    public static string Problem(Vector2 p)
    {
        float half = Terrain.Instance?.Half ?? 5000f;
        if (Mathf.Abs(p.X) > half || Mathf.Abs(p.Y) > half) return "A hub can't be off the map";
        if (NavGrid.Blocked(p.X, p.Y) || BuildingIndex.At(p.X, p.Y) != null) return "A hub needs open ground, clear of buildings";
        if (SupplyDepot.Near(p) != null) return "That's beside the main depot: put hubs farther forward";
        return null;
    }

    /// <summary>Start an empty hub at p (check Problem first).</summary>
    public static SupplyHub Create(Vector2 p)
    {
        var b = Battle.I;
        var h = new SupplyHub { HubName = $"Hub {++b.HubsMade}" };
        h.Name = h.HubName.Replace(' ', '_');
        h.Position = new Vector3(p.X, 0f, p.Y);
        b.AddChild(h);
        return h;
    }

    /// <summary>Take the hub off the map, with whatever is on it. Trucks and teams assigned to it stop work.</summary>
    public void Remove()
    {
        foreach (var u in Battle.I.Units) if (u is SupplyCarrier c && c.Hub == this) c.StopWork();
        QueueFree();
    }
}
