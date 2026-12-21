using System.Collections.Generic;
using Godot;

/// <summary>
/// The shape of the land and what it does. A generated map has regions of flat lowland, of gently swelling ground and of broken
/// hill country, and landforms of several kinds on them. On every map slopes slow whoever climbs them, ground too steep for wheels stops vehicles off the
/// roads, and ground that stands above its surroundings sees farther, shoots farther and is heard farther.
/// </summary>
public static class Topography
{
    public enum Kind { Ridge, Knoll, Plateau, Scarp }

    /// <summary>A landform. It fits in a rectangle HalfLength along Along and HalfWidth across it (a ridge's and a knoll's skirts
    /// reach a little further).</summary>
    public struct Form
    {
        public Kind Kind;
        public Vector2 Centre, Along, Ramp;     // Ramp: the side of a plateau that can be driven up
        public float HalfLength, HalfWidth, Height, Bend, Phase;
    }

    public static readonly List<Form> Forms = new();
    static FastNoiseLite _regions, _swellWhere, _swells;

    public static void Reset() { Forms.Clear(); _regions = _swellWhere = _swells = null; }

    // ---------------------------------------------------------------- regions

    public static void SetRegions(int seed)
    {
        _regions = new FastNoiseLite { NoiseType = FastNoiseLite.NoiseTypeEnum.SimplexSmooth, Seed = seed + 91, Frequency = 1f / 3500f, FractalOctaves = 2 };
        _swellWhere = new FastNoiseLite { NoiseType = FastNoiseLite.NoiseTypeEnum.SimplexSmooth, Seed = seed + 143, Frequency = 1f / 2500f, FractalOctaves = 1 };
        _swells = new FastNoiseLite { NoiseType = FastNoiseLite.NoiseTypeEnum.SimplexSmooth, Seed = seed + 197, Frequency = 1f / SwellWaveM, FractalOctaves = 1 };
    }

    /// <summary>0 in flat lowland, 1 in broken hill country.</summary>
    public static float Roughness(float x, float z)
    {
        if (_regions == null) return 0.5f;
        float r = Mathf.SmoothStep(-0.35f, 0.35f, _regions.GetNoise2D(x, z));
        // the troops' end of the map is never more than gently rolling
        float start = Mathf.Clamp(new Vector2(Mathf.Max(x + 3600f, 0f), Mathf.Max(Mathf.Abs(z) - 900f, 0f)).Length() / 800f, 0f, 1f);
        return Mathf.Lerp(Mathf.Min(r, 0.25f), r, start);
    }

    /// <summary>PLACEHOLDER: what the rolling hills' height is multiplied by here.</summary>
    public static float HillScale(float x, float z) => Mathf.Lerp(0.25f, 1.6f, Roughness(x, z));

    // ---------------------------------------------------------------- swells

    const float SwellWaveM = 650f, SwellM = 10f;     // PLACEHOLDERS: how far apart the swells are, and how high (at most) either way

    /// <summary>0 where the ground isn't lowland, or is the half of it left flat; 1 where it swells.</summary>
    public static float Swelling(float x, float z) => _swellWhere == null ? 0f :
        (1f - Mathf.SmoothStep(0.25f, 0.55f, Roughness(x, z))) * Mathf.SmoothStep(-0.08f, 0.08f, _swellWhere.GetNoise2D(x, z));

    /// <summary>How far the swells lift (or drop) the ground here.</summary>
    public static float Swell(float x, float z)
    {
        float w = Swelling(x, z);
        return w > 0f ? _swells.GetNoise2D(x, z) * SwellM * w : 0f;
    }

    // ---------------------------------------------------------------- landforms

    static float Ease(float t) => Mathf.SmoothStep(0f, 1f, Mathf.Clamp(t, 0f, 1f));

    /// <summary>How far the landforms raise the ground here.</summary>
    public static float Raise(float x, float z)
    {
        float h = 0f;
        foreach (var f in Forms) h = Mathf.Max(h, RaiseBy(f, x, z));
        return h;
    }

