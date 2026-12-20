using Godot;

/// <summary>
/// Mounted scouts: fast, sharp-eyed, with long-ranged carbines. They move and shoot like any unit but don't dig, occupy
/// trenches or garrison, and have no skirmish order. What else sets them apart is in data/stats_recon.tres.
/// </summary>
[Tool, GlobalClass]
public partial class Recon : Unit
{
    public override bool OnFoot => false;

    protected override (Mesh detail, Mesh capsule, Mesh box) SoldierMeshes()
    {
        static (Mesh, Transform3D) Part(float w, float h, float l, float y, float z, float x = 0f) =>
            (new BoxMesh { Size = new Vector3(w, h, l) }, new Transform3D(Basis.Identity, new Vector3(x, y, z)));
        var horse = MeshUtil.Merge(
            Part(0.55f, 0.6f, 1.6f, 1.1f, 0f),                                                  // body
            Part(0.12f, 0.85f, 0.12f, 0.43f, 0.65f, 0.18f), Part(0.12f, 0.85f, 0.12f, 0.43f, 0.65f, -0.18f),    // legs
            Part(0.12f, 0.85f, 0.12f, 0.43f, -0.65f, 0.18f), Part(0.12f, 0.85f, 0.12f, 0.43f, -0.65f, -0.18f),
            Part(0.22f, 0.65f, 0.3f, 1.6f, 0.8f), Part(0.2f, 0.22f, 0.45f, 1.95f, 1.0f),        // neck, head
            Part(0.4f, 0.75f, 0.3f, 1.75f, -0.1f), Part(0.24f, 0.24f, 0.24f, 2.27f, -0.1f),     // rider
            Part(0.06f, 0.06f, 0.95f, 1.85f, 0.25f, 0.26f));                                    // carbine
        var far = new BoxMesh { Size = new Vector3(0.6f, 1.9f, 1.9f) };
        return (horse, far, far);
    }
}
