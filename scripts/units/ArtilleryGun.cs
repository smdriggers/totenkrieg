using System.Collections.Generic;
using Godot;

/// <summary>
/// One light field gun and its crew. Fires shot-for-shot: every report and every shell burst is its own sound event,
/// so each shell visibly ripples through the horde. Select several guns to fire them as a group.
/// </summary>
[Tool, GlobalClass]
public partial class ArtilleryGun : Unit
{
    protected override bool NeedsBridge => true;
    float _reload;
    readonly List<(double t, Vector2 p)> _shells = new();
    readonly List<int> _blast = new();
    public int ShotsFired;
    const float LittleCraterM = 2.5f, LittleCraterDeepM = 0.7f;      // PLACEHOLDER: what a bomb too light to wreck anything leaves
    /// <summary>Seconds after moving before it can fire.</summary>
    protected virtual float SetUpTimeS => 0f;
    float _setUp;

    protected override Vector2[] BuildOffsets()
    {
        int n = SoldierCount;
        var o = new Vector2[n];
        for (int k = 0; k < n; k++)
        {
            float a = Mathf.Tau * k / n;
            o[k] = new Vector2(Mathf.Cos(a) * 2.8f, Mathf.Sin(a) * 2.8f - 1f);
        }
        return o;
    }

    // fire at will (base OrderFireAtWill): engage the closest visible zombie in range
    public override bool OnFoot => false;
    public override void OrderDigIn() { }                      // guns don't dig in (placeholder)
    public override void OrderOccupy(Trench t, float dAlong = -1f) { }             // nor occupy trenches (placeholder)
    public override bool CanGarrison(Building b) => false;                         // nor garrison buildings

    protected override float PortraitCrewM => 1.7f;

    protected override void BuildWeapon()
    {
        var mat = new StandardMaterial3D { AlbedoColor = new Color(0.20f, 0.22f, 0.20f) };
        var carriage = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(2.2f, 0.9f, 2.6f) }, Position = new Vector3(0, 0.6f, 0), MaterialOverride = mat };
        var barrel = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.11f, BottomRadius = 0.16f, Height = 3.4f, RadialSegments = 8 }, MaterialOverride = mat, RotationDegrees = new Vector3(-90, 0, 0), Position = new Vector3(0, 1.2f, -1.7f) };
        WeaponRoot.AddChild(carriage); WeaponRoot.AddChild(barrel);
    }

    protected override void TickFire(float dt, double now, int alive)
    {
        var T = Terrain.Instance; var sound = Battle.I.Sound; var horde = Battle.I.Horde; var rng = Battle.I.Rng;
        var s = Stats;
        _reload -= dt;
        // fire at will: aim at the closest visible zombie between min and max range
        Vector2 willPos = default; bool haveWill = false;
        _setUp = Order == OrderKind.Move ? SetUpTimeS : _setUp - dt;
        bool firing = Order != OrderKind.Move && _setUp <= 0f && Ammo >= 1f && !Resting && !Waking;     // guns don't fire on the move, or without shells
        if (firing && Fire == FireOrder.AtWill && alive > 0 && _reload <= 0f)
        {
            var vis = Battle.I.Vision;
            horde.GatherNear(Anchor, s.MaxRangeM, 64, _blast);
            float best = float.MaxValue;
            foreach (var z in _blast)
            {
                var zp = horde.PosOf(z);
                float d2 = (zp - Anchor).LengthSquared();
                if (d2 < s.MinRangeM * s.MinRangeM || d2 >= best || !horde.Seen(z, vis)) continue;
                best = d2; willPos = zp; haveWill = true;
            }
        }
        bool will = Fire == FireOrder.AtWill && haveWill;
        if (firing && (Fire == FireOrder.AtPoint || will) && alive > 0)
        {
            var aimPos = will ? willPos : FirePos;
            float orderRadius = will ? 0f : OrderRadius;
            float dist = (aimPos - Anchor).Length();
            if (dist >= s.MinRangeM && dist <= s.MaxRangeM && _reload <= 0f)
            {
                _reload = s.ReloadS / AimScale;        // tired crews serve the gun more slowly
                float a = rng.Randf() * Mathf.Tau, r = Mathf.Sqrt(rng.Randf()) * s.ScatterM * Mathf.Clamp(dist / s.MaxRangeM, s.ScatterNearShare, 1f);
                var impact = aimPos + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
                if (orderRadius > 0f)
                {
                    // fire for effect on an area: each shell lands somewhere in the disc (plus the usual gun scatter)
                    float aa = rng.Randf() * Mathf.Tau, rr = Mathf.Sqrt(rng.Randf()) * orderRadius;
                    impact += new Vector2(Mathf.Cos(aa), Mathf.Sin(aa)) * rr;
                }
                var muzzle = new Vector3(Anchor.X, T.HeightAt(Anchor.X, Anchor.Y) + 1.5f, Anchor.Y);
                if (s.FireSound != null) sound.Pulse(muzzle, s.FireSound);   // the report, shot for shot
                _shells.Add((now + s.FlightTimeS, impact));
                Battle.I.AddShell(muzzle, new Vector3(impact.X, T.HeightAt(impact.X, impact.Y), impact.Y), now, now + s.FlightTimeS, s.ArcApexM);
                ShotsFired++; Ammo -= 1f; PerfLog.Fired++;
                var d = aimPos - Anchor;
                if (d.LengthSquared() > 1f) Heading = Mathf.Atan2(d.X, d.Y);
            }
        }
        for (int i = _shells.Count - 1; i >= 0; i--)
        {
            if (_shells[i].t > now) continue;
            var p = _shells[i].p; _shells.RemoveAt(i); PerfLog.Impacts++;
            var pos = new Vector3(p.X, T.HeightAt(p.X, p.Y) + 0.5f, p.Y);
            if (s.BurstSound != null) sound.Pulse(pos, s.BurstSound);
            horde.InRadius(p, s.BlastRadiusM, _blast);
            // a shell takes the legs from under anything standing; one already crawling may be finished off
            foreach (var z in _blast) if (!horde.IsCrawler(z) || rng.Randf() < s.BlastKillChance) Shoot(z, 9999f);
            Battle.I.Flash(pos, s.BlastRadiusM);
            Battle.I.ShellOwnSide(p, s);       // before anything it flattens: a house still shelters those in it
            if (s.BlastWrecks) Battle.I.Devastate(p, s.BlastRadiusM);
            else Relief.AddCrater(p.X, p.Y, LittleCraterM, LittleCraterDeepM);
        }
    }
}
