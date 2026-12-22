using System.Collections.Generic;
using System.Linq;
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

    /// <summary>Less than this on a pile or a cart counts as nothing: under one round, as a supply is many rounds.</summary>
    public const float Least = 0.01f;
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
            PixelSize = 0.0011f, FontSize = 22, OutlineSize = 6, Position = new Vector3(0, 8f, 0), Modulate = new Color(1f, 0.85f, 0.5f)
        };
        AddChild(_label);
    }

    public override void _Process(double delta)
    {
        if (Engine.IsEditorHint() || Battle.I == null || _label == null) return;
        int show = Mathf.Min(MaxCrates, Mathf.CeilToInt(Stock / Mathf.Max(1f, Settings.PointsPerCrate)));
        for (int k = 0; k < _crates.Count; k++) _crates[k].Visible = k < show;
        _label.Text = $"{HubName}: {(Stock < SupplyHub.Least ? "empty" : $"{Stock:N0}")}" + (Restricted ? " (reserved)" : "");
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

    // ---------------------------------------------------------------- who it is for

    readonly List<Unit> _tied = new();
    /// <summary>Reserved for particular units. If not, it is for every unit in its area.</summary>
    public bool Restricted => _tied.Count > 0;
    public bool IsTied(Unit u) => _tied.Contains(u);
    /// <summary>Whether this hub's teams may supply u.</summary>
    public bool Serves(Unit u) => !Restricted || _tied.Contains(u);
    /// <summary>The tied units that still have anyone left.</summary>
    public IEnumerable<Unit> Tied => _tied.Where(u => IsInstanceValid(u) && u.AliveSoldiers > 0);

    /// <summary>Reserve the hub for u, besides any units it is already reserved for.</summary>
    public void Tie(Unit u)
    {
        _tied.RemoveAll(x => !IsInstanceValid(x) || x.AliveSoldiers == 0);
        if (!_tied.Contains(u)) _tied.Add(u);
    }

    /// <summary>No longer for u. With the last living one untied the hub is open to every unit again.</summary>
    public void Untie(Unit u) { _tied.Remove(u); if (!Tied.Any()) _tied.Clear(); }

    /// <summary>A detachment was split off a company: it stays on the same hubs.</summary>
    public static void OnSplit(Unit company, Unit detachment) { foreach (var h in All()) if (h.IsTied(company)) h.Tie(detachment); }
    /// <summary>gone fell in with into: a hub reserved for gone is now reserved for into.</summary>
    public static void OnMerge(Unit gone, Unit into) { foreach (var h in All()) if (h._tied.Remove(gone) && !h._tied.Contains(into)) h._tied.Add(into); }

    /// <summary>"only Squad 1, Squad 2" for the label; empty when the hub is for everyone.</summary>
    public string TiedText()
    {
        if (!Restricted) return "";
        var names = Tied.Select(u => u.UnitName).ToList();
        if (names.Count == 0) return "reserved, but nobody is left";
        return "only " + string.Join(", ", names.Take(4)) + (names.Count > 4 ? $" +{names.Count - 4}" : "");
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
        b.QueueTeams(h);
        return h;
    }

    /// <summary>Why this hub can't be moved to p (null: it can).</summary>
    public string MoveProblem(Vector2 p)
    {
        foreach (var h in All()) if (h != this && (h.Pos - p).Length() <= Settings.MergeM) return $"{h.HubName} is already there";
        return Problem(p);
    }

    /// <summary>Shift the pile and what is on it to p (check MoveProblem first). Its trucks and teams make for the new place.</summary>
    public void MoveTo(Vector2 p)
    {
        GlobalPosition = new Vector3(p.X, Terrain.Instance.HeightAt(p.X, p.Y), p.Y);
        foreach (var u in Battle.I.Units)
        {
            if (u is SupplyTruck t && t.UnloadingOnto(this)) t.StopWork();
            else if (u is SupplyTruck r && (r.Hub == this || r.Source == this)) r.AssignRoute(r.Source, r.Hub);
            else if (u is SupplyCarrier c && c.Hub == this) c.Assign(this);
        }
    }

    /// <summary>Take the hub off the map, with whatever is on it. Trucks and teams assigned to it stop work.</summary>
    public void Remove()
    {
        Battle.I.DismissTeams(this);
        foreach (var u in Battle.I.Units) if (u is SupplyCarrier c && (c.Hub == this || (c is SupplyTruck t && t.Source == this))) c.StopWork();
        QueueFree();
    }
}
