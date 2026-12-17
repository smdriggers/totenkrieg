using System.Collections.Generic;
using System.Linq;
using Godot;

/// <summary>Selection, unit orders and the HUD. Orders: select, move, fire, hold position, dig in, occupy trench.</summary>
public partial class PlayerController : CanvasLayer
{
    RtsCamera _rig;
    Label _stats, _help, _banner, _sel;
    Control _overlay;
    bool _dragging, _fireArmed;
    Button _fogBtn;
    Vector2 _dragStart, _dragNow;
    readonly List<Unit> _selected = new();
    string _toast = ""; float _toastT;

    public override void _Ready()
    {
        _rig = GetNode<RtsCamera>("../CameraRig");
        _overlay = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        _overlay.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _overlay.Draw += DrawOverlay;
        AddChild(_overlay);

        _stats = MakeLabel(new Vector2(12, 8), 16);
        _sel = MakeLabel(new Vector2(12, 74), 15);
        _help = MakeLabel(Vector2.Zero, 14);
        _help.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
        _help.Position = new Vector2(12, -150);
        _help.Text =
            "LMB select (drag a box, Shift adds)   Ctrl+A all units   RMB move  |  RMB on a trench = occupy it\n" +
            "F then LMB = fire at that point   H hold position (fire at will)   X cease fire   G dig in\n" +
            "WASD pan   Q/E rotate   wheel zoom   MMB drag orbit   screen edges scroll   Shift = faster\n" +
            "Space pause   1-5 sim speed (x1 x2 x4 x8 x16)   F4 sound rings   F2 occlusion areas   F3 / button: fog of war on/off   F1 hide this";
        _fogBtn = new Button { Text = "Fog of war: ON", FocusMode = Control.FocusModeEnum.None };
        _fogBtn.SetAnchorsPreset(Control.LayoutPreset.TopRight);
        _fogBtn.OffsetLeft = -210; _fogBtn.OffsetRight = -12; _fogBtn.OffsetTop = 10; _fogBtn.OffsetBottom = 46;
        _fogBtn.Pressed += ToggleFog;
        AddChild(_fogBtn);

        _banner = MakeLabel(Vector2.Zero, 56);
        _banner.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        _banner.Position = new Vector2(-380, 120);
        _banner.Visible = false;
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
            $"T+{t / 60:00}:{t % 60:00}  x{b.TimeScale:0.#}{(b.Paused ? "  PAUSED" : "")}   |   {(!b.Vision.Enabled ? $"Zombies {b.Horde.Alive} (shuffling {b.Horde.Moving}, in melee {b.Horde.Fighting})  [fog off]" : $"Zombies in sight {b.Horde.VisibleCount}")}   |   Soldiers {b.Soldiers.AliveCount}/{b.Soldiers.Count}  (infected {b.Soldiers.InfectedAlive}, turned/rising {b.Soldiers.TurnedTotal})\n" +
            $"Sound sources {b.Sound.ActiveCount}   |   sim {b.LastStepMs:0.0} ms/step  render-prep {b.LastRenderMs:0.0} ms   {Engine.GetFramesPerSecond():0} fps" +
            (_fireArmed ? "\nFIRE: click a point on the map (Esc cancels)" : "");
        if (_toastT > 0) { _toastT -= (float)delta; _stats.Text += "\n" + _toast; }
        _fogBtn.Text = b.Vision.Enabled ? "Fog of war: ON" : "Fog of war: OFF";
        _sel.Text = SelectionText();
        if (b.Result != Outcome.Running)
        {
            _banner.Visible = true;
            _banner.Text = b.Result == Outcome.Won ? "ALL ZOMBIES DEAD\nVICTORY" : "ALL SOLDIERS DEAD\nDEFEAT";
        }
        _overlay.QueueRedraw();
    }

    string SelectionText()
    {
        if (_selected.Count == 0) return "";
        var lines = new List<string> { $"Selected: {_selected.Count} unit(s)" };
        foreach (var u in _selected.Take(14))
        {
            string o = u.Order switch
            {
                OrderKind.Idle => "holding fire",
                OrderKind.Move => "moving",
                OrderKind.FireAt => "firing at point",
                OrderKind.Hold => "hold position, fire at will",
                OrderKind.Occupy => u.Digging ? "digging in" : (u.InTrench ? "in trench" : "moving to trench"),
                _ => ""
            };
            lines.Add($"  {u.UnitName}  [{u.AliveSoldiers}/{u.SoldierCount}]  {o}");
        }
        if (_selected.Count > 14) lines.Add("  ...");
        return string.Join("\n", lines);
    }

