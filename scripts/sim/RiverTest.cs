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
        int high = 0;
        foreach (var r in River.Ridges)
        {
            var side = r.Along.Orthogonal() * r.HalfWidth * 2.5f;
            Vector2 a = r.Centre - side, b = r.Centre + side;
            if (Terrain.BaseHeightAt(r.Centre.X, r.Centre.Y) - (Terrain.BaseHeightAt(a.X, a.Y) + Terrain.BaseHeightAt(b.X, b.Y)) * 0.5f > 15f) high++;
        }
        Check(high >= River.Ridges.Count - 1 && high >= 2, $"ridges stand above the ground either side ({high} of {River.Ridges.Count})");
        int across = 0;
        foreach (var r in River.Ridges)
            for (float u = -r.HalfLength; u <= r.HalfLength; u += 25f)
            {
                var p = r.Centre + r.Along * u;
                if (River.Deep(p.X, p.Y) || River.Wading(p.X, p.Y)) across++;
            }
        Check(across == 0, $"no ridge crosses the river or a stream ({across} places)");
        int wood = 0, slow = 0;
        foreach (var a in OcclusionArea.All)
            if (a is Forest f && !f.Orchard) { wood++; var p = f.GlobalPosition; if (Woods.Cleared(p.X, p.Z) || River.Pace(p.X, p.Z) < 1f) slow++; }
        Check(wood > 15 && slow == wood, $"woods are there and slow whoever goes through them ({slow} of {wood} blocks)");
        var st = River.Streams.Count > 0 ? River.Streams[0] : null;
        if (st == null) return;
        var mid = st.Centre(st.Length * 0.4f);
        Check(River.Wading(mid.X, mid.Y) && !NavGrid.Blocked(mid.X, mid.Y), $"a stream can be waded, at {River.Pace(mid.X, mid.Y):F2} of the usual pace");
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
