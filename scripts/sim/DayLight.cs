using Godot;

/// <summary>How the time of day looks: the sun crosses the sky and reddens at dawn and dusk; at night a dim blue moon stands in.</summary>
public partial class Battle
{
    DirectionalLight3D _sun;
    Godot.Environment _env;
    float _sunEnergy, _ambient;
    ProceduralSkyMaterial _sky;
    Color[] _skyColors;
    Color _haze;
    Vector3 _sunRest;
    float _shownHour = -1f;

    static readonly Color Noon = new(1f, 0.97f, 0.92f), Low = new(1f, 0.6f, 0.35f), Moon = new(0.55f, 0.65f, 1f);

    void InitDayLight()
    {
        _sun = GetNodeOrNull<DirectionalLight3D>("Sun");
        _env = GetNodeOrNull<WorldEnvironment>("WorldEnvironment")?.Environment;
        if (_sun != null) { _sunEnergy = _sun.LightEnergy; _sunRest = _sun.Rotation; }
        if (_env != null)
        {
            _env = (Godot.Environment)_env.Duplicate();
            GetNode<WorldEnvironment>("WorldEnvironment").Environment = _env;
            _ambient = _env.AmbientLightEnergy; _haze = _env.FogLightColor;
            // a copy of the sky too, so its colours can be darkened
            if (_env.Sky?.SkyMaterial is ProceduralSkyMaterial m)
            {
                _sky = (ProceduralSkyMaterial)m.Duplicate();
                _env.Sky = new Sky { SkyMaterial = _sky };
                _skyColors = new[] { _sky.SkyTopColor, _sky.SkyHorizonColor, _sky.GroundBottomColor, _sky.GroundHorizonColor };
            }
        }
    }

    void ShowDayLight()
    {
        float hour = DayNight.Hour;
        if (!DayNight.Enabled || Mathf.Abs(hour - _shownHour) < 0.05f) return;
        _shownHour = hour;
        float light = DayNight.Light;
        if (_sun != null)
        {
            // across the sky from 6 to 20, never so low that the ground goes black
            float across = Mathf.Clamp((hour - 6f) / 13f, 0f, 1f);
            _sun.Rotation = light > 0f
                ? new Vector3(-Mathf.DegToRad(25f + 32f * Mathf.Sin(across * Mathf.Pi)), _sunRest.Y + (across - 0.5f) * 2f, 0f)
                : new Vector3(-Mathf.DegToRad(50f), _sunRest.Y, 0f);
            _sun.LightEnergy = _sunEnergy * Mathf.Lerp(0.55f, 1f, light);
            _sun.LightColor = light <= 0f ? Moon : light < 0.5f ? Moon.Lerp(Low, light * 2f) : Low.Lerp(Noon, light * 2f - 1f);
        }
        if (_env != null)
        {
            _env.AmbientLightEnergy = _ambient * Mathf.Lerp(0.8f, 1f, light);
            float h = Mathf.Lerp(0.15f, 1f, light);
            _env.FogLightColor = new Color(_haze.R * h, _haze.G * h, _haze.B * h);      // the haze would glow otherwise
        }
        if (_sky != null)
        {
            float k = Mathf.Lerp(0.15f, 1f, light);
            Color Dim(Color c) => new(c.R * k, c.G * k, c.B * k);
            _sky.SkyTopColor = Dim(_skyColors[0]); _sky.SkyHorizonColor = Dim(_skyColors[1]);
            _sky.GroundBottomColor = Dim(_skyColors[2]); _sky.GroundHorizonColor = Dim(_skyColors[3]);
        }
    }
}
