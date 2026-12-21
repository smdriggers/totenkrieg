using System.Collections.Generic;
using Godot;

/// <summary>--mode=river (on the generated level, with --seed=3): a squad and a truck are sent over the river and zombies are
/// drawn over it; nobody may be in deep water on the way.</summary>
public partial class Battle
{
    Unit _rvSquad; SupplyTruck _rvTruck; Vector2 _rvFrom, _rvTo; List<int> _rvZ; int _rvWet, _rvZWet; bool _rvOk;

    void WaterChecks()
    {
        int uphill = 0, dry = 0, n = 0;
        float last = float.MaxValue;
        for (int k = 0; k <= 400; k++)
        {
            float u = -8000f + 40f * (River.Flow > 0f ? k : 400 - k);
            float level = River.LevelAt(u);
            if (level > last + 0.001f) uphill++;
            last = level;
            var p = River.Centre(u);
            if (Mathf.Abs(p.X) < 4900f && Mathf.Abs(p.Y) < 4900f) { n++; if (Terrain.BaseHeightAt(p.X, p.Y) > level - 0.2f) dry++; }
        }
        foreach (var s in River.Streams)
        {
            last = float.MaxValue;
            for (float up = s.Length - 300f; up >= 0f; up -= 40f)
            {
                float level = s.LevelAt(up);
                if (level > last + 0.001f) uphill++;
                last = level;
                var p = s.Centre(up); n++;
                if (Terrain.BaseHeightAt(p.X, p.Y) > level - 0.2f) dry++;
            }
        }
        Check(uphill == 0, $"the river and {River.Streams.Count} streams only ever run downhill ({uphill} rises)");
        Check(dry == 0, $"and the ground never stands above the water in their beds ({dry} of {n} places)");
        int houses = 0, wet = 0;
        foreach (var bn in GetTree().GetNodesInGroup("buildings"))
        {
            houses++; var b = (Building)bn; var p = new Vector2(b.GlobalPosition.X, b.GlobalPosition.Z);
            if (River.Deep(p.X, p.Y) || River.Wading(p.X, p.Y)) wet++;
        }
        Check(houses > 100 && wet == 0 && RoadNet.Nodes > 100, $"villages and farms stand on dry ground, with roads ({houses} buildings, {wet} in water, {RoadNet.Nodes} road points)");
        var bridgeAt = River.Centre(River.Crossings.Find(c => c.Bridge).Along);
        Check(RoadNet.On(bridgeAt), "a road runs over the bridge");
        LandChecks();
        int wood = 0, slow = 0;
        foreach (var a in OcclusionArea.All)
            if (a is Forest f && !f.Orchard) { wood++; var p = f.GlobalPosition; if (Woods.Cleared(p.X, p.Z) || River.Pace(p.X, p.Z) < 1f) slow++; }
        Check(wood > 15 && slow == wood, $"woods are there and slow whoever goes through them ({slow} of {wood} blocks)");
        var st = River.Streams.Count > 0 ? River.Streams[0] : null;
        if (st == null) return;
        var mid = st.Centre(st.Length * 0.4f);
        Check(River.Wading(mid.X, mid.Y) && !NavGrid.Blocked(mid.X, mid.Y), $"a stream can be waded, at {River.Pace(mid.X, mid.Y):F2} of the usual pace");
    }

