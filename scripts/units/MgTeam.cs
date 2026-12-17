using Godot;

/// <summary>A machine-gun team: one MG08 with its crew clustered round it. Rate of fire is per gun, not per crewman.</summary>
[Tool, GlobalClass]
public partial class MgTeam : Unit
{
    protected override Vector2[] BuildOffsets()
    {
        int n = SoldierCount;
        var o = new Vector2[n];
        for (int k = 0; k < n; k++)
        {
            float a = Mathf.Tau * k / n;
            o[k] = new Vector2(Mathf.Cos(a) * 1.4f, -1.2f + Mathf.Sin(a) * 1.0f);
        }
        return o;
    }

    protected override void BuildWeapon()
    {
        var mat = new StandardMaterial3D { AlbedoColor = new Color(0.12f, 0.12f, 0.13f) };
        var tripod = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.7f, 0.5f, 0.9f) }, Position = new Vector3(0, 0.35f, 0.2f), MaterialOverride = mat };
        var barrel = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.12f, 0.12f, 1.6f) }, Position = new Vector3(0, 0.75f, 0.9f), MaterialOverride = mat };
        // Weapon node faces local -Z; flip so the barrel points to forward.
        WeaponRoot.RotationDegrees = new Vector3(0, 180, 0);
        WeaponRoot.AddChild(tripod); WeaponRoot.AddChild(barrel);
    }
}
