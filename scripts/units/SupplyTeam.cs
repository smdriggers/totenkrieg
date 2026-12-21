using Godot;

/// <summary>
/// A distribution team: a few men with a handcart. Assigned to a forward hub they load from the pile, walk to the unit in the hub's area
/// that is shortest of ammunition, hand it over, and come back for more. Without a hub they do it by hand like a truck: stopped beside
/// units they share out their load, stopped at a hub or the depot they load up.
/// </summary>
[Tool, GlobalClass]
public partial class SupplyTeam : SupplyCarrier
{
    enum Job { ToHub, AtHub, ToUnit, Giving }
    Job _job;
    Unit _to;               // the unit being supplied
    Unit _skip; double _skipUntil;      // one it couldn't get to: try others for a while
    double _think;          // next time to look round for a unit in need / where that unit has got to
    const float HubParkM = 8f, SkipS = 30f, HeldSkipS = 10f;

    /// <summary>The unit this team is bringing supplies to, or null.</summary>
    public Unit Delivering => _job is Job.ToUnit or Job.Giving ? _to : null;
    /// <summary>The hub it came out of: it goes when that does, unless it has been given to another since.</summary>
    public SupplyHub Home;
    /// <summary>Off the battlefield.</summary>
    public void Leave() { StopWork(); StopSound(); StopSteps(); AliveSoldiers = 0; Ids = System.Array.Empty<int>(); Active = false; QueueFree(); }
    /// <summary>Times the team has loaded at its hub and set out again.</summary>
    public int Trips { get; private set; }

    protected override Vector2[] BuildOffsets()
    {
        // one man at each shaft, the rest in pairs beside and behind the cart
        var o = new Vector2[SoldierCount];
        for (int k = 0; k < o.Length; k++) o[k] = new Vector2(k % 2 == 0 ? -1.1f : 1.1f, 1.6f - k / 2 * 1.5f);
        return o;
    }

    protected override float PortraitCrewM => 1.2f;
    // standing at its hub it would only pile more words on the hub's
    protected override bool QuietLabel => Working && _job == Job.AtHub && !Selected;

    protected override void BuildWeapon()
    {
        // faces local -Z
        var wood = new StandardMaterial3D { AlbedoColor = new Color(0.45f, 0.36f, 0.24f) };
        var crate = new StandardMaterial3D { AlbedoColor = new Color(0.56f, 0.51f, 0.38f) };
        var dark = new StandardMaterial3D { AlbedoColor = new Color(0.10f, 0.10f, 0.10f) };
        void Part(Mesh m, Vector3 p, Material mat, Vector3 rotDeg = default) =>
            WeaponRoot.AddChild(new MeshInstance3D { Mesh = m, Position = p, MaterialOverride = mat, RotationDegrees = rotDeg });
        Part(new BoxMesh { Size = new Vector3(1.1f, 0.15f, 1.7f) }, new Vector3(0, 0.75f, 0), wood);
        Part(new BoxMesh { Size = new Vector3(0.9f, 0.5f, 1.3f) }, new Vector3(0, 1.05f, 0.05f), crate);
        var wheel = new CylinderMesh { TopRadius = 0.5f, BottomRadius = 0.5f, Height = 0.1f, RadialSegments = 12 };
        var shaft = new BoxMesh { Size = new Vector3(0.07f, 0.07f, 1.4f) };
        foreach (float x in new[] { -0.62f, 0.62f })
        {
            Part(wheel, new Vector3(x, 0.5f, 0.1f), dark, new Vector3(0, 0, 90));
            Part(shaft, new Vector3(x * 0.8f, 0.8f, -1.4f), wood);
        }
    }

    // ---------------------------------------------------------------- orders

    /// <summary>Supply the units round hub h until told otherwise.</summary>
    public override void Assign(SupplyHub h) { if (h != Home) Home = null; base.Assign(h); Trips = 0; _skip = null; GoToHub(); }
    public override void StopWork() { base.StopWork(); _to = null; _job = Job.ToHub; }

    void GoToHub() { _to = null; _job = Job.ToHub; DriveTo(ParkingSpot(Hub.Pos, HubParkM)); }

    public override string WorkText()
    {
        if (!Working) return base.WorkText();
        return $"supplying from {Hub.HubName}: " + _job switch
        {
            Job.ToHub => "going to the hub",
            Job.AtHub => Loading > 0f ? "loading" : Hub.Stock < SupplyHub.Least && Cargo < SupplyHub.Least ? "waiting, the hub is empty" : Hub.Restricted ? "waiting, none of its units nearby needs ammunition" : "waiting, nobody nearby needs ammunition",
            Job.ToUnit => $"on the way to {_to?.UnitName}",
            _ => $"handing over to {_to?.UnitName}"
        };
    }

    // ---------------------------------------------------------------- simulation step

