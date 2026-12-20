using Godot;

/// <summary>
/// Editable stats for a kind of unit. Values marked PLACEHOLDER are not in the design doc.
/// </summary>
[Tool, GlobalClass]
public partial class UnitStats : Resource
{
    [ExportGroup("General")]
    [Export] public string DisplayName { get; set; } = "Unit";
    [Export] public Color Tint { get; set; } = new Color(0.35f, 0.42f, 0.30f);
    /// <summary>PLACEHOLDER: walking speed.</summary>
    [Export] public float MoveSpeedMps { get; set; } = 2.2f;

    /// <summary>PLACEHOLDER: soldiers that fall behind their place run at this multiple of walking speed to catch up.</summary>
    [Export] public float RunMultiplier { get; set; } = 2.2f;

    /// <summary>PLACEHOLDER: on a road the unit moves this many times as fast. Also decides how big a detour by road is worth it.</summary>
    [Export] public float RoadSpeed { get; set; } = 1.4f;

    /// <summary>PLACEHOLDER: how much the unit's vehicle, gun or cart wears open ground, in men walking over it. Its men count 1 each.</summary>
    [Export] public float GroundWear { get; set; } = 0f;

    /// <summary>PLACEHOLDER: how far this unit can see over open, level ground (blocked by terrain, forest, buildings, hedges).</summary>
    [Export] public float VisionRangeM { get; set; } = 600f;

    [ExportGroup("Direct fire (rifles, MGs)")]
    /// <summary>PLACEHOLDER</summary>
    [Export] public float RangeM { get; set; } = 450f;
    /// <summary>PLACEHOLDER. Per soldier if RatePerSoldier, otherwise per unit (an MG team).</summary>
    [Export] public float ShotsPerMinute { get; set; } = 15f;
    [Export] public bool RatePerSoldier { get; set; } = true;
    /// <summary>PLACEHOLDER hit chance at point blank and at max range.</summary>
    [Export] public float HitChanceNear { get; set; } = 0.18f;
    [Export] public float HitChanceFar { get; set; } = 0.015f;
    /// <summary>PLACEHOLDER: how the hit chance falls between the two. 1 = evenly; above 1 = quickly at first, then levelling off.</summary>
    [Export] public float HitFalloff { get; set; } = 1f;
    /// <summary>Chance that one direct-fire shot at a zombie this far away hits it.</summary>
    public float HitChanceAt(float dist) =>
        HitChanceFar + (HitChanceNear - HitChanceFar) * Mathf.Pow(1f - Mathf.Clamp(dist / RangeM, 0f, 1f), HitFalloff);
    [Export] public float Damage { get; set; } = 1f;
    [Export] public SoundProfile FireSound { get; set; }
    /// <summary>Radius around a Fire-at point that a unit will shoot zombies in.</summary>
    [Export] public float FireAreaRadiusM { get; set; } = 40f;

    [ExportGroup("Skirmish line")]
    /// <summary>Fire and advance / withdraw: how fast a man walks between shots.</summary>
    [Export] public float SkirmishSpeedMps { get; set; } = 2f;
    /// <summary>PLACEHOLDER: space between men in a row, and between the three rows.</summary>
    [Export] public float SkirmishSpacingM { get; set; } = 4f;
    /// <summary>PLACEHOLDER: on the move, men stop to shoot only at zombies this close.</summary>
    [Export] public float SkirmishFireM { get; set; } = 250f;
    /// <summary>Advancing, a man comes no nearer to a zombie than this (50 yards).</summary>
    [Export] public float SkirmishStandOffM { get; set; } = 45.7f;

