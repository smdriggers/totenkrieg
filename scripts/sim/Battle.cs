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

    // tracers / blast flashes (visual only)
    ImmediateMesh _fx;
    MeshInstance3D _fxMi;
    readonly List<(Vector3 a, Vector3 b, float ttl)> _tracers = new();
    readonly List<(Vector3 p, float r, float ttl)> _flashes = new();
    readonly List<(Vector3 a, Vector3 b, double t0, double t1)> _shells = new();

    /// <summary>A shell in flight from a to b between sim times t0 and t1: drawn as its ballistic arc with the shell moving along it.</summary>
    public void AddShell(Vector3 a, Vector3 b, double t0, double t1) { _shells.Add((a, b, t0, t1)); }
    const float Gravity = 9.8f;
    static Vector3 ArcPoint(Vector3 a, Vector3 b, float u, float flightS)
    {
        float apex = Gravity * flightS * flightS / 8f;            // a drag-free lob that lands after flightS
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
    }

    public override void _ExitTree() { Vision?.Dispose(); }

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
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true }
        };
        AddChild(_fxMi);

        foreach (var a in OS.GetCmdlineUserArgs())
        {
            if (a == "--autotest") _auto = true;
            if (a.StartsWith("--mode=")) _autoMode = a.Substring(7);
            if (a.StartsWith("--scale=")) TimeScale = float.Parse(a.Substring(8));
            if (a.StartsWith("--limit=")) _autoLimit = double.Parse(a.Substring(8));
            if (a.StartsWith("--shot=")) _shotPath = a.Substring(7);
            if (a.StartsWith("--shotframe=")) _shotFrame = int.Parse(a.Substring(12));
            if (a == "--shotquit") _shotQuit = true;
            if (a == "--visdump") foreach (var u in Units) GD.Print($"[Vis] {u.UnitName} " + Vision.DebugNear(u.Anchor.X, u.Anchor.Y, 150f));
            if (a == "--fogtest") _fogTest = true;
            if (a == "--nofog") Vision.SetEnabled(false);
        }
        GD.Print($"[Battle] ready: {Horde.Alive} zombies, {Soldiers.AliveCount} soldiers, {Units.Count} units, field cell {Sound.Settings?.FieldCellM}");
    }

    public void AddTracer(Vector3 a, Vector3 b) { if (_tracers.Count < 120) _tracers.Add((a, b, 0.12f)); }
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
        Sound.Tick(SimTime);
        Horde.Step(dt, SimTime);
        Soldiers.Step(dt, Horde);
        foreach (var u in Units) u.Step(dt, SimTime);
        _visT -= dt;
        if (_visT <= 0f) { _visT = 0.3f; var vsw = Stopwatch.StartNew(); Vision.Update(Units, Soldiers); LastVisionMs = vsw.Elapsed.TotalMilliseconds; }
    }

    public override void _Process(double delta)
    {
        float real = (float)Mathf.Min(delta, 0.1);
        var sw = Stopwatch.StartNew();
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
        var rs = Stopwatch.StartNew();
        var cam = GetViewport().GetCamera3D();
        Vector3 cp = cam != null ? cam.GlobalPosition : Vector3.Zero;
        Horde.Render(cp, Vision);
        foreach (var u in Units) u.Render(cp);
        DrawFx(real);
        LastRenderMs = rs.Elapsed.TotalMilliseconds;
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

    /// <summary>The nearest standing building that unit u fits in whole.</summary>
    Building NearestFitting(Unit u, Building not = null)
    {
        Building best = null; float bd = float.MaxValue;
        foreach (var n in GetTree().GetNodesInGroup("buildings"))
        {
            var b = (Building)n;
            if (b == not || !u.CanGarrison(b)) continue;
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
    bool _fogTest;
    string _shotPath; int _shotFrame = 90, _frame; bool _shotQuit;

    void CheckOutcome()
    {
        if (Soldiers.AliveCount == 0) Result = Outcome.Lost;
        else if (Horde.Alive == 0 && Horde.PendingRises == 0 && Soldiers.InfectedAlive == 0) Result = Outcome.Won;
    }

    void DrawFx(float real)
    {
        _fx.ClearSurfaces();
        if (_tracers.Count == 0 && _flashes.Count == 0 && _shells.Count == 0) return;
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
                var q = ArcPoint(sh.a, sh.b, uk, flight);
                var col = uk <= u ? new Color(1f, 0.85f, 0.4f, 1f) : new Color(0.7f, 0.45f, 0.2f, 1f);
                _fx.SurfaceSetColor(col); _fx.SurfaceAddVertex(prev);
                _fx.SurfaceSetColor(col); _fx.SurfaceAddVertex(q);
                prev = q;
            }
            var cur = ArcPoint(sh.a, sh.b, u, flight);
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
        for (int i = _tracers.Count - 1; i >= 0; i--)
        {
            var t = _tracers[i];
            _fx.SurfaceSetColor(new Color(1f, 0.9f, 0.4f, 1f)); _fx.SurfaceAddVertex(t.a);
            _fx.SurfaceSetColor(new Color(1f, 0.6f, 0.2f, 1f)); _fx.SurfaceAddVertex(t.b);
            float ttl = t.ttl - real;
            if (ttl <= 0f) _tracers.RemoveAt(i); else _tracers[i] = (t.a, t.b, ttl);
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

    // -------------------------------------------------------------- headless/windowed smoke test: --autotest
    void AutoTest(float real)
    {
        _autoRealT += real;
        if (_autoRealT > 1f && (_autoMode == "trenchfire" || _autoMode == "garrison"))
        {
            _tSquad ??= Units.Find(u => u is RifleSquad);
            _tMg ??= Units.Find(u => u is MgTeam);
            if (_autoMode == "trenchfire") AutoTrenchFire(); else AutoGarrison();
        }
        if (_autoPhase == 0 && _autoRealT > 1f && _autoMode != "trenchfire" && _autoMode != "garrison")
        {
            _autoPhase = 1;
            // aim the guns and an MG at the middle of the zombie mass, a few km away
            var c = Vector2.Zero; int n = 0;
            foreach (var sp in GetTree().GetNodesInGroup("zombie_spawners")) { var s = (ZombieSpawner)sp; c += new Vector2(s.GlobalPosition.X, s.GlobalPosition.Z); n++; }
            c /= Mathf.Max(n, 1);
            GD.Print($"[Auto] zombie centroid {c}");
            if (_autoMode == "nearguns")
            {
                foreach (var u in Units) if (u is ArtilleryGun) u.OrderFireAt(new Vector2(u.Anchor.X + 700f, u.Anchor.Y));
            }
            if (_autoMode == "guns")
            {
                foreach (var u in Units) if (u is ArtilleryGun) u.OrderFireAt(c);
            }
            // one MG fires toward the zombies to draw them in; squads hold position and fire at will
            if (_autoMode != "silent" && _autoMode != "nearguns")
                foreach (var u in Units) if (u is MgTeam) { u.OrderFireAt(u.Anchor + (c - u.Anchor).Normalized() * 200f); break; }
            if (_autoMode != "melee" && _autoMode != "trench" && _autoMode != "form" && _autoMode != "nearguns") foreach (var u in Units) if (u is RifleSquad) u.OrderFireAtWill();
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