    protected override void TickWork(float dt, double now)
    {
        if (!Working)
        {
            base.TickWork(dt, now);
            if (Stopped && Space > 0f && Loading <= 0f) LoadFrom(SupplyHub.Near(Anchor, SupplyHub.Settings.HubReachM), dt);
            return;
        }
        switch (_job)
        {
            case Job.ToHub:
                if (!Stopped) break;
                if (AtHub) { _job = Job.AtHub; _think = 0; break; }
                Battle.I.Notify($"{UnitName}: can't get to {Hub.HubName}, stopped supplying from it");
                StopWork();
                break;
            case Job.AtHub:
                LoadFrom(Hub, dt);
                // set out once full, or with what there is if the pile has run out
                if (now < _think || Cargo < SupplyHub.Least || (Space > 0f && Hub.Stock >= SupplyHub.Least)) break;
                _think = now + 0.5;
                if (SetOut(now)) Trips++;
                break;
            case Job.ToUnit:
                if (!InNeed(_to)) { NextOrBack(now); break; }
                if (Reaches(_to)) { Halt(); _job = Job.Giving; break; }
                if (Stopped) { _skip = _to; _skipUntil = now + SkipS; NextOrBack(now); break; }      // as near as it could get
                if (now < _think) break;
                _think = now + 1.0;
                // zombies between it and the unit: see to somebody else meanwhile
                if (WaitingForZombies && now - HeldSince > HeldSkipS) { _skip = _to; _skipUntil = now + SkipS; NextOrBack(now); break; }
                if (!InArea(_to)) { NextOrBack(now); break; }
                OrderPos = PlaceToMeet(_to);      // it may be on the move
                break;
            case Job.Giving:
                if (InNeed(_to) && !Reaches(_to)) { SetOutTo(_to, now); break; }       // it moved off before it was full
                HandingOut = Resupply(Mathf.Min(Cargo, Stats.ResupplyRatePerS * dt)) / dt;
                if (Cargo < SupplyHub.Least || !InNeed(_to)) NextOrBack(now);
                break;
        }
    }

    void LoadFrom(SupplyHub h, float dt)
    {
        if (h == null) return;
        float n = h.Take(Mathf.Min(Space, SupplyHub.Settings.PickupPerS * dt));
        Cargo += n; Loading = n / dt;
    }

    /// <summary>Done with a unit (or it is gone): on to the next with what is left, or back for more.</summary>
    void NextOrBack(double now)
    {
        // out in the field it hands out until the cart is empty, to whoever has room, however little they are short
        if (Cargo >= SupplyHub.Least && SetOut(now, topUp: true)) return;
        GoToHub();
    }

    bool SetOut(double now, bool topUp = false)
    {
        var u = Neediest(now, topUp);
        if (u == null) return false;
        SetOutTo(u, now);
        return true;
    }

    void SetOutTo(Unit u, double now) { _to = u; _job = Job.ToUnit; _think = now + 1.0; DriveTo(PlaceToMeet(u)); }

    // ---------------------------------------------------------------- who to supply

    /// <summary>Still there, one this hub is for, and short of at least one round.</summary>
    bool InNeed(Unit u) => u != null && IsInstanceValid(u) && u.Active && u.AliveSoldiers > 0 && u.UsesSupplies && MaySupply(u) && u.MaxAmmo - u.Ammo >= 1f;
    bool InArea(Unit u) => u.DistanceToSoldiers(Hub.Pos) <= SupplyHub.Settings.ServiceRadiusM;

    /// <summary>The unit in the hub's area with the smallest share of its ammunition, counting what other teams are already bringing it.
    /// Setting out from the hub it only looks at units below DeliverBelow; topping up, at any with room for a whole supply.</summary>
    Unit Neediest(double now, bool topUp)
    {
        Unit best = null; float bl = topUp ? 1f : Stats.DeliverBelow;
        foreach (var u in Battle.I.Units)
        {
            if (!InNeed(u) || (u == _skip && now < _skipUntil)) continue;
            float left = u.StoreLeft;
            if (left >= bl || (topUp && u.MaxAmmo - u.Ammo < u.Stats.RoundsPerSupply)) continue;
            foreach (var o in Battle.I.Units)
                if (o != this && o is SupplyTeam t && t.AliveSoldiers > 0 && t.Delivering == u) left += t.Cargo / Mathf.Max(0.001f, u.MaxAmmo / Mathf.Max(0.001f, u.Stats.RoundsPerSupply));
            if (left < bl && InArea(u)) { bl = left; best = u; }
        }
        return best;
    }

    /// <summary>Where to walk to: the unit's nearest soldier, or the door of the building it holds.</summary>
    Vector2 PlaceToMeet(Unit u) => u.InBuilding && u.GarrisonBuilding != null ? u.GarrisonBuilding.DoorToward(Anchor) : u.NearestSoldier(Anchor);
}