    public static float RaiseBy(in Form f, float x, float z)
    {
        var d = new Vector2(x, z) - f.Centre;
        float u = d.Dot(f.Along), v = d.Dot(f.Along.Orthogonal());
        switch (f.Kind)
        {
            case Kind.Ridge:
                {
                    if (Mathf.Abs(u) > f.HalfLength) return 0f;
                    float w = (v - f.Bend * Mathf.Sin(u / f.HalfLength * 2.5f + f.Phase)) / f.HalfWidth;
                    if (Mathf.Abs(w) > 3f) return 0f;
                    return f.Height * Ease((f.HalfLength - Mathf.Abs(u)) / (f.HalfLength * 0.4f)) * Mathf.Exp(-w * w);
                }
            case Kind.Knoll:
                {
                    float r2 = d.LengthSquared() / (f.HalfWidth * f.HalfWidth * 0.5f);
                    return r2 > 9f ? 0f : f.Height * Mathf.Exp(-r2);
                }
            case Kind.Plateau:
                {
                    // flat on top; a steep rim all round but on the ramp side
                    float e = new Vector2(u / f.HalfLength, v / f.HalfWidth).Length(), dist = d.Length();
                    if (e < 1e-3f) return f.Height;
                    float toRamp = Mathf.Max(0f, d.Dot(f.Ramp) / dist);
                    float rim = Mathf.Lerp(80f, 500f, toRamp * toRamp * toRamp);
                    return f.Height * Ease((dist / e - dist) / rim + 0.5f);
                }
            default:
                {
                    // a step in the ground: a steep face on one side, a long gentle back on the other, and two ways up the face
                    if (Mathf.Abs(u) > f.HalfLength || Mathf.Abs(v) > f.HalfWidth) return 0f;
                    float s = v + f.HalfWidth * 0.6f - f.Bend * Mathf.Sin(u / f.HalfLength * 2.5f + f.Phase);
                    float gap = 0f;
                    foreach (float at in new[] { -0.4f, 0.35f })
                        gap = Mathf.Max(gap, Ease((130f - Mathf.Abs(u - at * f.HalfLength - f.Phase * 20f)) / 70f));
                    float face = Mathf.Lerp(45f, 260f, gap);
                    float up = Ease(s / face + 0.5f);
                    float back = 1f - Ease((s - face * 0.5f) / Mathf.Max(f.HalfWidth * 1.4f - face * 0.5f, 100f));
                    float side = Ease((f.HalfWidth - Mathf.Abs(v)) / 60f);
                    return f.Height * up * back * side * Ease((f.HalfLength - Mathf.Abs(u)) / 220f);
                }
        }
    }

    // ---------------------------------------------------------------- slopes

    /// <summary>PLACEHOLDERS. A grade is rise over run.</summary>
    public const float FlatGrade = 0.04f;           // gentler than this costs nothing
    public const float WheelLimit = 0.42f;          // steeper than this stops a vehicle off the road
    const float FootPerGrade = 1.2f, WheelPerGrade = 2.5f, FootLeast = 0.2f, WheelLeast = 0.3f, ProbeM = 10f;

    static float Base(float x, float z) => Terrain.Instance == null ? 0f : Terrain.Instance.BaseHeightAt(x, z);

    /// <summary>How steeply the ground rises going this way (negative: falls).</summary>
    public static float Grade(Vector2 p, Vector2 dir) => (Base(p.X + dir.X * ProbeM, p.Y + dir.Y * ProbeM) - Base(p.X, p.Y)) / ProbeM;

    /// <summary>How steep the ground is here, whichever way one faces.</summary>
    public static float Steepness(float x, float z) =>
        new Vector2(Base(x + ProbeM, z) - Base(x - ProbeM, z), Base(x, z + ProbeM) - Base(x, z - ProbeM)).Length() / (2f * ProbeM);

    /// <summary>Share of its speed somebody keeps going this way from here. Trenches and craters don't count.</summary>
    public static float Pace(Vector2 p, Vector2 dir, bool wheels)
    {
        if (dir == Vector2.Zero) return 1f;
        float g = Grade(p, dir.Normalized()) - FlatGrade;
        if (g <= 0f) return 1f;
        return wheels ? Mathf.Max(WheelLeast, 1f - WheelPerGrade * g) : Mathf.Max(FootLeast, 1f - FootPerGrade * g);
    }

    // ---------------------------------------------------------------- high ground

    const float AroundM = 500f, FullM = 35f;        // PLACEHOLDER: standing this far above the ground around gives the full advantage

    /// <summary>-1 (down in a hollow) to 1 (well above everything around).</summary>
    public static float Vantage(float x, float z)
    {
        float around = 0f;
        for (int k = 0; k < 8; k++)
        {
            float a = k * Mathf.Tau / 8f;
            around += Base(x + Mathf.Cos(a) * AroundM, z + Mathf.Sin(a) * AroundM);
        }
        return Mathf.Clamp((Base(x, z) - around / 8f) / FullM, -1f, 1f);
    }

    /// <summary>PLACEHOLDER: what a direct-fire weapon's range is multiplied by, fired from here.</summary>
    public static float RangeScale(Vector2 p) { float v = Vantage(p.X, p.Y); return 1f + v * (v > 0f ? 0.25f : 0.15f); }

    /// <summary>PLACEHOLDER: what a soldier's vision range is multiplied by.</summary>
    public static float SightScale(float x, float z) { float v = Vantage(x, z); return 1f + v * (v > 0f ? 0.4f : 0.2f); }

    /// <summary>PLACEHOLDER: what the chance of a hit is multiplied by: better firing down, worse firing up.</summary>
    public static float PlungeScale(Vector2 from, Vector2 to) => Mathf.Clamp(1f + (Base(from.X, from.Y) - Base(to.X, to.Y)) / 100f, 0.75f, 1.35f);

    /// <summary>PLACEHOLDER: decibels a source gains on a crest or loses in a hollow.</summary>
    public static float SourceDb(float x, float z) { float v = Vantage(x, z); return v * (v > 0f ? 5f : 3f); }
}
