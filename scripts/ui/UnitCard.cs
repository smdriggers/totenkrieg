using Godot;

/// <summary>The card shown while one unit of any kind is selected: picture, name, the state of its soldiers and what it is doing.
/// Infantry companies also get the Split button, and detachments Rejoin.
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

    Label _name, _kind, _strength, _health, _kills, _status, _share, _store, _storeNumbers;
    UnitPortrait _picture;
    Control _bar, _ammoBar;
    int _fit, _wounded, _infected, _lost;
    static readonly Color FitCol = new(0.45f, 0.72f, 0.35f), WoundedCol = new(0.85f, 0.5f, 0.2f), InfectedCol = new(0.72f, 0.85f, 0.2f), LostCol = new(0.25f, 0.1f, 0.1f),
        AmmoCol = new(0.8f, 0.66f, 0.3f), EmptyCol = new(0.22f, 0.2f, 0.14f);
    Control _splitBox;

    public override void _Ready()
    {
        CustomMinimumSize = new Vector2(300, 0);
        var col = new VBoxContainer();
        col.AddThemeConstantOverride("separation", 6);
        // solid, so unit labels on the map don't show through the text
        var back = new StyleBoxFlat { BgColor = new Color(0.15f, 0.16f, 0.13f) };
        back.SetCornerRadiusAll(4);
        AddThemeStyleboxOverride("panel", back);
        var pad = new MarginContainer();
        foreach (var side in new[] { "left", "right", "top", "bottom" }) pad.AddThemeConstantOverride("margin_" + side, 10);
        AddChild(pad);
        pad.AddChild(col);

        var top = new HBoxContainer();
        top.AddThemeConstantOverride("separation", 10);
        col.AddChild(top);
        _picture = new UnitPortrait();
        top.AddChild(_picture);
        var head = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        top.AddChild(head);
        _name = AddLabel(head, 20);
        _kind = AddLabel(head, 13);
        _strength = AddLabel(head, 15);
        _bar = new Control { CustomMinimumSize = new Vector2(0, 10), MouseFilter = MouseFilterEnum.Ignore };
        _bar.Draw += DrawBar;
        col.AddChild(_bar);
        _health = AddLabel(col, 14);
        _kills = AddLabel(col, 14);
        var ammo = new HBoxContainer();
        ammo.AddThemeConstantOverride("separation", 8);
        col.AddChild(ammo);
        _store = AddLabel(ammo, 14);
        _ammoBar = new Control { CustomMinimumSize = new Vector2(0, 10), MouseFilter = MouseFilterEnum.Ignore, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter };
        _ammoBar.Draw += DrawAmmo;
        ammo.AddChild(_ammoBar);
        _storeNumbers = AddLabel(ammo, 14);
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
        if (u != Shown) { Shown = u; CloseSplit(); if (u != null) _picture.Picture(u); }
        Visible = u != null;
        if (u == null) return;
        _name.Text = u.UnitName;
        _kind.Text = u.Stats.DisplayName;
        _strength.Text = $"{u.AliveSoldiers} / {u.SoldierCount} {(u is RifleSquad ? "soldiers" : u is Recon ? "riders" : "crew")}";
        (_fit, _wounded, _infected, _lost) = u.Health();
        _health.Text = $"{_fit} fit   {_wounded} wounded   {_infected} infected   {_lost} lost";
        _kills.Visible = u.Armed; _kills.Text = $"{u.Kills:N0} kill{(u.Kills == 1 ? "" : "s")}";
        _store.Text = u.StoreName; _storeNumbers.Text = u.StoreText;
        AmmoShown = u.StoreLeft; _ammoBar.QueueRedraw();
        _bar.QueueRedraw();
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

    public string HealthText => _health.Text;
    public string StatusText => _status.Text;
    /// <summary>What the ammo (trucks: cargo) line says, e.g. "Ammo 5,500 / 5,500".</summary>
    public string StoreShown => $"{_store.Text} {_storeNumbers.Text}";
    /// <summary>How full the ammo (trucks: cargo) bar is drawn (0-1).</summary>
    public float AmmoShown { get; private set; }

    void DrawAmmo()
    {
        _ammoBar.DrawRect(new Rect2(Vector2.Zero, _ammoBar.Size), EmptyCol);
        _ammoBar.DrawRect(new Rect2(0, 0, _ammoBar.Size.X * AmmoShown, _ammoBar.Size.Y), AmmoCol);
    }

    /// <summary>Strength bar: the unit's roll split into fit, wounded, infected and lost.</summary>
    void DrawBar()
    {
        float total = Mathf.Max(1, _fit + _wounded + _infected + _lost), x = 0f;
        foreach (var (n, c) in new[] { (_fit, FitCol), (_wounded, WoundedCol), (_infected, InfectedCol), (_lost, LostCol) })
        {
            float w = _bar.Size.X * n / total;
            _bar.DrawRect(new Rect2(x, 0, w, _bar.Size.Y), c);
            x += w;
        }
    }

    public void CloseSplit() => SetSplitOpen(false);

    void SetSplitOpen(bool open)
    {
        if (open && !SplitOpen) Slider.Value = 50;
        _splitBox.Visible = open; SplitButton.Visible = !open && Shown is RifleSquad;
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
