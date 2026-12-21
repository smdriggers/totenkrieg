using System.Collections.Generic;
using Godot;

/// <summary>The generated map's villages, farmsteads and the roads between them. Roads cross the river only by its bridges.</summary>
public partial class MapGen
{
    /// <summary>PLACEHOLDER counts.</summary>
    [Export] public int Villages { get; set; } = 7;
    [Export] public int Farms { get; set; } = 45;

    readonly List<(Vector2 a, Vector2 b)> _roadLines = new();
    readonly List<Vector2> _houses = new(), _villages = new();
    int _farms;

    static bool StartArea(Vector2 p) => p.X < -3900f && Mathf.Abs(p.Y) < 1100f;

    static bool Wet(Vector2 p, float margin)
    {
        if (River.Active && Mathf.Abs(River.Off(p.X, p.Y)) < River.HalfWidth + margin) return true;
        foreach (var s in River.Streams)
            if (s.Near(p.X, p.Y, out float off, out _) && Mathf.Abs(off) < Stream.HalfWidth + margin) return true;
        return false;
    }

    float RoadDistance(Vector2 p)
    {
        float best = float.MaxValue;
        foreach (var (a, b) in _roadLines)
        {
            var ab = b - a;
            var q = a + ab * Mathf.Clamp((p - a).Dot(ab) / Mathf.Max(ab.LengthSquared(), 1e-6f), 0f, 1f);
            best = Mathf.Min(best, (p - q).LengthSquared());
        }
        return Mathf.Sqrt(best);
    }

    void Settlements(RandomNumberGenerator rng)
    {
        var bridges = River.Crossings.FindAll(c => c.Bridge);
        // a village by each bridge, the rest anywhere dry, well apart
        foreach (var c in bridges)
        {
            var mid = River.Centre(c.Along);
            var across = River.Direction.Orthogonal();
            float side = rng.Randf() < 0.5f ? -1f : 1f;
            var p = mid + across * side * 340f;
            if (!StartArea(p) && !Wet(p, 60f) && Mathf.Abs(p.X) < 4600f && Mathf.Abs(p.Y) < 4600f) _villages.Add(p);
        }
        for (int attempt = 0; attempt < 500 && _villages.Count < Villages; attempt++)
        {
            var p = new Vector2(rng.RandfRange(-3800f, 4500f), rng.RandfRange(-4400f, 4400f));
            if (!StartArea(p) && !Wet(p, 150f) && Topography.Steepness(p.X, p.Y) < 0.12f && _villages.TrueForAll(v => (v - p).Length() > 1700f)) _villages.Add(p);
        }

        // ---- roads: join every village, the troops' end of the map and three ways off it, shortest links first
        var places = new List<Vector2>(_villages) { new(-4750f, 0f) };
        foreach (var e in new[] { new Vector2(4990f, rng.RandfRange(-3000f, 3000f)), new(rng.RandfRange(-2000f, 3500f), -4990f), new(rng.RandfRange(-2000f, 3500f), 4990f) })
            if (!Wet(e, 30f)) places.Add(e);
        var joined = new List<int> { 0 };
        var links = new HashSet<(int, int)>();
        while (joined.Count < places.Count)
        {
            float best = float.MaxValue; int from = -1, to = -1; List<Vector2> way = null;
            foreach (int i in joined)
                for (int j = 0; j < places.Count; j++)
                {
                    if (joined.Contains(j)) continue;
                    var w = Way(places[i], places[j], out float length);
                    if (length < best) { best = length; from = i; to = j; way = w; }
                }
            if (to < 0) break;
            joined.Add(to); links.Add((from, to));
            if (way != null) Lay(rng, way, 6f);
        }
        // and two more links between villages, so there is more than one way round
        for (int extra = 0, attempt = 0; extra < 2 && attempt < 40 && _villages.Count > 2; attempt++)
        {
            int i = rng.RandiRange(0, _villages.Count - 1), j = rng.RandiRange(0, _villages.Count - 1);
            if (i == j || links.Contains((i, j)) || links.Contains((j, i))) continue;
            var w = Way(places[i], places[j], out float length);
            if (w == null || length > 4500f) continue;
            links.Add((i, j)); Lay(rng, w, 6f); extra++;
        }

        // one village has been fought over already; the others have the odd burnt house
        for (int i = 0; i < _villages.Count; i++) { _ruinShare = i == _villages.Count - 1 ? 0.7f : 0.08f; Village(rng, _villages[i]); }
        _ruinShare = 0.1f;
        Farmsteads(rng);
        Ruins(rng);
    }

