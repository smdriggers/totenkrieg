using System.Collections.Generic;
using System.Diagnostics;
using Godot;

public enum Outcome { Running, Won, Lost }

/// <summary>Root of a battle scene. Owns time, the soldier pool, win/loss, tracers and the main sim step.</summary>
public partial class Battle : Node3D
{
    public static Battle I;

    [Export] public int SoldierCapacity { get; set; } = 8000;
    [Export] public float TimeScale { get; set; } = 1f;
    [Export] public bool Paused { get; set; }
    [Export] public SoundSettings SoundSettingsRes { get; set; }
    /// <summary>Numbers shared by all forward supply hubs.</summary>
    [Export] public SupplySettings SupplySettingsRes { get; set; }
    /// <summary>Forward hubs made so far this battle (numbers their names).</summary>
    public int HubsMade;

    public Terrain Terrain;
    public SoundSystem Sound;
    public Horde Horde;
    public Node3D TrenchRoot;
    public SoldierPool Soldiers;
    public Vision Vision;
    float _visT;
    public RandomNumberGenerator Rng = new();
    public double SimTime;
    public Outcome Result = Outcome.Running;
    public List<Unit> Units = new();
    public double LastStepMs, LastRenderMs, LastVisionMs;
    public int TotalZombiesStart;

    /// <summary>A detachment (first) fell in with another unit (second) and is about to be freed.</summary>
    public event System.Action<Unit, Unit> Merged;
    /// <summary>Something the player should be told about (shown as a toast).</summary>
    public event System.Action<string> Notice;
    public void NotifyMerged(Unit gone, Unit into) => Merged?.Invoke(gone, into);
    public void Notify(string text) => Notice?.Invoke(text);

    // tracers / blast flashes (visual only)
    ImmediateMesh _fx;
    MeshInstance3D _fxMi;
    readonly List<(Vector3 a, Vector3 b, float age, float life)> _tracers = new();     // bullets in flight; seconds of real time
    readonly List<(Vector3 p, float r, float ttl)> _flashes = new();
    readonly List<(Vector3 a, Vector3 b, double t0, double t1, float apex)> _shells = new();

    /// <summary>A shell in flight from a to b between sim times t0 and t1: drawn as its ballistic arc with the shell moving along it.
    /// The arc peaks apex metres up, or, without one, as high as a drag-free lob taking that long would.</summary>
    public void AddShell(Vector3 a, Vector3 b, double t0, double t1, float apex = 0f)
    {
        float s = (float)(t1 - t0);
        _shells.Add((a, b, t0, t1, apex > 0f ? apex : Gravity * s * s / 8f));
    }
    const float Gravity = 9.8f;
    static Vector3 ArcPoint(Vector3 a, Vector3 b, float u, float apex)
    {
        var p = a.Lerp(b, u);
        p.Y += 4f * apex * u * (1f - u);
        return p;
    }

    // autotest
    bool _auto; double _autoLimit = 240; double _autoNextLog; int _autoPhase; float _autoRealT;

    public override void _EnterTree()
    {
        I = this;
        NavGrid.Reset(10000f);
        BuildingIndex.Reset();
        RoadNet.Reset();
        Wear.Reset();
        River.Reset();
        DayNight.Enabled = true; DayNight.StartHour = DayNight.BattleStartHour; Unit.Tiring = true;
    }

    public override void _ExitTree() { Wear.Clear(); Vision?.Dispose(); PerfLog.Stop(); }

    public override void _Ready()
    {
        Rng.Seed = 4242;
        Terrain = GetNode<Terrain>("Terrain");
        Sound = GetNode<SoundSystem>("SoundSystem");
        Horde = GetNode<Horde>("Horde");
        TrenchRoot = GetNode<Node3D>("Trenches");
        float size = Terrain.Size;
        Soldiers = new SoldierPool(SoldierCapacity, size);
        Horde.Init(Sound, Soldiers, size);

        foreach (var n in GetTree().GetNodesInGroup("zombie_spawners"))
        {
            ((ZombieSpawner)n).SpawnInto(Horde);
        }
        Horde.Rng.Seed = 777;
        TotalZombiesStart = Horde.Alive;

        foreach (var n in GetTree().GetNodesInGroup("units"))
        {
            var u = (Unit)n;
            Units.Add(u);
            u.Activate();
        }

        Vision = new Vision();
        Vision.Init(this, Terrain, GetTree());
        Vision.UpdateNow(Units, Soldiers);

        _fx = new ImmediateMesh();
        _fxMi = new MeshInstance3D
        {
            Mesh = _fx, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            CustomAabb = new Aabb(new Vector3(-6000, -200, -6000), new Vector3(12000, 3000, 12000)),
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, CullMode = BaseMaterial3D.CullModeEnum.Disabled }
        };
        AddChild(_fxMi);

