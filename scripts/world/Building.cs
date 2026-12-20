using System.Collections.Generic;
using Godot;

/// <summary>Greybox house / barn / church. Blocks movement at runtime. Resize in the inspector.
/// Infantry can garrison it (right-click it with units selected) up to Capacity soldiers, who fire from the windows.</summary>
[Tool, GlobalClass]
public partial class Building : Node3D
{
    Vector3 _size = new(10f, 5f, 8f);
    float _roof = 3f;
    Color _wall = new(0.66f, 0.60f, 0.50f), _roofCol = new(0.45f, 0.20f, 0.14f);
    MeshInstance3D _mi;

    [Export] public Vector3 SizeM { get => _size; set { _size = value; Queue(); } }
    [Export] public float RoofHeightM { get => _roof; set { _roof = value; Queue(); } }
    [Export] public Color WallColor { get => _wall; set { _wall = value; Queue(); } }
    [Export] public Color RoofColor { get => _roofCol; set { _roofCol = value; Queue(); } }
    /// <summary>Drop the building onto the terrain when the scene loads.</summary>
    [Export] public bool SnapToGround { get; set; } = true;

    [ExportGroup("Garrison")]
    /// <summary>Soldiers that fit inside. 0 = work it out from the size (see AutoCapacity).</summary>
    [Export] public int Capacity { get; set; } = 0;
    /// <summary>PLACEHOLDER: chance a zombie hit on a garrisoned soldier is negated (walls, barricaded doors).</summary>
    [Export] public float Protection { get; set; } = 0.5f;

    // PLACEHOLDERS (not in the design doc)
    public const float WallPerSoldierM = 1.0f;   // auto capacity: one soldier per this much wall, per storey
    public const float StoreyM = 3f;             // auto capacity: storey height
    public const float WindowInsetM = 0.45f;     // soldiers stand this far inside the wall, at the windows
    public const float AssaultReachM = 6f;       // zombies this close to the walls reach the garrison through doors and windows

    public bool Destroyed { get; private set; }

    /// <summary>Capacity from the footprint: one soldier per WallPerSoldierM of wall on each storey.</summary>
    public int AutoCapacity => Mathf.Max(1, Mathf.FloorToInt(2f * (_size.X + _size.Z) / WallPerSoldierM) * Mathf.Max(1, Mathf.FloorToInt(_size.Y / StoreyM)));
    public int EffectiveCapacity => Destroyed ? 0 : (Capacity > 0 ? Capacity : AutoCapacity);

    // ---------------------------------------------------------------- garrison

    readonly Dictionary<Unit, int[]> _reserved = new();
    public IEnumerable<Unit> Occupants => _reserved.Keys;
    public int Reserved { get { Prune(); int n = 0; foreach (var v in _reserved.Values) n += v.Length; return n; } }

    /// <summary>A garrison wiped out (or a unit gone) gives its places back.</summary>
    void Prune()
    {
        List<Unit> gone = null;
        foreach (var u in _reserved.Keys) if (!IsInstanceValid(u) || (u.Active && u.AliveSoldiers == 0)) (gone ??= new()).Add(u);
        if (gone == null) return;
        foreach (var u in gone) _reserved.Remove(u);
        GarrisonMap.Rebuild();
    }
    public int FreePlaces => Mathf.Max(0, EffectiveCapacity - Reserved);
    public string DisplayName => Name.ToString();

    /// <summary>Reserve n window slots for u. Returns the slot indices, or null if there isn't room.</summary>
    public int[] Reserve(Unit u, int n)
    {
        Release(u);
        if (Destroyed || n <= 0 || n > FreePlaces) return null;
        var used = new HashSet<int>();
        foreach (var v in _reserved.Values) foreach (var i in v) used.Add(i);
        var res = new int[n];
        for (int i = 0, k = 0; k < n; i++) if (!used.Contains(i)) res[k++] = i;
        _reserved[u] = res;
        GarrisonMap.Rebuild();
        return res;
    }

    /// <summary>u holds only these of its window slots from now on (part of it was split off); the rest are free again.</summary>
    public void Keep(Unit u, int[] slots) { if (_reserved.ContainsKey(u)) _reserved[u] = slots; }

    /// <summary>Window slots u holds here.</summary>
    public int PlacesOf(Unit u) => _reserved.TryGetValue(u, out var v) ? v.Length : 0;

