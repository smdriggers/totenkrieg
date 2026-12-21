using Godot;

/// <summary>
/// Makes the map from a seed as the level loads. Must be the level's first child, so that it has done its work before the
/// terrain is built. River and streams, landforms, villages, roads, woods, orchards, fields. A new seed every game; --seed=N repeats one.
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
        Topography.SetRegions(seed);
        MakeLandforms(new RandomNumberGenerator { Seed = (ulong)seed + 13000 });
        var terrain = GetParent().GetNode<Terrain>("Terrain");
        terrain.NoiseSeed = seed;
        // long smooth hills, with little small bumpiness on them
        terrain.HillAmplitudeM = 60f;
        terrain.HillWavelengthM = 3600f;
        terrain.DetailAmplitudeM = 1f;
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

    /// <summary>PLACEHOLDER: how many woods, orchards and fields a map has, and the most trees in all (trees are what costs
    /// the graphics card most).</summary>
    [Export] public int WoodClumps { get; set; } = 18;
    [Export] public int OrchardCount { get; set; } = 25;
    [Export] public int FieldCount { get; set; } = 220;
    [Export] public int MaxTrees { get; set; } = 220000;

    const float WoodDensity = 0.8f;      // PLACEHOLDER: trees per 100 square metres
    int _trees, _woods, _orchards, _fields;

    /// <summary>Whether a rectangle is on the map, out of the water and clear of where the troops start.</summary>
    static bool Fits(Vector2 c, Vector2 size, float yaw, int ragged = -1)
    {
        var right = new Vector2(Mathf.Cos(yaw), -Mathf.Sin(yaw)); var fwd = new Vector2(Mathf.Sin(yaw), Mathf.Cos(yaw));
        int nx = Mathf.Max(2, Mathf.CeilToInt(size.X / 20f)), nz = Mathf.Max(2, Mathf.CeilToInt(size.Y / 20f));
        for (int i = 0; i <= nx; i++)
            for (int j = 0; j <= nz; j++)
            {
                if (ragged >= 0 && !Woods.Inside(size.X * (i / (float)nx - 0.5f), size.Y * (j / (float)nz - 0.5f), size, ragged)) continue;
                var p = c + right * (size.X * (i / (float)nx - 0.5f)) + fwd * (size.Y * (j / (float)nz - 0.5f));
                if (Mathf.Abs(p.X) > 4900f || Mathf.Abs(p.Y) > 4900f) return false;
                if (p.X < -4100f && Mathf.Abs(p.Y) < 900f) return false;
                if (ragged < 0 && Woods.Cleared(p.X, p.Y)) return false;     // a wood may stand across a road; a field or orchard not
                if (River.Active && Mathf.Abs(River.Off(p.X, p.Y)) < River.HalfWidth + 25f) return false;
                foreach (var s in River.Streams)
                    if (s.Near(p.X, p.Y, out float off, out _) && Mathf.Abs(off) < Stream.HalfWidth + 8f) return false;
            }
        return true;
    }

    bool Plant(RandomNumberGenerator rng, Vector2 c, Vector2 size, float yaw, bool orchard)
    {
        int seed = (int)(rng.Randi() % 1000000);
        int trees = orchard ? (int)(size.X / Forest.RowM) * (int)(size.Y / Forest.RowM) : (int)(size.X * size.Y / 100f * WoodDensity * 0.52f);
        if (_trees + trees > MaxTrees || !Fits(c, size, yaw, orchard ? -1 : seed)) return false;
        _trees += trees;
        AddChild(new Forest
        {
            Position = new Vector3(c.X, 0f, c.Y), Rotation = new Vector3(0f, yaw, 0f), Size = size, TreesPer100m2 = WoodDensity,
            Seed = seed, Db = orchard ? -3f : -12f, Orchard = orchard, Ragged = !orchard,
        });
        Woods.Add(c, size, yaw, orchard, seed);
        return true;
    }

    void Scenery(RandomNumberGenerator rng)
    {
        Vector2 Anywhere() => new(rng.RandfRange(-4600f, 4700f), rng.RandfRange(-4700f, 4700f));
        // woods: clumps of a few overlapping blocks, the first few of them great ones
        for (int attempt = 0; attempt < 600 && _woods < WoodClumps; attempt++)
        {
            var at = Anywhere(); bool great = _woods < 3, any = false;
            int lobes = great ? rng.RandiRange(6, 8) : rng.RandiRange(3, 5);
            for (int l = 0; l < lobes; l++)
            {
                var size = new Vector2(rng.RandfRange(440f, 980f), rng.RandfRange(310f, 710f)) * (great ? 1.4f : 1f);
                var c = at + new Vector2(rng.RandfRange(-1f, 1f), rng.RandfRange(-1f, 1f)) * (great ? 850f : 420f);
                any |= Plant(rng, c, size, rng.Randf() * Mathf.Pi, false);
            }
            if (any) _woods++;
        }
        var used = new System.Collections.Generic.List<(Vector2 c, float r)>();
        bool Free(Vector2 c, float r) => used.TrueForAll(u => (u.c - c).Length() > u.r + r) && Woods.Pace(c.X, c.Y, false) >= 1f;
        for (int attempt = 0; attempt < 600 && _orchards < OrchardCount; attempt++)
        {
            var c = Anywhere(); var size = new Vector2(rng.RandfRange(70f, 150f), rng.RandfRange(60f, 110f));
            if (Free(c, size.Length() * 0.5f) && Plant(rng, c, size, rng.Randf() * Mathf.Pi, true)) { used.Add((c, size.Length() * 0.5f)); _orchards++; }
        }
        // fields lie in groups, most with a hedge on three sides
        var crops = new[] { new Color(0.50f, 0.62f, 0.24f), new Color(0.68f, 0.64f, 0.28f), new Color(0.42f, 0.55f, 0.22f), new Color(0.58f, 0.46f, 0.28f), new Color(0.74f, 0.70f, 0.36f), new Color(0.34f, 0.50f, 0.24f) };
        for (int attempt = 0; attempt < 200 && _fields < FieldCount; attempt++)
        {
            var at = Anywhere(); float yaw = rng.Randf() * Mathf.Pi;
            var right = new Vector2(Mathf.Cos(yaw), -Mathf.Sin(yaw)); var fwd = new Vector2(Mathf.Sin(yaw), Mathf.Cos(yaw));
            var size = new Vector2(rng.RandfRange(160f, 260f), rng.RandfRange(110f, 180f));
            for (int gx = -2; gx <= 2; gx++)
                for (int gz = -2; gz <= 2; gz++)
                {
                    if (rng.Randf() < 0.45f || _fields >= FieldCount) continue;
                    var c = at + right * (gx * (size.X + 14f)) + fwd * (gz * (size.Y + 14f));
                    if (!Free(c, size.Y * 0.5f) || !Fits(c, size, yaw)) continue;
                    used.Add((c, size.Y * 0.5f)); _fields++;
                    AddChild(new FieldPatch { Position = new Vector3(c.X, 0f, c.Y), Rotation = new Vector3(0f, yaw, 0f), SizeM = size, CropColor = crops[rng.RandiRange(0, crops.Length - 1)] });
                    if (rng.Randf() < 0.4f) continue;
                    var corner = new[] { c - right * size.X * 0.5f - fwd * size.Y * 0.5f, c + right * size.X * 0.5f - fwd * size.Y * 0.5f, c + right * size.X * 0.5f + fwd * size.Y * 0.5f, c - right * size.X * 0.5f + fwd * size.Y * 0.5f };
                    var curve = new Curve3D(); int start = rng.RandiRange(0, 3);
                    for (int k = 0; k < 4; k++) { var p = corner[(start + k) % 4]; curve.AddPoint(new Vector3(p.X, 0f, p.Y)); }     // the fourth side is the gate
                    AddChild(new Hedgerow { Curve = curve });
                }
        }
        GD.Print($"[Map] {_woods} woods over {Woods.WoodedKm2():F2} km2, {_orchards} orchards ({_trees} trees), {_fields} fields");
    }

    /// <summary>PLACEHOLDER: how many landforms of each kind a map has.</summary>
    [Export] public int RidgeCount { get; set; } = 3;
    [Export] public int KnollCount { get; set; } = 4;
    [Export] public int PlateauCount { get; set; } = 2;
    [Export] public int ScarpCount { get; set; } = 2;

    void MakeLandforms(RandomNumberGenerator rng)
    {
        // the big ones first, while there is room
        foreach (var (kind, count) in new[] { (Topography.Kind.Scarp, ScarpCount), (Topography.Kind.Plateau, PlateauCount), (Topography.Kind.Ridge, RidgeCount), (Topography.Kind.Knoll, KnollCount) })
        {
            int made = 0;
            for (int attempt = 0; attempt < 3000 && made < count; attempt++)
            {
                // ridges and scarps lie along the river (the sides of its wider valley) or across the way east
                var lie = River.Active && rng.Randf() < 0.5f ? River.Direction : Vector2.Down;
                // scarps face either way
                if (kind == Topography.Kind.Scarp && rng.Randf() < 0.5f) lie = -lie;
                float small = attempt < 1500 ? 1f : 0.7f;       // smaller ones if there's no room
                var f = new Topography.Form
                {
                    Kind = kind,
                    Centre = new Vector2(rng.RandfRange(-2800f, 3900f), rng.RandfRange(-4000f, 4000f)),
                    Along = lie.Rotated(rng.RandfRange(-0.5f, 0.5f)),
                    Ramp = Vector2.FromAngle(rng.Randf() * Mathf.Tau),
                    Phase = rng.RandfRange(-3f, 3f),
                };
                switch (kind)
                {
                    case Topography.Kind.Ridge:
                        f.HalfLength = rng.RandfRange(900f, 2000f) * small; f.HalfWidth = rng.RandfRange(300f, 500f) * small;
                        f.Height = rng.RandfRange(50f, 110f); f.Bend = rng.RandfRange(0f, 160f); break;
                    case Topography.Kind.Knoll:
                        f.HalfLength = f.HalfWidth = rng.RandfRange(350f, 650f) * small; f.Height = rng.RandfRange(40f, 80f); break;
                    case Topography.Kind.Plateau:
                        f.HalfLength = rng.RandfRange(450f, 900f) * small; f.HalfWidth = rng.RandfRange(300f, 550f) * small;
                        f.Height = rng.RandfRange(40f, 60f); break;
                    default:
                        f.HalfLength = rng.RandfRange(700f, 1600f) * small; f.HalfWidth = 280f;
                        f.Height = rng.RandfRange(24f, 38f); f.Bend = rng.RandfRange(10f, 40f); break;
                }
                // most of them in the hill country
                if (rng.Randf() > 0.25f + 0.75f * Topography.Roughness(f.Centre.X, f.Centre.Y)) continue;
                float reach = Mathf.Max(f.HalfLength, f.HalfWidth);
                if (!ClearOfWater(f) || !Topography.Forms.TrueForAll(o => (o.Centre - f.Centre).Length() > (Mathf.Max(o.HalfLength, o.HalfWidth) + reach) * 0.7f + 150f)) continue;
                Topography.Forms.Add(f); made++;
            }
        }
    }

    /// <summary>A landform stands between watercourses, never across one.</summary>
    static bool ClearOfWater(in Topography.Form f)
    {
        Vector2 centre = f.Centre, along = f.Along, side = along.Orthogonal();
        float length = f.HalfLength + 40f, width = f.HalfWidth * 1.6f + 60f;
        bool Near(Vector2 p) => Mathf.Abs((p - centre).Dot(along)) < length && Mathf.Abs((p - centre).Dot(side)) < width;
        if (River.Active)
            for (float u = -8000f; u <= 8000f; u += 50f)
                if (Near(River.Centre(u))) return false;
        foreach (var s in River.Streams)
            for (float up = 0f; up <= s.Length; up += 50f)
                if (Near(s.Centre(up))) return false;
        return true;
    }

    public override void _Ready()
    {
        Settlements(new RandomNumberGenerator { Seed = (ulong)CurrentSeed + 9000 });
        Scenery(new RandomNumberGenerator { Seed = (ulong)CurrentSeed + 5000 });
        if (River.Active) NavGrid.BlockWhere(River.Deep);
        RoadNet.On(0f, 0f);       // built now, on the main thread
        NavGrid.MarkSteep((x, z) => Topography.Steepness(x, z) > Topography.WheelLimit && !RoadNet.On(x, z));
        GD.Print($"[Map] {_villages.Count} villages, {_farms} farmsteads,  {_houses.Count} buildings ({_ruins} in ruins), {Topography.Forms.Count} landforms, {RoadNet.Nodes} road points");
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
