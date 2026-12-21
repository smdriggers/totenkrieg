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
    /// <summary>A zombie "killed" the first time falls and crawls on: it has this many times the hit points...</summary>
    [Export] public float CrawlerHitsMul { get; set; } = 3f;
    /// <summary>...and goes this fraction of the pace it walked at. Only a killed crawler leaves a corpse.</summary>
    [Export] public float CrawlerSpeedMul { get; set; } = 0.5f;
    [Export] public float MeleeRangeM { get; set; } = 1.1f;
    [Export] public float AttackIntervalS { get; set; } = 1.5f;
    /// <summary>PLACEHOLDER: chance an attack wounds (before trench protection).</summary>
    [Export] public float MeleeHitChance { get; set; } = 0.6f;
    /// <summary>PLACEHOLDER: zombies aim at the sound source +/- this much so they don't all stack on one point.</summary>
    [Export] public float TargetJitterM { get; set; } = 12f;
    /// <summary>PLACEHOLDER: a zombie that can see a soldier within this range pursues that soldier (takes priority over sound).</summary>
    [Export] public float SightRangeM { get; set; } = 60f;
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

    // ---- gait and crowding
    /// <summary>PLACEHOLDER: a walking zombie veers this many degrees either side of its way, back and forth (0 = walks straight).</summary>
    [Export] public float LurchAngleDeg { get; set; } = 35f;
    /// <summary>PLACEHOLDER: seconds for one lurch to one side and back, +/-30% from zombie to zombie.</summary>
    [Export] public float LurchPeriodS { get; set; } = 4f;
    /// <summary>PLACEHOLDER: how much its pace rises and falls with each lurch (fraction).</summary>
    [Export] public float LurchPace { get; set; } = 0.3f;
    /// <summary>PLACEHOLDER: zombies don't stand closer to each other than this, metres (0 = they overlap freely).</summary>
    [Export] public float BodyM { get; set; } = 0.7f;
    /// <summary>PLACEHOLDER: far from a sound, each zombie slants off the direct way by its own angle, up to this many degrees either
    /// side, so a crowd closes on a wide front. The slant fades out over the last couple of hundred metres.</summary>
    [Export] public float FrontAngleDeg { get; set; } = 25f;
    /// <summary>PLACEHOLDER: zombies that started near each other press on and hang back together, by this much (fraction of speed)...</summary>
    [Export] public float SurgeStrength { get; set; } = 0.4f;
    /// <summary>...over a cycle this long, seconds, so a horde arrives in waves.</summary>
    [Export] public float SurgePeriodS { get; set; } = 45f;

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
