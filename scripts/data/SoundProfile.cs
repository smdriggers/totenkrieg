using Godot;

/// <summary>One kind of sound activity ("MG firing", "squad firing", "gun report"...).</summary>
[Tool, GlobalClass]
public partial class SoundProfile : Resource
{
    [Export] public string SourceName { get; set; } = "Sound";

    /// <summary>Level in dB measured at ReferenceDistanceM from the source.</summary>
    [Export] public float LevelDb { get; set; } = 160f;

    [Export] public float ReferenceDistanceM { get; set; } = 1f;

    /// <summary>Only used for one-shot events (artillery report / burst): how long the sound lasts. Continuous activities ignore it.</summary>
    [Export] public float DurationS { get; set; } = 1.5f;

    /// <summary>If true, a group of N shooters adds 10*log10(N) dB (incoherent sum). Squad firing uses this.</summary>
    [Export] public bool AddCountDb { get; set; } = false;

    [Export(PropertyHint.MultilineText)] public string Note { get; set; } = "";
}
