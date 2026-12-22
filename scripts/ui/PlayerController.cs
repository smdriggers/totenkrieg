using System.Collections.Generic;
using System.Linq;
using Godot;

/// <summary>Selection, unit orders and the HUD. Orders: select, move, fire at point / at will / cease fire, dig in, occupy trench, garrison building.
/// Position (open ground, trench, building) and fire order are independent: changing one leaves the other alone.</summary>
public partial class PlayerController : CanvasLayer
{
    RtsCamera _rig;
    Label _stats, _help, _banner, _sel;
    Control _overlay;
    Label _wireTip;
    bool _dragging, _fireArmed, _digArmed, _loopArmed, _hubArmed, _tieArmed, _advanceArmed, _withdrawArmed, _wireArmed, _moveArmed, _routeArmed;      // what the next left click on the map does (at most one)
    void Disarm() { _fireArmed = _digArmed = _loopArmed = _hubArmed = _tieArmed = _advanceArmed = _withdrawArmed = _wireArmed = _moveArmed = _routeArmed = false; _moving = null; _routeFrom = null; }
    SupplyHub _routeFrom;   // hub-to-hub route: the hub to load from, once clicked
    SupplyHub _moving;      // the hub picked up, once one has been clicked
    Button _fogBtn, _hubBtn, _moveBtn;
    bool _rDown; Vector2 _rStart, _rNow;
    Vector2 _dragStart, _dragNow;
    readonly List<Unit> _selected = new();
    string _toast = ""; float _toastT;
    public UnitCard Card { get; private set; }
    public IReadOnlyList<Unit> Selection => _selected;

    public override void _Ready()
    {
        _rig = GetNode<RtsCamera>("../CameraRig");
        _wireTip = new Label { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        _wireTip.AddThemeColorOverride("font_outline_color", Colors.Black);
        _wireTip.AddThemeConstantOverride("outline_size", 6);
        _overlay = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        _overlay.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _overlay.Draw += DrawOverlay;
        AddChild(_overlay);
        AddChild(_wireTip);

        _stats = MakeLabel(new Vector2(12, 8), 16);
        _sel = MakeLabel(new Vector2(12, 74), 15);
        _help = MakeLabel(Vector2.Zero, 14);
        _help.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
        _help.Position = new Vector2(12, -288);
        _help.Text =
            "LMB select (drag a box, Shift adds)   Ctrl+A all units   RMB move (RMB-drag = draw a line to form up along it, facing away from the camera side)  |  RMB on a trench = occupy it  |  RMB on a building = garrison it\n" +
            "Select one unit to see its card. Infantry: Split breaks off a detachment (choose the share with the slider), Rejoin sends a detachment back to its company\n" +
            "F then LMB = fire at point, drag = fire at area   H fire at will   X cease fire (fire orders don't move units out of a trench or building)   G dig in (joins nearby trench ends)\n" +
            "R then LMB (or drag a line) = fire and advance to there, V then LMB (or drag) = fire and withdraw to there (infantry: a walking skirmish line, each man stopping to shoot)\n" +
            "C then LMB-drag = pioneers lay barbed wire (costs supplies)\n" +
            "T then LMB-drag = dig a trench along that line (dug exactly on the line; ends within 25 m of another trench join it; hold Shift to not connect)\n" +
            "Supply: B then LMB = mark a forward hub (again on an empty hub removes it)   M then LMB on a hub, then on the ground = move it   L then LMB on a hub or the ground = selected trucks haul from the depot to it and back, selected teams carry from it to units nearby\n" +
            "J then LMB on a hub, then on another hub or the ground = selected trucks haul from the first to the second   Z = rest the selected units / stand them to again\n" +
            "K then LMB on a hub = reserve that hub for the selected units (more can be added later; again with units already on it takes them off; with none left it supplies everyone)\n" +
            "U = trucks unload where they stand (starts a hub)   any move order ends a truck's or team's supply work   parked trucks and teams without a hub fill up units beside them\n" +
            "WASD pan   Q/E rotate   wheel zoom   MMB drag orbit   screen edges scroll   Shift = faster\n" +
            "Space pause   1-5 sim speed (x1 x2 x4 x8 x16)   F4 sound rings   F2 occlusion areas   F3 / button: fog of war on/off   F1 hide this";
        _fogBtn = new Button { Text = "Fog of war: ON", FocusMode = Control.FocusModeEnum.None };
        _fogBtn.SetAnchorsPreset(Control.LayoutPreset.TopRight);
        _fogBtn.OffsetLeft = -210; _fogBtn.OffsetRight = -12; _fogBtn.OffsetTop = 10; _fogBtn.OffsetBottom = 46;
        _fogBtn.Pressed += ToggleFog;
        AddChild(_fogBtn);
        _hubBtn = new Button { Text = "Place supply hub [B]", FocusMode = Control.FocusModeEnum.None };
        _hubBtn.SetAnchorsPreset(Control.LayoutPreset.TopRight);
        _hubBtn.OffsetLeft = -210; _hubBtn.OffsetRight = -12; _hubBtn.OffsetTop = 52; _hubBtn.OffsetBottom = 88;
        _hubBtn.Pressed += ArmHub;
        _moveBtn = new Button { Text = "Move supply hub [M]", FocusMode = Control.FocusModeEnum.None };
        _moveBtn.SetAnchorsPreset(Control.LayoutPreset.TopRight);
        _moveBtn.OffsetLeft = -210; _moveBtn.OffsetRight = -12; _moveBtn.OffsetTop = 94; _moveBtn.OffsetBottom = 130;
        _moveBtn.Pressed += ArmMove;
        AddChild(_moveBtn);
        AddChild(_hubBtn);

        // order buttons: every action available for the selected units (mirrors the hotkeys)
        _bar = new HBoxContainer();
        _bar.AddThemeConstantOverride("separation", 6);
        _bar.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _bar.GrowHorizontal = Control.GrowDirection.Both; _bar.GrowVertical = Control.GrowDirection.Begin;
        _bar.OffsetTop = -52; _bar.OffsetBottom = -10;
        AddChild(_bar);
        _fireBtns.Add(AddOrderButton("Fire at point [F]", () => { if (AnyArmed) { Disarm(); _fireArmed = true; } }, false));
        _fireBtns.Add(AddOrderButton("Fire at will [H]", () => { foreach (var u in _selected) u.OrderFireAtWill(); }, false));
        _fireBtns.Add(AddOrderButton("Cease fire [X]", () => { foreach (var u in _selected) u.CeaseFire(); }, false));
        _infantryBtns.Add(AddOrderButton("Dig in [G]", () => { foreach (var u in _selected) if (u.OnFoot) u.OrderDigIn(); }, true));
        _infantryBtns.Add(AddOrderButton("Dig trench [T]", () => { if (_selected.Any(u => u.OnFoot)) { Disarm(); _digArmed = true; } }, true));
        _wireBtns.Add(AddOrderButton("Barbed wire [C]", ArmWire, true));
        _medBtns.Add(AddOrderButton("Hospital: deploy / pack up [U]", UnloadOrder, true));
        _boundBtns.Add(AddOrderButton("Fire and advance [R]", () => ArmBound(false), false));
        _boundBtns.Add(AddOrderButton("Fire and withdraw [V]", () => ArmBound(true), false));
        _fireBtns.Add(AddOrderButton("Tie to hub [K]", ArmTie, false));
        _carrierBtns.Add(AddOrderButton("Work for hub [L]", ArmLoop, false));
        _truckBtns.Add(AddOrderButton("Hub to hub [J]", ArmRoute, false));
        _fireBtns.Add(AddOrderButton("Rest / stand to [Z]", RestOrder, false));
        _truckBtns.Add(AddOrderButton("Unload here [U]", UnloadOrder, false));
        _bar.Visible = false;

        Card = new UnitCard { Name = "UnitCard" };
        AddChild(Card);
        Card.SetAnchorsPreset(Control.LayoutPreset.BottomRight);
        Card.GrowHorizontal = Control.GrowDirection.Begin; Card.GrowVertical = Control.GrowDirection.Begin;
        Card.OffsetLeft = Card.OffsetRight = -12; Card.OffsetTop = Card.OffsetBottom = -64;
        Card.SplitConfirmed += SplitOrder;
        Card.RejoinPressed += RejoinOrder;
        Battle.I.Merged += OnMerged;
        Battle.I.Dismissed += u => { if (_selected.Remove(u)) RefreshSel(); };
        Battle.I.Notice += Toast;

        _banner = MakeLabel(Vector2.Zero, 56);
        _banner.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        _banner.Position = new Vector2(-380, 120);
        _banner.Visible = false;
    }

    HBoxContainer _bar;
    readonly List<Button> _infantryBtns = new(), _fireBtns = new(), _carrierBtns = new(), _truckBtns = new(), _boundBtns = new(), _wireBtns = new(), _medBtns = new();
    void ArmWire() { if (_selected.Any(u => u.CanWire)) { Disarm(); _wireArmed = true; } }
    bool AnyArmed => _selected.Any(u => u.Armed);
    bool AnyCarrier => _selected.Any(u => u is SupplyCarrier && u.AliveSoldiers > 0);
    void ArmBound(bool withdraw) { if (_selected.Any(u => u.CanBound)) { Disarm(); if (withdraw) _withdrawArmed = true; else _advanceArmed = true; } }
    void ArmHub() { Disarm(); _hubArmed = true; }
    void ArmMove() { Disarm(); _moveArmed = true; }
    void ArmTie() { if (AnyArmed) { Disarm(); _tieArmed = true; } }
    void ArmLoop() { if (AnyCarrier) { Disarm(); _loopArmed = true; } }

    void ArmRoute() { if (_selected.Any(u => u is SupplyTruck && u.AliveSoldiers > 0)) { Disarm(); _routeArmed = true; } }

    /// <summary>Rest the selected fighting units; if they are all resting already, stand them to.</summary>
    void RestOrder()
    {
        var us = _selected.Where(u => u.CanRest && u.AliveSoldiers > 0).ToList();
        if (us.Count == 0) return;
        bool rest = us.Any(u => !u.Resting);
        foreach (var u in us) if (rest) u.OrderRest(); else u.Wake();
        Toast($"{string.Join(", ", us.Select(u => u.UnitName))}: {(rest ? "resting" : "standing to")}");
    }

    /// <summary>First click: the hub to load from. Second: where to take it (a hub, or open ground to start one).</summary>
    void RouteAtScreen(Vector2 p)
    {
        if (!GroundAt(p, out var g)) return;
        var at = new Vector2(g.X, g.Z);
        var h = HubAt(p, at);
        if (_routeFrom == null || !IsInstanceValid(_routeFrom))
        {
            _routeFrom = h;
            if (h == null) Toast("No hub there: click the hub to load from");
            return;
        }
        if (h == _routeFrom) { Toast("Click a different place to take the supplies to"); return; }
        var trucks = _selected.OfType<SupplyTruck>().Where(u => u.AliveSoldiers > 0).ToList();
        if (h == null)
        {
            var problem = SupplyHub.Problem(at);
            if (problem != null) { Toast(problem); return; }
            h = SupplyHub.Create(at);
        }
        foreach (var t in trucks) t.AssignRoute(_routeFrom, h);
        Toast($"{string.Join(", ", trucks.Select(u => u.UnitName))}: hauling from {_routeFrom.HubName} to {h.HubName}");
        Disarm();
    }

    Button AddOrderButton(string text, System.Action act, bool _)
    {
        var btn = new Button { Text = text, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 40) };
        btn.Pressed += act;
        _bar.AddChild(btn);
        return btn;
    }