    [ExportGroup("Indirect fire (artillery)")]
    /// <summary>PLACEHOLDER</summary>
    [Export] public float MinRangeM { get; set; } = 300f;
    [Export] public float MaxRangeM { get; set; } = 5500f;
    [Export] public float ReloadS { get; set; } = 6f;
    [Export] public float FlightTimeS { get; set; } = 8f;
    /// <summary>How high the shell is drawn to climb; 0: what its flight time gives.</summary>
    [Export] public float ArcApexM { get; set; } = 0f;
    /// <summary>PLACEHOLDER: shells land anywhere within this many metres of the aim point at maximum range; less when closer.</summary>
    [Export] public float ScatterM { get; set; } = 40f;
    /// <summary>PLACEHOLDER: at short range the scatter never falls below this share of ScatterM.</summary>
    [Export] public float ScatterNearShare { get; set; } = 0.4f;
    [Export] public float BlastRadiusM { get; set; } = 12f;
    /// <summary>Chance each zombie inside the blast radius is killed.</summary>
    [Export] public float BlastKillChance { get; set; } = 0.85f;
    [Export] public SoundProfile BurstSound { get; set; }
    /// <summary>Whether a burst digs a full crater and knocks down what stands in it; otherwise it only leaves a little hole.</summary>
    [Export] public bool BlastWrecks { get; set; } = true;

    [ExportGroup("Ammunition")]
    /// <summary>PLACEHOLDER: rounds (or shells) carried when full. Per living soldier if AmmoPerSoldier, otherwise for the whole unit.</summary>
    [Export] public float MaxAmmo { get; set; } = 60f;
    [Export] public bool AmmoPerSoldier { get; set; } = true;
    /// <summary>PLACEHOLDER: how many rounds (or shells) one supply replaces.</summary>
    [Export] public float RoundsPerSupply { get; set; } = 60f;

    /// <summary>PLACEHOLDER: supplies one runner brings back from a hub when the unit has run out.</summary>
    [Export] public float RunnerLoad { get; set; } = 5f;

    [ExportGroup("Supply trucks and teams")]
    /// <summary>PLACEHOLDER: supplies carried when full. Only used by SupplyTruck and SupplyTeam.</summary>
    [Export] public float SupplyCapacity { get; set; } = 0f;
    /// <summary>PLACEHOLDER: how far a stopped truck or team hands out supply, to a unit's nearest soldier.</summary>
    [Export] public float ResupplyRangeM { get; set; } = 60f;
    /// <summary>PLACEHOLDER: supplies a truck or team hands out per second, to all units together.</summary>
    [Export] public float ResupplyRatePerS { get; set; } = 10f;
    /// <summary>Noise it makes while it moves (a truck's engine); zombies that hear it come. None: silent.</summary>
    [Export] public SoundProfile MoveSound { get; set; }
    /// <summary>PLACEHOLDER: supplies a truck puts on a forward hub per second.</summary>
    [Export] public float UnloadRatePerS { get; set; } = 50f;
    /// <summary>PLACEHOLDER: a hub's distribution teams go to units with less than this share of their ammunition left.</summary>
    [Export] public float DeliverBelow { get; set; } = 0.8f;
    /// <summary>PLACEHOLDER: after a delivery, a team with less than this share of its load left goes back to the hub instead of on to the next unit.</summary>
    [Export] public float ReloadBelow { get; set; } = 0.2f;

    [ExportGroup("Survivability (melee wounds)")]
    /// <summary>PLACEHOLDER: zombie hits needed to put a soldier down.</summary>
    [Export] public int WoundsToDown { get; set; } = 3;
    /// <summary>PLACEHOLDER: chance the first wound infects the soldier (doc: "may turn into a zombie").</summary>
    [Export] public float TurnChanceOnWound { get; set; } = 0.35f;
    /// <summary>PLACEHOLDER: seconds from infection until the soldier rises as a zombie.</summary>
    [Export] public float TurnDelayS { get; set; } = 12f;

    /// <summary>Share of zombie attacks that get through to the man at all (armour): 1 for cloth.</summary>
    [Export] public float ZombieDamageTaken { get; set; } = 1f;

    [ExportGroup("Digging in")]
    /// <summary>PLACEHOLDER: seconds to fully dig in.</summary>
    [Export] public float DigTimeS { get; set; } = 300f;
    /// <summary>PLACEHOLDER: chance a zombie hit is negated at full dig-in depth.</summary>
    [Export] public float MaxDigProtection { get; set; } = 0.6f;
}