    void DrawOverlay()
    {
        if (_dragging && (_dragNow - _dragStart).Length() > 6f)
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
                case Key.Escape: _fireArmed = false; break;
                case Key.F: if (_selected.Count > 0) _fireArmed = true; break;
                case Key.H: foreach (var u in _selected) u.OrderHold(); break;
                case Key.X: foreach (var u in _selected) u.CeaseFire(); break;
                case Key.G: foreach (var u in _selected) if (u is not ArtilleryGun) u.OrderDigIn(); break;
                case Key.A:
                    if (k.CtrlPressed) { _selected.Clear(); foreach (var u in b.Units) if (u.AliveSoldiers > 0) _selected.Add(u); RefreshSel(); }
                    break;
            }
        }
        else if (e is InputEventMouseButton mb)
        {
            if (mb.ButtonIndex == MouseButton.Left && mb.Pressed && _fogBtn.GetGlobalRect().HasPoint(mb.Position)) return;
            if (mb.ButtonIndex == MouseButton.Left)
            {
                if (mb.Pressed) { _dragging = true; _dragStart = _dragNow = mb.Position; }
                else if (_dragging)
                {
                    _dragging = false;
                    if (_fireArmed) { FireAtScreen(mb.Position); _fireArmed = false; }
                    else if ((mb.Position - _dragStart).Length() < 6f) ClickSelect(mb.Position, mb.ShiftPressed);
                    else BoxSelect(new Rect2(_dragStart, mb.Position - _dragStart).Abs(), mb.ShiftPressed);
                }
            }
            else if (mb.ButtonIndex == MouseButton.Right && mb.Pressed)
            {
                if (_fireArmed) { _fireArmed = false; return; }
                MoveOrder(mb.Position);
            }
        }
        else if (e is InputEventMouseMotion mm && _dragging) _dragNow = mm.Position;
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

    void BoxSelect(Rect2 r, bool add)
    {
        if (!add) _selected.Clear();
        foreach (var u in Battle.I.Units)
        {
            if (u.AliveSoldiers == 0) continue;
            var w = new Vector3(u.Anchor.X, Terrain.Instance.HeightAt(u.Anchor.X, u.Anchor.Y) + 1f, u.Anchor.Y);
            if (Cam.IsPositionBehind(w)) continue;
            if (r.HasPoint(Cam.UnprojectPosition(w)) && !_selected.Contains(u)) _selected.Add(u);
        }
        RefreshSel();
    }

    void FireAtScreen(Vector2 p)
    {
        if (!GroundAt(p, out var hit)) return;
        var pt = new Vector2(hit.X, hit.Z);
        int ok = 0, far = 0;
        foreach (var u in _selected)
        {
            float range = u.Stats.RangeM;
            if (u is ArtilleryGun) range = u.Stats.MaxRangeM;
            if ((pt - u.Anchor).Length() > range) { far++; continue; }
            u.OrderFireAt(pt); ok++;
        }
        if (far > 0) Toast($"{far} unit(s) out of range for that point");
    }

    void MoveOrder(Vector2 p)
    {
        if (_selected.Count == 0 || !GroundAt(p, out var hit)) return;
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
            var us = _selected.Where(u => u is not ArtilleryGun && u.AliveSoldiers > 0)
                              .OrderBy(u => tr.NearestDistanceAlong(u.Anchor)).ToList();
            var widths = us.Select(u => Mathf.Min(u.AliveSoldiers * spacing, tr.LengthM)).ToList();
            float cur = dClick - widths.Sum() * 0.5f;
            for (int i = 0; i < us.Count; i++)
            {
                us[i].OrderOccupy(tr, cur + widths[i] * 0.5f);
                cur += widths[i];
            }
            return;
        }
        var c = Vector2.Zero;
        foreach (var u in _selected) c += u.Anchor;
        c /= _selected.Count;
        foreach (var u in _selected) u.OrderMove(pt + (u.Anchor - c));
    }
}
