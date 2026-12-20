using Godot;

/// <summary>The men lying where they went down, or being carried in: green if infected.</summary>
public partial class Battle
{
    public readonly Casualties Casualties = new();
    MultiMeshInstance3D _lying;

    void DrawCasualties(Vector3 cam)
    {
        if (_lying == null)
        {
            var mat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.9f };
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = new CapsuleMesh { Radius = 0.25f, Height = 1.7f, RadialSegments = 6, Rings = 2, Material = mat } };
            mm.InstanceCount = 2048;
            _lying = new MultiMeshInstance3D { Name = "Casualties", Multimesh = mm, CustomAabb = new Aabb(new Vector3(-6000, -100, -6000), new Vector3(12000, 600, 12000)) };
            AddChild(_lying);
        }
        var m = _lying.Multimesh; int n = 0;
        var flat = new Basis(Vector3.Right, Mathf.Pi * 0.5f);
        foreach (var c in Casualties.All)
        {
            if (c.Ward != null || n >= m.InstanceCount) continue;
            float y = Terrain.HeightAt(c.At.X, c.At.Y) + (c.Carried ? 0.9f : 0.3f);
            float s = Mathf.Clamp(new Vector3(c.At.X, y, c.At.Y).DistanceTo(cam) / 150f, 1f, 10f);
            m.SetInstanceTransform(n, new Transform3D(flat.Scaled(new Vector3(s, s, s)), new Vector3(c.At.X, y, c.At.Y)));
            m.SetInstanceColor(n++, c.Infected ? new Color(0.45f, 0.7f, 0.2f) : new Color(0.8f, 0.3f, 0.2f));
        }
        m.VisibleInstanceCount = n;
    }
}
