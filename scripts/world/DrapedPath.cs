using Godot;

/// <summary>Base for Path3D-driven ground features. Drag the curve points in the editor; the mesh follows the terrain.</summary>
[Tool, GlobalClass]
public partial class DrapedPath : Path3D
{
    MeshInstance3D _mi;
    bool _pending;

    bool _building;

    protected void QueueBuild()
    {
        if (!IsInsideTree() || _pending || _building) return;
        _pending = true;
        CallDeferred(nameof(DoBuild));
    }

    void DoBuild()
    {
        _pending = false;
        _building = true;      // BuildMesh may touch Curve.BakeInterval, which emits curve_changed: ignore that
        _mi?.QueueFree();
        _mi = null;
        var mesh = BuildMesh();
        _building = false;
        if (mesh == null) return;
        mesh.SurfaceSetMaterial(0, Drape.VertexColorMaterial());
        _mi = new MeshInstance3D { Name = "Mesh", Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(_mi);
    }

    protected virtual ArrayMesh BuildMesh() => null;

    Callable _cb;

    public override void _EnterTree()
    {
        Terrain.Rebuilt += QueueBuild;
        _cb = new Callable(this, nameof(QueueBuildSignal));
        if (!IsConnected(Path3D.SignalName.CurveChanged, _cb)) Connect(Path3D.SignalName.CurveChanged, _cb);
    }

    void QueueBuildSignal() => QueueBuild();

    public override void _ExitTree()
    {
        Terrain.Rebuilt -= QueueBuild;
    }

    public override void _Ready() => QueueBuild();
}
