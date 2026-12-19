using Godot;

/// <summary>The little picture on the unit card: the unit's own greybox model (a few soldiers and their weapon) in a small
/// 3D view of its own. PLACEHOLDER until there is unit art; it follows whatever models the units use.</summary>
public partial class UnitPortrait : SubViewportContainer
{
    SubViewport _view;
    Camera3D _cam;
    Node3D _model;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        CustomMinimumSize = new Vector2(96, 96);
        Stretch = true;
        _view = new SubViewport { OwnWorld3D = true, Msaa3D = Viewport.Msaa.Msaa4X, RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled };
        AddChild(_view);
        _view.AddChild(new WorldEnvironment
        {
            Environment = new Environment
            {
                BackgroundMode = Environment.BGMode.Color, BackgroundColor = new Color(0.55f, 0.53f, 0.45f),
                AmbientLightSource = Environment.AmbientSource.Color, AmbientLightColor = Colors.White, AmbientLightEnergy = 0.5f
            }
        });
        _view.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-45, 150, 0), LightEnergy = 1.1f });
        _cam = new Camera3D { Fov = 30f, Current = true };
        _view.AddChild(_cam);
    }

    /// <summary>Picture u. The view is drawn once, not every frame.</summary>
    public void Picture(Unit u)
    {
        _model?.QueueFree();
        _model = new Node3D();
        _view.AddChild(_model);
        float size = u.BuildPortrait(_model);      // how many metres across the picture has to take in
        // three-quarter view from the front (the model faces -Z)
        var look = new Vector3(0, size * 0.28f, 0);
        var dir = new Vector3(0.65f, 0.35f, -1f).Normalized();
        _cam.Position = look + dir * (size * 0.5f / Mathf.Tan(Mathf.DegToRad(15f)));
        _cam.LookAtFromPosition(_cam.Position, look);
        _view.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
    }
}