        foreach (var a in OS.GetCmdlineUserArgs())
        {
            if (a == "--autotest") _auto = true;
            if (a.StartsWith("--mode=")) _autoMode = a.Substring(7);
            if (a.StartsWith("--hour=")) DayNight.StartHour = float.Parse(a.Substring(7), System.Globalization.CultureInfo.InvariantCulture);
            if (a.StartsWith("--zombies=")) _loadZombies = int.Parse(a.Substring(10));
            if (a.StartsWith("--scale=")) TimeScale = float.Parse(a.Substring(8));
            if (a.StartsWith("--limit=")) _autoLimit = double.Parse(a.Substring(8));
            if (a.StartsWith("--shot=")) _shotPath = a.Substring(7);
            if (a.StartsWith("--shotframe=")) _shotFrame = int.Parse(a.Substring(12));
            if (a == "--shotquit") _shotQuit = true;
            if (a == "--visdump") foreach (var u in Units) GD.Print($"[Vis] {u.UnitName} " + Vision.DebugNear(u.Anchor.X, u.Anchor.Y, 150f));
            if (a == "--fogtest") _fogTest = true;
            if (a.StartsWith("--perflog=")) PerfLog.Start(a.Substring(10), GetViewport());
            if (a == "--nofog") Vision.SetEnabled(false);
        }
        if (_auto && _autoMode != "command") { DayNight.Enabled = false; Unit.Tiring = false; }
        InitDayLight();
        GD.Print($"[Battle] ready: {Horde.Alive} zombies, {Soldiers.AliveCount} soldiers, {Units.Count} units, field cell {Sound.Settings?.FieldCellM}");
    }

    const int MaxTracers = 1500;
    const float BulletMps = 450f;       // as drawn: slow enough for the eye to follow
    /// <summary>One bullet from a to b.</summary>
    public void AddTracer(Vector3 a, Vector3 b)
    {
        if (_tracers.Count < MaxTracers) _tracers.Add((a, b, 0f, Mathf.Max(0.1f, a.DistanceTo(b) / BulletMps)));
    }
    /// <summary>A shell burst at p: digs a crater, flattens buildings and fells trees inside the blast.</summary>
    public void Devastate(Vector2 p, float blastR)
    {
        Relief.AddCrater(p.X, p.Y, blastR * 0.5f, 2.5f);
        foreach (var n in GetTree().GetNodesInGroup("buildings"))
        {
            var b = (Building)n;
            if (b.Destroyed) continue;
            var g = b.GlobalPosition;
            float dx = g.X - p.X, dz = g.Z - p.Y;
            if (dx * dx + dz * dz > blastR * blastR) continue;
            b.Destroy();
            Vision.ClearObstacles(g.X, g.Z, Mathf.Sqrt(b.SizeM.X * b.SizeM.X + b.SizeM.Z * b.SizeM.Z) * 0.5f, 0.9f);
        }
        foreach (var a in OcclusionArea.All)
        {
            if (a is not Forest f || !f.Overlaps(p.X, p.Y, blastR)) continue;
            if (f.Fell(p.X, p.Y, blastR) > 0) Vision.ClearObstacles(p.X, p.Y, blastR, 0f, true);
        }
    }

    public void Flash(Vector3 p, float r) { _flashes.Add((p, r, 0.6f)); }

    void Step(float dt)
    {
        SimTime += dt;
        long pt = PerfLog.Now;
        Sound.Tick(SimTime); pt = PerfLog.Add(PerfLog.P.Sound, pt);
        foreach (var n in GetTree().GetNodesInGroup("zombie_spawners")) ((ZombieSpawner)n).Inflow(Horde, dt, Terrain.Size);
        Horde.Step(dt, SimTime); pt = PerfLog.Add(PerfLog.P.Horde, pt);
        Casualties.Step(dt, Soldiers, Horde);
        Soldiers.Step(dt, Horde); pt = PerfLog.Add(PerfLog.P.Soldiers, pt);
        foreach (var u in Units) { u.Step(dt, SimTime); pt = PerfLog.Add(u is ArtilleryGun ? PerfLog.P.Guns : PerfLog.P.Units, pt); }
        for (int i = Units.Count - 1; i >= 0; i--) Units[i].TickRejoin();     // may remove that unit from the list
        ManHubs();
        Wear.Step(Units, Soldiers);
        _visT -= dt;
        if (_visT <= 0f) { _visT = 0.3f; var vsw = Stopwatch.StartNew(); Vision.Update(Units, Soldiers); LastVisionMs = vsw.Elapsed.TotalMilliseconds; }
        PerfLog.Add(PerfLog.P.Vision, pt);
    }

    public override void _Process(double delta)
    {
        float real = (float)Mathf.Min(delta, 0.1);
        var sw = Stopwatch.StartNew();
        ManHubs();          // also while paused
        if (!Paused && Result == Outcome.Running)
        {
            float rem = real * TimeScale;
            int steps = 0;
            while (rem > 1e-5f && steps < 40)
            {
                float dt = Mathf.Min(rem, 0.1f);
                Step(dt);
                rem -= dt; steps++;
            }
            if (steps > 0) LastStepMs = sw.Elapsed.TotalMilliseconds / steps;
            CheckOutcome();
        }
        Wear.Push(delta);
        ShowDayLight();
        var rs = Stopwatch.StartNew();
        var cam = GetViewport().GetCamera3D();
        Vector3 cp = cam != null ? cam.GlobalPosition : Vector3.Zero;
        long pt = PerfLog.Now;
        Horde.Render(cp, Vision); pt = PerfLog.Add(PerfLog.P.HordeRender, pt);
        foreach (var u in Units) u.Render(cp);
        DrawCasualties(cp);
        pt = PerfLog.Add(PerfLog.P.UnitRender, pt);
        DrawFx(real); PerfLog.Add(PerfLog.P.Fx, pt);
        LastRenderMs = rs.Elapsed.TotalMilliseconds;
        PerfLog.Frame(this);
        if (_auto) AutoTest(real);
        if (_fogTest && _frame == 60) { Vision.DebugLightAll(); GD.Print("[FogTest] texture set to fully lit"); }
        _frame++;
        if (_shotPath != null && _frame == _shotFrame)
        {
            var img = GetViewport().GetTexture().GetImage();
            img.SavePng(_shotPath);
            Vision.DebugSave(_shotPath + ".fog.png");
            GD.Print($"[Shot] saved {_shotPath} {img.GetWidth()}x{img.GetHeight()} fps={Engine.GetFramesPerSecond():F0} step={LastStepMs:F2}ms prep={LastRenderMs:F2}ms");
            if (_shotQuit) GetTree().Quit();
        }
    }

    Trench _tnet; string _autoMode = "guns"; double _autoNextTrench;
    Unit _tSquad, _tMg; Building _tBld, _tBldMg; int _tStage, _tRounds; int _tFails;
    void Check(bool ok, string what) { GD.Print($"[Check] {(ok ? "PASS" : "FAIL")} {what}"); if (!ok) _tFails++; }

    /// <summary>The nearest standing building (of at most maxCap places) that unit u fits in whole.</summary>
    Building NearestFitting(Unit u, Building not = null, int maxCap = int.MaxValue)
    {
        Building best = null; float bd = float.MaxValue;
        foreach (var n in GetTree().GetNodesInGroup("buildings"))
        {
            var b = (Building)n;
            if (b == not || b.EffectiveCapacity > maxCap || !u.CanGarrison(b)) continue;
            float d = (new Vector2(b.GlobalPosition.X, b.GlobalPosition.Z) - u.Anchor).LengthSquared();
            if (d < bd) { bd = d; best = b; }
        }
        return best;
    }

    int SoldiersInside(Unit u, Building b)
    {
        int n = 0;
        foreach (var id in u.Ids) if (Soldiers.Alive[id] && b.Contains(new Vector2(Soldiers.X[id], Soldiers.Z[id]))) n++;
        return n;
    }

    /// <summary>--mode=trenchfire: being in a trench is a position, independent of hold fire / fire at will.</summary>
    void AutoTrenchFire()
    {
        var u = _tSquad;
        if (_tStage == 0)
        {
            _tStage = 1;
            var o = u.Anchor + new Vector2(40f, 0f);
            var t = TrenchNet.Create("TestTrench", new[] { o + new Vector2(0, -120), o, o + new Vector2(0, 120) }, 0.6f);
            u.OrderFireAtWill();               // fire at will first, then occupy: occupying must not change it
            u.OrderOccupy(t, t.LengthM * 0.5f);
            Check(u.Fire == FireOrder.AtWill, "occupying a trench keeps the fire order (fire at will)");
            u.CeaseFire();
            Check(u.Order == OrderKind.Occupy && u.OccupyTrench == t, "cease fire doesn't take the unit out of its trench order");
            Horde.SpawnDisc(new Vector3(u.Anchor.X + 200f, 0, u.Anchor.Y), 25f, 150);
            GD.Print($"[TF] squad {u.UnitName} ordered into trench, holding fire; 150 zombies spawned 200 m east");
        }
        else if (_tStage == 1 && u.InTrench && SimTime > 40)
        {
            _tStage = 2; _tRounds = u.RoundsFired;
            Check(u.RoundsFired == 0, $"in trench + hold fire: no shots (rounds={u.RoundsFired})");
            u.OrderFireAtWill();
            Check(u.Order == OrderKind.Occupy && u.InTrench, "fire at will keeps the unit in its trench");
            GD.Print($"[TF] t={SimTime:F0} fire at will");
        }
        else if (_tStage == 2 && SimTime > 70)
        {
            _tStage = 3;
            Check(u.RoundsFired > _tRounds, $"in trench + fire at will: shooting (rounds {_tRounds} -> {u.RoundsFired})");
            Check(u.Order == OrderKind.Occupy && u.InTrench, "still in trench after firing at will");
            u.CeaseFire(); _tRounds = u.RoundsFired;
            GD.Print($"[TF] t={SimTime:F0} cease fire");
        }
        else if (_tStage == 3 && SimTime > 85)
        {
            _tStage = 4;
            Check(u.RoundsFired - _tRounds <= 2, $"in trench + cease fire: stopped (rounds since {u.RoundsFired - _tRounds})");
            Check(u.Order == OrderKind.Occupy && u.InTrench, "still in trench after cease fire");
            u.OrderFireAt(u.Anchor + new Vector2(200f, 0f), 40f); _tRounds = u.RoundsFired;
            Check(u.Order == OrderKind.Occupy && u.Fire == FireOrder.AtPoint, "fire at point keeps the unit in its trench");
        }
        else if (_tStage == 4 && SimTime > 100)
        {
            _tStage = 5;
            Check(u.RoundsFired > _tRounds && u.InTrench, $"in trench + fire at point: shooting from the trench (rounds +{u.RoundsFired - _tRounds})");
            GD.Print($"[Check] trenchfire done, failures={_tFails}");
        }
    }

    /// <summary>--mode=walkpast: units only go into a building that was clicked. The click test hits the building as drawn
    /// (not the air beside its roof); units marching past or through a village stay out of the buildings; a detachment
    /// coming out of a building to a spot right by its wall leaves nobody inside.</summary>
    void AutoWalkPast()
    {
        int InsideAny(Unit u)
        {
            int n = 0;
            foreach (var bn in GetTree().GetNodesInGroup("buildings"))
            {
                var b = (Building)bn;
                var bp = new Vector2(b.GlobalPosition.X, b.GlobalPosition.Z);
                if ((bp - u.Anchor).Length() > 400f) continue;
                foreach (var id in u.Ids) if (Soldiers.Alive[id] && b.Contains(new Vector2(Soldiers.X[id], Soldiers.Z[id]))) n++;
            }
            return n;
        }
        if (_tStage == 0)
        {
            _tStage = 1;
            // ---- click test against the drawn shape
            Building B = null; float bd = float.MaxValue;
            foreach (var bn in GetTree().GetNodesInGroup("buildings"))
            {
                var b = (Building)bn;
                if (b.Destroyed || b.RoofHeightM < 1f) continue;
                float d = (new Vector2(b.GlobalPosition.X, b.GlobalPosition.Z) - _tSquad.Anchor).LengthSquared();
                if (d < bd) { bd = d; B = b; }
            }
            var g = B.GlobalTransform;
            float w = B.SizeM.X * 0.5f, dd = B.SizeM.Z * 0.5f, h = B.SizeM.Y, r = B.RoofHeightM;
            Vector3 W(float x, float y, float z) => g * new Vector3(x, y, z);
            Vector3 D(float x, float y, float z) => (g.Basis * new Vector3(x, y, z)).Normalized();
            Check(B.RayHit(W(0, h + r + 100, 0), D(0, -1, 0), out _), $"click straight down on {B.DisplayName} hits it");
            Check(!B.RayHit(W(w + 1.5f, h + r + 100, 0), D(0, -1, 0), out _), "click on the ground 1.5 m beside the wall misses it");
            Check(!B.RayHit(W(-w - 20, h + r * 0.9f, dd * 0.9f), D(1, 0, 0), out _), "ray through the empty air beside the roof ridge misses it (the old box test hit here)");
            Check(B.RayHit(W(-w - 20, h + r * 0.5f, 0), D(1, 0, 0), out _), "ray into the roof hits it");
            Check(!B.RayHit(W(-w - 20, h * 0.5f, dd + 1f), D(1, 0, 0), out _), "ray grazing past the side wall misses it");
            // ---- march straight through the nearest building and out the other side
            var bp = new Vector2(B.GlobalPosition.X, B.GlobalPosition.Z);
            var dir = (bp - _tSquad.Anchor).Normalized();
            _tWalkTo = bp + dir * 80f;
            _tSquad.OrderMove(_tWalkTo);
            _tBld = B;
            GD.Print($"[W] {_tSquad.UnitName} marching from {_tSquad.Anchor} through {B.DisplayName} at {bp} to {_tWalkTo}");
            // ---- a detachment garrisons a building, then comes out to a spot right by the wall
            var sq2 = Units.FindAll(u => u is RifleSquad)[1];
            _tDet = sq2.Split(40);
            _tBldMg = NearestFitting(_tDet, B);
            Check(_tDet != null && _tBldMg != null && _tDet.OrderGarrison(_tBldMg), $"40-man detachment ordered into {_tBldMg?.DisplayName} (cap {_tBldMg?.EffectiveCapacity})");
        }
        else if (_tStage == 1 && SimTime >= _autoNextTrench)
        {
            _autoNextTrench = SimTime + 20;
            int inside = InsideAny(_tSquad);
            _tMaxInside = Mathf.Max(_tMaxInside, inside);
            GD.Print($"[W] t={SimTime:F0} squad anchor={_tSquad.Anchor} order={_tSquad.Order} insideAnyBuilding={inside}  det in={_tDet?.InBuilding}");
            if (_tDet != null && _tDet.InBuilding && _tStage3T == 0)
            {
                _tStage3T = SimTime;
                var c = new Vector2(_tBldMg.GlobalPosition.X, _tBldMg.GlobalPosition.Z);
                var to = _tBldMg.DoorToward(_tDet.Anchor + new Vector2(30, 0), 2f);
                _tDet.OrderMove(to);
                GD.Print($"[W] detachment inside; ordered out to {to}, 2 m from the wall of {_tBldMg.DisplayName}");
            }
            if ((_tSquad.Order == OrderKind.Idle && (_tSquad.Anchor - _tWalkTo).Length() < 5f && _tStage3T > 0 && SimTime > _tStage3T + 60) || SimTime > 700)
            {
                _tStage = 2;
                Check(_tSquad.Order != OrderKind.Garrison && _tSquad.GarrisonBuilding == null, "the squad that marched through the village never garrisoned anything");
                Check(_tBld.Reserved == 0, $"{_tBld.DisplayName} has no places taken");
                Check(_tMaxInside == 0, $"no soldier of the marching squad ever stood inside a building (max seen {_tMaxInside})");
                Check((_tSquad.Anchor - _tWalkTo).Length() < 5f, $"the squad got past the building to its destination ({(_tSquad.Anchor - _tWalkTo).Length():F0} m off)");
                if (_tDet != null)
                {
                    int left = 0;
                    foreach (var id in _tDet.Ids) if (Soldiers.Alive[id] && _tBldMg.Contains(new Vector2(Soldiers.X[id], Soldiers.Z[id]))) left++;
                    Check(_tStage3T > 0 && left == 0 && _tDet.GarrisonBuilding == null, $"detachment that came out next to the wall left nobody inside (still inside {left})");
                }
                GD.Print($"[Check] walkpast done, failures={_tFails}");
                GetTree().Quit();
            }
        }
    }
    Vector2 _tWalkTo; int _tMaxInside;

    /// <summary>--mode=garrison: right-click garrison, capacity, fire from windows, zombies at the walls, coming back out.</summary>
    void AutoGarrison()
    {
        if (_tStage == 0)
        {
            _tStage = 1;
            _tBldMg = NearestFitting(_tMg);
            var big = _tSquad;
            _tBld = NearestFitting(big, _tBldMg);
            GD.Print($"[G] MG {_tMg.UnitName} -> {_tBldMg?.DisplayName} cap {_tBldMg?.EffectiveCapacity} at {_tBldMg?.GlobalPosition} (unit at {_tMg.Anchor})");
            GD.Print($"[G] squad {big.UnitName} ({big.AliveSoldiers}) -> {_tBld?.DisplayName} cap {_tBld?.EffectiveCapacity} at {_tBld?.GlobalPosition} (unit at {big.Anchor})");
            // a building too small for a 200-man squad must refuse it
            Building small = null;
            foreach (var n in GetTree().GetNodesInGroup("buildings")) { var b = (Building)n; if (!b.Destroyed && b.EffectiveCapacity < big.AliveSoldiers) { small = b; break; } }
            Check(small != null && !big.OrderGarrison(small), $"squad of {big.AliveSoldiers} refused by {small?.DisplayName} (capacity {small?.EffectiveCapacity})");
            Check(big.Order != OrderKind.Garrison, "refused garrison leaves the squad's order alone");
            Check(_tMg.OrderGarrison(_tBldMg), "MG team garrison order accepted");
            Check(_tBldMg.Reserved == _tMg.AliveSoldiers, $"places reserved = crew ({_tBldMg.Reserved})");
            if (_tBld != null) Check(big.OrderGarrison(_tBld), "squad garrison order accepted");
            _tMg.OrderFireAtWill();
            Check(_tMg.Order == OrderKind.Garrison, "fire at will doesn't cancel a garrison order");
        }
        else if (_tStage == 1 && SimTime >= _autoNextTrench && !(_tMg.InBuilding && (_tBld == null || _tSquad.InBuilding)))
        {
            _autoNextTrench = SimTime + 20;
            GD.Print($"[G] t={SimTime:F0} MG anchor={_tMg.Anchor} in={_tMg.InBuilding} inside={SoldiersInside(_tMg, _tBldMg)}  squad anchor={_tSquad.Anchor} in={_tSquad.InBuilding} inside={(_tBld != null ? SoldiersInside(_tSquad, _tBld) : 0)}");
        }
        else if (_tStage == 1 && _tMg.InBuilding && (_tBld == null || _tSquad.InBuilding))
        {
            _tStage = 2;
            GD.Print($"[G] t={SimTime:F0} both in. MG inside={SoldiersInside(_tMg, _tBldMg)}/{_tMg.AliveSoldiers}" + (_tBld != null ? $" squad inside={SoldiersInside(_tSquad, _tBld)}/{_tSquad.AliveSoldiers}" : ""));
            Check(SoldiersInside(_tMg, _tBldMg) == _tMg.AliveSoldiers, "MG crew all inside the walls");
            _tStage2T = SimTime;
            var bp = new Vector2(_tBldMg.GlobalPosition.X, _tBldMg.GlobalPosition.Z);
            Horde.SpawnDisc(new Vector3(bp.X + 120f, 0, bp.Y), 20f, 300);
            _tRounds = _tMg.RoundsFired;
            GD.Print($"[G] 300 zombies spawned 120 m east of {_tBldMg.DisplayName}");
        }
        else if (_tStage == 2 && SimTime >= _autoNextTrench)
        {
            _autoNextTrench = SimTime + 10;
            int hurt = 0; foreach (var id in _tMg.Ids) if (Soldiers.Hits[id] > 0 || !Soldiers.Alive[id]) hurt++;
            GD.Print($"[G] t={SimTime:F0} MG rounds={_tMg.RoundsFired} alive={_tMg.AliveSoldiers} hurt/down={hurt} inBuilding={_tMg.InBuilding} zombies={Horde.Alive} fighting={Horde.Fighting}");
            if (_tMg.RoundsFired > _tRounds + 5 && _tGotShots == 0) { _tGotShots = 1; Check(true, $"garrisoned MG fires from the windows (rounds {_tMg.RoundsFired})"); }
            if (Horde.Fighting > 0 && _tSawAssault == 0) { _tSawAssault = 1; Check(true, $"zombies at the walls attack the garrison (fighting={Horde.Fighting})"); }
            if (_tBld != null && _tChecked90 == 0 && SimTime > _tStage2T + 30)
            {
                _tChecked90 = 1;
                Check(SoldiersInside(_tSquad, _tBld) >= _tSquad.AliveSoldiers * 9 / 10, $"squad (90%+) inside the walls 30 s after going in ({SoldiersInside(_tSquad, _tBld)}/{_tSquad.AliveSoldiers})");
            }
            if (SimTime > _tStage2T + 240 || (_tSawAssault == 1 && SimTime > _tStage2T + 120))
            {
                _tStage = 3;
                if (_tGotShots == 0) Check(false, "garrisoned MG never fired");
                if (_tSawAssault == 0) GD.Print("[G] note: no zombie reached the walls");
                if (_tBld != null)
                {
                    var out1 = _tBld.DoorToward(_tSquad.Anchor, 60f);
                    _tSquad.OrderMove(out1);
                    Check(_tBld.Reserved == 0 || _tBld == _tBldMg, "moving out frees the squad's places");
                    GD.Print($"[G] t={SimTime:F0} squad ordered out to {out1}");
                }
                _tStage3T = SimTime;
            }
        }
        else if (_tStage == 3 && SimTime > _tStage3T + 60)
        {
            _tStage = 4;
            if (_tBld != null)
            {
                int inside = SoldiersInside(_tSquad, _tBld);
                Check(inside == 0, $"squad came back out of {_tBld.DisplayName} (still inside {inside})");
            }
            Devastate(new Vector2(_tBldMg.GlobalPosition.X, _tBldMg.GlobalPosition.Z), 6f);
            Check(_tMg.GarrisonBuilding == null && _tMg.Order != OrderKind.Garrison, "shelling the building flat forces the garrison out");
            Check(_tMg.Fire == FireOrder.AtWill, "eviction keeps the fire order");
            GD.Print($"[Check] garrison done, failures={_tFails}");
        }
    }
    int _tGotShots, _tSawAssault, _tChecked90; double _tStage3T, _tStage2T;

    Unit _tDet, _tDet2, _tOpen, _tTrenchSq; Trench _tTrench;

    /// <summary>A mouse click at p through the real input path (PlayerController first, then the GUI).</summary>
    void Drag(Vector2 a, Vector2 b)
    {
        GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = a, GlobalPosition = a }, true);
        GetViewport().PushInput(new InputEventMouseMotion { Position = b, GlobalPosition = b }, true);
        GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = b, GlobalPosition = b }, true);
    }

    void Click(Vector2 p)
    {
        foreach (var down in new[] { true, false })
            GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down, Position = p, GlobalPosition = p }, true);
    }

    /// <summary>Every soldier is on exactly one unit's roll, and the pool agrees which.</summary>
    bool RollsConsistent()
    {
        var seen = new HashSet<int>();
        foreach (var u in Units)
        {
            if (u.Ids.Length != u.SoldierCount) return false;
            foreach (var id in u.Ids) if (!seen.Add(id) || Soldiers.Units[Soldiers.UnitIdx[id]] != u) return false;
        }
        return seen.Count == Soldiers.Count;
    }

    /// <summary>--mode=split: the unit card and its slider (by simulated mouse clicks), splitting in the open, in a building and in
    /// a trench, a detachment garrisoning a house its company can't, and zombies attacking a detachment.</summary>
    void AutoSplit()
    {
        var ui = GetNode<PlayerController>("Player"); var card = ui.Card; var u = _tSquad;
        Vector2 Mid(Control c) => c.GetGlobalRect().GetCenter();
        // headless starts with a 64x64 window: too small for the HUD to be clicked
        if (GetWindow().Size.X < 1600) { GetWindow().Size = new Vector2I(1600, 900); return; }
        switch (_tStage)
        {
            case 0:
                Check(!card.Visible, "no card with nothing selected");
                Check(u.Split(0) == null && u.Split(u.AliveSoldiers) == null && u.Split(-5) == null && u.SoldierCount == 200, "splits leaving either side empty are refused");
                Check(!_tMg.CanSplit && _tMg.Split(2) == null, "an MG team can't be split");
                u.OrderFireAtWill();
                Click(GetViewport().GetCamera3D().UnprojectPosition(u.GlobalPosition));
                _tStage = 1; break;
            case 1:
                Check(ui.Selection.Count == 1 && ui.Selection[0] == u && card.Visible && card.Shown == u, "clicking a company shows its card");
                Check(!card.SplitOpen, "slider hidden until Split is pressed");
                Click(Mid(card.SplitButton)); _tStage = 2; break;
            case 2:
                Check(card.SplitOpen && ui.Selection.Count == 1, "Split button opens the slider and the click keeps the selection");
                _tStage = 3; break;         // a frame for the layout
            case 3:
                Check(GetViewport().GetVisibleRect().Encloses(card.GetGlobalRect()) && card.GetGlobalRect().End.Y <= 840f, $"the open card is on screen, clear of the order buttons ({card.GetGlobalRect()})");
                Click(Mid(card.CancelButton)); _tStage = 4; break;
            case 4:
                Check(!card.SplitOpen && u.SoldierCount == 200, "Cancel closes the slider and changes nothing");
                Click(Mid(card.SplitButton)); _tStage = 5; break;
            case 5:
                card.Slider.Value = 30; _tStage = 6; break;
            case 6:
                _tStage2T = SimTime; _tRounds = Units.Count;
                Click(Mid(card.ConfirmButton)); _tStage = 7; break;
            case 7:
            {
                _tStage = 8;
                _tDet = ui.Selection.Count == 1 ? ui.Selection[0] : null;
                Check(_tDet != null && _tDet != u && Units.Count == _tRounds + 1 && Units.Contains(_tDet), "confirm makes a new unit and selects it");
                if (_tDet == null || _tDet == u) { GD.Print($"[Check] split done, failures={_tFails}"); GetTree().Quit(); return; }
                Check(_tDet.AliveSoldiers == 60 && u.AliveSoldiers == 140 && _tDet.SoldierCount == 60 && u.SoldierCount == 140, $"30% of 200: {_tDet.AliveSoldiers} detached, {u.AliveSoldiers} stay");
                Check(RollsConsistent(), "every soldier on exactly one roll");
                Check(card.Shown == _tDet && !card.SplitOpen, "card now shows the detachment");
                Check(_tDet.Fire == FireOrder.AtWill && _tDet.Order == OrderKind.Idle && _tDet.Stats == u.Stats, "detachment inherits the fire order and stands in the open");
                float gap = (_tDet.Anchor - u.Anchor).Length();
                Check(gap >= (_tDet.FrontageM + u.FrontageM) * 0.5f && gap < 80f, $"detachment is beside its company ({gap:F0} m between centres)");
                // the nearest house that takes the detachment but not the company
                var small = NearestFitting(_tDet, null, _tDet.AliveSoldiers + 79);
                GD.Print($"[S] {_tDet.UnitName} -> {small?.DisplayName} cap {small?.EffectiveCapacity}");
                Check(small != null && !u.OrderGarrison(small), "company of 140 refused by the house");
                Check(small != null && _tDet.OrderGarrison(small), "detachment of 60 accepted by the same house");
                _tBld = small;
                // a second detachment is left in the open for the zombies, and another company splits in a trench
                _tOpen = u.Split(20);
                Check(_tOpen != null && _tOpen.UnitName != _tDet.UnitName && u.AliveSoldiers == 120, $"a company can be split again ({_tOpen?.UnitName})");
                _tOpen.CeaseFire(); u.CeaseFire();
                _tTrenchSq = Units.FindAll(x => x is RifleSquad)[3];
                var o = _tTrenchSq.Anchor + new Vector2(30f, 0f);
                _tTrench = TrenchNet.Create("TestTrench", new[] { o + new Vector2(0, -45), o, o + new Vector2(0, 45) }, 0.6f);
                _tTrenchSq.OrderOccupy(_tTrench, _tTrench.LengthM * 0.5f);
                break;
            }
            case 8:
                if (!_tTrenchSq.InTrench) { if (SimTime > _tStage2T + 200) { Check(false, "company reached its trench"); _tStage = 9; } break; }
            {
                _tStage = 9;
                var d = _tTrenchSq.Split(50);
                Check(d != null && _tTrenchSq.InTrench && _tTrenchSq.OccupyTrench == _tTrench && _tTrenchSq.AliveSoldiers == 150, "company keeps its trench after a split");
                Check(d != null && d.OccupyTrench == null && d.Order == OrderKind.Idle, "its detachment is out of the trench");
                Check(RollsConsistent(), "rolls consistent after the trench split");
                var open = _tOpen.Anchor;
                Horde.SpawnDisc(new Vector3(open.X, 0, open.Y), 8f, 60);
                _tStage3T = SimTime;
                break;
            }
            case 9:
            {
                int hurt = 0; foreach (var id in _tOpen.Ids) if (Soldiers.Hits[id] > 0 || !Soldiers.Alive[id]) hurt++;
                if (hurt == 0 && SimTime < _tStage3T + 60) break;
                _tStage = 10;
                Check(hurt > 0, $"zombies attack a detachment ({hurt} hit)");
                break;
            }
            case 10:
                if (!_tDet.InBuilding && SimTime < _tStage2T + 2500) break;
                _tStage = 11; _tStage3T = SimTime;
                Check(_tDet.InBuilding && _tDet.GarrisonBuilding == _tBld, $"detachment garrisoned {_tBld.DisplayName} (t={SimTime:F0})");
                break;
            case 11:
            {
                if (SimTime < _tStage3T + 30) break;
                _tStage = 12; _tStage3T = SimTime;
                Check(SoldiersInside(_tDet, _tBld) == _tDet.AliveSoldiers, $"all of it inside the walls ({SoldiersInside(_tDet, _tBld)}/{_tDet.AliveSoldiers})");
                int before = _tDet.AliveSoldiers;
                _tDet2 = _tDet.Split(_tDet.SplitSize(50f));
                Check(_tDet2 != null && _tDet.InBuilding && _tDet2.GarrisonBuilding == null && _tDet.AliveSoldiers + _tDet2.AliveSoldiers == before, "a garrison can be split: the rest holds the building");
                Check(_tBld.Reserved == _tDet.AliveSoldiers, $"the windows it left are free ({_tBld.Reserved}/{_tBld.EffectiveCapacity} taken)");
                break;
            }
            case 12:
                if (SimTime < _tStage3T + 45) break;
                _tStage = 13;
                Check(SoldiersInside(_tDet2, _tBld) == 0 && SoldiersInside(_tDet, _tBld) == _tDet.AliveSoldiers, "the split-off half came out, the rest is still in");
                Check(RollsConsistent(), "rolls consistent at the end");
                GD.Print($"[Check] split done, failures={_tFails}");
                GetTree().Quit();
                break;
        }
    }
    Unit _m1, _m2, _m3; int _mAlive;

    /// <summary>Put a soldier down without infecting him (test only).</summary>
    void Fell(int id) { for (int i = 0; i < 200 && Soldiers.Alive[id]; i++) { Soldiers.Hits[id] = 2; Soldiers.Wound(id, Rng, Horde); } Casualties.Forget(id); }

    /// <summary>--mode=merge: detachments rejoining their company at once, after a march, in a building with limited room, in a trench,
    /// and each other when the company is gone.</summary>
    void AutoMerge()
    {
        var ui = GetNode<PlayerController>("Player"); var card = ui.Card; var u = _tSquad;
        if (GetWindow().Size.X < 1600) { GetWindow().Size = new Vector2I(1600, 900); return; }
        switch (_tStage)
        {
            case 0:
                _tRounds = Units.Count;
                Click(GetViewport().GetCamera3D().UnprojectPosition(u.GlobalPosition)); _tStage = 1; break;
            case 1:
                Check(card.Visible && !card.RejoinButton.Visible, "a company's card has no Rejoin button");
                Click(card.SplitButton.GetGlobalRect().GetCenter()); _tStage = 2; break;
            case 2: _tStage = 3; break;     // a frame for the layout
            case 3: Click(card.ConfirmButton.GetGlobalRect().GetCenter()); _tStage = 4; break;
            case 4:
                _m1 = ui.Selection[0];
                Check(_m1.IsDetachment && _m1.AliveSoldiers == 100 && card.RejoinButton.Visible, "a detachment's card has a Rejoin button");
                for (int i = 0; i < 5; i++) Soldiers.Hits[_m1.Ids[i]] = 1;
                _tStage = 5; break;
            case 5: Click(card.RejoinButton.GetGlobalRect().GetCenter()); _tStage = 6; break;
            case 6:
            {
                int hits = 0; foreach (var id in u.Ids) if (Soldiers.Hits[id] == 1) hits++;
                Check(u.AliveSoldiers == 200 && u.SoldierCount == 200, $"split then rejoin restores the company ({u.AliveSoldiers}/{u.SoldierCount})");
                Check(hits == 5, $"wounds came along ({hits} wounded)");
                Check(Units.Count == _tRounds && !Units.Contains(_m1) && !IsInstanceValid(_m1), "the detachment is gone from the battle");
                Check(RollsConsistent(), "no soldier still belongs to it");
                Check(ui.Selection.Count == 1 && ui.Selection[0] == u && card.Shown == u, "the company is selected instead");
                // far away, with a man lost
                _m1 = u.Split(60); Fell(_m1.Ids[0]);
                Check(_m1.UnitName == "Squad 1 Det 2", $"detachment names aren't reused ({_m1.UnitName})");
                _m1.OrderMove(u.Anchor + new Vector2(-40f, -150f));
                _tStage3T = SimTime; _tStage = 7; break;
            }
            case 7:
                if (_m1.Order != OrderKind.Idle) break;
                Check(_m1.OrderRejoin() == null && _m1.Rejoining && Units.Contains(_m1) && u.AliveSoldiers == 140, "too far away: it marches back first");
                _m1.OrderMove(_m1.Anchor + new Vector2(-5f, 0f));
                Check(!_m1.Rejoining, "a move order cancels rejoining");
                _m1.OrderRejoin(); _tStage3T = SimTime; _tStage = 8; break;
            case 8:
                if (Units.Contains(_m1) && SimTime < _tStage3T + 200) break;
                Check(!Units.Contains(_m1) && u.AliveSoldiers == 199 && u.SoldierCount == 200, $"fell in on arrival after {SimTime - _tStage3T:F0} s ({u.AliveSoldiers}/{u.SoldierCount}, one fallen)");
                Check(ui.Selection.Count == 1 && ui.Selection[0] == u, "a detachment that wasn't selected leaves the selection alone");
                Check(RollsConsistent(), "rolls consistent after the march");
                // company of 99 into a house of 130: 20 fit, 80 don't, and neither does a second 20 once the first is in
                _m3 = u.Split(100); _m1 = _m3.Split(20); _m2 = _m3.Split(20);
                _tBld = NearestFitting(u, null, 130);
                Check(_tBld != null && _tBld.EffectiveCapacity >= 119 && u.OrderGarrison(_tBld), $"company of {u.AliveSoldiers} sent into {_tBld?.DisplayName} ({_tBld?.EffectiveCapacity} places)");
                {
                    var why = _m3.OrderRejoin();
                    Check(why != null && !_m3.Rejoining && _m3.Order == OrderKind.Idle, $"refused at once: \"{why}\"");
                }
                Check(_m1.OrderRejoin() == null && _m2.OrderRejoin() == null, "20 men can rejoin");
                _tStage3T = SimTime; _tStage = 9; break;
            case 9:
            {
                bool one = Units.Contains(_m1) != Units.Contains(_m2);
                var rest = Units.Contains(_m1) ? _m1 : _m2;
                if (!(one && u.InBuilding && !rest.Rejoining) && SimTime < _tStage3T + 900) break;
                Check(one && u.AliveSoldiers == 119, $"one of the two rejoined the garrison ({u.AliveSoldiers})");
                Check(one && !rest.Rejoining && rest.AliveSoldiers == 20 && rest.Order == OrderKind.Idle, "the other was turned away for lack of room and halted");
                Check(_tBld.Reserved == 119 && u.GarrisonBuilding == _tBld, $"a window each ({_tBld.Reserved}/{_tBld.EffectiveCapacity})");
                _m1 = u.Split(30);
                _tStage3T = SimTime; _tStage = 10; break;
            }
            case 10:    // outside the building the detachment left: rejoin a garrison that is already inside
                if (SimTime < _tStage3T + 30) break;
                Check(SoldiersInside(_m1, _tBld) == 0 && _m1.OrderRejoin() == null, "detachment outside its garrisoned company goes back in");
                _tStage3T = SimTime; _tStage = 11; break;
            case 11:
                if (SimTime < _tStage3T + 45) break;
                Check(u.InBuilding && u.AliveSoldiers == 119 && SoldiersInside(u, _tBld) == 119 && _tBld.Reserved == 119, $"all back inside the walls ({SoldiersInside(u, _tBld)}/119)");
                Check(RollsConsistent(), "rolls consistent after the garrison merges");
                _tTrenchSq = Units.FindAll(x => x is RifleSquad && !x.IsDetachment)[3];
                {
                    var o = _tTrenchSq.Anchor + new Vector2(30f, 0f);
                    _tTrench = TrenchNet.Create("TestTrench", new[] { o + new Vector2(0, -45), o, o + new Vector2(0, 45) }, 0.6f);
                    _tTrenchSq.OrderOccupy(_tTrench, _tTrench.LengthM * 0.5f);
                }
                _tStage3T = SimTime; _tStage = 12; break;
            case 12:
                if (!_tTrenchSq.InTrench && SimTime < _tStage3T + 200) break;
                _m1 = _tTrenchSq.Split(50);
                Check(_m1.OrderRejoin() == null, "detachment behind the trench rejoins");
                _tStage3T = SimTime; _tStage = 13; break;
            case 13:
                if (Units.Contains(_m1) && SimTime < _tStage3T + 60) break;
                Check(_tTrenchSq.AliveSoldiers == 200 && _tTrenchSq.InTrench && _tTrenchSq.OccupyTrench == _tTrench, "company whole again and still in its trench");
                Horde.SpawnDisc(new Vector3(_tTrenchSq.Anchor.X, 0, _tTrenchSq.Anchor.Y), 8f, 60);
                _tStage3T = SimTime; _tStage = 14; break;
            case 14:
            {
                if (SimTime < _tStage3T + 30) break;
                int hurt = 0; foreach (var id in _tTrenchSq.Ids) if (Soldiers.Hits[id] > 0) hurt++;
                Check(hurt > 0 && RollsConsistent(), $"zombies attack the merged company, nobody is hit on a removed unit's roll ({hurt} hit)");
                // the company wiped out: its detachments join each other
                var c = Units.FindAll(x => x is RifleSquad && !x.IsDetachment)[5];
                _m1 = c.Split(40); _m2 = c.Split(70);
                foreach (var id in (int[])c.Ids.Clone()) Fell(id);
                _mAlive = _m1.AliveSoldiers + _m2.AliveSoldiers; _m3 = c;
                _tStage3T = SimTime; _tStage = 15; break;
            }
            case 15:
                if (SimTime < _tStage3T + 1) break;
                Check(_m3.AliveSoldiers == 0 && _m1.RejoinTarget() == _m2, "with the company wiped out, the target is the other detachment");
                _m1.OrderRejoin(); _tStage3T = SimTime; _tStage = 16; break;
            case 16:
                if (Units.Contains(_m1) && SimTime < _tStage3T + 200) break;
                Check(!Units.Contains(_m1) && _m2.AliveSoldiers == _mAlive, $"they became one unit ({_m2.AliveSoldiers})");
                Check(_m2.RejoinTarget() == null && _m2.OrderRejoin() != null, "nobody left to rejoin: refused");
                Check(RollsConsistent(), "rolls consistent at the end");
                GD.Print($"[Check] merge done, failures={_tFails}");
                GetTree().Quit(); break;
        }
    }
    int _cWait; Unit[] _cUnits;

    /// <summary>--mode=card: each kind of unit shows its card with the right numbers and controls, on screen. With --shot=path also
    /// saves path_Kind.png for each (needs a window).</summary>
    void AutoCard()
    {
        var ui = GetNode<PlayerController>("Player"); var card = ui.Card;
        if (GetWindow().Size.X < 1280) { GetWindow().Size = new Vector2I(1280, 720); return; }    // a small screen: the card must still fit
        if (_cWait > 0) { _cWait--; return; }
        _cUnits ??= new[] { _tSquad, _tMg, Units.Find(x => x is ArtilleryGun) };
        int k = _tStage / 3;
        if (k >= _cUnits.Length) { GD.Print($"[Check] card done, failures={_tFails}"); GetTree().Quit(); return; }
        var u = _cUnits[k]; string kind = u.GetType().Name;
        switch (_tStage++ % 3)
        {
            case 0:
                // one wounded, one infected, one dead
                Soldiers.Hits[u.Ids[0]] = 1;
                Soldiers.Infected[u.Ids[1]] = true; Soldiers.TurnT[u.Ids[1]] = 1e6f; Soldiers.InfectedAlive++;
                Fell(u.Ids[2]);
                u.OrderFireAt(u.Anchor + new Vector2(350f, 0f)); _tStage3T = SimTime;
                GetNode<RtsCamera>("CameraRig").FocusOn(u.GlobalPosition);
                _cWait = 2; break;
            case 1: Click(GetViewport().GetCamera3D().UnprojectPosition(u.GlobalPosition)); _cWait = 15; break;
            case 2:
                int fired = u is ArtilleryGun g ? g.ShotsFired : u.RoundsFired;
                if (fired == 0 && SimTime < _tStage3T + 30) { _tStage--; return; }
                if (u.Fire != FireOrder.HoldFire) { u.CeaseFire(); _cWait = 2; _tStage--; return; }     // so the card, drawn last frame, has caught up
                Check(card.Visible && card.Shown == u, $"{kind}: clicking {u.UnitName} shows its card");
                Check(card.HealthText == $"{u.SoldierCount - 3} fit   1 wounded   1 infected   1 lost", $"{kind}: health \"{card.HealthText}\"");
                Check(fired > 0 && card.AmmoShown < 1f && Mathf.Abs(card.AmmoShown - u.Ammo / u.MaxAmmo) < 0.001f, $"{kind}: ammo bar went down after firing ({fired} shots, \"{card.StoreShown}\")");
                Check(card.SplitButton.Visible == (u is RifleSquad) && !card.RejoinButton.Visible, $"{kind}: Split only for infantry");
                Check(GetViewport().GetVisibleRect().Encloses(card.GetGlobalRect()), $"{kind}: card on screen ({card.GetGlobalRect()})");
                if (_shotPath != null) GetViewport().GetTexture().GetImage().SavePng($"{_shotPath}_{kind}.png");
                break;
        }
    }
    SupplyTruck _t1, _t2; Unit _sGun, _sSq2; SupplyDepot _sDepot;
    float _sCargo, _sAmmo, _sAmmo2; bool _sLowInRange, _sMovedCargo, _sPriorityOk; double _sT0;
    Dictionary<Unit, float> _sBefore;

    /// <summary>Supply points' worth of ammunition gained by all units since _sBefore was taken.</summary>
    float SupplyGained() { float g = 0f; foreach (var (u, a) in _sBefore) g += (u.Ammo - a) / u.Stats.RoundsPerSupply; return g; }
    void SupplySnapshot(SupplyTruck t)
    {
        _sBefore = new(); foreach (var u in Units) if (u.Armed) _sBefore[u] = u.Ammo;
        _sCargo = t.Cargo; _sT0 = SimTime;
    }

    /// <summary>--mode=supply: firing uses ammunition, an empty unit stops, trucks resupply units near them when stopped (and only
    /// then), the emptiest first, and load up at the depot; the cards show it.</summary>
    void AutoSupply()
    {
        var ui = GetNode<PlayerController>("Player"); var card = ui.Card; var sq = _tSquad; var mg = _tMg;
        if (GetWindow().Size.X < 1600) { GetWindow().Size = new Vector2I(1600, 900); return; }
        var fireAt = new Vector2(sq.Anchor.X + 350f, sq.Anchor.Y);
        switch (_tStage)
        {
            case 0:
            {
                _t1 = Units.Find(u => u.UnitName == "Truck 1") as SupplyTruck; _t2 = Units.Find(u => u.UnitName == "Truck 2") as SupplyTruck;
                _sGun = Units.Find(u => u is ArtilleryGun); _sSq2 = Units.FindAll(u => u is RifleSquad)[1];
                _sDepot = GetTree().GetFirstNodeInGroup(SupplyDepot.Group) as SupplyDepot;
                Check(_t1 != null && _t2 != null && _sDepot != null, "the level has two trucks and a depot");
                if (_t1 == null || _t2 == null || _sDepot == null) { GetTree().Quit(); return; }
                Check(_t1.AtDepot() == _sDepot && _t2.AtDepot() == _sDepot && !NavGrid.Blocked(_t1.Anchor.X, _t1.Anchor.Y) && !NavGrid.Blocked(_t2.Anchor.X, _t2.Anchor.Y), "trucks start at the depot on clear ground");
                Check(_t1.Cargo == 1000f && _t1.StoreLeft == 1f, $"a truck starts full ({_t1.StoreText})");
                Check(Units.TrueForAll(u => !u.Armed || (u.Ammo == u.MaxAmmo && u.Ammo > 0f)), $"every unit starts with full ammo (squad {sq.Ammo}, MG {mg.Ammo}, gun {_sGun.Ammo})");
                // a truck takes no fire, dig, trench or garrison orders
                Building any = null; foreach (var n in GetTree().GetNodesInGroup("buildings")) { any = (Building)n; break; }
                _t1.OrderFireAtWill(); _t1.OrderFireAt(fireAt); _t1.OrderDigIn();
                Check(_t1.Fire == FireOrder.HoldFire && _t1.Order == OrderKind.Idle && !_t1.OrderGarrison(any) && _t1.OccupyTrench == null && !_t1.CanSplit, "a truck can't fire, dig in, garrison or split");
                sq.OrderFireAt(fireAt); mg.OrderFireAt(fireAt); _sGun.OrderFireAt(_sGun.Anchor + new Vector2(900f, 0f));
                _sT0 = SimTime; _tStage = 1; break;
            }
            case 1:     // (a) ammunition goes down by exactly the rounds fired
                if (SimTime < _sT0 + 30) break;
                Check(sq.RoundsFired > 0 && sq.Ammo == sq.MaxAmmo - sq.RoundsFired, $"(a) squad: {sq.RoundsFired} rounds fired, ammo {sq.StoreText}");
                Check(mg.RoundsFired > 0 && mg.Ammo == mg.MaxAmmo - mg.RoundsFired, $"(a) MG: {mg.RoundsFired} rounds fired, ammo {mg.StoreText}");
                { int shots = ((ArtilleryGun)_sGun).ShotsFired; Check(shots > 0 && _sGun.Ammo == _sGun.MaxAmmo - shots, $"(a) gun: {shots} shells fired, ammo {_sGun.StoreText}"); }
                // run them nearly dry
                sq.Ammo = 100f; mg.Ammo = 100f; _sGun.Ammo = 2f;
                _tRounds = sq.RoundsFired; _sAmmo = mg.RoundsFired; _sAmmo2 = ((ArtilleryGun)_sGun).ShotsFired;
                _sT0 = SimTime; _tStage = 2; break;
            case 2:     // (b) empty: no more shots, the fire order stays
                if (SimTime < _sT0 + 40) break;
                Check(sq.Ammo == 0f && mg.Ammo == 0f && _sGun.Ammo == 0f, "(b) ammo stops at exactly 0");
                Check(sq.RoundsFired == _tRounds + 100 && mg.RoundsFired == (int)_sAmmo + 100 && ((ArtilleryGun)_sGun).ShotsFired == (int)_sAmmo2 + 2, "(b) each fired what it had left and then stopped");
                Check(sq.Fire == FireOrder.AtPoint && mg.Fire == FireOrder.AtPoint && _sGun.Fire == FireOrder.AtPoint && sq.OutOfAmmo, "(b) the fire order is kept");
                // (d) drive a truck up to them: it passes units that are empty, but hands out nothing until it stops
                sq.CeaseFire(); mg.CeaseFire(); _sGun.CeaseFire();
                _sSq2.Ammo = _sSq2.MaxAmmo * 0.75f;
                _t1.Cargo = 333f;       // less than the three need together
                SupplySnapshot(_t1);
                _tWalkTo = new Vector2(-4680f, -200f);      // MG 1, Squad 1 and Squad 2 are all in reach of here
                _t1.OrderMove(_tWalkTo); _sAmmo = (_tWalkTo - _t1.Anchor).Length();
                _sLowInRange = _sMovedCargo = false; _tStage = 3; break;
            case 3:
                if (_t1.Order == OrderKind.Move && SimTime < _sT0 + 200)
                {
                    if (_t1.Reaches(sq) || _t1.Reaches(mg)) _sLowInRange = true;
                    if (_t1.Cargo != _sCargo || SupplyGained() != 0f) _sMovedCargo = true;
                    break;
                }
                Check((_t1.Anchor - _tWalkTo).Length() < 1f, $"the truck drove {_sAmmo:F0} m in {SimTime - _sT0:F0} s");
                Check(_sLowInRange && !_sMovedCargo, "(d) moving past empty units it handed out nothing");
                Check(_t1.Reaches(sq) && _t1.Reaches(mg) && _t1.Reaches(_sSq2) && !_t1.Reaches(_sGun), "three units in reach of the stopped truck, the gun isn't");
                SupplySnapshot(_t1); _sPriorityOk = true; _tStage = 4; break;
            case 4:     // (c) stopped: the emptiest fill first, the cargo pays for it
                // Squad 2 (three quarters full) must wait until the two empty units have caught up with it
                if (_sSq2.Ammo > _sBefore[_sSq2] + 1f && (sq.StoreLeft < 0.74f || mg.StoreLeft < 0.74f)) _sPriorityOk = false;
                if (SimTime < _sT0 + 10) break;
                {
                    float gave = _sCargo - _t1.Cargo, want = 10f * (float)(SimTime - _sT0);
                    Check(gave > 0f && Mathf.Abs(gave - want) < 0.1f, $"(c) rate: {gave:F0} supplies in {SimTime - _sT0:F1} s (10/s)");
                    Check(Mathf.Abs(gave - SupplyGained()) < 0.1f, $"(c) cargo paid {gave:F0}, units gained {SupplyGained():F0}");
                }
                // an empty unit with a fire order starts again by itself once it has rounds
                _tRounds = mg.RoundsFired; mg.OrderFireAt(fireAt);
                _tStage = 5; break;
            case 5:
                if (_sSq2.Ammo > _sBefore[_sSq2] + 1f && (sq.StoreLeft < 0.74f || mg.StoreLeft < 0.74f)) _sPriorityOk = false;
                if (SimTime < _sT0 + 12) break;
                Check(mg.RoundsFired > _tRounds, "a resupplied unit fires again");
                mg.CeaseFire(); _tStage = 6; break;
            case 6:
                if (_sSq2.Ammo > _sBefore[_sSq2] + 1f && (sq.StoreLeft < 0.74f || mg.StoreLeft < 0.74f)) _sPriorityOk = false;
                if (_t1.Cargo > 0f && (sq.StoreLeft < 1f || mg.StoreLeft < 1f || _sSq2.StoreLeft < 1f) && SimTime < _sT0 + 120) break;
                Check(_sPriorityOk, "(c) the three-quarters-full squad waited for the emptier units");
                // 24,000 + 5,500 + 6,000 rounds are 592 supplies, more than is on board, so the truck runs dry before everyone is full
                Check(_t1.Cargo == 0f && _t1.HandingOut == 0f && sq.StoreLeft < 1f, $"(c) the truck ran empty ({_t1.StoreText}); squad {sq.StoreText}, MG {mg.StoreText}, squad 2 {_sSq2.StoreText}");
                _sAmmo = sq.Ammo; _sT0 = SimTime; _tStage = 7; break;
            case 7:
                if (SimTime < _sT0 + 3) break;
                Check(_t1.Cargo == 0f && sq.Ammo == _sAmmo, "an empty truck gives nothing");
                // the other truck fills them right up, and then keeps the rest of its load
                SupplySnapshot(_t2); _t2.OrderMove(_tWalkTo + new Vector2(0f, 8f));
                _t1.OrderMove(new Vector2(_sDepot.GlobalPosition.X + 35f, _sDepot.GlobalPosition.Z - 20f));
                _sMovedCargo = false; _tStage = 8; break;
            case 8:     // (e) the empty truck loads at the depot once it stops
                if (_t1.Order == OrderKind.Move && SimTime < _sT0 + 200) { if (_t1.Cargo != 0f) _sMovedCargo = true; break; }
                Check(!_sMovedCargo && _t1.AtDepot() == _sDepot, "(e) back at the depot, nothing loaded before it stopped");
                _sCargo = _t1.Cargo; _sT0 = SimTime; _tStage = 9; break;
            case 9:
                if (SimTime < _sT0 + 5) break;
                { float got = _t1.Cargo - _sCargo, want = 100f * (float)(SimTime - _sT0); Check(Mathf.Abs(got - Mathf.Min(want, 1000f - _sCargo)) < 0.25f, $"(e) loaded {got:F0} supplies in {SimTime - _sT0:F1} s (100/s)"); }
                _tStage = 10; break;
            case 10:
                if (SimTime < _sT0 + 12) break;
                Check(_t1.Cargo == 1000f, $"(e) full again and no more than full ({_t1.StoreText})");
                _tStage = 11; break;
            case 11:
                if ((_t2.Order == OrderKind.Move || sq.StoreLeft < 1f || mg.StoreLeft < 1f || _sSq2.StoreLeft < 1f) && SimTime < _sT0 + 200) break;
                Check(sq.Ammo == sq.MaxAmmo && mg.Ammo == mg.MaxAmmo && _sSq2.Ammo == _sSq2.MaxAmmo, "the second truck filled everyone, no more than full");
                Check(_t2.Cargo > 0f && Mathf.Abs(CargoUsed(_t2) - SupplyGained()) < 0.1f, $"and kept the rest ({_t2.StoreText})");
                // shells: two to a supply
                SupplySnapshot(_t1); _t1.OrderMove(_sGun.Anchor + new Vector2(25f, 0f)); _sT0 = SimTime; _tStage = 12; break;
            case 12:
                if (_sGun.Ammo < _sGun.MaxAmmo && SimTime < _sT0 + 200) break;
                Check(_sGun.Ammo == 50f && Mathf.Abs(_sCargo - _t1.Cargo - 25f) < 0.1f, $"50 shells cost {_sCargo - _t1.Cargo:F0} supplies (2 shells each)");
                // splitting and rejoining share the ammunition out and put it back
                sq.Ammo = 6000f;
                _tDet = sq.Split(50);
                Check(_tDet != null && Mathf.Abs(_tDet.Ammo - 1500f) < 1f && Mathf.Abs(sq.Ammo - 4500f) < 1f, $"a quarter of the squad takes a quarter of its ammo ({_tDet?.Ammo:F0} + {sq.Ammo:F0})");
                _tDet.OrderRejoin(); _sT0 = SimTime; _tStage = 13; break;
            case 13:
                if (Units.Contains(_tDet) && SimTime < _sT0 + 60) break;
                // Truck 2 is still parked beside them, so there may be more by now, never less
                Check(!Units.Contains(_tDet) && sq.Ammo >= 5999f && sq.Ammo <= sq.MaxAmmo, $"rejoined with its ammo ({sq.StoreText})");
                // the truck's card
                GetNode<RtsCamera>("CameraRig").FocusOn(_t2.GlobalPosition); _tStage = 14; break;
            case 14:
                Click(GetViewport().GetCamera3D().UnprojectPosition(_t2.GlobalPosition)); _sT0 = SimTime; _tStage = 15; break;
            case 15:
                // let it finish filling Squad 1 first, so the numbers stand still while they are compared
                if (SimTime < _sT0 + 2 || (_t2.Cargo != _sCargo && SimTime < _sT0 + 60)) { _sCargo = _t2.Cargo; break; }     // the card was drawn last frame
                Check(ui.Selection.Count == 1 && card.Visible && card.Shown == _t2, $"clicking a truck shows its card (shown: {card.Shown?.UnitName})");
                Check(card.StoreShown == $"Cargo {_t2.Cargo:N0} / 1,000" && Mathf.Abs(card.AmmoShown - _t2.Cargo / 1000f) < 0.001f, $"the card shows its cargo (\"{card.StoreShown}\", bar {card.AmmoShown:P0}; on board {_t2.Cargo:F1})");
                Check(!card.SplitButton.Visible && !card.RejoinButton.Visible, "no Split or Rejoin on a truck's card");
                if (_shotPath != null) GetViewport().GetTexture().GetImage().SavePng($"{_shotPath}_truck.png");
                GD.Print($"[Check] supply done, failures={_tFails}");
                GetTree().Quit(); break;
        }
    }
    float CargoUsed(SupplyTruck t) => t.Stats.SupplyCapacity - t.Cargo;
    bool _fogTest;
    string _shotPath; int _shotFrame = 90, _frame; bool _shotQuit;

    void CheckOutcome()
    {
        if (Soldiers.AliveCount == 0 && Casualties.Saveable == 0) Result = Outcome.Lost;
        else if (Horde.Alive == 0 && Horde.PendingRises == 0 && Soldiers.InfectedAlive == 0) Result = Outcome.Won;
    }

    void DrawFx(float real)
    {
        _fx.ClearSurfaces();
        DrawTracers(real);
        if (_flashes.Count == 0 && _shells.Count == 0) return;
        _fx.SurfaceBegin(Mesh.PrimitiveType.Lines);
        for (int i = _shells.Count - 1; i >= 0; i--)
        {
            var sh = _shells[i];
            if (SimTime >= sh.t1) { _shells.RemoveAt(i); continue; }
            float flight = (float)(sh.t1 - sh.t0), u = Mathf.Clamp((float)((SimTime - sh.t0) / flight), 0f, 1f);
            const int seg = 32;
            Vector3 prev = sh.a;
            for (int k = 1; k <= seg; k++)
            {
                float uk = k / (float)seg;
                var q = ArcPoint(sh.a, sh.b, uk, sh.apex);
                var col = uk <= u ? new Color(1f, 0.85f, 0.4f, 1f) : new Color(0.7f, 0.45f, 0.2f, 1f);
                _fx.SurfaceSetColor(col); _fx.SurfaceAddVertex(prev);
                _fx.SurfaceSetColor(col); _fx.SurfaceAddVertex(q);
                prev = q;
            }
            var cur = ArcPoint(sh.a, sh.b, u, sh.apex);
            var hot = new Color(1f, 1f, 0.8f, 1f);
            foreach (var d in new[] { new Vector3(4, 0, 0), new Vector3(0, 4, 0), new Vector3(0, 0, 4) })
            {
                _fx.SurfaceSetColor(hot); _fx.SurfaceAddVertex(cur - d);
                _fx.SurfaceSetColor(hot); _fx.SurfaceAddVertex(cur + d);
            }
            // ground marker where it will land
            var land = sh.b;
            _fx.SurfaceSetColor(new Color(1f, 0.3f, 0.2f, 1f)); _fx.SurfaceAddVertex(land + new Vector3(-6, 0.3f, 0));
            _fx.SurfaceSetColor(new Color(1f, 0.3f, 0.2f, 1f)); _fx.SurfaceAddVertex(land + new Vector3(6, 0.3f, 0));
            _fx.SurfaceSetColor(new Color(1f, 0.3f, 0.2f, 1f)); _fx.SurfaceAddVertex(land + new Vector3(0, 0.3f, -6));
            _fx.SurfaceSetColor(new Color(1f, 0.3f, 0.2f, 1f)); _fx.SurfaceAddVertex(land + new Vector3(0, 0.3f, 6));
        }
        for (int i = _flashes.Count - 1; i >= 0; i--)
        {
            var f = _flashes[i];
            float k = 1f - f.ttl / 0.6f;
            float r = f.r * (0.4f + 0.6f * k);
            var col = new Color(1f, 0.55f, 0.15f, 1f);
            Vector3 prev = default;
            for (int s = 0; s <= 24; s++)
            {
                float a = s * Mathf.Tau / 24f;
                var p = new Vector3(f.p.X + Mathf.Cos(a) * r, Terrain.HeightAt(f.p.X + Mathf.Cos(a) * r, f.p.Z + Mathf.Sin(a) * r) + 1f, f.p.Z + Mathf.Sin(a) * r);
                if (s > 0) { _fx.SurfaceSetColor(col); _fx.SurfaceAddVertex(prev); _fx.SurfaceSetColor(col); _fx.SurfaceAddVertex(p); }
                prev = p;
            }
            _fx.SurfaceSetColor(col); _fx.SurfaceAddVertex(f.p);
            _fx.SurfaceSetColor(col); _fx.SurfaceAddVertex(f.p + new Vector3(0, 25f * (1f - k), 0));
            float ttl = f.ttl - real;
            if (ttl <= 0f) _flashes.RemoveAt(i); else _flashes[i] = (f.p, f.r, ttl);
        }
        _fx.SurfaceEnd();
    }

    /// <summary>Each bullet is a short bright streak flying to its target, turned to face the camera and kept a couple of pixels
    /// wide however far off it is, with a flash at the muzzle as it leaves.</summary>
    void DrawTracers(float real)
    {
        if (_tracers.Count == 0) return;
        var cam = GetViewport().GetCamera3D();
        var eye = cam != null ? cam.GlobalPosition : Vector3.Up * 100f;
        var right = cam != null ? cam.GlobalBasis.X : Vector3.Right; var up = cam != null ? cam.GlobalBasis.Y : Vector3.Up;
        var head = new Color(1f, 0.97f, 0.7f); var tail = new Color(1f, 0.5f, 0.1f);
        _fx.SurfaceBegin(Mesh.PrimitiveType.Triangles);
        void V(Vector3 p, Color c) { _fx.SurfaceSetColor(c); _fx.SurfaceAddVertex(p); }
        for (int i = _tracers.Count - 1; i >= 0; i--)
        {
            var t = _tracers[i];
            float u = Mathf.Min(1f, t.age / t.life), len = t.a.DistanceTo(t.b);
            var p = t.a.Lerp(t.b, u);
            float far = eye.DistanceTo(p), w = Mathf.Max(0.05f, far * 0.0012f);
            float streak = Mathf.Min(len * u, Mathf.Clamp(far * 0.03f, 6f, 30f));
            if (len > 0.1f && streak > 0.05f)
            {
                var dir = (t.b - t.a) / len;
                var side = dir.Cross(eye - p).Normalized() * w;
                var q = p - dir * streak;
                V(p - side, head); V(p + side, head); V(q, tail);
            }
            if (t.age <= 0f)
            {
                float f = Mathf.Max(0.3f, eye.DistanceTo(t.a) * 0.003f);
                V(t.a - right * f, head); V(t.a + up * f, head); V(t.a + right * f, head);
                V(t.a - right * f, tail); V(t.a - up * f, tail); V(t.a + right * f, tail);
            }
            if (Paused) continue;
            if (t.age >= t.life) _tracers.RemoveAt(i); else _tracers[i] = (t.a, t.b, t.age + real, t.life);
        }
        _fx.SurfaceEnd();
    }

    // -------------------------------------------------------------- headless/windowed smoke test: --autotest
    void AutoTest(float real)
    {
        _autoRealT += real;
        bool scripted = _autoMode is "trenchfire" or "garrison" or "split" or "merge" or "card" or "walkpast" or "supply" or "hubs" or "runners" or "snag" or "bounds" or "rifles" or "avoid" or "roads" or "load" or "movement" or "river" or "companies" or "medics" or "hubteams" or "combat" or "command";
        if (_autoRealT > 1f && scripted)
        {
            // the older checks place their own teams: hubs bring none there
            if (_autoMode is not ("hubteams" or "combat")) SupplyHub.Settings.TeamsPerHub = 0;
            _tSquad ??= Units.Find(u => u is RifleSquad);
            _tMg ??= Units.Find(u => u is MgTeam);
            if (_autoMode == "trenchfire") AutoTrenchFire(); else if (_autoMode == "garrison") AutoGarrison(); else if (_autoMode == "split") AutoSplit(); else if (_autoMode == "merge") AutoMerge(); else if (_autoMode == "walkpast") AutoWalkPast(); else if (_autoMode == "supply") AutoSupply(); else if (_autoMode == "hubs") AutoHubs(); else if (_autoMode == "runners") AutoRunners(); else if (_autoMode == "snag") AutoSnag(); else if (_autoMode == "bounds") AutoBounds(); else if (_autoMode == "rifles") AutoRifles(); else if (_autoMode == "avoid") AutoAvoid(); else if (_autoMode == "roads") AutoRoads(); else if (_autoMode == "load") AutoLoad(); else if (_autoMode == "movement") AutoMovement(); else if (_autoMode == "river") AutoRiver(); else if (_autoMode == "companies") AutoCompanies(); else if (_autoMode == "medics") AutoMedics(); else if (_autoMode == "hubteams") AutoHubTeams(); else if (_autoMode == "combat") AutoCombat(); else if (_autoMode == "command") AutoCommand(); else AutoCard();
        }
        if (_autoPhase == 0 && _autoRealT > 1f && !scripted)
        {
            _autoPhase = 1;
            // aim the guns and an MG at the middle of the zombie mass, a few km away
            var c = Vector2.Zero; int n = 0;
            foreach (var sp in GetTree().GetNodesInGroup("zombie_spawners")) { var s = (ZombieSpawner)sp; c += new Vector2(s.GlobalPosition.X, s.GlobalPosition.Z); n++; }
            c /= Mathf.Max(n, 1);
            GD.Print($"[Auto] zombie centroid {c}");
            if (_autoMode is "nearguns" or "gunsonly")
            {
                foreach (var u in Units) if (u is ArtilleryGun) u.OrderFireAt(new Vector2(u.Anchor.X + 700f, u.Anchor.Y));
            }
            if (_autoMode == "guns")
            {
                foreach (var u in Units) if (u is ArtilleryGun) u.OrderFireAt(c);
            }
            // one MG fires toward the zombies to draw them in; squads hold position and fire at will
            if (_autoMode != "silent" && _autoMode != "nearguns" && _autoMode != "gunsonly")
                foreach (var u in Units) if (u is MgTeam) { u.OrderFireAt(u.Anchor + (c - u.Anchor).Normalized() * 200f); break; }
            if (_autoMode != "melee" && _autoMode != "trench" && _autoMode != "form" && _autoMode != "nearguns" && _autoMode != "gunsonly") foreach (var u in Units) if (u is RifleSquad) u.OrderFireAtWill();
            if (_autoMode == "form")
            {
                int k = 0;
                foreach (var u in Units) if (u is RifleSquad && k < 3) { u.OrderMoveFormation(new Vector2(-480f, -200f + k * 160f), Mathf.Pi * 0.5f, 140f); k++; }
            }
            if (_autoMode == "far")
            {
                var s6 = Units.FindAll(u => u is RifleSquad)[5];
                s6.OrderMoveFormation(new Vector2(-3700f, 300f), -Mathf.Pi * 0.5f, 60f);
            }
            if (_autoMode == "dip")
            {
                var s6 = Units.FindAll(u => u is RifleSquad)[5];
                s6.OrderMoveFormation(new Vector2(-4540f, 330f), -Mathf.Pi * 0.5f, 60f);
            }
            if (_autoMode == "trenchnet")
            {
                var sq = Units.FindAll(u => u is RifleSquad);
                var o = sq[0].Anchor;
                GD.Print($"[TNet] connect distance {TrenchNet.ConnectDistance():F0} m");
                var t1 = TrenchNet.Create("T1", new[] { o, o + new Vector2(100, 0) }, 0.6f);
                var t2 = TrenchNet.Create("T2", new[] { o + new Vector2(124, 5), o + new Vector2(224, 5) }, 0.6f);
                var t3 = TrenchNet.Create("T3", new[] { o + new Vector2(0, 90), o + new Vector2(100, 90) }, 0.6f);
                t1 = TrenchNet.Connect(t1, 20f);
                GD.Print($"[TNet] gap 24 with 20m reach: trenches={GetTree().GetNodesInGroup("trenches").Count} len={t1.LengthM:F0}");
                t1 = TrenchNet.Connect(t1, TrenchNet.ConnectDistance());
                GD.Print($"[TNet] with auto reach: trenches={GetTree().GetNodesInGroup("trenches").Count} len={t1.LengthM:F0} (expect 2, ~230)");
                sq[0].OrderDigOn(t1, 60f); sq[1].OrderDigOn(t1, 170f);
                _tnet = t1;
            }
            if (_autoMode == "trench")
            {
                var tr = TrenchRoot.GetNode<Trench>("Trench_East");
                int i = 0;
                foreach (var u in Units) if (u is RifleSquad && i < 3) { u.OrderOccupy(tr, tr.LengthM * 0.5f + (i - 1) * 90f); i++; }
            }
        }
        if (_autoMode == "far")
        {
            var s6 = Units.FindAll(u => u is RifleSquad)[5];
            var rig = GetNodeOrNull<Node3D>("CameraRig");
            if (rig != null) rig.GlobalPosition = new Vector3(s6.Anchor.X, 0f, s6.Anchor.Y);
        }
        if (_autoMode == "dip" && SimTime >= _autoNextLog)
        {
            var s6 = Units.FindAll(u => u is RifleSquad)[5];
            var cen = Vector2.Zero; int cn = 0;
            foreach (var id in s6.Ids) { cen += new Vector2(Soldiers.X[id], Soldiers.Z[id]); cn++; }
            cen /= Mathf.Max(cn, 1);
            GD.Print($"[Dip] t={SimTime:F0} centroid=({cen.X:F0},{cen.Y:F0}) visibleHere={Vision.IsVisible(cen.X, cen.Y)} alpha={Vision.DebugAlpha(cen.X, cen.Y)} " + Vision.DebugNear(cen.X, cen.Y, 70f).Substring(0, 120));
        }
        if (SimTime >= _autoNextLog)
        {
            _autoNextLog += 20;
            { var sb2 = new System.Text.StringBuilder("[Anchors]"); foreach (var u in Units) if (u is RifleSquad) sb2.Append($" {u.UnitName}=({u.Anchor.X:F0},{u.Anchor.Y:F0}) {u.Order}/{u.Fire}"); GD.Print(sb2.ToString()); }
            GD.Print("[Auto] sample:" + Horde.DebugSample());
            GD.Print($"[Auto] meanX={Horde.MeanX():F0} visible={Horde.VisibleCount}");
            GD.Print($"[Auto] t={SimTime:F0}s zombies={Horde.Alive} moving={Horde.Moving} fighting={Horde.Fighting} soldiers={Soldiers.AliveCount} infected={Soldiers.InfectedAlive} rises={Horde.PendingRises} sources={Sound.ActiveCount} audibleCells={Sound.AudibleCells} visionMs={LastVisionMs:F1} stepMs={LastStepMs:F2} renderMs={LastRenderMs:F2} fps={Engine.GetFramesPerSecond():F0} result={Result}");
        }
        if (_autoMode == "trenchnet" && _tnet != null && SimTime >= _autoNextTrench)
        {
            _autoNextTrench += 15;
            foreach (var u in Units)
            {
                if (u.OccupyTrench == null) continue;
                var c = Vector2.Zero; int n = 0;
                foreach (var id in u.Ids) { c += new Vector2(Soldiers.X[id], Soldiers.Z[id]); n++; }
                c /= Mathf.Max(n, 1);
                var th = TrenchNet.ThreatDir(u.OccupyTrench, c);
                var line = u.OccupyTrench.NearestPointXZ(c, out float off);
                GD.Print($"[TNet] t={SimTime:F0} {u.UnitName} inTrench={u.InTrench} depth={u.OccupyTrench.Depth:F2} centroid-minus-line·threat={(c - line).Dot(th):F2} (negative = behind)");
            }
        }
        if ((_autoMode == "trench" || _autoMode == "form") && SimTime >= _autoNextTrench)
        {
            _autoNextTrench += 15;
            int i = 0;
            foreach (var u in Units)
            {
                if (u is not RifleSquad || i++ >= 3) continue;
                float mnx = 1e9f, mxx = -1e9f, mnz = 1e9f, mxz = -1e9f;
                foreach (var id in u.Ids) { mnx = Mathf.Min(mnx, Soldiers.X[id]); mxx = Mathf.Max(mxx, Soldiers.X[id]); mnz = Mathf.Min(mnz, Soldiers.Z[id]); mxz = Mathf.Max(mxz, Soldiers.Z[id]); }
                GD.Print($"[Trench] t={SimTime:F0} {u.UnitName} inTrench={u.InTrench} x[{mnx:F0},{mxx:F0}] z[{mnz:F0},{mxz:F0}] anchor=({u.Anchor.X:F0},{u.Anchor.Y:F0})");
            }
        }
        if (SimTime >= _autoLimit || Result != Outcome.Running)
        {
            GD.Print($"[Auto] done. result={Result} t={SimTime:F0}");
            GetTree().Quit();
        }
    }
}
