using Godot;

/// <summary>
/// Place these anywhere on the map. At battle start each one spawns Count zombies scattered evenly over a disc (RadiusM)
/// or an axis-aligned rectangle (RectSizeM, centred on the node).
/// Spawned zombies wander (see ZombieStats) until they see or hear something.
/// </summary>
[Tool, GlobalClass]
public partial class ZombieSpawner : Node3D
{
    public enum ShapeKind { Disc, Rect }
    float _radius = 150f;
    ShapeKind _shape = ShapeKind.Disc;
    Vector2 _rect = new(4600f, 9800f);
    MeshInstance3D _vis;
    [Export] public int Count { get; set; } = 2000;
    [Export] public float RadiusM { get => _radius; set { _radius = value; if (IsInsideTree()) CallDeferred(nameof(Vis)); } }
    [Export] public ShapeKind Shape { get => _shape; set { _shape = value; if (IsInsideTree()) CallDeferred(nameof(Vis)); } }
    /// <summary>Rect shape only: full width (X) and depth (Z) in metres.</summary>
    [Export] public Vector2 RectSizeM { get => _rect; set { _rect = value; if (IsInsideTree()) CallDeferred(nameof(Vis)); } }
    [Export] public int Seed { get; set; } = 1;

    public override void _EnterTree() => AddToGroup("zombie_spawners");
    public override void _Ready() { Vis(); }

