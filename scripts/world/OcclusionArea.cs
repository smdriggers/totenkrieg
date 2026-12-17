using System.Collections.Generic;
using Godot;

/// <summary>
/// Sound occlusion (doc Section 8): a negative dB value tied to an area. Any sound whose straight path to a listener
/// crosses the area is reduced by Db. Forests and the village use this. Select the node to see/edit its size.
/// </summary>
[Tool, GlobalClass]
public partial class OcclusionArea : Node3D
{
    public static readonly List<OcclusionArea> All = new();
    public static bool ShowAtRuntime;

    Vector2 _size = new(300, 200);
    float _db = -10f;
    MeshInstance3D _vis;

    [Export] public Vector2 Size { get => _size; set { _size = value; OnChanged(); } }
    /// <summary>Negative decibels applied to sound crossing this area. PLACEHOLDER values; tune freely.</summary>
    [Export] public float Db { get => _db; set { _db = value; } }

    public struct Snap { public float Ox, Oz, C, S, Hx, Hz, Db; }

    protected virtual void OnChanged()
    {
        if (!IsInsideTree()) return;
        CallDeferred(nameof(RebuildVis));
        CallDeferred(nameof(RebuildContent));
    }

    protected virtual void RebuildContent() { }

    public override void _EnterTree() { All.Add(this); }
    public override void _ExitTree() { All.Remove(this); }

    public override void _Ready()
    {
        RebuildVis();
        RebuildContent();
    }

    public override void _Process(double delta)
    {
        if (_vis != null) _vis.Visible = Engine.IsEditorHint() || ShowAtRuntime;
    }

    void RebuildVis()
    {
        _vis?.QueueFree();
        var box = new BoxMesh { Size = new Vector3(_size.X, 30f, _size.Y) };
        var mat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.9f, 0.2f, 0.2f, 0.18f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        _vis = new MeshInstance3D { Name = "OcclusionVis", Mesh = box, MaterialOverride = mat, Position = new Vector3(0, 15f, 0), Visible = Engine.IsEditorHint() || ShowAtRuntime, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(_vis);
    }

    public Snap Capture()
    {
        var g = GlobalTransform;
        float yaw = g.Basis.GetEuler().Y;
        return new Snap { Ox = g.Origin.X, Oz = g.Origin.Z, C = Mathf.Cos(yaw), S = Mathf.Sin(yaw), Hx = _size.X * 0.5f, Hz = _size.Y * 0.5f, Db = _db };
    }

    /// <summary>Does the segment (ax,az)-(bx,bz) cross this area? (Thread-safe, uses a captured snapshot.)</summary>
    public static bool Hits(in Snap a, float ax, float az, float bx, float bz)
    {
        float lax = a.C * (ax - a.Ox) - a.S * (az - a.Oz), laz = a.S * (ax - a.Ox) + a.C * (az - a.Oz);
        float lbx = a.C * (bx - a.Ox) - a.S * (bz - a.Oz), lbz = a.S * (bx - a.Ox) + a.C * (bz - a.Oz);
        float t0 = 0f, t1 = 1f;
        float dx = lbx - lax, dz = lbz - laz;
        if (!Clip(-dx, lax + a.Hx, ref t0, ref t1)) return false;
        if (!Clip(dx, a.Hx - lax, ref t0, ref t1)) return false;
        if (!Clip(-dz, laz + a.Hz, ref t0, ref t1)) return false;
        if (!Clip(dz, a.Hz - laz, ref t0, ref t1)) return false;
        return true;
    }

    static bool Clip(float p, float q, ref float t0, ref float t1)
    {
        if (Mathf.Abs(p) < 1e-9f) return q >= 0f;
        float r = q / p;
        if (p < 0f) { if (r > t1) return false; if (r > t0) t0 = r; }
        else { if (r < t0) return false; if (r < t1) t1 = r; }
        return true;
    }
}
