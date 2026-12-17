using System.Collections.Generic;
using Godot;

/// <summary>
/// Trench-line logic: auto-connecting trenches whose ends are close, snapping explicit dig orders to existing ends,
/// and working out which side of a trench is "away from the zombies".
/// </summary>
public static class TrenchNet
{
    /// <summary>Fraction of the average infantry frontage within which two trench ends join up on their own.</summary>
    public const float ConnectFraction = 0.35f;
    /// <summary>An explicit dig-trench order snaps to an existing end within this many auto-connect distances.</summary>
    public const float SnapMultiplier = 3f;

    /// <summary>
    /// Auto-connect distance (m). Regiments lined up in formation sit one frontage apart, so this is tied to the
    /// average frontage of the infantry squads (which already reflects any right-drag formation width).
    /// </summary>
    public static float ConnectDistance()
    {
        float sum = 0f; int n = 0;
        if (Battle.I != null)
            foreach (var u in Battle.I.Units)
                if (u is RifleSquad && u.AliveSoldiers > 0) { sum += u.FrontageM; n++; }
        float avg = n > 0 ? sum / n : 120f;
        return Mathf.Max(20f, avg * ConnectFraction);
    }

    public static Trench Create(string name, IList<Vector2> pts, float maxProtection)
    {
        var curve = new Curve3D();
        foreach (var p in pts) curve.AddPoint(new Vector3(p.X, 0, p.Y));
        var t = new Trench { Name = name, Curve = curve, Depth = 0.03f, MaxProtection = maxProtection };
        Battle.I.TrenchRoot.AddChild(t);
        return t;
    }

    /// <summary>The existing trench end nearest p within radius r, or false.</summary>
    public static bool NearestEnd(Vector2 p, float r, Trench exclude, out Vector2 end)
    {
        end = p; float best = r * r; bool found = false;
        foreach (var n in Battle.I.GetTree().GetNodesInGroup("trenches"))
        {
            var t = (Trench)n;
            if (t == exclude || !GodotObject.IsInstanceValid(t) || t.IsQueuedForDeletion()) continue;
            foreach (var e in new[] { t.EndXZ(false), t.EndXZ(true) })
            {
                float d = (e - p).LengthSquared();
                if (d <= best) { best = d; end = e; found = true; }
            }
        }
        return found;
    }

    /// <summary>
    /// Merge t with any other trench whose end lies within maxDist of one of t's ends, repeatedly (t can bridge two lines).
    /// t always survives; the merged-in trenches are freed and their occupants re-pointed at t.
    /// </summary>
    public static Trench Connect(Trench t, float maxDist)
    {
        for (int guard = 0; guard < 8; guard++)
        {
            Trench bo = null; bool bte = false, boe = false; float bd = maxDist;
            foreach (var n in t.GetTree().GetNodesInGroup("trenches"))
            {
                var o = (Trench)n;
                if (o == t || !GodotObject.IsInstanceValid(o) || o.IsQueuedForDeletion()) continue;
                foreach (bool te in new[] { false, true })
                    foreach (bool oe in new[] { false, true })
                    {
                        float d = (t.EndXZ(te) - o.EndXZ(oe)).Length();
                        if (d <= bd) { bd = d; bo = o; bte = te; boe = oe; }
                    }
            }
            if (bo == null) break;
            Merge(t, bte, bo, boe);
        }
        return t;
    }

    static List<Vector3> Sample(Trench t)
    {
        var l = new List<Vector3>();
        float len = t.LengthM;
        int n = Mathf.Max(2, Mathf.CeilToInt(len / 5f));
        for (int i = 0; i <= n; i++)
        {
            var w = t.GlobalTransform * t.Curve.SampleBaked(len * i / n);
            l.Add(w);
        }
        return l;
    }

    static void Merge(Trench a, bool aEnd, Trench b, bool bEnd)
    {
        float la = a.LengthM, lb = b.LengthM, gap = (a.EndXZ(aEnd) - b.EndXZ(bEnd)).Length();
        var pa = Sample(a); if (!aEnd) pa.Reverse();   // joint at the end
        var pb = Sample(b); if (bEnd) pb.Reverse();    // joint at the start
        var inv = a.GlobalTransform.AffineInverse();
        var curve = new Curve3D();
        foreach (var p in pa) curve.AddPoint(inv * p);
        foreach (var p in pb) curve.AddPoint(inv * p);

        float total = la + lb + gap;
        float depth = (a.Depth * la + b.Depth * lb + 0.03f * gap) / Mathf.Max(total, 1f);
        var occupants = new List<Unit>();
        foreach (var u in Battle.I.Units) if (u.OccupyTrench == a || u.OccupyTrench == b) occupants.Add(u);

        b.RemoveFromGroup("trenches");
        a.MaxProtection = Mathf.Max(a.MaxProtection, b.MaxProtection);
        if (!a.ThreatKnown && b.ThreatKnown) { a.ThreatKnown = true; a.ThreatDir = b.ThreatDir; }
        a.Curve = curve;
        a.Depth = depth;
        b.QueueFree();
        foreach (var u in occupants) u.RebindTrench(a);
    }

    // ------------------------------------------------------------------ threat

    static List<(Vector2 pos, int count)> _spawners;
    static readonly List<int> _near = new();

    /// <summary>
    /// Direction (unit vector) from p toward where zombies are known or expected: visible zombies nearby first,
    /// else the last known direction for that trench, else toward the zombie spawn areas.
    /// </summary>
    public static Vector2 ThreatDir(Trench t, Vector2 p)
    {
        var b = Battle.I;
        b.Horde.GatherNear(p, 600f, 48, _near);
        Vector2 sum = Vector2.Zero;
        foreach (var i in _near)
        {
            var zp = b.Horde.PosOf(i);
            if (!b.Vision.IsVisible(zp.X, zp.Y)) continue;
            var d = zp - p; float len = d.Length();
            if (len < 1f) continue;
            sum += d / len * (1f / (1f + len / 100f));
        }
        if (sum.LengthSquared() > 1e-6f)
        {
            var dir = sum.Normalized();
            if (t != null) { t.ThreatKnown = true; t.ThreatDir = dir; }
            return dir;
        }
        if (t != null && t.ThreatKnown) return t.ThreatDir;
        if (_spawners == null)
        {
            _spawners = new();
            foreach (var n in b.GetTree().GetNodesInGroup("zombie_spawners"))
            { var s = (ZombieSpawner)n; _spawners.Add((new Vector2(s.GlobalPosition.X, s.GlobalPosition.Z), s.Count)); }
        }
        Vector2 e = Vector2.Zero;
        foreach (var (sp, c) in _spawners)
        {
            var d = sp - p; float len = Mathf.Max(d.Length(), 1f);
            e += d / len * (c / len);
        }
        return e.LengthSquared() > 1e-9f ? e.Normalized() : Vector2.Zero;
    }
}
