using Godot;

/// <summary>
/// A supply truck. Assigned to a forward hub it runs a loop on its own: load at the depot, drive to the hub, unload everything onto the
/// pile, drive back. On a route between two hubs it loads from the first pile instead of the depot. Without either it hands its cargo to units nearby while stopped, and loads when stopped at the depot. Its crew ride in the cab.
/// </summary>
[Tool, GlobalClass]
public partial class SupplyTruck : SupplyCarrier
{
    enum Leg { ToDepot, AtDepot, ToHub, AtHub }
    Leg _leg;
    SupplyHub _dump;        // unloading once, where it stands (no loop)
    const float HubParkM = 12f, DepotParkM = 30f;       // how far from the middle of the pile / depot trucks on a loop stop

    /// <summary>Full trips to the hub finished on the current loop.</summary>
    public int Trips { get; private set; }

    public override bool CrewRides => true;
    protected override bool NeedsBridge => true;
    protected override bool Walks => false;       // its engine is what is heard
    protected override float PortraitCrewM => 2.2f;
    Vector2 _was;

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

    // ---------------------------------------------------------------- orders

    /// <summary>The hub it loads from on a hub-to-hub route (null: it loads at the depot).</summary>
    public SupplyHub Source { get; private set; }

    /// <summary>Run supplies from the depot to hub h until told otherwise. What is on board goes first, unless it stands at the depot and can fill up.</summary>
    public override void Assign(SupplyHub h) => AssignRoute(null, h);

    /// <summary>Run supplies from hub from (null: the depot) to hub to, over and over.</summary>
    public void AssignRoute(SupplyHub from, SupplyHub to)
    {
        base.Assign(to);
        Source = from == to ? null : from;
        Trips = 0;
        if (Source == null && AtDepot() != null && Space > 0f) { Halt(); _leg = Leg.AtDepot; }
        else if (Cargo >= SupplyHub.Least) GoToHub();
        else GoToLoad();
    }

    public override void StopWork() { base.StopWork(); Source = null; _dump = null; }
    /// <summary>Putting its load on h where it stands, outside any loop.</summary>
    public bool UnloadingOnto(SupplyHub h) => _dump == h;

    /// <summary>Stop here and put the whole load on the ground: onto the hub beside the truck if there is one, else as a new hub.
    /// Returns why not, or null.</summary>
    public string OrderUnloadHere()
    {
        if (Cargo < SupplyHub.Least) return $"{UnitName} is empty";
        var h = SupplyHub.Near(Anchor, SupplyHub.Settings.MergeM);
        if (h == null)
        {
            var problem = SupplyHub.Problem(Anchor);
            if (problem != null) return problem;
            h = SupplyHub.Create(Anchor);
        }
        StopWork(); Halt();
        _dump = h;
        return null;
    }

    void GoToHub() { _leg = Leg.ToHub; DriveTo(ParkingSpot(Hub.Pos, HubParkM)); }

    void GoToLoad()
    {
        if (Source != null) { _leg = Leg.ToDepot; DriveTo(ParkingSpot(Source.Pos, HubParkM)); return; }
        var d = SupplyDepot.Nearest(Hub.Pos);
        if (d == null) { GiveUp("no depot to load at"); return; }
        _leg = Leg.ToDepot; DriveTo(ParkingSpot(d.Pos, Mathf.Min(DepotParkM, d.RadiusM * 0.5f)));
    }

    void GiveUp(string why) { StopWork(); Halt(); Battle.I.Notify($"{UnitName}: {why}, supply loop stopped"); }

    public override string WorkText()
    {
        if (!Working) return base.WorkText();
        string from = Source == null ? "the depot" : Source.HubName;
        return $"supply loop {(Source == null ? "" : $"from {from} ")}to {Hub.HubName}: " + _leg switch
        {
            Leg.ToDepot => "going back to load", Leg.AtDepot => Source != null && Source.Stock < SupplyHub.Least ? $"waiting for supplies at {from}" : $"loading at {from}", Leg.ToHub => "taking supplies up", _ => "unloading"
        };
    }

    // ---------------------------------------------------------------- simulation step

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
        // the engine can be heard while it drives
        UpdateSound(Stats.MoveSound, Order == OrderKind.Move && (Anchor - _was).LengthSquared() > 1e-6f, now, 1);
        _was = Anchor;
        base.TickFire(dt, now, alive);
    }

    protected override void TickWork(float dt, double now)
    {
        if (_dump != null) { if (!IsInstanceValid(_dump) || _dump.IsQueuedForDeletion() || UnloadOnto(_dump, dt)) _dump = null; return; }
        if (!Working) { base.TickWork(dt, now); return; }
        if (!Stopped) return;
        switch (_leg)
        {
            case Leg.ToDepot:
                bool there = Source == null ? AtDepot() != null : (Source.Pos - Anchor).Length() <= SupplyHub.Settings.HubReachM;
                if (there) _leg = Leg.AtDepot; else GiveUp($"can't get to {(Source == null ? "the depot" : Source.HubName)}");
                break;
            case Leg.AtDepot:
                if (Source == null) LoadAtDepot(dt);
                else
                {
                    float got = Source.Take(Mathf.Min(Space, Stats.UnloadRatePerS * dt));
                    Cargo += got; Loading = got / dt;
                }
                // full, or the source pile is bare and there is something to take up
                if (Space <= 0f || (Source != null && Source.Stock < SupplyHub.Least && Cargo >= SupplyHub.Least)) GoToHub();
                break;
            case Leg.ToHub:
                if (AtHub) _leg = Leg.AtHub; else GiveUp($"can't get to {Hub.HubName}");
                break;
            case Leg.AtHub:
                if (UnloadOnto(Hub, dt)) { Trips++; GoToLoad(); }
                break;
        }
    }

    /// <summary>Move cargo onto the pile. True once the truck is empty.</summary>
    bool UnloadOnto(SupplyHub h, float dt)
    {
        float n = Mathf.Min(Cargo, Stats.UnloadRatePerS * dt);
        Cargo -= n; h.Stock += n; Unloading = n / dt;
        return Cargo <= 0f;
    }
}
