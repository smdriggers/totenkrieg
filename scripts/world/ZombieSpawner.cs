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
    /// <summary>When Trickle is off: true = scatter the zombies as awake packs (uneven sizes, PackSizeMedian/Sigma/SpreadM); false = spaced evenly.</summary>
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

    /// <summary>Even scatter only. PLACEHOLDER: the spacing is bent by smooth noise, moving each zombie up to about this far, so it
    /// is thicker here and thinner there without forming clumps. 0 = perfectly even.</summary>
    [Export] public float DistortM { get; set; } = 0f;
    /// <summary>PLACEHOLDER: roughly how far apart the thick and thin places are, metres.</summary>
    [Export] public float DistortScaleM { get; set; } = 2000f;

    /// <summary>Even scatter only. PLACEHOLDER: the western side thins out over this many metres, half inside the rectangle and half
    /// beyond it, instead of stopping at a line. 0 = a hard edge.</summary>
    [Export] public float WestFadeM { get; set; } = 0f;

    // ---- inflow: during the battle more walk in over the north, south and east edges of the map (the west is the safe side)
    /// <summary>PLACEHOLDER: zombies a minute over all three edges together, one at a time, each at its own random place. 0 = none.</summary>
    [Export] public float InflowPerMinute { get; set; } = 0f;
    /// <summary>PLACEHOLDER: a newcomer walks this long straight in from its edge before it starts to wander.</summary>
    [Export] public float InflowWalkS { get; set; } = 400f;

    float _due;
    readonly RandomNumberGenerator _in = new();

    /// <summary>One sim step of the inflow. Only the east edge and the eastern halves of the north and south edges are used.</summary>
    public void Inflow(Horde horde, float dt, float mapSize)
    {
        if (InflowPerMinute <= 0f) return;
        _due += InflowPerMinute / 60f * dt;
        float edge = mapSize * 0.5f - 30f;
        for (; _due >= 1f; _due -= 1f)
        {
            float at = _in.Randf() * 4f * edge;      // half the north edge, half the south edge, then the whole east edge
            Vector2 p, inward;
            if (at < edge) { p = new(at, -edge); inward = new(0f, 1f); }
            else if (at < 2f * edge) { p = new(at - edge, edge); inward = new(0f, -1f); }
            else { p = new(edge, at - 3f * edge); inward = new(-1f, 0f); }
            p += inward * (_in.Randf() * 60f);
            horde.SpawnEntering(p.X, p.Y, inward, InflowWalkS * _in.RandfRange(0.5f, 1.5f));
        }
    }

    public void SpawnInto(Horde horde)
    {
        _in.Seed = (ulong)Seed * 31 + 7;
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
            // one to each cell of a grid over the rectangle, anywhere within it: no clumps and no bare patches
            int cols = Mathf.Max(1, Mathf.CeilToInt(Mathf.Sqrt(Count * _rect.X / _rect.Y))), rows = Mathf.CeilToInt(Count / (float)cols);
            float w = _rect.X / cols, h = _rect.Y / rows, x0 = GlobalPosition.X - _rect.X * 0.5f, z0 = GlobalPosition.Z - _rect.Y * 0.5f;
            var nx = new FastNoiseLite { Seed = Seed, Frequency = 1f / DistortScaleM, FractalOctaves = 1 };
            var nz = new FastNoiseLite { Seed = Seed + 57, Frequency = 1f / DistortScaleM, FractalOctaves = 1 };
            for (int k = 0; k < Count; k++)
            {
                int cell = (int)((long)k * cols * rows / Count);     // the few spare cells are left out all over, not in one corner
                float x = x0 + (cell % cols + rng.Randf()) * w, z = z0 + (cell / cols + rng.Randf()) * h;
                if (DistortM > 0f)
                {
                    // fades out towards the rectangle's sides, so nobody is pushed over them
                    float room = Mathf.Min(Mathf.Min(x - x0, x0 + _rect.X - x), Mathf.Min(z - z0, z0 + _rect.Y - z));
                    float a = DistortM * 2f * Mathf.Clamp(room / (DistortM * 2f), 0f, 1f);
                    float wx = nx.GetNoise2D(x, z) * a, wz = nz.GetNoise2D(x, z) * a;
                    x = Mathf.Clamp(x + wx, x0, x0 + _rect.X); z = Mathf.Clamp(z + wz, z0, z0 + _rect.Y);
                }
                // the westernmost strip, half as wide as the fade, is stretched over all of it: thinner the further west
                if (x - x0 < WestFadeM * 0.5f) x = x0 - WestFadeM * 0.5f + Mathf.Sqrt(2f * WestFadeM * (x - x0));
                horde.Spawn(x, z);
            }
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