    /// <summary>The corners of a road from a to b, over the best bridge if the river is between; null if it can't be built.</summary>
    static List<Vector2> Way(Vector2 a, Vector2 b, out float length)
    {
        length = float.MaxValue;
        var way = new List<Vector2> { a };
        if (River.Apart(a, b))
        {
            if (!River.Over(a, b, true, out var enter, out var leave) || enter == null) return null;
            way.Add(enter.Value); way.Add(leave);
        }
        way.Add(b);
        float sum = 0f;
        for (int k = 1; k < way.Count; k++)
        {
            float len = (way[k] - way[k - 1]).Length(); sum += len;
            bool overBridge = way.Count == 4 && k == 2;
            for (float d = 0f; !overBridge && River.Active && d < len; d += 15f)
                if (Mathf.Abs(River.Off(way[k - 1].Lerp(way[k], d / len).X, way[k - 1].Lerp(way[k], d / len).Y)) < River.HalfWidth + 4f) return null;
        }
        length = sum;
        return way;
    }

    /// <summary>A road through these corners, wandering a little between them.</summary>
    void Lay(RandomNumberGenerator rng, List<Vector2> way, float width)
    {
        var pts = new List<Vector2> { way[0] };
        for (int k = 1; k < way.Count; k++)
        {
            Vector2 a = way[k - 1], b = way[k];
            float len = (b - a).Length();
            int parts = Mathf.CeilToInt(len / 350f);
            var side = (b - a).Normalized().Orthogonal();
            for (int i = 1; i < parts; i++)
            {
                var p = a.Lerp(b, i / (float)parts);
                var q = p + side * rng.RandfRange(-55f, 55f);
                pts.Add(River.Active && Mathf.Abs(River.Off(q.X, q.Y)) < River.HalfWidth + 40f ? p : q);
            }
            pts.Add(b);
        }
        var curve = new Curve3D();
        foreach (var p in pts) curve.AddPoint(new Vector3(p.X, 0f, p.Y));
        AddChild(new Road { Curve = curve, WidthM = width });
        for (int i = 1; i < pts.Count; i++)
        {
            _roadLines.Add((pts[i - 1], pts[i]));
            float len = (pts[i] - pts[i - 1]).Length();
            for (float d = 0f; d <= len; d += 6f) Woods.Clear(pts[i - 1].Lerp(pts[i], d / len), width * 0.5f + 8f);
        }
    }

    void Village(RandomNumberGenerator rng, Vector2 centre)
    {
        // a main street lies along whatever road runs through, and a cross street over it
        var along = Vector2.Right;
        float nearest = float.MaxValue;
        foreach (var (a, b) in _roadLines)
        {
            float d = Mathf.Min((a - centre).Length(), (b - centre).Length());
            if (d < nearest) { nearest = d; along = (b - a).Normalized(); }
        }
        var across = along.Orthogonal();
        var streets = new List<(Vector2 a, Vector2 b)>();
        foreach (var (dir, half) in new[] { (along, rng.RandfRange(150f, 230f)), (across, rng.RandfRange(80f, 140f)) })
        {
            Vector2 a = centre - dir * half, b = centre + dir * half;
            while (Wet(a, 12f) && (a - centre).Length() > 20f) a += dir * 10f;
            while (Wet(b, 12f) && (b - centre).Length() > 20f) b -= dir * 10f;
            Lay(rng, new List<Vector2> { a, b }, 4.5f);
            streets.Add((a, b));
        }
        Woods.Clear(centre, 190f);
        float yaw = Mathf.Atan2(-along.Y, along.X);
        AddChild(new OcclusionArea { Position = new Vector3(centre.X, 0f, centre.Y), Rotation = new Vector3(0f, yaw, 0f), Size = new Vector2(340f, 200f), Db = -8f });
        // the church first, then houses down both sides of each street
        House(rng, centre + along * 28f + across * 30f, yaw + Mathf.Pi * 0.5f, new Vector3(11f, 9f, 24f), 5f);
        foreach (var (a, b) in streets)
        {
            var dir = (b - a).Normalized(); var side = dir.Orthogonal();
            float length = (b - a).Length();
            for (float d = 8f; d < length; d += rng.RandfRange(22f, 32f))
                foreach (float s in new[] { -1f, 1f })
                    if (rng.Randf() < 0.85f) House(rng, a + dir * (d + rng.RandfRange(-4f, 4f)) + side * s * rng.RandfRange(13f, 18f), Mathf.Atan2(-dir.Y, dir.X) + rng.RandfRange(-0.08f, 0.08f));
        }
    }

