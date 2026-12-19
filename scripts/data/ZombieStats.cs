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

    // ---- stirring: zombies on the move after something rouse idle ones nearby, who make for the same place
    /// <summary>PLACEHOLDER: side of the squares zombies notice each other in, metres (an idle one looks at its own and the eight round it).</summary>
    [Export] public float StirCellM { get; set; } = 75f;
    /// <summary>PLACEHOLDER: it takes at least this many roused zombies in a square to stir anyone.</summary>
    [Export] public int StirMinMovers { get; set; } = 5;
    /// <summary>PLACEHOLDER: chance per second that an idle zombie by a roused group joins in. 0 = no chain reaction.</summary>
    [Export] public float StirChancePerS { get; set; } = 0.3f;
    /// <summary>PLACEHOLDER: a stirred zombie is this much as roused as the one that stirred it (one that hears or sees for itself: 1).</summary>
    [Export] public float StirPassOn { get; set; } = 0.8f;
    /// <summary>PLACEHOLDER: too little roused to matter; the chain stops here.</summary>
    [Export] public float StirMin { get; set; } = 0.25f;
    /// <summary>PLACEHOLDER: seconds for a fully roused zombie with nothing more to hear or see to calm down.</summary>
    [Export] public float CalmDownS { get; set; } = 60f;

    // ---- wandering: zombies that have nothing to chase or listen to drift about, with a slight lean toward the safe edge
    /// <summary>PLACEHOLDER: shamble speed while wandering, m/s (a trudge, well under the pursuit speed).</summary>
    [Export] public float WanderSpeedMps { get; set; } = 0.8f;
    /// <summary>PLACEHOLDER: how strongly each wander leg leans toward SafeDirection. 0 = pure random walk, ~0.5 = slight drift, 2+ = a steady march.</summary>
    [Export] public float WanderBias { get; set; } = 0.5f;
    /// <summary>Direction of the safe edge of the map (x,z). The default points west, where the player's troops start.</summary>
    [Export] public Vector2 SafeDirection { get; set; } = new(-1f, 0f);
    /// <summary>PLACEHOLDER: each wander leg lasts a random time between these, seconds.</summary>
    [Export] public float WanderLegMinS { get; set; } = 6f;
    [Export] public float WanderLegMaxS { get; set; } = 20f;
    /// <summary>PLACEHOLDER: chance that the next leg is a pause (standing about) instead of a walk, and how long it lasts.</summary>
    [Export] public float WanderPauseChance { get; set; } = 0.35f;
    [Export] public float WanderPauseMinS { get; set; } = 2f;
    [Export] public float WanderPauseMaxS { get; set; } = 10f;
}