    static string FogAtSelected(Battle b)
    {
        foreach (var u in b.Units) if (u.Selected) return "| " + b.Vision.DebugAt(u.Anchor.X, u.Anchor.Y);
        return "";
    }

    Label MakeLabel(Vector2 pos, int size)
    {
        var l = new Label { Position = pos, MouseFilter = Control.MouseFilterEnum.Ignore };
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_outline_color", Colors.Black);
        l.AddThemeConstantOverride("outline_size", 6);
        AddChild(l);
        return l;
    }

    // ------------------------------------------------------------------ HUD

    public override void _Process(double delta)
    {
        var b = Battle.I;
        if (b == null) return;
        int t = (int)b.SimTime;
        _stats.Text =
            (River.Generated ? $"Map seed {MapGen.CurrentSeed}   |   " : "") +
            $"{DayNight.Text}   T+{t / 60:00}:{t % 60:00}  x{b.TimeScale:0.#}{(b.Paused ? "  PAUSED" : "")}   |   {(!b.Vision.Enabled ? $"Zombies {b.Horde.Alive} (shuffling {b.Horde.Moving}, in melee {b.Horde.Fighting})  [fog off]" : $"Zombies in sight {b.Horde.VisibleCount}")}   |   Soldiers {b.Soldiers.AliveCount}/{b.Soldiers.Count - b.Soldiers.Withdrawn}  (infected {b.Soldiers.InfectedAlive}, turned/rising {b.Soldiers.TurnedTotal})\n" +
            $"Sound sources {b.Sound.ActiveCount}   |   sim {b.LastStepMs:0.0} ms/step  render-prep {b.LastRenderMs:0.0} ms   {Engine.GetFramesPerSecond():0} fps   |   build: close-sight fog (viewers {b.Vision.Viewers}, sweeps {b.Vision.Updates}, failed {b.Vision.Failures} {b.Vision.LastError}) " + FogAtSelected(b) +
            (_fireArmed ? "\nFIRE: click a point on the map (Esc cancels)" : "") + (_digArmed ? "\nDIG TRENCH: drag a line on the map (Esc cancels)" : "") +
            (_advanceArmed ? "\nFIRE AND ADVANCE: click where to advance to, or drag a line to form up along (Esc cancels)" : "") + (_withdrawArmed ? "\nFIRE AND WITHDRAW: click where to fall back to, or drag a line to form up along (Esc cancels)" : "") +
            (_wireArmed ? "\nBARBED WIRE: drag a line on the map (Esc cancels)" : "") +
            (_hubArmed ? "\nSUPPLY HUB: click where to mark one, or an empty hub to remove it (Esc cancels)" : "") +
            (_moveArmed ? _moving == null ? "\nMOVE HUB: click the hub to move (Esc cancels)" : $"\nMOVE HUB: click where {_moving.HubName} should go (Esc cancels)" : "") +
            (_routeArmed ? _routeFrom == null ? "\nHUB TO HUB: click the hub to load from (Esc cancels)" : $"\nHUB TO HUB: click a hub or open ground to take supplies from {_routeFrom.HubName} to (Esc cancels)" : "") +
            (_loopArmed ? "\nWORK FOR HUB: click a hub, or open ground to start one there (Esc cancels)" : "") +
            (_tieArmed ? "\nTIE TO HUB: click the hub to reserve for the selected units, or to take them off it (Esc cancels)" : "");
        if (_toastT > 0) { _toastT -= (float)delta; _stats.Text += "\n" + _toast; }
        _fogBtn.Text = b.Vision.Enabled ? "Fog of war: ON" : "Fog of war: OFF";
        _sel.Text = SelectionText();
        _sel.Position = new Vector2(12, 28 + _stats.GetMinimumSize().Y);      // below the status lines, however many there are
        // the card is for one unit of any kind
        var one = _selected.Count == 1 && _selected[0].AliveSoldiers > 0 ? _selected[0] : null;
        Card.Display(one, one == null ? "" : $"{(one.CanRest ? $"{WatchText(one)} ({one.Fatigue * 100f:0}% fatigue), " : "")}{PositionText(one)}, {TaskText(one)}");
        bool anyFire = AnyArmed, anyCarrier = AnyCarrier, anyTruck = _selected.Any(u => u is SupplyTruck && u.AliveSoldiers > 0);
        _bar.Visible = anyFire || anyCarrier || _selected.Any(u => u is Ambulance);
        foreach (var btn in _fireBtns) btn.Visible = anyFire;
        foreach (var btn in _carrierBtns) btn.Visible = anyCarrier;
        foreach (var btn in _truckBtns) btn.Visible = anyTruck;
        bool anyInf = _selected.Any(u => u.OnFoot);
        foreach (var btn in _infantryBtns) btn.Visible = anyInf;
        bool anyBound = _selected.Any(u => u.CanBound);
        foreach (var btn in _boundBtns) btn.Visible = anyBound;
        bool anyWire = _selected.Any(u => u.CanWire);
        foreach (var btn in _wireBtns) btn.Visible = anyWire;
        bool anyMed = _selected.Any(u => u is Ambulance);
        foreach (var btn in _medBtns) btn.Visible = anyMed;
        if (b.Result != Outcome.Running)
        {
            _banner.Visible = true;
            _banner.Text = b.Result == Outcome.Won ? "ALL ZOMBIES DEAD\nVICTORY" : "ALL SOLDIERS DEAD\nDEFEAT";
        }
        WireTip();
        _overlay.QueueRedraw();
    }