    void Farmsteads(RandomNumberGenerator rng)
    {
        for (int attempt = 0; attempt < 600 && _farms < Farms && _roadLines.Count > 0; attempt++)
        {
            var (a, b) = _roadLines[rng.RandiRange(0, _roadLines.Count - 1)];
            var dir = (b - a).Normalized();
            var p = a.Lerp(b, rng.Randf()) + dir.Orthogonal() * (rng.Randf() < 0.5f ? -1f : 1f) * rng.RandfRange(40f, 110f);
            if (!_villages.TrueForAll(v => (v - p).Length() > 420f)) continue;
            float yaw = Mathf.Atan2(-dir.Y, dir.X);
            if (!House(rng, p, yaw)) continue;
            Woods.Clear(p, 40f);
            _farms++;
            House(rng, p + dir * 22f, yaw + Mathf.Pi * 0.5f);
            if (rng.Randf() < 0.5f) House(rng, p + dir.Orthogonal() * 20f, yaw);
        }
    }

    float _ruinShare;
    int _ruins;

    /// <summary>PLACEHOLDER: clusters of wrecked houses standing by themselves.</summary>
    [Export] public int RuinedHamlets { get; set; } = 6;

    void Ruins(RandomNumberGenerator rng)
    {
        _ruinShare = 1f;
        for (int attempt = 0, done = 0; attempt < 300 && done < RuinedHamlets; attempt++)
        {
            var c = new Vector2(rng.RandfRange(-3500f, 4600f), rng.RandfRange(-4500f, 4500f));
            if (!_villages.TrueForAll(v => (v - c).Length() > 600f) || Wet(c, 80f)) continue;
            int built = 0;
            for (int k = 0; k < 14 && built < 8; k++)
                if (House(rng, c + new Vector2(rng.RandfRange(-55f, 55f), rng.RandfRange(-55f, 55f)), rng.Randf() * Mathf.Pi)) built++;
            if (built == 0) continue;
            Woods.Clear(c, 80f);
            done++;
        }
    }

    bool House(RandomNumberGenerator rng, Vector2 p, float yaw, Vector3? size = null, float roof = 0f)
    {
        var s = size ?? new Vector3(rng.RandfRange(8f, 13f), rng.RandfRange(4.5f, 6.5f), rng.RandfRange(7.5f, 10.5f));
        float clear = Mathf.Max(s.X, s.Z) * 0.5f;
        if (Mathf.Abs(p.X) > 4900f || Mathf.Abs(p.Y) > 4900f || StartArea(p) || Wet(p, clear + 6f) || Topography.Steepness(p.X, p.Y) > 0.2f || RoadDistance(p) < clear + 4f) return false;
        if (!_houses.TrueForAll(h => (h - p).LengthSquared() > (clear + 9f) * (clear + 9f))) return false;
        _houses.Add(p);
        var walls = new[] { new Color(0.70f, 0.64f, 0.52f), new Color(0.62f, 0.58f, 0.50f), new Color(0.72f, 0.66f, 0.56f) };
        var roofs = new[] { new Color(0.45f, 0.20f, 0.14f), new Color(0.38f, 0.22f, 0.17f), new Color(0.30f, 0.28f, 0.30f) };
        var house = new Building
        {
            Name = $"House_{_houses.Count:000}", Position = new Vector3(p.X, 0f, p.Y), Rotation = new Vector3(0f, yaw, 0f), SizeM = s,
            RoofHeightM = roof > 0f ? roof : rng.RandfRange(2.6f, 3.6f), WallColor = walls[rng.RandiRange(0, 2)], RoofColor = roofs[rng.RandiRange(0, 2)],
        };
        AddChild(house);
        if (roof <= 0f && rng.Randf() < _ruinShare) { house.Destroy(); _ruins++; }      // never the church
        return true;
    }
}