    /// <summary>n more window slots for u on top of those it holds (a detachment rejoined it). Returns the new ones, or null if there isn't room.</summary>
    public int[] ReserveMore(Unit u, int n)
    {
        if (Destroyed || n <= 0 || n > FreePlaces || !_reserved.TryGetValue(u, out var held)) return null;
        var used = new HashSet<int>();
        foreach (var v in _reserved.Values) foreach (var i in v) used.Add(i);
        var res = new int[n];
        for (int i = 0, k = 0; k < n; i++) if (!used.Contains(i)) res[k++] = i;
        var all = new int[held.Length + n];
        held.CopyTo(all, 0); res.CopyTo(all, held.Length);
        _reserved[u] = all;
        return res;
    }

    public void Release(Unit u)
    {
        if (_reserved.Remove(u)) GarrisonMap.Rebuild();
    }

    public bool HasGarrison => _reserved.Count > 0;
    public bool AnyInside { get { foreach (var u in _reserved.Keys) if (u.InBuilding && u.AliveSoldiers > 0) return true; return false; } }

    /// <summary>World XZ of window slot i and the wall's outward normal there. Slots are spread round the walls in
    /// golden-ratio order, so any run of them (one unit's share) covers every side of the building.</summary>
    public (Vector2 pos, Vector2 normal) Slot(int i)
    {
        float w = _size.X * 0.5f - WindowInsetM, d = _size.Z * 0.5f - WindowInsetM;
        w = Mathf.Max(w, 0.3f); d = Mathf.Max(d, 0.3f);
        float per = 4f * (w + d);
        float t = (i * 0.618034f) % 1f * per;
        Vector2 lp, ln;
        if (t < 2f * w) { lp = new Vector2(-w + t, d); ln = new Vector2(0, 1); }
        else if ((t -= 2f * w) < 2f * d) { lp = new Vector2(w, d - t); ln = new Vector2(1, 0); }
        else if ((t -= 2f * d) < 2f * w) { lp = new Vector2(w - t, -d); ln = new Vector2(0, -1); }
        else { t -= 2f * w; lp = new Vector2(-w, -d + t); ln = new Vector2(-1, 0); }
        return (ToWorld(lp), ToWorldDir(ln));
    }

    Vector2 C2 => new(GlobalPosition.X, GlobalPosition.Z);
    float Yaw => GlobalTransform.Basis.GetEuler().Y;

    // local x/z -> world x/z (Godot yaw rotates +X toward -Z)
    Vector2 ToWorldDir(Vector2 l) { float c = Mathf.Cos(Yaw), s = Mathf.Sin(Yaw); return new Vector2(c * l.X + s * l.Y, -s * l.X + c * l.Y); }
    Vector2 ToWorld(Vector2 l) => C2 + ToWorldDir(l);
    Vector2 ToLocal(Vector2 p) { var d = p - C2; float c = Mathf.Cos(Yaw), s = Mathf.Sin(Yaw); return new Vector2(c * d.X - s * d.Y, s * d.X + c * d.Y); }

    /// <summary>How far p is outside the walls (0 if inside).</summary>
    public float DistanceOutside(Vector2 p)
    {
        var l = ToLocal(p);
        float ox = Mathf.Max(0f, Mathf.Abs(l.X) - _size.X * 0.5f), oz = Mathf.Max(0f, Mathf.Abs(l.Y) - _size.Z * 0.5f);
        return Mathf.Sqrt(ox * ox + oz * oz);
    }

    public bool Contains(Vector2 p) => DistanceOutside(p) <= 0f;

    /// <summary>p if it's outside the walls, else the nearest point outside them, marginM clear of the wall.</summary>
    public Vector2 PushedOut(Vector2 p, float marginM = 0.5f)
    {
        var l = ToLocal(p);
        float w = _size.X * 0.5f, d = _size.Z * 0.5f;
        if (Mathf.Abs(l.X) > w || Mathf.Abs(l.Y) > d) return p;
        if (w - Mathf.Abs(l.X) < d - Mathf.Abs(l.Y)) l.X = (l.X >= 0f ? 1f : -1f) * (w + marginM);
        else l.Y = (l.Y >= 0f ? 1f : -1f) * (d + marginM);
        return ToWorld(l);
    }