    string SelectionText()
    {
        if (_selected.Count == 0) return "";
        var lines = new List<string> { $"Selected: {_selected.Count} unit(s)" };
        foreach (var u in _selected.Take(14))
            lines.Add($"  {u.UnitName}  [{u.AliveSoldiers}/{u.SoldierCount}]  {(u.CanRest ? WatchText(u) + ", " : "")}{PositionText(u)}, {TaskText(u)}{(u is SupplyCarrier ? $" ({u.StoreText})" : "")}{(u.Armed ? $", {u.Kills:N0} kills" : "")}");
        if (_selected.Count > 14) lines.Add("  ...");
        return string.Join("\n", lines);
    }

    static string WatchText(Unit u) => (u.Asleep ? "asleep, " : u.Resting ? "going to rest, " : u.Waking ? "waking, " : "") + u.FatigueText;

    static string PositionText(Unit u) => u.Order switch
    {
        OrderKind.Idle when u is Ambulance { Deployed: true } a => $"forward hospital: {a.Patients} healing, {a.PartiesOut} stretcher part{(a.PartiesOut == 1 ? "y" : "ies")} out{(a.Waiting > 0 ? $", {a.Waiting} WAITING FOR SUPPLIES" : "")}",
        OrderKind.Idle => u.WireJob != null ? $"laying wire ({u.WireJob.Built:0} of {u.WireJob.LengthM:0} m)" : "in the open",
        OrderKind.Move => u.Rejoining ? "marching to rejoin" : "moving",
        OrderKind.Bound => u.Withdrawing ? "withdrawing in skirmish line" : "advancing in skirmish line",
        OrderKind.Occupy => u.Digging ? "digging in" : (u.InTrench ? "in trench" : "moving to trench"),
        OrderKind.Garrison => u.GarrisonBuilding == null ? "" :
            (u.InBuilding ? "garrisoning " : "moving into ") + $"{u.GarrisonBuilding.DisplayName} ({u.GarrisonBuilding.Reserved}/{u.GarrisonBuilding.EffectiveCapacity})",
        _ => ""
    };

    /// <summary>What the unit is doing besides where it is: its fire order, or a truck's supply work.</summary>
    static string TaskText(Unit u)
    {
        if (u is SupplyCarrier c) return c.WaitingForZombies ? c.WorkText() + ", waiting: zombies in the way" : c.WorkText();
        var hubs = string.Join(", ", SupplyHub.All().Where(h => h.IsTied(u)).Select(h => h.HubName));
        int down = Battle.I.Casualties.All.Count(m => Battle.I.Soldiers.Units[Battle.I.Soldiers.UnitIdx[m.Id]] == u);
        return FireText(u) + (down > 0 ? $", {down} down" : "") + (u.OutOfAmmo ? ", OUT OF SUPPLIES" : "") + RunnerText(u) + (hubs == "" ? "" : $", tied to {hubs}");
    }

    static string RunnerText(Unit u) => u.RunnersOut == 0 ? "" :
        $", {u.RunnersOut} runner{(u.RunnersOut == 1 ? "" : "s")} out{(u.RunnersLaden > 0 ? $" ({u.RunnersLaden} bringing supplies)" : "")}";

    static string FireText(Unit u) => u.Fire switch
    {
        FireOrder.HoldFire => "holding fire",
        FireOrder.AtWill => "fire at will",
        FireOrder.AtPoint => "firing at point",
        _ => ""
    };

    /// <summary>A circle on the ground, drawn over the view.</summary>
    void DrawCircleOnGround(Vector2 c, float r, Color col, float width)
    {
        Vector2 prev = default; bool had = false;
        for (int k = 0; k <= 64; k++)
        {
            var p = c + Vector2.FromAngle(k * Mathf.Tau / 64f) * r;
            bool ok = OnScreen(p, out var s);
            if (ok && had) _overlay.DrawLine(prev, s, col, width);
            prev = s; had = ok;
        }
    }

