using System.Collections.Generic;
using Godot;

/// <summary>
/// A lesser watercourse of a generated map: from its mouth (on the river, or on the low edge of the map) up to its source,
/// with one meander. Shallow enough to wade anywhere, which slows whoever does. "Up" is the distance from the mouth.
/// </summary>
public class Stream
{
    public const float HalfWidth = 4f;          // PLACEHOLDER
    public const float Step = 20f;              // between the entries of the level table

    public Vector2 Mouth, Dir, Perp;
    public float Length, Swing, Wave, Phase;
    public float[] Level;                       // water level, from the mouth up: only ever rises

    float Bend(float up) => Swing * Mathf.Sin(up / Wave + Phase) * Mathf.Min(up / 300f, 1f);
    public Vector2 Centre(float up) => Mouth + Dir * up + Perp * Bend(up);
    public float LevelAt(float up) => River.Sample(Level, up / Step);

    /// <summary>How far a place is to one side of the stream, and how far up it; false if it is beyond either end.</summary>
    public bool Near(float x, float z, out float off, out float up)
    {
        var d = new Vector2(x, z) - Mouth;
        up = d.Dot(Dir); off = 0f;
        if (up < -10f || up > Length) return false;
        off = d.Dot(Perp) - Bend(up);
        return true;
    }
}

/// <summary>
/// The river of a generated map: a straight course from edge to edge in any direction, with two sine meanders, deep water
/// everywhere but at its crossings. Everything is worked out from the course, so asking about a place is cheap and safe from
/// any thread. Positions are (x, z). "Along" is how far down the course, "off" how far to one side of the centre line.
/// </summary>
public static class River
{
    public struct Crossing { public float Along, Half; public bool Bridge; }   // Half: half the width of the way over

    public const float HalfWidth = 12f;          // PLACEHOLDER: deep water either side of the centre line
    public const float ApproachM = 25f;          // a crossing is entered this far back from the water
    public const float BridgeHalf = 8f, FordHalf = 20f;

    /// <summary>The level is generated: its river (if any) replaces the built-in stream.</summary>
    public static bool Generated;
    public static bool Active;
    public static readonly List<Crossing> Crossings = new();

    static Vector2 _dir, _perp;
    static float _off, _a1, _a2, _l1, _l2, _p1, _p2;

    public static void Reset() { Generated = false; Active = false; Crossings.Clear(); Streams.Clear(); Ridges.Clear(); _level = null; Fall = Vector2.Right; Woods.Reset(); }

    // ---- ridges: long rises that hide what is behind them. Water cuts through them like through any other ground.
    public struct Ridge { public Vector2 Centre, Along; public float HalfLength, HalfWidth, Height; }
    public static readonly List<Ridge> Ridges = new();

    /// <summary>How far the ridges raise the ground here.</summary>
    public static float RidgeHeight(float x, float z)
    {
        float h = 0f;
        foreach (var r in Ridges)
        {
            var d = new Vector2(x, z) - r.Centre;
            float u = Mathf.Abs(d.Dot(r.Along)), v = d.Dot(r.Along.Orthogonal()) / r.HalfWidth;
            if (u > r.HalfLength || Mathf.Abs(v) > 3f) continue;
            float end = Mathf.SmoothStep(0f, 1f, Mathf.Clamp((r.HalfLength - u) / (r.HalfLength * 0.4f), 0f, 1f));
            h = Mathf.Max(h, r.Height * end * Mathf.Exp(-v * v));
        }
        return h;
    }

    // ---- the lie of the water
    public static readonly List<Stream> Streams = new();
    /// <summary>The way the land falls, and so the way the water runs.</summary>
    public static Vector2 Fall = Vector2.Right;
    public const float WadePace = 0.45f, WheelWadePace = 0.3f;      // PLACEHOLDER: share of its speed somebody wading keeps
    const float Depth = 0.6f;                   // the bed below the water, as far as the ground mesh shows it
    const float LevelStep = 20f, LevelFrom = -8000f;
    static float[] _level;                      // the river's water level along its course

    public static Vector2 Direction => _dir;
    /// <summary>1 if the river runs towards greater "along", -1 if the other way.</summary>
    public static float Flow => _dir.Dot(Fall) >= 0f ? 1f : -1f;
    public static float LevelAt(float along) => Sample(_level, (along - LevelFrom) / LevelStep);

    public static float Sample(float[] a, float at)
    {
        if (a == null) return 0f;
        at = Mathf.Clamp(at, 0f, a.Length - 1.001f);
        int i = (int)at;
        return Mathf.Lerp(a[i], a[i + 1], at - i);
    }