    /// <summary>Where a walker at p (outside the walls) ends up when he tries to move by d: p + d if that doesn't take him
    /// inside, else he slides along the wall he meets (the part of d going into it is dropped), or stays put in a corner.</summary>
    public Vector2 SlideAlong(Vector2 p, Vector2 d)
    {
        var l0 = ToLocal(p); var l1 = ToLocal(p + d);
        float w = _size.X * 0.5f, h = _size.Z * 0.5f;
        if (Mathf.Abs(l1.X) > w || Mathf.Abs(l1.Y) > h) return p + d;
        bool outX = Mathf.Abs(l0.X) > w, outZ = Mathf.Abs(l0.Y) > h;
        if (!outX && !outZ) return p + d;                       // already inside (walking out): not this method's business
        var alongX = new Vector2(l0.X, l1.Y);                    // stays off the side wall, slides along it
        var alongZ = new Vector2(l1.X, l0.Y);                    // stays off the end wall, slides along it
        var r = outX && !outZ ? alongX : outZ && !outX ? alongZ : (Mathf.Abs(l1.Y - l0.Y) > Mathf.Abs(l1.X - l0.X) ? alongX : alongZ);
        return ToWorld(r);
    }

    /// <summary>A point outside the building, on the side facing from, clear of the walls: where a unit forms up to go in or comes out.</summary>
    public Vector2 DoorToward(Vector2 from, float outM = 9f)
    {
        var l = ToLocal(from);
        float w = _size.X * 0.5f, d = _size.Z * 0.5f;
        Vector2 lp;
        if (Mathf.Abs(l.X) / Mathf.Max(w, 0.1f) > Mathf.Abs(l.Y) / Mathf.Max(d, 0.1f)) lp = new Vector2(Mathf.Sign(l.X) * (w + outM), Mathf.Clamp(l.Y, -d, d));
        else lp = new Vector2(Mathf.Clamp(l.X, -w, w), (l.Y >= 0 ? 1f : -1f) * (d + outM));
        return ToWorld(lp);
    }

    /// <summary>The window on the wall facing target (a point on the wall).</summary>
    public Vector2 WindowToward(Vector2 target)
    {
        var l = ToLocal(target);
        float w = _size.X * 0.5f, d = _size.Z * 0.5f;
        float sx = Mathf.Abs(l.X) / Mathf.Max(w, 0.1f), sz = Mathf.Abs(l.Y) / Mathf.Max(d, 0.1f);
        float k = 1f / Mathf.Max(Mathf.Max(sx, sz), 1e-4f);
        return ToWorld(l * Mathf.Min(k, 1f));
    }

    /// <summary>Ray (world) against the building as drawn: the walls, and the gable roof as a prism (not a box round it),
    /// so a click on the empty air beside the roof or past the corner of a house misses it. Returns the distance along the ray.</summary>
    public bool RayHit(Vector3 o, Vector3 dir, out float t)
    {
        var inv = GlobalTransform.AffineInverse();
        var lo = inv * o; var ld = inv.Basis * dir;
        float w = _size.X * 0.5f, d = _size.Z * 0.5f, h = _size.Y, r = _roof;
        float tw = float.MaxValue, tr = float.MaxValue;
        bool walls = Convex(lo, ld, new (Vector3, float)[]
        {
            (new Vector3(1, 0, 0), w), (new Vector3(-1, 0, 0), w), (new Vector3(0, 1, 0), h),
            (new Vector3(0, -1, 0), 0f), (new Vector3(0, 0, 1), d), (new Vector3(0, 0, -1), d),
        }, out tw);
        bool roof = r > 0.01f && Convex(lo, ld, new (Vector3, float)[]
        {
            (new Vector3(1, 0, 0), w), (new Vector3(-1, 0, 0), w), (new Vector3(0, -1, 0), -h),
            (new Vector3(0, 1, r / Mathf.Max(d, 0.01f)), h + r), (new Vector3(0, 1, -r / Mathf.Max(d, 0.01f)), h + r),
        }, out tr);
        t = Mathf.Min(tw, tr);
        return walls || roof;
    }

    /// <summary>Ray o + t*dir (t >= 0) against the convex solid {p : n.p <= c for every plane}. Cyrus-Beck clipping.</summary>
    static bool Convex(Vector3 o, Vector3 dir, (Vector3 n, float c)[] planes, out float t)
    {
        float t0 = 0f, t1 = float.MaxValue;
        t = float.MaxValue;
        foreach (var (n, c) in planes)
        {
            float num = c - n.Dot(o), den = n.Dot(dir);
            if (Mathf.Abs(den) < 1e-7f) { if (num < 0f) return false; continue; }
            float tt = num / den;
            if (den < 0f) t0 = Mathf.Max(t0, tt); else t1 = Mathf.Min(t1, tt);
            if (t0 > t1) return false;
        }
        t = t0;
        return true;
    }