    /// <summary>Screen position of a point on the ground; false if it is behind the camera.</summary>
    bool OnScreen(Vector2 p, out Vector2 screen)
    {
        var w = new Vector3(p.X, Terrain.Instance.HeightAt(p.X, p.Y) + 1f, p.Y);
        if (Cam.IsPositionBehind(w)) { screen = default; return false; }
        screen = Cam.UnprojectPosition(w);
        return true;
    }

    /// <summary>While supply orders are being given: each hub's area, where the next click would put a hub, and the selected carriers' routes.</summary>
    void DrawSupply()
    {
        // which units each reserved hub is for: while tying, or when a tied unit is selected
        var tie = new Color(0.5f, 0.85f, 1f, 0.8f);
        foreach (var h in SupplyHub.All())
            foreach (var u in h.Tied)
                if ((_tieArmed || _selected.Contains(u) || _selected.Any(s => s is SupplyCarrier c && c.Hub == h)) && OnScreen(h.Pos, out var ha) && OnScreen(u.Anchor, out var ua))
                    _overlay.DrawLine(ha, ua, tie, 1.5f);
        bool arming = _hubArmed || _routeArmed || _loopArmed || _tieArmed || _moveArmed;
        if (!arming && !AnyCarrier) return;
        var amber = new Color(1f, 0.8f, 0.3f, 0.75f);
        float area = SupplyHub.Settings.ServiceRadiusM;
        foreach (var h in SupplyHub.All())
            if (arming || _selected.Any(u => u is SupplyCarrier c && c.Hub == h)) DrawCircleOnGround(h.Pos, area, amber, 2f);
        if (arming && !_tieArmed && (!_routeArmed || _routeFrom != null) && (!_moveArmed || _moving != null) && GroundAt(_overlay.GetLocalMousePosition(), out var g))
        {
            var at = new Vector2(g.X, g.Z);
            if (SupplyHub.Near(at, SupplyHub.Settings.MergeM) == null)
            {
                var col = (_moveArmed ? _moving.MoveProblem(at) : SupplyHub.Problem(at)) == null ? new Color(0.5f, 1f, 0.5f, 0.75f) : new Color(1f, 0.35f, 0.25f, 0.75f);
                DrawCircleOnGround(at, area, col, 1.5f); DrawCircleOnGround(at, 8f, col, 2.5f);
            }
        }
        foreach (var u in _selected)
        {
            if (u is not SupplyCarrier c || !c.Working || c.AliveSoldiers == 0) continue;
            var other = c is SupplyTeam t ? (t.Delivering?.Anchor ?? c.Anchor) : (c as SupplyTruck)?.Source?.Pos ?? SupplyDepot.Nearest(c.Hub.Pos)?.Pos ?? c.Anchor;
            if (OnScreen(c.Hub.Pos, out var a) && OnScreen(other, out var b)) _overlay.DrawDashedLine(a, b, amber, 2f, 10f);
        }
    }

    /// <summary>Selected units moving by halves: a line to where they are going.</summary>
    void DrawBounds()
    {
        foreach (var u in _selected)
            if (u.Bounding && u.AliveSoldiers > 0 && OnScreen(u.Anchor, out var a) && OnScreen(u.OrderPos, out var b))
            {
                var col = u.Withdrawing ? new Color(1f, 0.75f, 0.35f, 0.85f) : new Color(0.4f, 1f, 0.5f, 0.85f);
                _overlay.DrawDashedLine(a, b, col, 2f, 10f);
                DrawCircleOnGround(u.OrderPos, 5f, col, 2f);
            }
    }

    /// <summary>While dragging out a skirmish line: each unit's share, front and back, and which way it will face.</summary>
    void DrawBoundDrag()
    {
        if (!_dragging || !(_advanceArmed || _withdrawArmed) || (_dragNow - _dragStart).Length() < 14f) return;
        if (!GroundAt(_dragStart, out var pa) || !GroundAt(_dragNow, out var pb)) return;
        Vector2 Scr(Vector2 w) => Cam.UnprojectPosition(new Vector3(w.X, Terrain.Instance.HeightAt(w.X, w.Y) + 1f, w.Y));
        var col = _withdrawArmed ? new Color(1f, 0.75f, 0.35f, 0.95f) : new Color(0.4f, 1f, 0.5f, 0.95f);
        foreach (var (u, c, h, w) in PlanBound(new Vector2(pa.X, pa.Z), new Vector2(pb.X, pb.Z), _withdrawArmed))
        {
            var fwd = new Vector2(Mathf.Sin(h), Mathf.Cos(h)); var side = new Vector2(fwd.Y, -fwd.X);
            var (wide, deep) = u.SkirmishSize(w);
            var half = side * (wide * 0.5f); var back = fwd * (deep * 0.5f);
            var corners = new[] { Scr(c - half + back), Scr(c + half + back), Scr(c + half - back), Scr(c - half - back) };
            _overlay.DrawLine(corners[0], corners[1], col, 5f);
            for (int i = 1; i < 4; i++) _overlay.DrawLine(corners[i], corners[(i + 1) % 4], col, 1.5f);
            _overlay.DrawLine(Scr(c), Scr(c + fwd * (deep * 0.5f + 12f)), col, 2f);
        }
    }

    /// <summary>The selected infantry's shares of a skirmish line dragged from a to b. They face square to the line, toward the way
    /// they are going (withdrawing: back toward where they came from), whichever end it was dragged from.</summary>
    List<(Unit u, Vector2 centre, float heading, float width)> PlanBound(Vector2 a, Vector2 b, bool withdraw)
    {
        var plan = PlanFormation(a, b, _selected.Where(u => u.CanBound).ToList());
        if (plan.Count == 0) return plan;
        var from = Vector2.Zero;
        foreach (var p in plan) from += p.u.Anchor;
        var way = (a + b) * 0.5f - from / plan.Count;
        if (withdraw) way = -way;
        float h = plan[0].heading;
        if (way.Dot(new Vector2(Mathf.Sin(h), Mathf.Cos(h))) < 0f) h = Mathf.Wrap(h + Mathf.Pi, -Mathf.Pi, Mathf.Pi);
        return plan.Select(p => (p.u, p.centre, h, p.width)).ToList();
    }

    /// <summary>Fire and advance / withdraw to form up along a dragged line.</summary>
    void BoundFormation(Vector2 sa, Vector2 sb, bool withdraw)
    {
        if (!GroundAt(sa, out var ha) || !GroundAt(sb, out var hb)) return;
        var plan = PlanBound(new Vector2(ha.X, ha.Z), new Vector2(hb.X, hb.Z), withdraw);
        foreach (var (u, c, h, w) in plan) u.OrderBound(c, withdraw, w, h);
        if (plan.Count > 0) BoundToast(plan.Select(p => p.u).ToList(), withdraw);
    }

    void BoundToast(List<Unit> us, bool withdraw)
    {
        int rest = _selected.Count(u => u.AliveSoldiers > 0) - us.Count;
        Toast((withdraw ? "Fire and withdraw: " : "Fire and advance: ") + string.Join(", ", us.Select(u => u.UnitName)) +
              (rest > 0 ? $"  |  {rest} other unit(s) stay where they are (infantry only)" : ""));
    }

