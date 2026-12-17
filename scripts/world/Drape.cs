using System.Collections.Generic;
using Godot;

/// <summary>Helpers to build ground-hugging meshes (roads, hedges, trenches) from Path3D curves.</summary>
public static class Drape
{
    /// <summary>When true, Ground() is the surface without trench cuts and ramparts (used to draw the works themselves).</summary>
    public static bool UseSurface;
    public static float Ground(float x, float z) => Terrain.Instance == null ? 0f : UseSurface ? Terrain.Instance.HeightNoWorks(x, z) : Terrain.Instance.HeightAt(x, z);

    /// <summary>Sample the curve in world space (x,z real, y = ground).</summary>
    public static List<Vector3> SampleWorld(Path3D path, float interval = 4f)
    {
        var res = new List<Vector3>();
        if (path.Curve == null || path.Curve.PointCount < 2) return res;
        if (!Mathf.IsEqualApprox(path.Curve.BakeInterval, interval)) path.Curve.BakeInterval = interval;
        var pts = path.Curve.GetBakedPoints();
        var xf = path.GlobalTransform;
        foreach (var p in pts)
        {
            var w = xf * p;
            res.Add(new Vector3(w.X, Ground(w.X, w.Z), w.Z));
        }
        return res;
    }

    static Vector3 Side(List<Vector3> pts, int i)
    {
        var a = pts[Mathf.Max(i - 1, 0)];
        var b = pts[Mathf.Min(i + 1, pts.Count - 1)];
        var d = new Vector3(b.X - a.X, 0, b.Z - a.Z);
        if (d.LengthSquared() < 1e-6f) d = Vector3.Forward;
        d = d.Normalized();
        return new Vector3(-d.Z, 0, d.X);
    }

    /// <summary>Flat ribbon hugging the ground. Vertices are in the path's local space.</summary>
    public static ArrayMesh Ribbon(Path3D path, float width, float yOff, Color color)
    {
        var pts = SampleWorld(path);
        if (pts.Count < 2) return null;
        var inv = path.GlobalTransform.AffineInverse();
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        st.SetColor(color);
        for (int i = 0; i < pts.Count - 1; i++)
        {
            var s0 = Side(pts, i) * (width * 0.5f);
            var s1 = Side(pts, i + 1) * (width * 0.5f);
            var a = Lift(pts[i] - s0, yOff); var b = Lift(pts[i] + s0, yOff);
            var c = Lift(pts[i + 1] - s1, yOff); var d = Lift(pts[i + 1] + s1, yOff);
            Quad(st, inv * a, inv * b, inv * d, inv * c, Vector3.Up);
        }
        return st.Commit();
    }

    static Vector3 Lift(Vector3 p, float yOff) => new Vector3(p.X, Ground(p.X, p.Z) + yOff, p.Z);

    /// <summary>Wall / hedge: a box-section extrusion along the path.</summary>
    public static ArrayMesh Wall(Path3D path, float width, float height, float yOff, Color color, System.Func<Vector3, float> lateral = null)
    {
        var pts = SampleWorld(path);
        if (pts.Count < 2) return null;
        var inv = path.GlobalTransform.AffineInverse();
        if (lateral != null)
        {
            var moved = new List<Vector3>(pts.Count);
            for (int i = 0; i < pts.Count; i++)
            {
                var sd = Side(pts, i); var q = pts[i] + sd * lateral(sd);
                moved.Add(new Vector3(q.X, Ground(q.X, q.Z), q.Z));
            }
            pts = moved;
        }
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        st.SetColor(color);
        for (int i = 0; i < pts.Count - 1; i++)
        {
            var s0 = Side(pts, i) * (width * 0.5f);
            var s1 = Side(pts, i + 1) * (width * 0.5f);
            Vector3 b0 = pts[i] + new Vector3(0, yOff, 0), b1 = pts[i + 1] + new Vector3(0, yOff, 0);
            var h = new Vector3(0, height, 0);
            // top
            Quad(st, inv * (b0 - s0 + h), inv * (b0 + s0 + h), inv * (b1 + s1 + h), inv * (b1 - s1 + h), Vector3.Up);
            // left / right sides
            Quad(st, inv * (b0 - s0), inv * (b0 - s0 + h), inv * (b1 - s1 + h), inv * (b1 - s1), -s0.Normalized());
            Quad(st, inv * (b0 + s0 + h), inv * (b0 + s0), inv * (b1 + s1), inv * (b1 + s1 + h), s0.Normalized());
        }
        return st.Commit();
    }

    static void Quad(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normalHint)
    {
        var n = (b - a).Cross(c - a);
        bool flip = n.Dot(normalHint) < 0f;
        Vector3 nn = flip ? -n.Normalized() : n.Normalized();
        // Godot front faces are clockwise when viewed from the normal side.
        if (flip)
        {
            Tri(st, a, b, c, nn); Tri(st, a, c, d, nn);
        }
        else
        {
            Tri(st, a, c, b, nn); Tri(st, a, d, c, nn);
        }
    }

    static void Tri(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 n)
    {
        st.SetNormal(n); st.AddVertex(a);
        st.SetNormal(n); st.AddVertex(b);
        st.SetNormal(n); st.AddVertex(c);
    }

    public static StandardMaterial3D VertexColorMaterial(float roughness = 1f) =>
        new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = roughness };
}
