using System.Collections.Generic;
using Godot;

/// <summary>
/// A run of barbed wire, laid by pioneers from A toward B. Zombies crossing it crawl; soldiers and vehicles are not slowed
/// (PLACEHOLDER: they are taken to know the gaps). Numbers below are PLACEHOLDER.
/// </summary>
public partial class Wire : Node3D
{
    public const float DepthM = 10f;            // how deep the belt is
    public const float ZombiePace = 0.15f;      // share of their pace zombies make in it
    public const float SuppliesPerM = 0.5f;
    public const float LayMps = 1f;             // a whole pioneer company; fewer men, slower

    public Vector2 A, B;
    public float Built { get; private set; }    // metres laid so far
    public float LengthM => (B - A).Length();
    public bool Done => Built >= LengthM;

    const float CellM = 2f;
    static readonly HashSet<long> _cells = new();
    float _stamped, _drawn;
    MeshInstance3D _mesh;

    static long Key(float x, float z) => ((long)Mathf.FloorToInt(x / CellM) << 32) ^ (uint)Mathf.FloorToInt(z / CellM);

    /// <summary>How fast a zombie goes here, as a share of its pace. Read by the horde's worker threads; written between their passes.</summary>
    public static float Pace(float x, float z) => _cells.Count > 0 && _cells.Contains(Key(x, z)) ? ZombiePace : 1f;

    public static Wire Lay(Node parent, Vector2 a, Vector2 b)
    {
        var w = new Wire { Name = "Wire", A = a, B = b };
        parent.AddChild(w, true);
        return w;
    }

    public override void _Ready()
    {
        _mesh = new MeshInstance3D
        {
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.16f, 0.13f, 0.11f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        AddChild(_mesh);
    }

    public override void _ExitTree() => _cells.Clear();     // the level is going

    public void Build(float metres)
    {
        Built = Mathf.Min(LengthM, Built + metres);
        var dir = (B - A).Normalized(); var side = new Vector2(-dir.Y, dir.X);
        for (; _stamped <= Built; _stamped += 1f)
            for (float d = -DepthM * 0.5f; d <= DepthM * 0.5f; d += 1f)
            {
                var p = A + dir * _stamped + side * d;
                _cells.Add(Key(p.X, p.Y));
            }
        if (Built - _drawn >= 3f || (Done && _drawn < Built)) Draw();
    }

    /// <summary>Posts in three rows with sagging strands crossing between them.</summary>
    void Draw()
    {
        _drawn = Built;
        var m = new ImmediateMesh();
        var dir = (B - A).Normalized(); var side = new Vector2(-dir.Y, dir.X);
        var T = Terrain.Instance;
        Vector3 At(float along, float across, float up) { var p = A + dir * along + side * across; return new Vector3(p.X, T.HeightAt(p.X, p.Y) + up, p.Y); }
        m.SurfaceBegin(Mesh.PrimitiveType.Lines);
        void Line(Vector3 a, Vector3 b) { m.SurfaceAddVertex(a); m.SurfaceAddVertex(b); }
        const float Post = 3f;
        for (float s = 0f; s < Built; s += Post)
            for (int r = -1; r <= 1; r++)
            {
                float across = r * DepthM * 0.35f, e = Mathf.Min(Built, s + Post);
                Line(At(s, across, 0f), At(s, across, 1.1f));
                Line(At(s, across, 1.0f), At(e, across, 0.7f));
                Line(At(s, across, 0.5f), At(e, across, 0.9f));
                if (r < 1) { Line(At(s, across, 0.8f), At(e, across + DepthM * 0.35f, 0.4f)); Line(At(s, across + DepthM * 0.35f, 0.8f), At(e, across, 0.4f)); }
            }
        m.SurfaceEnd();
        _mesh.Mesh = m;
    }
}