    /// <summary>By the cursor while wire is being laid out: what the line would cost.</summary>
    void WireTip()
    {
        _wireTip.Visible = _wireArmed;
        if (!_wireArmed) return;
        var us = _selected.Where(u => u.CanWire && u.AliveSoldiers > 0).ToList();
        float have = us.Sum(u => u.Ammo / u.Stats.RoundsPerSupply);
        string text = $"drag a line: {Wire.SuppliesPerM:0.#} supplies a metre  (carried: {have:0})";
        if (_dragging && GroundAt(_dragStart, out var a) && GroundAt(_dragNow, out var b))
        {
            float m = new Vector2(b.X - a.X, b.Z - a.Z).Length(), cost = m * Wire.SuppliesPerM;
            text = $"{m:0} m of wire: {cost:0} supplies  (carried: {have:0})" + (cost > have ? "\nnot enough: the rest waits for more" : "");
        }
        _wireTip.Text = text;
        _wireTip.Position = _wireTip.GetViewport().GetMousePosition() + new Vector2(18f, 12f);
        if (_dragging) _wireTip.Position = _dragNow + new Vector2(18f, 12f);
    }

    /// <summary>Barbed wire along the dragged line: the selected pioneers take a stretch each.</summary>
    void WireOrder(Vector2 sa, Vector2 sb)
    {
        var us = _selected.Where(u => u.CanWire && u.AliveSoldiers > 0).ToList();
        if (us.Count == 0 || !GroundAt(sa, out var ha) || !GroundAt(sb, out var hb)) return;
        var a = new Vector2(ha.X, ha.Z); var b = new Vector2(hb.X, hb.Z);
        float len = (b - a).Length();
        if (len < 5f) { Toast("Barbed wire: drag a line on the map"); return; }
        us = us.OrderBy(u => (u.Anchor - a).Dot(b - a)).ToList();
        for (int i = 0; i < us.Count; i++)
            us[i].OrderWire(Wire.Lay(Battle.I, a.Lerp(b, i / (float)us.Count), a.Lerp(b, (i + 1f) / us.Count)));
        float have = us.Sum(u => u.Ammo / u.Stats.RoundsPerSupply);
        Toast($"Laying {len:0} m of wire: {len * Wire.SuppliesPerM:0} supplies" + (have < len * Wire.SuppliesPerM ? $" (they carry {have:0}; the rest waits for more)" : ""));
    }

    void DrawOverlay()
    {
        DrawSupply();
        DrawBounds();
        DrawBoundDrag();
        if (_rDown && (_rNow - _rStart).Length() > 14f && GroundAt(_rStart, out var pa) && GroundAt(_rNow, out var pb))
        {
            var A = new Vector2(pa.X, pa.Z); var B = new Vector2(pb.X, pb.Z);
            Vector2 Scr(Vector2 w) { var v = new Vector3(w.X, Terrain.Instance.HeightAt(w.X, w.Y) + 1f, w.Y); return Cam.UnprojectPosition(v); }
            _overlay.DrawLine(_rStart, _rNow, new Color(0.4f, 0.9f, 1f, 0.5f), 1.5f);
            var dn = (B - A).Normalized(); var fwd = new Vector2(dn.Y, -dn.X);
            foreach (var (u, c, h, w) in PlanFormation(A, B))
            {
                var s0 = Scr(c - dn * (w * 0.5f)); var s1 = Scr(c + dn * (w * 0.5f)); var tip = Scr(c + fwd * 12f);
                _overlay.DrawLine(s0, s1, new Color(0.4f, 1f, 0.5f, 0.95f), 5f);
                _overlay.DrawLine(Scr(c), tip, new Color(0.4f, 1f, 0.5f, 0.8f), 2f);
            }
        }
        if (_dragging && _fireArmed && (_dragNow - _dragStart).Length() > 8f && GroundAt(_dragStart, out var fc) && GroundAt(_dragNow, out var fe))
        {
            float rad = new Vector2(fe.X - fc.X, fe.Z - fc.Z).Length();
            Vector2 prev = default;
            for (int k = 0; k <= 48; k++)
            {
                float a = k * Mathf.Tau / 48f;
                float wx = fc.X + Mathf.Cos(a) * rad, wz = fc.Z + Mathf.Sin(a) * rad;
                var sp = Cam.UnprojectPosition(new Vector3(wx, Terrain.Instance.HeightAt(wx, wz) + 1f, wz));
                if (k > 0) _overlay.DrawLine(prev, sp, new Color(1f, 0.35f, 0.25f, 0.95f), 2.5f);
                prev = sp;
            }
        }
        if (_dragging && _wireArmed) _overlay.DrawLine(_dragStart, _dragNow, new Color(0.75f, 0.55f, 0.4f, 0.95f), 4f);
        if (_dragging && _digArmed) _overlay.DrawLine(_dragStart, _dragNow, new Color(1f, 0.7f, 0.2f, 0.95f), 4f);
        else if (_dragging && !_wireArmed && !_hubArmed && !_routeArmed && !_moveArmed && !_loopArmed && !_tieArmed && !_advanceArmed && !_withdrawArmed && (_dragNow - _dragStart).Length() > 6f)
        {
            var r = new Rect2(_dragStart, _dragNow - _dragStart).Abs();
            _overlay.DrawRect(r, new Color(0.3f, 1f, 0.3f, 0.12f));
            _overlay.DrawRect(r, new Color(0.3f, 1f, 0.3f, 0.9f), false, 1.5f);
        }
    }

    void ToggleFog()
    {
        var v = Battle.I.Vision;
        v.SetEnabled(!v.Enabled);
        _fogBtn.Text = v.Enabled ? "Fog of war: ON" : "Fog of war: OFF";
    }

    void Toast(string s) { _toast = s; _toastT = 3f; }

    // ------------------------------------------------------------------ input

