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
        Unstamp(b);
        a.MaxProtection = Mathf.Max(a.MaxProtection, b.MaxProtection);
        if (!a.ThreatKnown && b.ThreatKnown) { a.ThreatKnown = true; a.ThreatDir = b.ThreatDir; }
        a.Curve = curve;
        a.Depth = depth;
        b.QueueFree();
        Restamp(a);
        foreach (var u in occupants) u.RebindTrench(a);
    }

    // ------------------------------------------------------------------ relief (trench cut + rampart)

    // PLACEHOLDERS: how deep a finished trench is cut, how high its spoil rampart is, and how far from the trench centre.
    public const float CutDepthM = 1.8f, CutReachM = 3.2f, RampartHeightM = 1.0f, RampartOffsetM = 4.0f, RampartReachM = 2.6f;

    static bool Live(Trench t, Trench exclude) =>
        t != exclude && GodotObject.IsInstanceValid(t) && !t.IsQueuedForDeletion() && t.IsInsideTree() && t.Curve != null && t.Curve.PointCount >= 2;

    /// <summary>
    /// Write t's cut and rampart into the relief grid. Cuts and ramparts merge by min/max, so the affected area is
    /// cleared and every trench touching it is re-stamped.
    /// </summary>
    public static void Restamp(Trench t)
    {
        if (t == null || !Relief.Ready || Battle.I == null || !t.IsInsideTree() || Engine.IsEditorHint()) return;
        Rect2 box = t.Stamped ? t.StampBox : default; bool any = t.Stamped;
        if (Live(t, null))
        {
            var b = Footprint(t);
            box = any ? box.Merge(b) : b; any = true;
        }
        if (!any) return;
        Apply(box, null);
        t.Stamped = Live(t, null);
        if (t.Stamped) t.StampBox = Footprint(t);
    }

    /// <summary>Remove t's works from the relief (merged away or deleted) and re-stamp any trench that overlapped.</summary>
    public static void Unstamp(Trench t)
    {
        if (t == null || !t.Stamped || !Relief.Ready) return;
        var box = t.StampBox; t.Stamped = false;
        Apply(box, t);
    }

    static void Apply(Rect2 box, Trench exclude)
    {
        Relief.ClearWorks(box.Position.X, box.Position.Y, box.End.X, box.End.Y);
        foreach (var n in Battle.I.GetTree().GetNodesInGroup("trenches"))
        {
            var o = (Trench)n;
            if (!Live(o, exclude)) continue;
            if (!Footprint(o).Intersects(box, true)) continue;
            Stamp(o);
        }
        Relief.Notify(box.Position.X - 6f, box.Position.Y - 6f, box.End.X + 6f, box.End.Y + 6f);
    }

    static Rect2 Footprint(Trench t)
    {
        float len = t.LengthM; float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
        int n = Mathf.Max(2, Mathf.CeilToInt(len / 10f));
        for (int i = 0; i <= n; i++) { var p = t.PointAt(len * i / n); x0 = Mathf.Min(x0, p.X); x1 = Mathf.Max(x1, p.X); z0 = Mathf.Min(z0, p.Z); z1 = Mathf.Max(z1, p.Z); }
        float pad = RampartOffsetM + RampartReachM + Relief.Cell;
        return new Rect2(x0 - pad, z0 - pad, x1 - x0 + 2 * pad, z1 - z0 + 2 * pad);
    }

    static void Stamp(Trench t)
    {
        float depth = t.Depth;
        if (depth < 0.05f) return;
        float len = t.LengthM;
        int n = Mathf.Max(2, Mathf.CeilToInt(len / 1f));
        var mid = t.PointAt(len * 0.5f);
        var threat = ThreatDir(t, new Vector2(mid.X, mid.Z));
        for (int i = 0; i <= n; i++)
        {
            float d = len * i / n;
            var p = t.PointAt(d); var pa = t.PointAt(d - 1.5f); var pb = t.PointAt(d + 1.5f);
            var tan = new Vector2(pb.X - pa.X, pb.Z - pa.Z);
            if (tan.LengthSquared() < 1e-4f) continue;
            tan = tan.Normalized();
            var perp = new Vector2(-tan.Y, tan.X);
            float side = perp.Dot(threat) >= 0f ? 1f : -1f;      // the rampart goes up on the zombie side
            Relief.StampCut(p.X, p.Z, CutDepthM * depth, CutReachM);
            Relief.StampFill(p.X + perp.X * side * RampartOffsetM, p.Z + perp.Y * side * RampartOffsetM, RampartHeightM * depth, RampartReachM);
        }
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
