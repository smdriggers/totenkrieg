using Godot;

/// <summary>
/// RTS camera rig. Edge-of-screen scroll, WASD pan, Q/E rotate, mouse wheel zoom, middle-mouse orbit.
/// </summary>
public partial class RtsCamera : Node3D
{
    [Export] public float EdgePx { get; set; } = 8f;
    [Export] public bool EdgeScroll { get; set; } = true;
    [Export] public float PanSpeedPerM { get; set; } = 0.9f;     // metres/s per metre of zoom distance
    [Export] public float RotateSpeed { get; set; } = 1.4f;      // rad/s for Q/E
    [Export] public float MinDistance { get; set; } = 8f;
    [Export] public float MaxDistance { get; set; } = 9000f;
    [Export] public float StartDistance { get; set; } = 450f;
    [Export] public float StartYawDeg { get; set; } = 0f;

    public Camera3D Cam;
    float _yaw, _pitch = Mathf.DegToRad(-52f), _dist;
    bool _orbit;

    public override void _Ready()
    {
        Cam = GetNodeOrNull<Camera3D>("Camera3D");
        if (Cam == null) { Cam = new Camera3D { Name = "Camera3D", Far = 30000f, Near = 0.5f, Fov = 60f, Current = true }; AddChild(Cam); }
        Cam.Far = 30000f;
        _dist = StartDistance; _yaw = Mathf.DegToRad(StartYawDeg);
        foreach (var a in OS.GetCmdlineUserArgs())
            if (a.StartsWith("--cam="))
            {
                var v = a.Substring(6).Split(',');   // x,z,distance,yawDeg,pitchDeg
                GlobalPosition = new Vector3(float.Parse(v[0]), 0, float.Parse(v[1]));
                _dist = float.Parse(v[2]); _yaw = Mathf.DegToRad(float.Parse(v[3])); _pitch = Mathf.DegToRad(float.Parse(v[4]));
            }
        Apply();
    }

    public void FocusOn(Vector3 p) { GlobalPosition = p; Apply(); }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventMouseButton mb)
        {
            if (mb.ButtonIndex == MouseButton.WheelUp && mb.Pressed) _dist = Mathf.Max(MinDistance, _dist * 0.88f);
            else if (mb.ButtonIndex == MouseButton.WheelDown && mb.Pressed) _dist = Mathf.Min(MaxDistance, _dist * 1.14f);
            else if (mb.ButtonIndex == MouseButton.Middle) _orbit = mb.Pressed;
        }
        else if (e is InputEventMouseMotion mm && _orbit)
        {
            _yaw -= mm.Relative.X * 0.005f;
            _pitch = Mathf.Clamp(_pitch - mm.Relative.Y * 0.005f, Mathf.DegToRad(-88f), Mathf.DegToRad(-8f));
        }
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        if (Input.IsKeyPressed(Key.Q)) _yaw += RotateSpeed * dt;
        if (Input.IsKeyPressed(Key.E)) _yaw -= RotateSpeed * dt;

        Vector2 mv = Vector2.Zero;
        bool ctrl = Input.IsKeyPressed(Key.Ctrl);
        if (!ctrl)
        {
            if (Input.IsKeyPressed(Key.W)) mv.Y += 1;
            if (Input.IsKeyPressed(Key.S)) mv.Y -= 1;
            if (Input.IsKeyPressed(Key.A)) mv.X -= 1;
            if (Input.IsKeyPressed(Key.D)) mv.X += 1;
        }
        if (EdgeScroll && DisplayServer.WindowIsFocused() && !_orbit)
        {
            var vp = GetViewport();
            var m = vp.GetMousePosition(); var sz = vp.GetVisibleRect().Size;
            if (m.X >= 0 && m.Y >= 0 && m.X <= sz.X && m.Y <= sz.Y)
            {
                if (m.X < EdgePx) mv.X -= 1; else if (m.X > sz.X - EdgePx) mv.X += 1;
                if (m.Y < EdgePx) mv.Y += 1; else if (m.Y > sz.Y - EdgePx) mv.Y -= 1;
            }
        }
        if (mv != Vector2.Zero)
        {
            mv = mv.Normalized();
            float sp = _dist * PanSpeedPerM * (Input.IsKeyPressed(Key.Shift) ? 2.5f : 1f);
            var fwd = new Vector3(-Mathf.Sin(_yaw), 0, -Mathf.Cos(_yaw));
            var right = new Vector3(Mathf.Cos(_yaw), 0, -Mathf.Sin(_yaw));
            var p = GlobalPosition + (fwd * mv.Y + right * mv.X) * sp * dt;
            float lim = (Terrain.Instance?.Half ?? 5000f);
            p.X = Mathf.Clamp(p.X, -lim, lim); p.Z = Mathf.Clamp(p.Z, -lim, lim);
            GlobalPosition = p;
        }
        Apply();
    }

    void Apply()
    {
        var g = GlobalPosition;
        float gy = Terrain.Instance != null ? Terrain.Instance.HeightAt(g.X, g.Z) : 0f;
        GlobalPosition = new Vector3(g.X, gy, g.Z);
        Rotation = new Vector3(_pitch, _yaw, 0);
        Cam.Position = new Vector3(0, 0, _dist);
    }
}