    public override void _Input(InputEvent e)
    {
        var b = Battle.I;
        if (b == null) return;
        if (e is InputEventKey k && k.Pressed && !k.Echo)
        {
            switch (k.Keycode)
            {
                case Key.F1: _help.Visible = !_help.Visible; break;
                case Key.F2: OcclusionArea.ShowAtRuntime = !OcclusionArea.ShowAtRuntime; break;
                case Key.F3: ToggleFog(); break;
                case Key.F4: b.Sound.ShowRings = !b.Sound.ShowRings; break;
                case Key.Space: b.Paused = !b.Paused; break;
                case Key.Key1: b.TimeScale = 1; break;
                case Key.Key2: b.TimeScale = 2; break;
                case Key.Key3: b.TimeScale = 4; break;
                case Key.Key4: b.TimeScale = 8; break;
                case Key.Key5: b.TimeScale = 16; break;
                case Key.Escape: Disarm(); Card.CloseSplit(); break;
                case Key.T: if (_selected.Count > 0) { Disarm(); _digArmed = true; } break;
                case Key.F: if (AnyArmed) { Disarm(); _fireArmed = true; } break;
                case Key.C: ArmWire(); break;
                case Key.R: ArmBound(false); break;
                case Key.V: ArmBound(true); break;
                case Key.B: ArmHub(); break;
                case Key.L: ArmLoop(); break;
                case Key.J: ArmRoute(); break;
                case Key.Z: RestOrder(); break;
                case Key.M: ArmMove(); break;
                case Key.K: ArmTie(); break;
                case Key.U: UnloadOrder(); break;
                case Key.H: foreach (var u in _selected) u.OrderFireAtWill(); break;
                case Key.X: foreach (var u in _selected) u.CeaseFire(); break;
                case Key.G: foreach (var u in _selected) if (u.OnFoot) u.OrderDigIn(); break;
                case Key.A:
                    if (k.CtrlPressed) { _selected.Clear(); _selected.AddRange(LeaveWorkers(b.Units.Where(u => u.AliveSoldiers > 0 && u is not Ambulance { Deployed: true }).ToList())); RefreshSel(); }
                    break;
            }
        }
        else if (e is InputEventMouseButton mb)
        {
            if (mb.Pressed && Card.Visible && Card.GetGlobalRect().HasPoint(mb.Position)) return;     // a press on the card is not an order
            if (mb.ButtonIndex == MouseButton.Left && mb.Pressed && (_fogBtn.GetGlobalRect().HasPoint(mb.Position) || _hubBtn.GetGlobalRect().HasPoint(mb.Position) || _moveBtn.GetGlobalRect().HasPoint(mb.Position) || (_bar.Visible && _bar.GetGlobalRect().HasPoint(mb.Position)))) return;
            if (mb.ButtonIndex == MouseButton.Left)
            {
                if (mb.Pressed) { _dragging = true; _dragStart = _dragNow = mb.Position; }
                else if (_dragging)
                {
                    _dragging = false;
                    if (_hubArmed) { Disarm(); HubAtScreen(mb.Position); }
                    else if (_moveArmed) MoveHubAtScreen(mb.Position);
                    else if (_routeArmed) RouteAtScreen(mb.Position);
                    else if (_loopArmed) { Disarm(); LoopAtScreen(mb.Position); }
                    else if (_tieArmed) { Disarm(); TieAtScreen(mb.Position); }
                    else if (_advanceArmed || _withdrawArmed)
                    {
                        bool back = _withdrawArmed; Disarm();
                        if ((mb.Position - _dragStart).Length() < 14f) BoundAtScreen(mb.Position, back);
                        else BoundFormation(_dragStart, mb.Position, back);
                    }
                    else if (_wireArmed) { Disarm(); WireOrder(_dragStart, mb.Position); }
                    else if (_digArmed) { DigTrenchOrder(_dragStart, mb.Position, mb.ShiftPressed); _digArmed = false; }
                    else if (_fireArmed) { FireAtScreen(_dragStart, mb.Position); _fireArmed = false; }
                    else if ((mb.Position - _dragStart).Length() < 6f) ClickSelect(mb.Position, mb.ShiftPressed);
                    else BoxSelect(new Rect2(_dragStart, mb.Position - _dragStart).Abs(), mb.ShiftPressed);
                }
            }
            else if (mb.ButtonIndex == MouseButton.Right)
            {
                if (mb.Pressed)
                {
                    if (_fireArmed || _digArmed || _moveArmed || _hubArmed || _loopArmed || _tieArmed || _advanceArmed || _withdrawArmed || _wireArmed || _routeArmed) { Disarm(); return; }
                    _rDown = true; _rStart = _rNow = mb.Position;
                }
                else if (_rDown)
                {
                    _rDown = false;
                    if ((mb.Position - _rStart).Length() < 14f) MoveOrder(mb.Position);
                    else FormationOrder(_rStart, mb.Position);
                }
            }
        }
        else if (e is InputEventMouseMotion mm)
        {
            if (_dragging) _dragNow = mm.Position;
            if (_rDown) _rNow = mm.Position;
        }
    }

    Camera3D Cam => _rig.Cam;

    bool GroundAt(Vector2 screen, out Vector3 hit)
    {
        hit = default;
        var o = Cam.ProjectRayOrigin(screen); var d = Cam.ProjectRayNormal(screen);
        return Terrain.Instance.Raycast(o, d, out hit);
    }

    void RefreshSel()
    {
        foreach (var u in Battle.I.Units) u.Selected = _selected.Contains(u);
    }

    /// <summary>Select u alone (tests).</summary>
    public void Choose(Unit u) { _selected.Clear(); _selected.Add(u); RefreshSel(); }
    /// <summary>Add u to the selection (tests).</summary>
    public void ChooseAlso(Unit u) { _selected.Add(u); RefreshSel(); }

    /// <summary>Split card confirmed: break n soldiers off u and select the new detachment.</summary>
    void SplitOrder(Unit u, int n)
    {
        var d = u.Split(n);
        if (d == null) { Toast($"{u.UnitName} can't be split that way"); return; }
        _selected.Clear(); _selected.Add(d);
        RefreshSel();
        Toast($"{d.UnitName}: {d.AliveSoldiers} soldiers detached, {u.AliveSoldiers} stay with {u.UnitName}");
    }

    void RejoinOrder(Unit u)
    {
        var to = u.RejoinTarget();
        var problem = u.OrderRejoin();
        if (problem != null) Toast(problem);
        else if (u.Rejoining) Toast($"{u.UnitName}: marching to rejoin {to.UnitName}");
    }

    /// <summary>gone fell in with into: if gone was selected, into takes its place in the selection.</summary>
    void OnMerged(Unit gone, Unit into)
    {
        if (_selected.Remove(gone) && !_selected.Contains(into)) _selected.Add(into);
        RefreshSel();
        Toast($"{gone.UnitName} rejoined {into.UnitName}: {into.AliveSoldiers} soldiers");
    }

    void ClickSelect(Vector2 p, bool add)
    {
        Unit best = null; float bd = 45f;
        foreach (var u in Battle.I.Units)
        {
            if (u.AliveSoldiers == 0) continue;
            var w = new Vector3(u.Anchor.X, Terrain.Instance.HeightAt(u.Anchor.X, u.Anchor.Y) + 1f, u.Anchor.Y);
            if (Cam.IsPositionBehind(w)) continue;
            float d = (Cam.UnprojectPosition(w) - p).Length();
            if (d < bd) { bd = d; best = u; }
        }
        if (!add) _selected.Clear();
        if (best != null) { if (!_selected.Contains(best)) _selected.Add(best); else if (add) _selected.Remove(best); }
        RefreshSel();
    }

    /// <summary>Selecting many at once leaves out trucks and teams that are working for a hub, unless there is nothing else: a move order to
    /// the troops would otherwise end their supply work. Click one to pick it out.</summary>
    static List<Unit> LeaveWorkers(List<Unit> us)
    {
        var rest = us.Where(u => u is not SupplyCarrier { Working: true }).ToList();
        return rest.Count > 0 ? rest : us;
    }

    // ------------------------------------------------------------------ supply orders

