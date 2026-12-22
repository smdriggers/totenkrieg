using Godot;

/// <summary>
/// Fatigue and watches. A unit on duty tires, faster when it marches, digs or fights and at night. Tired men shoot worse, march
/// slower and see less. Only rest takes it away: a resting unit sleeps where it stands (or once it is into its trench or building),
/// seeing and firing nothing, so another unit has to hold its place. Zombies close by, or an order, wake it, and waking takes a moment.
/// All numbers PLACEHOLDER.
/// </summary>
public partial class Unit
{
    /// <summary>Off in the older scripted checks.</summary>
    public static bool Tiring = true;

    // per game hour
    const float AwakePerH = 0.04f, MarchPerH = 0.05f, WorkPerH = 0.07f, FightPerH = 0.06f, NightMul = 1.5f, SleepPerH = 0.14f;
    const float TiredFrom = 0.35f;              // no effect up to here
    public const float WakeS = 10f;
    const float AlarmM = 40f;                   // zombies this close beyond the unit's flank wake it
    const float SleepSightM = 40f;              // the one man who is up

    /// <summary>0 = fresh, 1 = spent.</summary>
    public float Fatigue;
    /// <summary>Ordered to rest.</summary>
    public bool Resting { get; private set; }
    float _wakeT, _alarmT;

    /// <summary>Only fighting units keep watches.</summary>
    public bool CanRest => Armed;
    /// <summary>Resting and settled: actually sleeping.</summary>
    public bool Asleep => Resting && Settled;
    /// <summary>Just roused and not yet able to do anything.</summary>
    public bool Waking => _wakeT > 0f;

    float Worn => Tiring ? Mathf.Clamp((Fatigue - TiredFrom) / (1f - TiredFrom), 0f, 1f) : 0f;
    /// <summary>Multipliers for a tired unit.</summary>
    public float AimScale => 1f - 0.4f * Worn;
    public float PaceScale => 1f - 0.3f * Worn;
    public float EyeScale => 1f - 0.2f * Worn;

    public string FatigueText => Fatigue < TiredFrom ? "fresh" : Fatigue < 0.65f ? "tired" : Fatigue < 0.9f ? "weary" : "exhausted";

    /// <summary>How far one of its men can see from x, z, by day or night.</summary>
    public float SightAt(float x, float z)
    {
        float far = Stats.VisionRangeM * Topography.SightScale(x, z) * DayNight.SightScale * EyeScale;
        return Asleep ? Mathf.Min(far, SleepSightM) : far;
    }

    /// <summary>Lie down. A unit on the march halts; one on its way into a trench or building finishes going in first.</summary>
    public void OrderRest()
    {
        if (!CanRest) return;
        if (Order == OrderKind.Bound) { Order = OrderKind.Idle; CloseUp(); }
        HaltIfMarching();
        WireJob = null;
        Resting = true; _wakeT = 0f;
    }

    /// <summary>Back on duty. Men who were asleep take a moment.</summary>
    public void Wake()
    {
        if (!Resting) return;
        if (Asleep) _wakeT = WakeS;
        Resting = false;
    }

    void TickFatigue(float dt, double now)
    {
        if (!CanRest) return;
        _wakeT = Mathf.Max(0f, _wakeT - dt);
        float hours = dt / DayNight.SecondsPerHour;
        if (Asleep)
        {
            Fatigue = Mathf.Max(0f, Fatigue - SleepPerH * hours);
            _alarmT -= dt;
            if (_alarmT > 0f) return;
            _alarmT = 0.5f;
            Battle.I.Horde.GatherNear(Anchor, FrontageM * 0.5f + AlarmM, 1, _near);
            if (_near.Count == 0) return;
            Wake();
            Battle.I.Notify($"{UnitName}: woken, zombies close");
            return;
        }
        if (!Tiring) return;
        float rate = AwakePerH;
        if (Order is OrderKind.Move or OrderKind.Bound || (Order == OrderKind.Occupy && !InTrench) || (Order == OrderKind.Garrison && !InBuilding)) rate += MarchPerH;
        if (Digging || (WireJob != null && Order == OrderKind.Idle)) rate += WorkPerH;
        if (now - _lastShot < 2.0) rate += FightPerH;
        if (DayNight.IsNight) rate *= NightMul;
        Fatigue = Mathf.Min(1f, Fatigue + rate * hours);
    }
}