    void Vis()
    {
        _vis?.QueueFree();
        var mat = new StandardMaterial3D { AlbedoColor = new Color(0.8f, 0.15f, 0.15f, 0.35f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        _vis = new MeshInstance3D { Name = "SpawnerVis", Mesh = _shape == ShapeKind.Rect ? new BoxMesh { Size = new Vector3(_rect.X, 4f, _rect.Y) } : new CylinderMesh { TopRadius = _radius, BottomRadius = _radius, Height = 4f, RadialSegments = 32 }, MaterialOverride = mat, Visible = Engine.IsEditorHint(), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(_vis);
    }

    // ---- trickle: the horde is released as packs of uneven size, speed and timing instead of all at once
    /// <summary>If true, zombies are grouped into packs released over TrickleSpanS (with lulls and surges); otherwise they all wait for sound.</summary>
    [Export] public bool Trickle { get; set; } = false;
    /// <summary>When Trickle is off: true = scatter the zombies as awake packs (uneven sizes, PackSizeMedian/Sigma/SpreadM); false = an even scatter.</summary>
    [Export] public bool Clustered { get; set; } = true;
    /// <summary>PLACEHOLDER: seconds from the first to the last pack release.</summary>
    [Export] public float TrickleSpanS { get; set; } = 1500f;
    /// <summary>PLACEHOLDER: seconds before the first pack is released.</summary>
    [Export] public float StartDelayS { get; set; } = 20f;
    /// <summary>PLACEHOLDER: typical pack size.</summary>
    [Export] public int PackSizeMedian { get; set; } = 250;
    /// <summary>PLACEHOLDER: log-normal spread of pack size (0 = all equal; ~1 gives stragglers of a handful up to thousands).</summary>
    [Export] public float PackSizeSigma { get; set; } = 1.0f;
    /// <summary>PLACEHOLDER: pack radius is this times sqrt(size), metres.</summary>
    [Export] public float PackSpreadM { get; set; } = 2.5f;
    /// <summary>PLACEHOLDER: per-pack speed +/- fraction (fast packs outrun slow ones, so arrivals bunch and stretch).</summary>
    [Export] public float PackSpeedVariation { get; set; } = 0.25f;
    /// <summary>PLACEHOLDER: chance the gap before a pack is a long lull / a short surge gap.</summary>
    [Export] public float LullChance { get; set; } = 0.2f;
    [Export] public float SurgeChance { get; set; } = 0.25f;
    /// <summary>Trickle only: where released packs march (the safe edge) until they hear something else.</summary>
    [Export] public Vector2 MarchTargetM { get; set; } = new(-4500f, 0f);

    public void SpawnInto(Horde horde)
    {
        horde.Rng.Seed = (ulong)Seed;
        var rng = horde.Rng;
        if (!Trickle && Clustered)
        {
            for (int left = Count; left > 0;)
            {
                float g = Mathf.Sqrt(-2f * Mathf.Log(Mathf.Max(rng.Randf(), 1e-6f))) * Mathf.Cos(Mathf.Tau * rng.Randf());
                int n = Mathf.Min(Mathf.Clamp(Mathf.RoundToInt(PackSizeMedian * Mathf.Exp(PackSizeSigma * g)), 5, 4000), left); left -= n;
                float cx, cz;
                if (_shape == ShapeKind.Disc) { float a0 = rng.Randf() * Mathf.Tau, r0 = Mathf.Sqrt(rng.Randf()) * _radius; cx = GlobalPosition.X + Mathf.Cos(a0) * r0; cz = GlobalPosition.Z + Mathf.Sin(a0) * r0; }
                else { cx = GlobalPosition.X + (rng.Randf() - 0.5f) * _rect.X; cz = GlobalPosition.Z + (rng.Randf() - 0.5f) * _rect.Y; }
                float pr = PackSpreadM * Mathf.Sqrt(n);
                for (int m = 0; m < n; m++)
                {
                    float a = rng.Randf() * Mathf.Tau, r = Mathf.Sqrt(rng.Randf()) * pr;
                    horde.Spawn(cx + Mathf.Cos(a) * r, cz + Mathf.Sin(a) * r);
                }
            }
            return;
        }
        if (!Trickle)
        {
            if (_shape == ShapeKind.Disc) { horde.SpawnDisc(GlobalPosition, _radius, Count); return; }
            for (int k = 0; k < Count; k++)
                horde.Spawn(GlobalPosition.X + (rng.Randf() - 0.5f) * _rect.X, GlobalPosition.Z + (rng.Randf() - 0.5f) * _rect.Y);
            return;
        }
        // 1. pack sizes and a raw release schedule (exponential gaps, stretched into lulls or squeezed into surges)
        var sizes = new System.Collections.Generic.List<int>();
        for (int left = Count; left > 0;)
        {
            float g = Mathf.Sqrt(-2f * Mathf.Log(Mathf.Max(rng.Randf(), 1e-6f))) * Mathf.Cos(Mathf.Tau * rng.Randf());
            int n = Mathf.Clamp(Mathf.RoundToInt(PackSizeMedian * Mathf.Exp(PackSizeSigma * g)), 5, 4000);
            n = Mathf.Min(n, left); sizes.Add(n); left -= n;
        }
        var t = new float[sizes.Count]; float acc = 0f;
        for (int k = 0; k < t.Length; k++)
        {
            float gap = -Mathf.Log(Mathf.Max(rng.Randf(), 1e-6f)), mood = rng.Randf();
            if (mood < LullChance) gap *= 4f; else if (mood < LullChance + SurgeChance) gap *= 0.15f;
            acc += gap; t[k] = acc;
        }
        float scale = t.Length > 0 && acc > 0f ? TrickleSpanS / acc : 0f;
        // 2. place each pack and spawn it dormant
        for (int k = 0; k < t.Length; k++)
        {
            float cx, cz;
            if (_shape == ShapeKind.Disc) { float a = rng.Randf() * Mathf.Tau, r = Mathf.Sqrt(rng.Randf()) * _radius; cx = GlobalPosition.X + Mathf.Cos(a) * r; cz = GlobalPosition.Z + Mathf.Sin(a) * r; }
            else { cx = GlobalPosition.X + (rng.Randf() - 0.5f) * _rect.X; cz = GlobalPosition.Z + (rng.Randf() - 0.5f) * _rect.Y; }
            float wake = StartDelayS + t[k] * scale, mul = 1f + PackSpeedVariation * (rng.Randf() * 2f - 1f);
            float pr = PackSpreadM * Mathf.Sqrt(sizes[k]);
            for (int m = 0; m < sizes[k]; m++)
            {
                float a = rng.Randf() * Mathf.Tau, r = Mathf.Sqrt(rng.Randf()) * pr;
                horde.SpawnDormant(cx + Mathf.Cos(a) * r, cz + Mathf.Sin(a) * r, wake, mul * (1f + rng.RandfRange(-0.04f, 0.04f)), MarchTargetM.X, MarchTargetM.Y);
            }
        }
    }
}