    /// <summary>The hub at the clicked place (on the pile, or within merging distance of it on the ground), or null.</summary>
    SupplyHub HubAt(Vector2 screen, Vector2 ground)
    {
        SupplyHub best = null; float bd = 30f;
        foreach (var h in SupplyHub.All())
            if (OnScreen(h.Pos, out var s) && (s - screen).Length() < bd) { bd = (s - screen).Length(); best = h; }
        return best ?? SupplyHub.Near(ground, SupplyHub.Settings.MergeM);
    }

    /// <summary>Mark a new hub at the clicked place, or take an empty one off the map.</summary>
    void HubAtScreen(Vector2 p)
    {
        if (!GroundAt(p, out var g)) return;
        var at = new Vector2(g.X, g.Z);
        var h = HubAt(p, at);
        if (h != null)
        {
            if (h.Stock >= SupplyHub.Least) { Toast($"{h.HubName} still has {h.Stock:N0} supply on it"); return; }
            Toast($"{h.HubName} removed"); h.Remove(); return;
        }
        var problem = SupplyHub.Problem(at);
        Toast(problem ?? $"{SupplyHub.Create(at).HubName} marked: its teams are ready; select trucks, press L and click it");
    }

    /// <summary>First click picks a hub up, the second puts it down.</summary>
    void MoveHubAtScreen(Vector2 p)
    {
        if (!GroundAt(p, out var g)) return;
        var at = new Vector2(g.X, g.Z);
        if (_moving == null || !IsInstanceValid(_moving))
        {
            _moving = HubAt(p, at);
            if (_moving == null) Toast("No hub there: click a hub to move it");
            return;
        }
        var problem = _moving.MoveProblem(at);
        if (problem != null) { Toast(problem); return; }        // still in hand: click somewhere else
        _moving.MoveTo(at);
        Toast($"{_moving.HubName} moved");
        Disarm();
    }

    /// <summary>Put the selected trucks and teams to work for the clicked hub; on open ground a new one is started.</summary>
    void LoopAtScreen(Vector2 p)
    {
        var us = _selected.OfType<SupplyCarrier>().Where(u => u.AliveSoldiers > 0).ToList();
        if (us.Count == 0 || !GroundAt(p, out var g)) return;
        var at = new Vector2(g.X, g.Z);
        var h = HubAt(p, at);
        if (h == null)
        {
            var problem = SupplyHub.Problem(at);
            if (problem != null) { Toast(problem); return; }
            h = SupplyHub.Create(at);
        }
        foreach (var u in us) u.Assign(h);
        Toast($"{h.HubName}: {string.Join(", ", us.Select(u => u.UnitName))} at work");
    }

    /// <summary>Reserve the clicked hub for the selected units, added to any it already has. If they are all on it, take them off.</summary>
    void TieAtScreen(Vector2 p)
    {
        var us = _selected.Where(u => u.Armed && u.AliveSoldiers > 0).ToList();
        if (us.Count == 0 || !GroundAt(p, out var g)) return;
        var h = HubAt(p, new Vector2(g.X, g.Z));
        if (h == null) { Toast("No hub there: press K again and click a hub"); return; }
        bool off = us.All(h.IsTied);
        foreach (var u in us) if (off) h.Untie(u); else h.Tie(u);
        Toast(h.Restricted ? $"{h.HubName} supplies {h.TiedText()}" : $"{h.HubName} supplies every unit in its area again");
    }

    void UnloadOrder()
    {
        var vans = _selected.OfType<Ambulance>().Where(u => u.AliveSoldiers > 0).ToList();
        if (vans.Count > 0)
        {
            bool up = vans.Any(v => !v.Deployed);
            foreach (var v in vans) if (up) v.Deploy(); else v.PackUp();
            Toast($"{string.Join(", ", vans.Select(v => v.UnitName))}: {(up ? "forward hospital deployed" : "packed up")}");
        }
        var trucks = _selected.OfType<SupplyTruck>().Where(u => u.AliveSoldiers > 0).ToList();
        if (trucks.Count == 0) return;
        string problem = null;
        foreach (var t in trucks) problem = t.OrderUnloadHere() ?? problem;
        Toast(problem ?? $"{string.Join(", ", trucks.Select(u => u.UnitName))}: unloading");
    }

    void BoxSelect(Rect2 r, bool add)
    {
        if (!add) _selected.Clear();
        var hit = new List<Unit>();
        foreach (var u in Battle.I.Units)
        {
            if (u.AliveSoldiers == 0) continue;
            var w = new Vector3(u.Anchor.X, Terrain.Instance.HeightAt(u.Anchor.X, u.Anchor.Y) + 1f, u.Anchor.Y);
            if (Cam.IsPositionBehind(w)) continue;
            if (r.HasPoint(Cam.UnprojectPosition(w)) && !_selected.Contains(u)) hit.Add(u);
        }
        _selected.AddRange(LeaveWorkers(hit));
        RefreshSel();
    }

    /// <summary>Click = fire at a point; drag = fire at the area inside the circle from the press point out to the release point.</summary>
    void FireAtScreen(Vector2 p, Vector2 end)
    {
        if (!GroundAt(p, out var hit)) return;
        var pt = new Vector2(hit.X, hit.Z);
        float radius = 0f;
        if ((end - p).Length() > 8f && GroundAt(end, out var eh)) radius = (new Vector2(eh.X, eh.Z) - pt).Length();
        int ok = 0, far = 0;
        foreach (var u in _selected)
        {
            if (!u.Armed) continue;
            float range = u.Stats.RangeM;
            if (u is ArtilleryGun) range = u.Stats.MaxRangeM;
            if ((pt - u.Anchor).Length() > range) { far++; continue; }
            u.OrderFireAt(pt, radius); ok++;
        }
        if (far > 0) Toast($"{far} unit(s) out of range for that point");
    }

    /// <summary>Spread the selected units along the dragged line A->B; they face away from the camera side of the line.</summary>
    List<(Unit u, Vector2 centre, float heading, float width)> PlanFormation(Vector2 a, Vector2 b, List<Unit> units = null)
    {
        var res = new List<(Unit, Vector2, float, float)>();
        var us = (units ?? _selected).Where(u => u.AliveSoldiers > 0).ToList();
        var d = b - a; float len = d.Length();
        if (us.Count == 0 || len < 4f) return res;
        var dn = d / len;
        us = us.OrderBy(u => (u.Anchor - a).Dot(dn)).ToList();
        var wts = us.Select(u => (float)Mathf.Max(u.AliveSoldiers, 10)).ToList();
        float tot = wts.Sum(), cum = 0f;
        var fwd = new Vector2(dn.Y, -dn.X);
        float heading = Mathf.Atan2(fwd.X, fwd.Y);
        for (int i = 0; i < us.Count; i++)
        {
            float w = Mathf.Max(5f, len * wts[i] / tot);
            res.Add((us[i], a + dn * (cum + w * 0.5f), heading, w));
            cum += w;
        }
        return res;
    }