    /// <summary>Shelled flat: becomes a low heap of rubble (still in the way of movement for now). Any garrison is forced out.</summary>
    public void Destroy()
    {
        if (Destroyed) return;
        Destroyed = true;
        foreach (var u in new List<Unit>(_reserved.Keys)) u.EvictFromBuilding();
        _reserved.Clear(); GarrisonMap.Rebuild();
        _size = new Vector3(_size.X, 0.9f, _size.Z); _roof = 0.15f;
        _wall = new Color(0.34f, 0.31f, 0.28f); _roofCol = new Color(0.27f, 0.22f, 0.19f);
        Build();
    }

    void Queue() { if (IsInsideTree()) CallDeferred(nameof(Build)); }

    public override void _EnterTree() { AddToGroup("buildings"); }
    public override void _ExitTree() { GarrisonMap.Forget(this); }

    public override void _Ready()
    {
        if (SnapToGround && Terrain.Instance != null)
            Position = new Vector3(Position.X, Terrain.Instance.HeightAt(GlobalPosition.X, GlobalPosition.Z), Position.Z);
        Build();
        if (!Engine.IsEditorHint())
            NavGrid.AddBox(GlobalPosition, new Vector2(_size.X, _size.Z) * 0.5f, GlobalTransform.Basis.GetEuler().Y);
    }

    void Build()
    {
        _mi?.QueueFree();
        float w = _size.X * 0.5f, d = _size.Z * 0.5f, h = _size.Y;
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        // walls (box without roof)
        var walls = new BoxMesh { Size = new Vector3(_size.X, h, _size.Z) };
        st.SetColor(_wall);
        // Build with explicit quads so each part can have its own colour.
        var bm = new SurfaceTool(); bm.Begin(Mesh.PrimitiveType.Triangles);
        AddBox(bm, new Vector3(-w, 0, -d), new Vector3(w, h, d), _wall);
        // gable roof: prism along X
        var r0 = new Vector3(-w - 0.4f, h, -d - 0.4f); var r1 = new Vector3(w + 0.4f, h, -d - 0.4f);
        var r2 = new Vector3(w + 0.4f, h, d + 0.4f); var r3 = new Vector3(-w - 0.4f, h, d + 0.4f);
        var ra = new Vector3(-w - 0.4f, h + _roof, 0); var rb = new Vector3(w + 0.4f, h + _roof, 0);
        AddQuad(bm, r1, rb, ra, r0, _roofCol);          // back slope
        AddQuad(bm, r3, ra, rb, r2, _roofCol);          // front slope
        AddTri(bm, r0, ra, r3, _wall); AddTri(bm, r1, r2, rb, _wall); // gables
        var mesh = bm.Commit();
        mesh.SurfaceSetMaterial(0, Drape.VertexColorMaterial());
        _mi = new MeshInstance3D { Name = "Mesh", Mesh = mesh };
        AddChild(_mi);
    }

    static void AddTri(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Color col)
    {
        var n = (b - a).Cross(c - a).Normalized();
        // Godot: clockwise from outside is front. cross points inward for CW, so use -n for normal and keep order.
        foreach (var v in new[] { a, b, c }) { st.SetColor(col); st.SetNormal(-n); st.AddVertex(v); }
    }

    static void AddQuad(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color col)
    {
        AddTri(st, a, b, c, col); AddTri(st, a, c, d, col);
    }

    static void AddBox(SurfaceTool st, Vector3 min, Vector3 max, Color col)
    {
        var p000 = new Vector3(min.X, min.Y, min.Z); var p100 = new Vector3(max.X, min.Y, min.Z);
        var p010 = new Vector3(min.X, max.Y, min.Z); var p110 = new Vector3(max.X, max.Y, min.Z);
        var p001 = new Vector3(min.X, min.Y, max.Z); var p101 = new Vector3(max.X, min.Y, max.Z);
        var p011 = new Vector3(min.X, max.Y, max.Z); var p111 = new Vector3(max.X, max.Y, max.Z);
        AddQuad(st, p001, p011, p111, p101, col); // +Z
        AddQuad(st, p100, p110, p010, p000, col); // -Z
        AddQuad(st, p101, p111, p110, p100, col); // +X
        AddQuad(st, p000, p010, p011, p001, col); // -X
    }
}

