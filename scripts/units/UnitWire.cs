using Godot;

/// <summary>Laying barbed wire: walk to the stretch, form up behind it and put it up, out of the unit's own supplies.</summary>
public partial class Unit
{
    /// <summary>Pioneers only.</summary>
    public virtual bool CanWire => false;
    /// <summary>The wire this unit is on its way to lay, or laying.</summary>
    public Wire WireJob { get; private set; }
    Vector2 _wireAt;
    const float WireStandM = 9f;        // behind the middle of the belt

    public void OrderWire(Wire w)
    {
        if (!CanWire || w == null) return;
        var dir = (w.B - w.A).Normalized(); var fwd = new Vector2(dir.Y, -dir.X);
        var mid = (w.A + w.B) * 0.5f;
        if (fwd.Dot(mid - Anchor) < 0f) fwd = -fwd;          // work from the near side, facing across the wire
        _wireAt = mid - fwd * WireStandM;
        OrderMoveFormation(_wireAt, Mathf.Atan2(fwd.X, fwd.Y), Mathf.Max(10f, w.LengthM));
        WireJob = w;
    }

    void TickWire(float dt, int alive)
    {
        var w = WireJob;
        if (w == null) return;
        if (!IsInstanceValid(w) || w.Done) { WireJob = null; return; }
        if (Order != OrderKind.Idle || (Anchor - _wireAt).LengthSquared() > 25f) return;
        // a supply is so many rounds; without enough for the next stretch the work waits for more
        float perM = Wire.SuppliesPerM * _stats.RoundsPerSupply;
        float metres = Mathf.Min(Wire.LayMps * Mathf.Min(1f, alive / 150f) * dt, Mathf.Min(w.LengthM - w.Built, Ammo / perM));
        if (metres <= 0.001f) return;
        Ammo -= metres * perM;
        w.Build(metres);
        if (w.Done) WireJob = null;
    }
}