    void FormationOrder(Vector2 sa, Vector2 sb)
    {
        if (_selected.Count == 0 || !GroundAt(sa, out var ha) || !GroundAt(sb, out var hb)) return;
        var plan = PlanFormation(new Vector2(ha.X, ha.Z), new Vector2(hb.X, hb.Z));
        foreach (var (u, c, h, w) in plan) u.OrderMoveFormation(c, h, w);
    }

    /// <summary>Dig a new trench along the dragged line with the selected infantry, each on its own stretch. Dug exactly where dragged, then joins trench ends within 25 m unless Shift is held.</summary>
    const float DigConnectM = 25f;   // T tool: the trench is dug exactly where dragged; ends within this of another trench's end join up

    void DigTrenchOrder(Vector2 sa, Vector2 sb, bool noConnect)
    {
        var us = _selected.Where(u => u.OnFoot && u.AliveSoldiers > 0).ToList();
        if (us.Count == 0 || (sb - sa).Length() < 10f) { Toast("Dig trench: drag a line on the map"); return; }
        if (!GroundAt(sa, out var ha) || !GroundAt(sb, out var hb)) return;
        var A = new Vector2(ha.X, ha.Z); var B = new Vector2(hb.X, hb.Z);
        if ((B - A).Length() < 6f) return;
        var pts = new List<Vector2>(); int seg = Mathf.Max(2, Mathf.CeilToInt((B - A).Length() / 20f));
        for (int i = 0; i <= seg; i++) pts.Add(A.Lerp(B, i / (float)seg));
        var t = TrenchNet.Create("Dug_" + (int)(Battle.I.SimTime * 10) + "_" + A.X.ToString("F0"), pts, us[0].Stats.MaxDigProtection);
        if (!noConnect) t = TrenchNet.Connect(t, DigConnectM);
        // each unit digs the stretch around its share of the line, nearest-first so they don't cross
        var dn = (B - A).Normalized(); float len = (B - A).Length();
        us = us.OrderBy(u => (u.Anchor - A).Dot(dn)).ToList();
        float tot = us.Sum(u => (float)Mathf.Max(u.AliveSoldiers, 10)), cum = 0f;
        foreach (var u in us)
        {
            float w = Mathf.Max(u.AliveSoldiers, 10) / tot;
            var centre = A + dn * (len * (cum + w * 0.5f)); cum += w;
            u.OrderDigOn(t, t.NearestDistanceAlong(centre));
        }
        Toast($"Digging a {t.LengthM:0} m trench" + (noConnect ? " (not connected)" : ""));
    }

    /// <summary>The standing building under the cursor (nearer than the ground behind it), or null.</summary>
    Building BuildingAt(Vector2 screen)
    {
        var o = Cam.ProjectRayOrigin(screen); var d = Cam.ProjectRayNormal(screen);
        float groundT = Terrain.Instance.Raycast(o, d, out var gh) ? (gh - o).Length() : float.MaxValue;
        Building best = null; float bt = groundT;
        foreach (var n in GetTree().GetNodesInGroup("buildings"))
        {
            var b = (Building)n;
            if (b.Destroyed) continue;
            if (b.RayHit(o, d, out float t) && t < bt) { bt = t; best = b; }
        }
        return best;
    }

    /// <summary>Send the selected infantry into building b, nearest first, as many units as fit. A unit only goes in whole.</summary>
    void GarrisonOrder(Building b)
    {
        var bp = new Vector2(b.GlobalPosition.X, b.GlobalPosition.Z);
        var us = _selected.Where(u => u.OnFoot && u.AliveSoldiers > 0).OrderBy(u => (u.Anchor - bp).LengthSquared()).ToList();
        if (us.Count == 0) { Toast("Only infantry and MG teams can garrison a building"); return; }
        var sent = new List<string>(); var full = new List<string>();
        foreach (var u in us)
        {
            if (u.OrderGarrison(b)) sent.Add(u.UnitName);
            else full.Add($"{u.UnitName} ({u.AliveSoldiers})");
        }
        string msg = $"{b.DisplayName}: {b.Reserved}/{b.EffectiveCapacity} places taken";
        if (sent.Count > 0) msg += "  |  going in: " + string.Join(", ", sent);
        if (full.Count > 0) msg += "  |  won't fit: " + string.Join(", ", full);
        Toast(msg);
    }

    void MoveOrder(Vector2 p)
    {
        if (_selected.Count == 0 || !GroundAt(p, out var hit)) return;
        // building under the cursor? -> garrison it
        var bld = BuildingAt(p);
        if (bld != null) { GarrisonOrder(bld); return; }
        var pt = new Vector2(hit.X, hit.Z);
        // trench under the cursor? -> occupy
        Trench tr = null; float bd = 14f;
        foreach (var n in GetTree().GetNodesInGroup("trenches"))
        {
            var t = (Trench)n;
            t.NearestPointXZ(pt, out float d);
            if (d < bd) { bd = d; tr = t; }
        }
        if (tr != null)
        {
            // units take adjacent stretches of the trench, centred on the clicked point and spreading both ways from it
            float dClick = tr.NearestDistanceAlong(pt);
            float spacing = 1f / tr.SoldiersPerMetre;
            var us = _selected.Where(u => u.OnFoot && u.AliveSoldiers > 0)
                              .OrderBy(u => tr.NearestDistanceAlong(u.Anchor)).ToList();
            var widths = us.Select(u => Mathf.Min(u.AliveSoldiers * spacing, tr.LengthM)).ToList();
            float cur = dClick - widths.Sum() * 0.5f;
            for (int i = 0; i < us.Count; i++)
            {
                us[i].OrderOccupy(tr, cur + widths[i] * 0.5f);
                cur += widths[i];
            }
            MoveGroup(_selected.Where(u => u is SupplyCarrier or Recon or Mortar or Ambulance).ToList(), pt);      // trucks, teams and riders go up to the trench
            return;
        }
        MoveGroup(_selected, pt);
    }

    /// <summary>Fire and advance / withdraw to the clicked place. Only infantry can; the other selected units keep their orders.</summary>
    void BoundAtScreen(Vector2 p, bool withdraw)
    {
        var us = _selected.Where(u => u.CanBound).ToList();
        if (us.Count == 0 || !GroundAt(p, out var g)) return;
        foreach (var (u, to) in GroupPlaces(us, new Vector2(g.X, g.Z))) u.OrderBound(to, withdraw);
        BoundToast(us, withdraw);
    }

    /// <summary>Move units to pt, keeping their places relative to each other.</summary>
    static void MoveGroup(List<Unit> us, Vector2 pt)
    {
        foreach (var (u, to) in GroupPlaces(us, pt)) u.OrderMove(to);
    }

    /// <summary>Where each unit goes when the group is sent to pt, keeping their places relative to each other.</summary>
    static List<(Unit u, Vector2 to)> GroupPlaces(List<Unit> us, Vector2 pt)
    {
        if (us.Count == 0) return new();
        var c = Vector2.Zero;
        foreach (var u in us) c += u.Anchor;
        c /= us.Count;
        return us.Select(u => (u, pt + (u.Anchor - c))).ToList();
    }
}