    /// <summary>Work out every water level from the ground as it would be with no water: each runs downhill all the way,
    /// cutting through whatever stands across it.</summary>
    public static void BuildLevels(System.Func<float, float, float> ground)
    {
        float half = 5000f;
        float At(Vector2 p) => ground(Mathf.Clamp(p.X, -half, half), Mathf.Clamp(p.Y, -half, half));
        if (Active)
        {
            _level = new float[(int)(-2f * LevelFrom / LevelStep) + 2];
            float prev = float.MaxValue;
            for (int k = 0; k < _level.Length; k++)
            {
                int i = Flow > 0f ? k : _level.Length - 1 - k;      // from the upstream end
                prev = Mathf.Min(prev - 0.0008f * LevelStep, At(Centre(LevelFrom + i * LevelStep)) - 3f);
                _level[i] = prev;
            }
        }
        foreach (var s in Streams)
        {
            s.Level = new float[(int)(s.Length / Stream.Step) + 2];
            float prev = float.MaxValue;
            for (int i = s.Level.Length - 1; i >= 0; i--)
            {
                prev = Mathf.Min(prev - 0.002f * Stream.Step, At(s.Centre(i * Stream.Step)) - 2.5f);
                s.Level[i] = prev;
            }
            if (!Active) continue;
            // it meets the river at the river's level
            float mouth = LevelAt(Along(s.Mouth.X, s.Mouth.Y));
            for (int i = 0; i < s.Level.Length; i++)
                s.Level[i] = Mathf.Clamp(s.Level[i], mouth + 0.002f * i * Stream.Step, mouth + 0.02f * i * Stream.Step);
        }
    }

    /// <summary>The ground at a place once the water has cut its valleys into it.</summary>
    public static float Carve(float x, float z, float ground)
    {
        float cut = ground, bed = float.MaxValue;
        void Valley(float off, float level, float flat, float least, float steep, float fade)
        {
            float d = Mathf.Abs(off), floor = level - Depth;
            if (d <= flat) { bed = Mathf.Min(bed, floor); return; }
            float width = Mathf.Max(least, Mathf.Abs(ground - floor) * steep);
            if (d >= flat + width) return;
            float h = Mathf.Lerp(floor, ground, Mathf.SmoothStep(0f, 1f, (d - flat) / width));
            cut = Mathf.Min(cut, Mathf.Lerp(ground, h, fade));
        }
        // the flat floor reaches well past the water: the ground mesh is only 20 m fine
        if (Active) Valley(Off(x, z), LevelAt(Along(x, z)), HalfWidth + 28f, 200f, 5f, 1f);
        foreach (var s in Streams)
            if (s.Near(x, z, out float off, out float up))
                Valley(off, s.LevelAt(up), Stream.HalfWidth + 28f, 60f, 4f, Mathf.Clamp((s.Length - up) / 300f, 0f, 1f));
        return bed < float.MaxValue ? bed : cut;
    }

    /// <summary>Whether somebody here has wet feet: in a stream, or on a ford.</summary>
    public static bool Wading(float x, float z)
    {
        if (!Generated) return false;
        if (Active && Mathf.Abs(Off(x, z)) < HalfWidth)
        {
            float u = Along(x, z);
            foreach (var c in Crossings) if (Mathf.Abs(u - c.Along) < c.Half) return !c.Bridge;
        }
        foreach (var s in Streams)
            if (s.Near(x, z, out float off, out float up) && up < s.Length - 300f && Mathf.Abs(off) < Stream.HalfWidth) return true;
        return false;
    }

    /// <summary>The share of its speed somebody keeps here.</summary>
    public static float Pace(float x, float z, bool wheels = false) => Wading(x, z) ? (wheels ? WheelWadePace : WadePace) : Woods.Pace(x, z, wheels);