    void LandChecks()
    {
        var kinds = new int[4];
        int across = 0;
        foreach (var f in Topography.Forms)
        {
            kinds[(int)f.Kind]++;
            for (float u = -f.HalfLength; u <= f.HalfLength; u += 25f)
            {
                var p = f.Centre + f.Along * u;
                if (River.Deep(p.X, p.Y) || River.Wading(p.X, p.Y)) across++;
            }
        }
        Check(kinds[0] >= 2 && kinds[1] >= 3 && kinds[2] >= 1 && kinds[3] >= 1, $"there are ridges, knolls, plateaus and scarps ({kinds[0]}, {kinds[1]}, {kinds[2]}, {kinds[3]})");
        Check(across == 0, $"no landform crosses the river or a stream ({across} places)");
        float least = float.MaxValue, most = 0f;
        for (float x = -3000f; x <= 4000f; x += 1000f)
            for (float z = -4000f; z <= 4000f; z += 1000f)
            {
                float lo = float.MaxValue, hi = float.MinValue;
                for (float a = -400f; a <= 400f; a += 100f)
                    for (float b = -400f; b <= 400f; b += 100f) { float h = Terrain.BaseHeightAt(x + a, z + b); lo = Mathf.Min(lo, h); hi = Mathf.Max(hi, h); }
                least = Mathf.Min(least, hi - lo); most = Mathf.Max(most, hi - lo);
            }
        Check(most > least * 3f, $"some country is flat and some broken ({least:F0} to {most:F0} m from low to high in 800 m)");

        int steep = 0, onRoad = 0;
        for (int j = 0; j < NavGrid.N; j += 2)
            for (int i = 0; i < NavGrid.N; i += 2)
                if (NavGrid.SteepCell(i, j)) { steep++; if (RoadNet.On(NavGrid.CenterOf(i), NavGrid.CenterOf(j))) onRoad++; }
        Check(steep > 100 && onRoad == 0, $"there is ground too steep for vehicles, but no road is shut ({steep} samples, {onRoad} on roads)");

        // a truck's way up a scarp goes round its face
        bool tried = false;
        foreach (var f in Topography.Forms)
        {
            if (tried || f.Kind != Topography.Kind.Scarp) continue;
            var side = f.Along.Orthogonal();
            float s = -f.HalfWidth * 0.6f + f.Bend * Mathf.Sin(f.Phase);     // where the face is at the middle
            Vector2 foot = f.Centre + side * (s - 120f), top = f.Centre + side * (s + 150f);
            if (NavPath.Clear(foot, top, true) || NavPath.SafeGoal(top) != top) continue;
            tried = true;
            float Length(System.Collections.Generic.List<Vector2> way) { float sum = 0f; var at = foot; foreach (var w in way) { sum += (w - at).Length(); at = w; } return sum; }
            bool Climbs(System.Collections.Generic.List<Vector2> way) { var at = foot; foreach (var w in way) { if (!NavPath.Clear(at, w, true)) return true; at = w; } return false; }
            var round = NavPath.Find(foot, top, noSteep: true);
            Check(!Climbs(round) && (round[^1] - top).Length() < 1f && Length(round) > 280f, $"a vehicle goes round a scarp ({Length(round):F0} m for 270 m straight)");
            Check(Topography.Pace(f.Centre + side * s, side, false) < 0.6f && Topography.Pace(f.Centre + side * s, -side, false) == 1f, "climbing it slows men, coming down doesn't");
        }
        Check(tried, "a scarp's face was found to try");

        {
            // about half of the lowland swells, gently
            int low = 0, swelling = 0; float steepest = 0f, highest = 0f; var crest = Vector2.Zero;
            for (float z = -4900f; z <= 4900f; z += 50f)
                for (float x = -4900f; x <= 4900f; x += 50f)
                {
                    if (Topography.Roughness(x, z) > 0.25f) continue;
                    low++;
                    if (Topography.Swelling(x, z) < 0.5f) continue;
                    swelling++;
                    float rise = Mathf.Abs(Topography.Swell(x, z) - Topography.Swell(x + 20f, z)) / 20f;
                    steepest = Mathf.Max(steepest, rise);
                    if (Topography.Swell(x, z) > highest) { highest = Topography.Swell(x, z); crest = new Vector2(x, z); }
                }
            float share = swelling / (float)Mathf.Max(1, low);
            Check(share > 0.3f && share < 0.7f && highest > 3f && steepest < 0.12f, $"{share:P0} of the lowland swells (up to {highest:F1} m, grade at most {steepest:P0}; one crest at {crest.X:F0},{crest.Y:F0})");
        }
        var high = Topography.Forms.Find(f => f.Kind == Topography.Kind.Knoll);
        float v = Topography.Vantage(high.Centre.X, high.Centre.Y);
        Check(v > 0.3f && Topography.RangeScale(high.Centre) > 1f && Topography.SightScale(high.Centre.X, high.Centre.Y) > 1f, $"a hilltop sees and shoots farther (vantage {v:F2})");
    }

    void AutoRiver()
    {
        if (_tStage == 0)
        {
            if (!River.Active || !River.Crossings.Exists(c => c.Bridge)) { Check(false, "seed gives a river with a bridge"); GetTree().Quit(); return; }
            var bridge = River.Crossings.Find(c => c.Bridge);
            var mid = River.Centre(bridge.Along);
            var n = new Vector2(River.Off(mid.X + 1f, mid.Y) - River.Off(mid.X, mid.Y), River.Off(mid.X, mid.Y + 1f) - River.Off(mid.X, mid.Y)).Normalized();
            _rvFrom = mid - n * 180f; _rvTo = mid + n * 180f;
            WaterChecks();
            _rvSquad = Units.Find(u => u is RifleSquad); _rvTruck = Units.Find(u => u is SupplyTruck) as SupplyTruck;
            Horde.SnagTestClear();
            _rvSquad.PlaceAt(_rvFrom, 0f); _rvSquad.CeaseFire(); _rvSquad.OrderMove(_rvTo);
            _rvTruck.PlaceAt(_rvFrom - n * 60f, 0f); _rvTruck.OrderMove(_rvTo + n * 60f);
            _rvZ = Horde.TestGroup(_rvTo + n * 500f, 40f, 200);
            _rvZ.AddRange(Horde.TestGroup(_rvFrom - n * 400f, 30f, 100));
            Sound.Begin(new Vector3(_rvTo.X, Terrain.HeightAt(_rvTo.X, _rvTo.Y), _rvTo.Y), GD.Load<SoundProfile>("res://data/sound_gun_report.tres"));
            Next(); return;
        }
        foreach (var u in new[] { _rvSquad })
            foreach (var id in u.Ids) if (Soldiers.Alive[id] && River.Deep(Soldiers.X[id], Soldiers.Z[id])) _rvWet++;
        foreach (int i in _rvZ) { var p = Horde.PosOf(i); if (Horde.IsAlive(i) && River.Deep(p.X, p.Y)) _rvZWet++; }
        if (SimTime < _hT0 + 600) return;
        Check((_rvSquad.Anchor - _rvTo).Length() < 20f, $"a squad sent over the river gets there ({(_rvSquad.Anchor - _rvTo).Length():F0} m off)");
        Check(_rvTruck.Stopped && !River.Apart(_rvTruck.Anchor, _rvTo), $"so does a truck ({River.Off(_rvTruck.Anchor.X, _rvTruck.Anchor.Y):F0} m from the river)");
        Check(_rvWet < 50, $"the squad keeps out of the deep water ({_rvWet} soldier-frames in it)");
        int over = 0;
        for (int k = 200; k < 300; k++) if (!River.Apart(Horde.PosOf(_rvZ[k]), _rvTo)) over++;
        Check(over > 50, $"zombies find their way over to a noise ({over} of 100 across)");
        Check(_rvZWet == 0, $"and keep out of the deep water ({_rvZWet})");
        GD.Print($"[Check] river done, failures={_tFails}");
        GetTree().Quit();
    }
}
