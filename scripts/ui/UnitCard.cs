using Godot;

/// <summary>The card shown while one infantry company is selected: name, strength, what it is doing, the Split button, and Rejoin for a detachment.
/// Split opens a slider for the share of the company to break off as a detachment; nothing changes until it is confirmed.</summary>
public partial class UnitCard : PanelContainer
{
    /// <summary>Raised on confirm: break this many living soldiers off the unit.</summary>
    public event System.Action<Unit, int> SplitConfirmed;

    /// <summary>Raised by the Rejoin button: send the detachment back to its company.</summary>
    public event System.Action<Unit> RejoinPressed;

    public Unit Shown { get; private set; }
    public Button RejoinButton { get; private set; }
    public Button SplitButton { get; private set; }
    public Button ConfirmButton { get; private set; }
    public Button CancelButton { get; private set; }
    public HSlider Slider { get; private set; }
    public bool SplitOpen => _splitBox.Visible;

    Label _name, _strength, _status, _share;
    ProgressBar _bar;
    Control _splitBox;

    public override void _Ready()
    {
        CustomMinimumSize = new Vector2(300, 0);
        var col = new VBoxContainer();
        col.AddThemeConstantOverride("separation", 6);
        var pad = new MarginContainer();
        foreach (var side in new[] { "left", "right", "top", "bottom" }) pad.AddThemeConstantOverride("margin_" + side, 10);
        AddChild(pad);
        pad.AddChild(col);

        _name = AddLabel(col, 20);
        _strength = AddLabel(col, 15);
        _bar = new ProgressBar { ShowPercentage = false, CustomMinimumSize = new Vector2(0, 8), MouseFilter = MouseFilterEnum.Ignore };
        col.AddChild(_bar);
        _status = AddLabel(col, 14);
        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;

        SplitButton = AddButton(col, "Split");
        SplitButton.Pressed += () => SetSplitOpen(true);
        RejoinButton = AddButton(col, "Rejoin");
        RejoinButton.Pressed += () => { if (Shown != null) RejoinPressed?.Invoke(Shown); };

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 6);
        _splitBox = box;
        col.AddChild(box);
        _share = AddLabel(box, 15);
        Slider = new HSlider { MinValue = 1, MaxValue = 99, Step = 1, Value = 50, Scrollable = false, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 26) };
        box.AddChild(Slider);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        box.AddChild(row);
        ConfirmButton = AddButton(row, "Confirm");
        ConfirmButton.Pressed += Confirm;
        CancelButton = AddButton(row, "Cancel");
        CancelButton.Pressed += CloseSplit;

        SetSplitOpen(false);
        Visible = false;
    }

    static Label AddLabel(Control parent, int size)
    {
        var l = new Label { MouseFilter = MouseFilterEnum.Ignore };
        l.AddThemeFontSizeOverride("font_size", size);
        parent.AddChild(l);
        return l;
    }

    static Button AddButton(Control parent, string text)
    {
        var b = new Button { Text = text, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 34), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        parent.AddChild(b);
        return b;
    }

    /// <summary>Show u (null hides the card). Call every frame: the numbers follow losses. Changing unit closes the slider.</summary>
    public void Display(Unit u, string status)
    {
        if (u != Shown) { Shown = u; CloseSplit(); }
        Visible = u != null;
        if (u == null) return;
        _name.Text = u.UnitName;
        _strength.Text = $"{u.AliveSoldiers} / {u.SoldierCount} soldiers";
        _bar.MaxValue = u.SoldierCount; _bar.Value = u.AliveSoldiers;
        _status.Text = status;
        SplitButton.Disabled = !u.CanSplit;
        if (RejoinButton.Visible != (u.IsDetachment && !SplitOpen)) SetSplitOpen(SplitOpen);
        if (u.IsDetachment)
        {
            var to = u.RejoinTarget();
            RejoinButton.Disabled = to == null || u.Rejoining;
            RejoinButton.Text = to == null ? "Rejoin (nobody left)" : (u.Rejoining ? "Rejoining " : "Rejoin ") + to.UnitName;
        }
        if (!SplitOpen) return;
        if (!u.CanSplit) { CloseSplit(); return; }
        int n = u.SplitSize((float)Slider.Value);
        bool ok = n > 0 && n < u.AliveSoldiers;
        _share.Text = $"Detach {Slider.Value:0}%:  {n} go, {u.AliveSoldiers - n} stay";
        ConfirmButton.Disabled = !ok;
    }

    public void CloseSplit() => SetSplitOpen(false);

    void SetSplitOpen(bool open)
    {
        if (open && !SplitOpen) Slider.Value = 50;
        _splitBox.Visible = open; SplitButton.Visible = !open;
        RejoinButton.Visible = !open && Shown != null && Shown.IsDetachment;
        OffsetTop = OffsetBottom;     // shrink back round what is left; it grows up from the bottom corner (GrowVertical)
    }

    void Confirm()
    {
        if (Shown == null || !Shown.CanSplit) return;
        var u = Shown; int n = u.SplitSize((float)Slider.Value);
        if (n <= 0 || n >= u.AliveSoldiers) return;
        CloseSplit();
        SplitConfirmed?.Invoke(u, n);
    }
}