/// <summary>Which garrisoned building (if any) a zombie standing at x,z can reach through the doors and windows.
/// A sparse 5 m grid holding only the ground round occupied buildings, rebuilt when a garrison comes or goes.</summary>
public static class GarrisonMap
{
    const float Cell = 5f;
    static readonly Dictionary<long, Building> _cells = new();
    static readonly HashSet<Building> _occupied = new();
    public static bool Any => _occupied.Count > 0;

    static long Key(int i, int j) => ((long)i << 32) ^ (uint)j;

    public static void Forget(Building b) { if (_occupied.Remove(b)) Rebuild(); }

    public static void Rebuild()
    {
        _cells.Clear(); _occupied.Clear();
        var tree = Engine.GetMainLoop() as SceneTree;
        if (tree == null) return;
        foreach (var n in tree.GetNodesInGroup("buildings"))
        {
            var b = (Building)n;
            if (!b.HasGarrison) continue;
            _occupied.Add(b);
            var c = b.GlobalPosition;
            float r = Mathf.Sqrt(b.SizeM.X * b.SizeM.X + b.SizeM.Z * b.SizeM.Z) * 0.5f + Building.AssaultReachM;
            int i0 = Mathf.FloorToInt((c.X - r) / Cell), i1 = Mathf.FloorToInt((c.X + r) / Cell);
            int j0 = Mathf.FloorToInt((c.Z - r) / Cell), j1 = Mathf.FloorToInt((c.Z + r) / Cell);
            for (int j = j0; j <= j1; j++)
                for (int i = i0; i <= i1; i++)
                {
                    var p = new Vector2((i + 0.5f) * Cell, (j + 0.5f) * Cell);
                    if (b.DistanceOutside(p) <= Building.AssaultReachM + Cell * 0.71f) _cells[Key(i, j)] = b;
                }
        }
    }

    /// <summary>Could (x,z) be within reach of a garrisoned building? A plain lookup, safe from any thread; At() gives the answer.</summary>
    public static bool Touches(float x, float z) => _cells.ContainsKey(Key(Mathf.FloorToInt(x / Cell), Mathf.FloorToInt(z / Cell)));

    /// <summary>The garrisoned building whose walls are within reach of (x,z), or null.</summary>
    public static Building At(float x, float z)
    {
        if (_cells.Count == 0) return null;
        if (!_cells.TryGetValue(Key(Mathf.FloorToInt(x / Cell), Mathf.FloorToInt(z / Cell)), out var b)) return null;
        return b.DistanceOutside(new Vector2(x, z)) <= Building.AssaultReachM ? b : null;
    }

    /// <summary>The garrison soldier nearest (x,z) in building b, or -1.</summary>
    public static int Victim(Building b, float x, float z)
    {
        var pool = Battle.I.Soldiers;
        int best = -1; float bd = float.MaxValue;
        foreach (var u in b.Occupants)
        {
            if (!u.InBuilding) continue;
            foreach (var id in u.Ids)
            {
                if (!pool.Alive[id] || u.IsRunner(id)) continue;
                float dx = pool.X[id] - x, dz = pool.Z[id] - z, d = dx * dx + dz * dz;
                if (d < bd) { bd = d; best = id; }
            }
        }
        return best;
    }
}

/// <summary>Which building's walls (if any) stand on a point: a sparse 20 m grid of building footprints, built on first use.
/// The 5 m NavGrid only roughly follows walls, so soldiers check this to keep out of buildings they weren't sent into.</summary>
public static class BuildingIndex
{
    const float Cell = 20f;
    static Dictionary<long, List<Building>> _cells;

    static long Key(int i, int j) => ((long)i << 32) ^ (uint)j;

    public static void Reset() { _cells = null; }

