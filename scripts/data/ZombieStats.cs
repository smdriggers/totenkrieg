using Godot;

[Tool, GlobalClass]
public partial class ZombieStats : Resource
{
    /// <summary>Doc says ~3 mph (1.34 m/s). Raised to 2.5 m/s (~5.6 mph) at the designer's request so the horde arrives in a playable time.</summary>
    [Export] public float SpeedMps { get; set; } = 2.5f;
    /// <summary>PLACEHOLDER: per-zombie speed spread (+/- fraction) so the horde isn't a rigid block.</summary>
    [Export] public float SpeedVariation { get; set; } = 0.12f;
    /// <summary>PLACEHOLDER</summary>
    [Export] public float HitPoints { get; set; } = 3f;
    [Export] public float MeleeRangeM { get; set; } = 1.1f;
    [Export] public float AttackIntervalS { get; set; } = 1.5f;
    /// <summary>PLACEHOLDER: chance an attack wounds (before trench protection).</summary>
    [Export] public float MeleeHitChance { get; set; } = 0.6f;
    /// <summary>PLACEHOLDER: zombies aim at the sound source +/- this much so they don't all stack on one point.</summary>
    [Export] public float TargetJitterM { get; set; } = 12f;
    /// <summary>PLACEHOLDER: a zombie that can see a soldier within this range pursues that soldier (takes priority over sound).</summary>
    [Export] public float SightRangeM { get; set; } = 45f;
    /// <summary>PLACEHOLDER: a pursuing zombie gives up when its target is further than SightRangeM times this.</summary>
    [Export] public float LoseSightFactor { get; set; } = 1.6f;
    /// <summary>Zombie stops when this close to the sound source point.</summary>
    [Export] public float ArrivalRadiusM { get; set; } = 2f;
    /// <summary>PLACEHOLDER: uphill speed loss per unit grade (rise/run). 2.5: a 20% slope halves speed less a bit; ~36% crawls.</summary>
    [Export] public float UphillPenalty { get; set; } = 2.5f;
    /// <summary>PLACEHOLDER: floor on the slope speed factor (steep ground never fully stops them).</summary>
    [Export] public float MinGradeSpeed { get; set; } = 0.1f;
    /// <summary>PLACEHOLDER: extra speed per unit downhill grade (capped at +25%).</summary>
    [Export] public float DownhillBonus { get; set; } = 0.4f;
    /// <summary>How far ahead (m) a zombie looks when choosing a heading around steep or blocked ground.</summary>
    [Export] public float SteerProbeM { get; set; } = 6f;
    /// <summary>PLACEHOLDER: a dormant pack that hears gunfire/shelling has its remaining wait multiplied by this (0 = wakes at once, 1 = ignores sound).</summary>
    [Export] public float SoundPullFactor { get; set; } = 0.25f;
}
