using Godot;

/// <summary>
/// A mortar team: two light mortars and their crews, lobbing bombs like a small gun battery. It walks anywhere men can, and needs
/// a moment to set up after moving. Numbers: data/stats_mortar.tres.
/// </summary>
[Tool, GlobalClass]
public partial class Mortar : ArtilleryGun
{
    protected override bool NeedsBridge => false;       // carried: it wades
    public const float SetUpS = 15f;                    // PLACEHOLDER
    protected override float SetUpTimeS => SetUpS;

    protected override float PortraitCrewM => 1.2f;

    protected override void BuildWeapon()
    {
        var mat = new StandardMaterial3D { AlbedoColor = new Color(0.16f, 0.17f, 0.16f) };
        foreach (float x in new[] { -0.8f, 0.8f })
        {
            WeaponRoot.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.11f, BottomRadius = 0.13f, Height = 1.2f, RadialSegments = 8 }, MaterialOverride = mat, RotationDegrees = new Vector3(-40, 0, 0), Position = new Vector3(x, 0.55f, -0.2f) });
            WeaponRoot.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.6f, 0.12f, 0.6f) }, MaterialOverride = mat, Position = new Vector3(x, 0.06f, 0.2f) });
        }
    }
}