    static void Build()
    {
        _cells = new();
        if (Engine.GetMainLoop() is not SceneTree tree) return;
        foreach (var n in tree.GetNodesInGroup("buildings"))
        {
            var b = (Building)n;
            var c = b.GlobalPosition;
            float r = Mathf.Sqrt(b.SizeM.X * b.SizeM.X + b.SizeM.Z * b.SizeM.Z) * 0.5f;
            for (int j = Mathf.FloorToInt((c.Z - r) / Cell); j <= Mathf.FloorToInt((c.Z + r) / Cell); j++)
                for (int i = Mathf.FloorToInt((c.X - r) / Cell); i <= Mathf.FloorToInt((c.X + r) / Cell); i++)
                {
                    if (!_cells.TryGetValue(Key(i, j), out var l)) _cells[Key(i, j)] = l = new List<Building>(2);
                    l.Add(b);
                }
        }
    }

    /// <summary>The building whose footprint contains (x,z), or null.</summary>
    public static Building At(float x, float z)
    {
        if (_cells == null) Build();
        if (!_cells.TryGetValue(Key(Mathf.FloorToInt(x / Cell), Mathf.FloorToInt(z / Cell)), out var l)) return null;
        var p = new Vector2(x, z);
        foreach (var b in l) if (GodotObject.IsInstanceValid(b) && b.Contains(p)) return b;
        return null;
    }
}

/// <summary>Movement against the true walls of buildings (not the coarse 5 m NavGrid), for soldiers on foot.</summary>
public static class Walls
{
    /// <summary>Move by (dx,dz), sliding along any wall in the way instead of stopping dead.</summary>
    public static void Move(ref float x, ref float z, float dx, float dz)
    {
        var b = BuildingIndex.At(x + dx, z + dz);
        if (b == null) { x += dx; z += dz; return; }
        if (b.Contains(new Vector2(x, z))) { x += dx; z += dz; return; }     // already inside it: let him out
        var q = b.SlideAlong(new Vector2(x, z), new Vector2(dx, dz));
        if (BuildingIndex.At(q.X, q.Y) == null) { x = q.X; z = q.Y; }
    }

    /// <summary>Step len metres in the open direction nearest to dir (dir itself, then 45, 90, 135 degrees off it either
    /// way). False if every way is walled.</summary>
    public static bool StepAny(ref float x, ref float z, Vector2 dir, float len)
    {
        foreach (float deg in new[] { 0f, 45f, -45f, 90f, -90f, 135f, -135f })
        {
            var d = dir.Rotated(Mathf.DegToRad(deg)) * len;
            if (BuildingIndex.At(x + d.X, z + d.Y) == null && BuildingIndex.At(x + d.X * 0.5f, z + d.Y * 0.5f) == null) { x += d.X; z += d.Y; return true; }
        }
        return false;
    }

    /// <summary>True if the straight line a-b crosses no building (sampled every stepM metres).</summary>
    public static bool Clear(Vector2 a, Vector2 b, float stepM = 1f)
    {
        float len = (b - a).Length();
        int n = Mathf.Min(600, Mathf.CeilToInt(len / stepM));
        for (int i = 1; i <= n; i++) { var p = a.Lerp(b, i / (float)n); if (BuildingIndex.At(p.X, p.Y) != null) return false; }
        return true;
    }

    /// <summary>1 if b is outside every building, else how far (0..1) along a-b the last point outside the walls is, coming back
    /// from b toward a, marginM clear of them.</summary>
    public static float OutsideFraction(Vector2 a, Vector2 b, float marginM = 1f, float stepM = 1f)
    {
        if (BuildingIndex.At(b.X, b.Y) == null) return 1f;
        float len = (b - a).Length();
        if (len < 0.01f) return 1f;
        int n = Mathf.Min(600, Mathf.CeilToInt(len / stepM));
        for (int i = n - 1; i >= 0; i--)
        {
            var p = a.Lerp(b, i / (float)n);
            if (BuildingIndex.At(p.X, p.Y) == null) return Mathf.Max(0f, (i / (float)n * len - marginM) / len);
        }
        return 0f;
    }

    /// <summary>How far (0..1) one can go along a-b before meeting a building, less marginM: 1 if the line is clear.</summary>
    public static float ClearFraction(Vector2 a, Vector2 b, float marginM = 1f, float stepM = 1f)
    {
        float len = (b - a).Length();
        if (len < 0.01f) return 1f;
        int n = Mathf.Min(600, Mathf.CeilToInt(len / stepM));
        for (int i = 1; i <= n; i++)
        {
            var p = a.Lerp(b, i / (float)n);
            if (BuildingIndex.At(p.X, p.Y) != null) return Mathf.Max(0f, ((i - 1) / (float)n * len - marginM) / len);
        }
        return 1f;
    }
}

