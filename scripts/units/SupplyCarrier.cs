using System.Collections.Generic;
using Godot;

/// <summary>
/// Anything that carries generic supplies: trucks and distribution teams. Unarmed. Left to itself, one that is stopped hands its
/// cargo to units in reach that are short of ammunition, the emptiest first. Assigned to a forward hub it works on its own (see the
/// subclasses) until it gets a move order.
/// </summary>
[Tool]
public partial class SupplyCarrier : Unit
{
    /// <summary>Supply points on board.</summary>
    public float Cargo;
    /// <summary>Points handed out / loaded / put on a hub per second in the last step (0 = idle). For the status text.</summary>
    public float HandingOut { get; protected set; }
    public float Loading { get; protected set; }
    public float Unloading { get; protected set; }

    /// <summary>The forward hub this carrier works for, or null.</summary>
    public SupplyHub Hub { get; protected set; }
    public bool Working => Hub != null;

    MeshInstance3D _rangeRing;
    readonly List<Unit> _short = new();

    public override bool OnFoot => false;
    public override bool Armed => false;
    protected override bool AvoidsZombies => true;
    /// <summary>It can't go on without running into zombies, and is waiting for the way to clear.</summary>
    public bool WaitingForZombies => HeldSince >= 0;
    bool _toldHeld;
    public override void OrderDigIn() { }
    public override void OrderOccupy(Trench t, float dAlong = -1f) { }
    public override void OrderDigOn(Trench t, float dAlong) { }
    public override bool CanGarrison(Building b) => false;
    public override void OrderFireAt(Vector2 p, float radius = 0f) { }
    public override void OrderFireAtWill() { }

    public override string StoreName => "Cargo";
    public override float StoreLeft => Stats.SupplyCapacity > 0f ? Mathf.Clamp(Cargo / Stats.SupplyCapacity, 0f, 1f) : 0f;
    public override string StoreText => $"{Cargo:N0} / {Stats.SupplyCapacity:N0}";
    protected float Space => Mathf.Max(0f, Stats.SupplyCapacity - Cargo);

    public override void Activate()
    {
        base.Activate();
        Cargo = Stats.SupplyCapacity;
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

    // ---------------------------------------------------------------- orders

    /// <summary>A move order from the player ends whatever work the carrier was doing.</summary>
    public override void OrderMove(Vector2 p) { StopWork(); base.OrderMove(p); }

    /// <summary>Work for hub h from now on.</summary>
    public virtual void Assign(SupplyHub h) { StopWork(); Hub = h; }
    public virtual void StopWork() { Hub = null; }

    /// <summary>Go to p as part of the carrier's own work.</summary>
    protected void DriveTo(Vector2 p) => base.OrderMove(p);
    protected void Halt() { if (Order == OrderKind.Move) Order = OrderKind.Idle; }

    /// <summary>What it is doing, for the selection list and the card.</summary>
    public virtual string WorkText() =>
        Loading > 0f ? "loading" : Unloading > 0f ? "unloading" : HandingOut > 0f ? "handing out supply" : Cargo < SupplyHub.Least ? "empty" : "carrying supply";

    // ---------------------------------------------------------------- where it is

    /// <summary>Stopped, so it can load and unload.</summary>
    public bool Stopped => Order == OrderKind.Idle;

    /// <summary>Whether u is close enough to be supplied: its nearest living soldier counts, as a company covers a lot of ground, or the
    /// walls of the building it holds.</summary>
    public bool Reaches(Unit u) => u.DistanceToSoldiers(Anchor) <= Stats.ResupplyRangeM
        || (u.InBuilding && u.GarrisonBuilding != null && u.GarrisonBuilding.DistanceOutside(Anchor) <= Stats.ResupplyRangeM);

    /// <summary>The depot this carrier stands at, or null.</summary>
    public SupplyDepot AtDepot() => SupplyDepot.Near(Anchor);
    protected bool AtHub => Hub != null && (Hub.Pos - Anchor).Length() <= SupplyHub.Settings.HubReachM;

    /// <summary>This carrier's own place to stop near centre, so several at one place don't stand on top of each other.</summary>
    protected Vector2 ParkingSpot(Vector2 centre, float radius)
    {
        float first = Battle.I.Units.IndexOf(this) * 2.39996f;      // golden angle: spreads any number of them round the circle
        for (int k = 0; k < 12; k++)
        {
            float a = first + k * Mathf.Tau / 12f;
            var p = centre + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius;
            if (!NavGrid.Blocked(p.X, p.Y) && BuildingIndex.At(p.X, p.Y) == null) return p;
        }
        return centre;
    }

    // ---------------------------------------------------------------- the work itself

    /// <summary>No weapon: this is where a carrier does its own work each step instead.</summary>
    protected override void TickFire(float dt, double now, int alive)
    {
        HandingOut = Loading = Unloading = 0f;
        if (!WaitingForZombies) _toldHeld = false;
        else if (!_toldHeld && now - HeldSince > 3.0) { _toldHeld = true; Battle.I.Notify($"{UnitName}: zombies in the way, waiting"); }
        if (dt > 0f) TickWork(dt, now);
    }

    /// <summary>One step of work. Here: what a carrier without a hub does, handing out while stopped and loading at the depot.</summary>
    protected virtual void TickWork(float dt, double now)
    {
        if (!Stopped) return;
        HandingOut = Resupply(Mathf.Min(Cargo, Stats.ResupplyRatePerS * dt)) / dt;
        LoadAtDepot(dt);
    }

    protected void LoadAtDepot(float dt)
    {
        var depot = AtDepot();
        if (depot == null) return;
        float load = Mathf.Min(Space, depot.RefillPerS * dt);
        Cargo += load; Loading = load / dt;
    }

    /// <summary>Whether u may have some of this load: a hub can be reserved for particular units.</summary>
    protected bool MaySupply(Unit u) => Hub == null || Hub.Serves(u);

    /// <summary>Hand out up to budget points, the unit with the smallest share of its ammunition first. Returns the points handed out.</summary>
    protected float Resupply(float budget)
    {
        if (budget <= 0f) return 0f;
        _short.Clear();
        foreach (var u in Battle.I.Units)
            if (u.AliveSoldiers > 0 && u.Ammo < u.MaxAmmo && MaySupply(u) && Reaches(u)) _short.Add(u);
        _short.Sort((a, b) => a.StoreLeft.CompareTo(b.StoreLeft));
        float left = budget;
        foreach (var u in _short)
        {
            float per = Mathf.Max(0.001f, u.Stats.RoundsPerSupply), wants = (u.MaxAmmo - u.Ammo) / per;
            float points = Mathf.Min(left, wants);
            u.Ammo = points >= wants ? u.MaxAmmo : u.Ammo + points * per;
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
