using System.Collections.Generic;
using Godot;

/// <summary>
/// A supply truck. It carries generic supply points and, while stopped, hands them to units nearby that are short of ammunition,
/// the emptiest first. Stopped at a SupplyDepot it loads up again. Unarmed; its crew ride in the cab.
/// </summary>
[Tool, GlobalClass]
public partial class SupplyTruck : Unit
{
    /// <summary>Supply points on board.</summary>
    public float Cargo;
    /// <summary>Points handed out / loaded per second in the last step (0 = idle). For the status text.</summary>
    public float HandingOut { get; private set; }
    public float Loading { get; private set; }

    MeshInstance3D _rangeRing;
    readonly List<Unit> _short = new();

    public override bool OnFoot => false;
    public override bool Armed => false;
    public override void OrderDigIn() { }
    public override void OrderOccupy(Trench t, float dAlong = -1f) { }
    public override void OrderDigOn(Trench t, float dAlong) { }
    public override bool CanGarrison(Building b) => false;
    public override void OrderFireAt(Vector2 p, float radius = 0f) { }
    public override void OrderFireAtWill() { }

    public override string StoreName => "Cargo";
    public override float StoreLeft => Stats.SupplyCapacity > 0f ? Mathf.Clamp(Cargo / Stats.SupplyCapacity, 0f, 1f) : 0f;
    public override string StoreText => $"{Cargo:N0} / {Stats.SupplyCapacity:N0}";

    protected override float PortraitCrewM => 2.2f;

    public override void Activate()
    {
        base.Activate();
        Cargo = Stats.SupplyCapacity;
    }

    protected override Vector2[] BuildOffsets()
    {
        var o = new Vector2[SoldierCount];
        for (int k = 0; k < o.Length; k++) o[k] = new Vector2(k % 2 == 0 ? -0.45f : 0.45f, 1.5f - k / 2 * 0.9f);
        return o;
    }

    protected override void BuildWeapon()
    {
        // faces local -Z
        var body = new StandardMaterial3D { AlbedoColor = new Color(0.30f, 0.33f, 0.24f) };
        var canvas = new StandardMaterial3D { AlbedoColor = new Color(0.56f, 0.51f, 0.38f) };
        var dark = new StandardMaterial3D { AlbedoColor = new Color(0.10f, 0.10f, 0.10f) };
        void Part(Mesh m, Vector3 p, Material mat, Vector3 rotDeg = default) =>
            WeaponRoot.AddChild(new MeshInstance3D { Mesh = m, Position = p, MaterialOverride = mat, RotationDegrees = rotDeg });
        Part(new BoxMesh { Size = new Vector3(1.9f, 0.25f, 5.6f) }, new Vector3(0, 0.85f, 0), body);          // chassis
        Part(new BoxMesh { Size = new Vector3(1.3f, 0.9f, 1.1f) }, new Vector3(0, 1.35f, -2.3f), body);       // bonnet
        Part(new BoxMesh { Size = new Vector3(1.9f, 1.5f, 1.3f) }, new Vector3(0, 1.7f, -1.15f), body);       // cab
        Part(new BoxMesh { Size = new Vector3(2.1f, 1.7f, 3.2f) }, new Vector3(0, 1.85f, 1.2f), canvas);      // covered load
        var wheel = new CylinderMesh { TopRadius = 0.5f, BottomRadius = 0.5f, Height = 0.25f, RadialSegments = 12 };
        foreach (float x in new[] { -0.95f, 0.95f })
            foreach (float z in new[] { -2.0f, 1.6f })
                Part(wheel, new Vector3(x, 0.5f, z), dark, new Vector3(0, 0, 90));
    }

    public override void _Ready()
    {
        base._Ready();
        _rangeRing = RangeRing.Make("ResupplyRing", Stats.ResupplyRangeM, new Color(0.9f, 0.75f, 0.3f, 0.35f));
        AddChild(_rangeRing);
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        if (_rangeRing != null) _rangeRing.Visible = Active && Selected && AliveSoldiers > 0;
    }

    /// <summary>Stopped, so it can load and unload.</summary>
    public bool Stopped => Order == OrderKind.Idle;

    /// <summary>Whether u is close enough to be supplied: its nearest living soldier counts, as a company covers a lot of ground.</summary>
    public bool Reaches(Unit u) => u.DistanceToSoldiers(Anchor) <= Stats.ResupplyRangeM;

    /// <summary>The depot this truck stands at, or null.</summary>
    public SupplyDepot AtDepot()
    {
        foreach (var n in GetTree().GetNodesInGroup(SupplyDepot.Group))
        {
            var d = (SupplyDepot)n;
            if ((new Vector2(d.GlobalPosition.X, d.GlobalPosition.Z) - Anchor).Length() <= d.RadiusM) return d;
        }
        return null;
    }

    /// <summary>No weapon: this is where the truck does its own work each step instead.</summary>
    protected override void TickFire(float dt, double now, int alive)
    {
        // the crew ride along, whatever the walking code did with them
        var pool = Battle.I.Soldiers;
        for (int k = 0; k < Ids.Length; k++)
        {
            if (!pool.Alive[Ids[k]]) continue;
            var p = SlotWorld(k);
            pool.X[Ids[k]] = p.X; pool.Z[Ids[k]] = p.Y;
        }

        HandingOut = Loading = 0f;
        if (!Stopped || dt <= 0f) return;
        HandingOut = Resupply(Mathf.Min(Cargo, Stats.ResupplyRatePerS * dt)) / dt;
        var depot = AtDepot();
        if (depot == null) return;
        float load = Mathf.Min(Stats.SupplyCapacity - Cargo, depot.RefillPerS * dt);
        Cargo += load; Loading = load / dt;
    }

    /// <summary>Hand out up to budget points, the unit with the smallest share of its ammunition first. Returns the points handed out.</summary>
    float Resupply(float budget)
    {
        if (budget <= 0f) return 0f;
        _short.Clear();
        foreach (var u in Battle.I.Units)
            if (u.AliveSoldiers > 0 && u.Ammo < u.MaxAmmo && Reaches(u)) _short.Add(u);
        _short.Sort((a, b) => a.StoreLeft.CompareTo(b.StoreLeft));
        float left = budget;
        foreach (var u in _short)
        {
            float cost = Mathf.Max(0.001f, u.Stats.SupplyPerRound);
            float points = Mathf.Min(left, (u.MaxAmmo - u.Ammo) * cost);
            u.Ammo = Mathf.Min(u.MaxAmmo, u.Ammo + points / cost);
            left -= points;
            if (left <= 0f) break;
        }
        Cargo = Mathf.Max(0f, Cargo - (budget - left));
        return budget - left;
    }
}

/// <summary>A faint flat ring on the ground showing a supply radius.</summary>
public static class RangeRing
{
    public static MeshInstance3D Make(string name, float radiusM, Color col) => new()
    {
        Name = name, Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        Mesh = new TorusMesh { InnerRadius = Mathf.Max(0.1f, radiusM - 0.5f), OuterRadius = Mathf.Max(0.2f, radiusM), Rings = 96, RingSegments = 4 },
        Position = new Vector3(0, 0.5f, 0),
        MaterialOverride = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = col, NoDepthTest = true,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha
        }
    };
}
