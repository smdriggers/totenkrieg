using System.Collections.Generic;
using Godot;

/// <summary>
/// Two men and one flamethrower. It burns every zombie in a short cone, and the corpse mounds in it. Fire at will turns it on whatever
/// comes close; fire at a point holds the flame on that spot, if it is close enough to reach.
/// </summary>
[Tool, GlobalClass]
public partial class Flamethrower : Unit
{
    public const float ReachM = 10f;
    const float HalfAngle = 0.35f;          // PLACEHOLDER: about 20 degrees to either side
    const float BurnEveryS = 0.2f;

    public override bool CanGarrison(Building b) => false;     // PLACEHOLDER: not from a window

    MeshInstance3D _flame;
    readonly List<int> _near = new();
    float _burnT;
    double _lit = -9;
    Vector2 _aim = Vector2.Down;
    /// <summary>Zombies burned (tests).</summary>
    public int Burned;

    protected override void BuildWeapon()
    {
        var tank = new StandardMaterial3D { AlbedoColor = new Color(0.18f, 0.2f, 0.18f) };
        WeaponRoot.RotationDegrees = new Vector3(0, 180, 0);
        WeaponRoot.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.18f, BottomRadius = 0.18f, Height = 0.6f, RadialSegments = 8 }, MaterialOverride = tank, Position = new Vector3(0, 1.15f, -0.3f) });
        WeaponRoot.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.08f, 0.08f, 1.2f) }, MaterialOverride = tank, Position = new Vector3(0.2f, 1.0f, 0.4f) });
    }

    public override void _Ready()
    {
        base._Ready();
        var fire = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(1f, 0.5f, 0.1f, 0.7f), CullMode = BaseMaterial3D.CullModeEnum.Disabled
        };
        _flame = new MeshInstance3D
        {
            Name = "Flame", Visible = false, TopLevel = true, MaterialOverride = fire, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            // the narrow end at the nozzle, lying along +Y; turned to the aim below
            Mesh = new CylinderMesh { BottomRadius = 0.15f, TopRadius = ReachM * Mathf.Tan(HalfAngle), Height = ReachM, RadialSegments = 10, Rings = 1 }
        };
        AddChild(_flame);
    }

    protected override void TickFire(float dt, double now, int alive)
    {
        var horde = Battle.I.Horde;
        bool burning = false;
        if (CanFireNow && Ammo >= 1f)
        {
            Vector2 at = default; bool have = false;
            if (Fire == FireOrder.AtPoint) { at = FirePos; have = (at - Anchor).Length() <= ReachM + 2f; }
            else
            {
                horde.InRadius(Anchor, ReachM, _near);
                float best = float.MaxValue;
                foreach (var i in _near)
                {
                    float d = (horde.PosOf(i) - Anchor).LengthSquared();
                    if (d < best) { best = d; at = horde.PosOf(i); have = true; }
                }
            }
            if (have)
            {
                burning = true;
                if ((at - Anchor).LengthSquared() > 0.04f) _aim = (at - Anchor).Normalized();
                // ShotsPerMinute is the fuel burned in a minute of flame
                Ammo = Mathf.Max(0f, Ammo - Stats.ShotsPerMinute / 60f * dt);
                _burnT -= dt;
                if (_burnT <= 0f)
                {
                    _burnT = BurnEveryS;
                    horde.InRadius(Anchor, ReachM, _near);
                    float cos = Mathf.Cos(HalfAngle);
                    foreach (var i in _near)
                    {
                        var to = horde.PosOf(i) - Anchor; float l = to.Length();
                        if ((l < 1.5f || to.Dot(_aim) >= cos * l) && horde.Burn(i)) { Burned++; Kills++; }
                    }
                    for (float d = 2f; d <= ReachM; d += 2f) { var p = Anchor + _aim * d; Relief.Burn(p.X, p.Y, Mathf.Max(1.5f, d * Mathf.Tan(HalfAngle))); }
                }
            }
        }
        if (burning) _lit = now;
        _flame.Visible = now - _lit < 0.3;
        if (_flame.Visible)
        {
            var T = Terrain.Instance;
            var from = new Vector3(Anchor.X, T.HeightAt(Anchor.X, Anchor.Y) + 1.1f, Anchor.Y);
            var dir = new Vector3(_aim.X, 0f, _aim.Y);
            var side = dir.Cross(Vector3.Up);
            float flicker = 0.85f + 0.3f * GD.Randf();
            _flame.GlobalTransform = new Transform3D(new Basis(side * flicker, dir, side.Cross(dir) * flicker), from + dir * (ReachM * 0.5f));
        }
        UpdateSound(burning, now, 1);
    }
}
