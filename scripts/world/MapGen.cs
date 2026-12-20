using Godot;

/// <summary>
/// Makes the map from a seed as the level loads. Must be the level's first child, so that it has done its work before the
/// terrain is built. So far: the river and its crossings. A new seed every game; --seed=N repeats one.
/// </summary>
[GlobalClass]
public partial class MapGen : Node3D
{
    public static int CurrentSeed = -1;

    /// <summary>PLACEHOLDER: chance a map has no river at all.</summary>
    [Export] public float NoRiverChance { get; set; } = 0.15f;
    [Export] public int Bridges { get; set; } = 2;
    [Export] public int Fords { get; set; } = 3;

    public override void _EnterTree()
    {
        int seed = -1;
        foreach (var a in OS.GetCmdlineUserArgs()) if (a.StartsWith("--seed=")) seed = int.Parse(a.Substring(7));
        if (seed < 0) seed = (int)(GD.Randi() % 100000);
        CurrentSeed = seed;
        River.Generated = true;
        var rng = new RandomNumberGenerator { Seed = (ulong)seed + 1 };
        River.Fall = Vector2.FromAngle(rng.Randf() * Mathf.Tau);
        if (rng.Randf() >= NoRiverChance) MakeRiver(rng);
        MakeStreams(rng);
        var terrain = GetParent().GetNode<Terrain>("Terrain");
        terrain.NoiseSeed = seed;
        terrain.HillAmplitudeM = 35f;
        GD.Print($"[Map] seed {seed}: " + $"{River.Streams.Count} streams, water runs towards ({River.Fall.X:F1},{River.Fall.Y:F1}), " + (River.Active ? $"river, crossings " + string.Join(", ", River.Crossings.ConvertAll(c => { var p = River.Centre(c.Along); return $"{(c.Bridge ? "bridge" : "ford")} at ({p.X:F0},{p.Y:F0})"; })) : "no river"));
    }

    void MakeRiver(RandomNumberGenerator rng)
    {
        // any course, but well clear of where the troops start
        for (int attempt = 0; attempt < 50; attempt++)
        {
            River.SetCourse(rng.Randf() * Mathf.Pi, new Vector2(rng.RandfRange(-3000f, 2500f), rng.RandfRange(-2500f, 2500f)), rng);
            bool clear = true;
            foreach (var p in new[] { new Vector2(-4900f, 0f), new Vector2(-4700f, -300f), new Vector2(-4700f, 0f), new Vector2(-4700f, 300f), new Vector2(-4300f, 0f) })
                if (Mathf.Abs(River.Off(p.X, p.Y)) < 300f) clear = false;
            if (clear) break;
            River.Active = false;
        }
        if (!River.Active) return;

        float first = float.MaxValue, last = float.MinValue;
        for (float u = -8000f; u <= 8000f; u += 50f)
        {
            var c = River.Centre(u);
            if (Mathf.Abs(c.X) < 4500f && Mathf.Abs(c.Y) < 4500f) { first = Mathf.Min(first, u); last = Mathf.Max(last, u); }
        }
        // the land falls along the river, one way or the other
        River.Fall = River.Direction * (rng.Randf() < 0.5f ? 1f : -1f);
        // one crossing to each stretch of the course; bridges are likelier the further downstream, fords the further up
        int n = Bridges + Fords;
        var isBridge = new bool[n];
        for (int b = 0; b < Mathf.Min(Bridges, n); b++)
        {
            float Weight(int i) => isBridge[i] ? 0f : Mathf.Pow(0.05f + (River.Flow > 0f ? (i + 0.5f) / n : 1f - (i + 0.5f) / n), 3f);
            float total = 0f;
            for (int i = 0; i < n; i++) total += Weight(i);
            float pick = rng.Randf() * total;
            int chosen = 0;
            for (int i = 0; i < n; i++) if (Weight(i) > 0f) { chosen = i; if ((pick -= Weight(i)) <= 0f) break; }
            isBridge[chosen] = true;
        }
        for (int i = 0; i < n; i++)
        {
            bool bridge = isBridge[i];
            float along = first + (last - first) * (i + rng.RandfRange(0.25f, 0.75f)) / n;
            River.Crossings.Add(new River.Crossing { Along = along, Bridge = bridge, Half = bridge ? River.BridgeHalf : River.FordHalf });
        }
    }

    /// <summary>PLACEHOLDER: streams on a map with a river (tributaries), and without one.</summary>
    [Export] public int Tributaries { get; set; } = 4;
    [Export] public int LoneStreams { get; set; } = 3;