    public static void SetCourse(float angle, Vector2 through, RandomNumberGenerator rng)
    {
        _dir = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle)); _perp = new Vector2(_dir.Y, -_dir.X);
        _a1 = rng.RandfRange(150f, 450f); _l1 = rng.RandfRange(1100f, 1900f); _p1 = rng.Randf() * Mathf.Tau;
        _a2 = rng.RandfRange(40f, 140f); _l2 = rng.RandfRange(380f, 650f); _p2 = rng.Randf() * Mathf.Tau;
        _off = through.Dot(_perp) - Bend(through.Dot(_dir));
        Active = true;
    }

    static float Bend(float u) => _a1 * Mathf.Sin(u / _l1 + _p1) + _a2 * Mathf.Sin(u / _l2 + _p2);

    public static float Along(float x, float z) => x * _dir.X + z * _dir.Y;
    public static float Off(float x, float z) => x * _perp.X + z * _perp.Y - _off - Bend(Along(x, z));
    public static Vector2 Centre(float along) => _dir * along + _perp * (_off + Bend(along));
    static float Side(float off) => off < 0f ? -1f : 1f;

    public static bool Deep(float x, float z)
    {
        if (!Active || Mathf.Abs(Off(x, z)) >= HalfWidth) return false;
        float u = Along(x, z);
        foreach (var c in Crossings) if (Mathf.Abs(u - c.Along) < c.Half) return false;
        return true;
    }

    /// <summary>A place moved to the nearer bank if it is in deep water.</summary>
    public static Vector2 Dry(Vector2 p, float margin = 3f)
    {
        if (!Deep(p.X, p.Y)) return p;
        float off = Off(p.X, p.Y);
        return p + _perp * (Side(off) * (HalfWidth + margin) - off);
    }

    /// <summary>The point on one bank from which a crossing is entered.</summary>
    static Vector2 End(in Crossing c, float side, float lateral) => Centre(c.Along + lateral) + _perp * (side * (HalfWidth + ApproachM));

    static bool On(in Crossing c, Vector2 p) => Mathf.Abs(Along(p.X, p.Y) - c.Along) < c.Half && Mathf.Abs(Off(p.X, p.Y)) < HalfWidth + ApproachM + 1f;

    public static bool Apart(Vector2 a, Vector2 b) => Active && Side(Off(a.X, a.Y)) != Side(Off(b.X, b.Y));

    /// <summary>The crossing that makes the shortest way from one place to another; -1 if there is none it can use.</summary>
    static int Best(Vector2 from, Vector2 to, bool bridgeOnly)
    {
        float side = Side(Off(to.X, to.Y)), best = float.MaxValue; int found = -1;
        for (int i = 0; i < Crossings.Count; i++)
        {
            var c = Crossings[i];
            if (bridgeOnly && !c.Bridge) continue;
            float cost = (On(c, from) ? 0f : (End(c, -side, 0f) - from).Length()) + (End(c, side, 0f) - to).Length();
            if (cost < best) { best = cost; found = i; }
        }
        return found;
    }

    /// <summary>For a march from one bank to the other: where to enter a crossing (null if already on it) and where it comes out.</summary>
    public static bool Over(Vector2 from, Vector2 to, bool bridgeOnly, out Vector2? enter, out Vector2 leave)
    {
        enter = null; leave = to;
        int i = Best(from, to, bridgeOnly);
        if (i < 0) return false;
        var c = Crossings[i]; float side = Side(Off(to.X, to.Y));
        if (!On(c, from)) enter = End(c, -side, 0f);
        leave = End(c, side, 0f);
        return true;
    }

    /// <summary>Somebody walking at p after goal: if the river is between them, the place to walk at instead.</summary>
    public static bool Via(Vector2 p, ref Vector2 goal, bool bridgeOnly = false)
    {
        if (!Active) return false;
        float off = Off(p.X, p.Y), goalSide = Side(Off(goal.X, goal.Y));
        bool wet = Mathf.Abs(off) < HalfWidth + 1f;
        // a place on a crossing, over the water, is reached from the crossing's end, not by cutting across from the bank
        bool overWater = Mathf.Abs(Off(goal.X, goal.Y)) < HalfWidth;
        if (!wet && Side(off) == goalSide && !overWater) return false;
        int i = Best(p, goal, bridgeOnly);
        if (i < 0) return false;
        var c = Crossings[i];
        if (!wet && Side(off) == goalSide && On(c, p)) return false;
        // abreast rather than in single file: keep the place across the width that he already has
        float lat = Mathf.Clamp(Along(p.X, p.Y) - c.Along, -c.Half * 0.6f, c.Half * 0.6f);
        goal = End(c, On(c, p) ? goalSide : Side(off), lat);
        return true;
    }

    /// <summary>Undo a step that would take somebody off dry ground into deep water, keeping what of it runs along the bank.</summary>
    public static void KeepDry(ref float x, ref float z, float ox, float oz)
    {
        if (!Active || !Deep(x, z) || Deep(ox, oz)) return;
        if (!Deep(x, oz)) z = oz; else if (!Deep(ox, z)) x = ox; else { x = ox; z = oz; }
    }

    /// <summary>A soldier at p making for his place in a unit whose centre is at anchor.</summary>
    public static Vector2 SoldierGoal(Vector2 p, Vector2 place, Vector2 anchor)
    {
        if (!Active) return place;
        float off = Off(place.X, place.Y);
        if (Mathf.Abs(off) < HalfWidth + 2f)
        {
            // his place is in or right by the water: on a crossing it closes up to fit, else it goes to the unit's bank
            float u = Along(place.X, place.Y);
            foreach (var c in Crossings)
                if (Mathf.Abs(u - c.Along) < c.Half + 150f && Mathf.Abs(Along(anchor.X, anchor.Y) - c.Along) < c.Half + 20f)
                    return Centre(Mathf.Clamp(u, c.Along - c.Half * 0.7f, c.Along + c.Half * 0.7f)) + _perp * off;
            place += _perp * (Side(Off(anchor.X, anchor.Y)) * (HalfWidth + 3f) - off);
        }
        var goal = place;
        Via(p, ref goal);
        return goal;
    }
}
