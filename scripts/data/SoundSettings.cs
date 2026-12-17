using Godot;

/// <summary>Global sound-system constants from the design doc (Section 8). Edit the .tres to tweak.</summary>
[Tool, GlobalClass]
public partial class SoundSettings : Resource
{
    /// <summary>Anything quieter than this is inaudible to zombies.</summary>
    [Export] public float FloorDb { get; set; } = 45f;
    /// <summary>Speed of sound. Doc: ~343 m/s.</summary>
    [Export] public float SpeedMps { get; set; } = 343f;
    /// <summary>Doc: a sound fades over ~1 s after its last part reaches a listener.</summary>
    [Export] public float FadeS { get; set; } = 1f;
    /// <summary>PLACEHOLDER (not in doc): extra air absorption per km. 0 = pure inverse-square as the doc says.</summary>
    [Export] public float ExtraDbPerKm { get; set; } = 0f;
    /// <summary>Resolution of the combined flow field. Doc suggests 5 m; 25 m is the default to keep it cheap. Rebuilds 10x per second.</summary>
    [Export] public float FieldCellM { get; set; } = 25f;
    [Export] public float FieldIntervalS { get; set; } = 0.1f;
    /// <summary>Debug rings: how long after a sound starts its wavefront ring is drawn.</summary>
    [Export] public float RingMaxAgeS { get; set; } = 16f;
}