    void MakeStreams(RandomNumberGenerator rng)
    {
        int want = River.Active ? Tributaries : LoneStreams;
        for (int attempt = 0; attempt < 200 && River.Streams.Count < want; attempt++)
        {
            var s = new Stream { Swing = rng.RandfRange(60f, 180f), Wave = rng.RandfRange(180f, 420f), Phase = rng.Randf() * Mathf.Tau };
            float side = 0f, length;
            if (River.Active)
            {
                // joins the river from one side, pointing downstream as tributaries do
                float u = rng.RandfRange(-6000f, 6000f);
                s.Mouth = River.Centre(u);
                side = rng.Randf() < 0.5f ? -1f : 1f;
                var across = River.Direction.Orthogonal();
                if (River.Off(s.Mouth.X + across.X * 50f, s.Mouth.Y + across.Y * 50f) * side < 0f) across = -across;
                float a = rng.RandfRange(0.15f, 0.8f);
                s.Dir = (across * Mathf.Cos(a) - River.Fall * Mathf.Sin(a)).Normalized();
                length = rng.RandfRange(1200f, 3500f);
            }
            else
            {
                // runs out over the low edge of the map
                var q = River.Fall.Orthogonal() * rng.RandfRange(-3500f, 3500f);
                while (Mathf.Max(Mathf.Abs(q.X), Mathf.Abs(q.Y)) < 4950f) q += River.Fall * 25f;
                s.Mouth = q;
                s.Dir = (-River.Fall).Rotated(rng.RandfRange(-0.5f, 0.5f));
                length = rng.RandfRange(4000f, 8000f);
            }
            s.Perp = s.Dir.Orthogonal();
            if (Mathf.Abs(s.Mouth.X) > 4960f || Mathf.Abs(s.Mouth.Y) > 4960f) continue;
            // as long as it stays on the map, on its own side of the river and clear of the other streams
            bool fouls = false;
            s.Length = length;
            for (float up = 100f; up <= length; up += 100f)
            {
                var p = s.Centre(up);
                if (Mathf.Abs(p.X) > 4900f || Mathf.Abs(p.Y) > 4900f) { s.Length = up - 100f; break; }
                if (River.Active && up > 150f && River.Off(p.X, p.Y) * side < 40f) { fouls = true; break; }
                foreach (var o in River.Streams)
                    for (float v = 0f; v <= o.Length && !fouls; v += 100f) if ((o.Centre(v) - p).LengthSquared() < 500f * 500f) fouls = true;
                if (fouls) break;
            }
            if (!fouls && s.Length >= 800f) River.Streams.Add(s);
        }
    }

    public override void _Ready()
    {
        if (River.Active) NavGrid.BlockWhere(River.Deep);
        // greybox: a blue ribbon, pale over the fords, with a wooden deck at each bridge
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        st.SetNormal(Vector3.Up);
        var water = new Color(0.20f, 0.38f, 0.55f); var ford = new Color(0.52f, 0.62f, 0.55f); var deck = new Color(0.45f, 0.32f, 0.20f);
        void Strip(float u0, float u1, float off0, float off1, float lift, Color col)
        {
            Vector2 a = River.Centre(u0), b = River.Centre(u1), n = (b - a).Normalized().Orthogonal();
            if (Mathf.Abs(a.X) > 4990f || Mathf.Abs(a.Y) > 4990f) return;
            float ya = River.LevelAt(u0) + lift, yb = River.LevelAt(u1) + lift;
            Vector2 a0 = a + n * off0, a1 = a + n * off1, b0 = b + n * off0, b1 = b + n * off1;
            var q = new[] { new Vector3(a0.X, ya, a0.Y), new Vector3(a1.X, ya, a1.Y), new Vector3(b0.X, yb, b0.Y), new Vector3(b1.X, yb, b1.Y) };
            st.SetColor(col);
            foreach (int i in new[] { 0, 1, 2, 1, 3, 2 }) st.AddVertex(q[i]);
        }
        foreach (var s in River.Streams)
            for (float up = 0f; up < s.Length - 300f; up += 8f)
            {
                Vector2 a = s.Centre(up), b = s.Centre(up + 8f), n = (b - a).Normalized().Orthogonal() * Stream.HalfWidth;
                if (River.Active && Mathf.Abs(River.Off(a.X, a.Y)) < River.HalfWidth - 1f) continue;
                float ya = s.LevelAt(up), yb = s.LevelAt(up + 8f);
                var q = new[] { new Vector3(a.X - n.X, ya, a.Y - n.Y), new Vector3(a.X + n.X, ya, a.Y + n.Y), new Vector3(b.X - n.X, yb, b.Y - n.Y), new Vector3(b.X + n.X, yb, b.Y + n.Y) };
                st.SetColor(water);
                foreach (int i in new[] { 0, 1, 2, 1, 3, 2 }) st.AddVertex(q[i]);
            }
        for (float u = -8000f; River.Active && u < 8000f; u += 4f)      // none under a bridge
            if (!River.Crossings.Exists(c => c.Bridge && Mathf.Abs(u + 2f - c.Along) < c.Half - 1f)) Strip(u, u + 4f, -River.HalfWidth, River.HalfWidth, 0f, water);
        foreach (var c in River.Crossings)
            for (float u = c.Along - c.Half; u < c.Along + c.Half; u += 4f)
                Strip(u, Mathf.Min(u + 4f, c.Along + c.Half), -River.HalfWidth - (c.Bridge ? 4f : 1f), River.HalfWidth + (c.Bridge ? 4f : 1f), c.Bridge ? 0.1f : 0.03f, c.Bridge ? deck : ford);
        var mat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, CullMode = BaseMaterial3D.CullModeEnum.Disabled };
        var mesh = st.Commit();
        mesh.SurfaceSetMaterial(0, mat);
        AddChild(new MeshInstance3D { Name = "RiverMesh", Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
    }
}
