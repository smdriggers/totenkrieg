using System;
using System.Collections.Generic;
using Godot;

/// <summary>
/// Ground worn by traffic: open ground that men and vehicles cross again and again slowly turns light brown. Looks only, it changes no
/// speeds. A 2 m grid in tiles that exist once somebody has walked there; the terrain and field shader reads it as one texture layer
/// per tile, and only tiles that changed are sent to the graphics card. Roads and the stream don't wear. Zombies don't count.
/// </summary>
public static class Wear
{
    /// <summary>PLACEHOLDER: a weight of this much passing over the same spot wears it fully. Vehicles weigh UnitStats.GroundWear.</summary>
    public const float FullPasses = 800f;
    /// <summary>PLACEHOLDER: what each man weighs, so a unit on foot leaves a track; the few of a small team weigh SmallUnit between
    /// them, so that they leave one too.</summary>
    const float ManWear = 8f, SmallUnitWear = 80f;
    const float Cell = 2f, MoveM = 1f, JumpM = 12f;
    const int Tile = 320, Tiles = 16, N = Tile * Tiles, Border = 4, Tex = Tile + 2 * Border;
    const float Half = N * Cell * 0.5f;

    static float[][] _t;                        // per tile: wear 0..1
    static readonly HashSet<int> _dirty = new();
    static Vector2[] _man; static readonly Dictionary<Unit, Vector2> _vehicle = new();
    static Texture2DArray _tex; static ShaderMaterial _mat;
    static double _pushT;

    public static void Reset()
    {
        _t = new float[Tiles * Tiles][]; _dirty.Clear(); _man = null; _vehicle.Clear();
        var blank = Image.CreateFromData(Tex, Tex, false, Image.Format.R8, new byte[Tex * Tex]); blank.GenerateMipmaps();
        var all = new Godot.Collections.Array<Image>();
        for (int i = 0; i < Tiles * Tiles; i++) all.Add(blank);
        var a = new Texture2DArray(); a.CreateFromImages(all); _tex = a;
        GroundMaterial().SetShaderParameter("wear", _tex);
        GroundMaterial().SetShaderParameter("has_wear", true);
    }

    public static void Clear() { _t = null; _tex = null; _man = null; _vehicle.Clear(); _mat?.SetShaderParameter("has_wear", false); }

    /// <summary>Material for the ground (terrain, fields): its vertex colours, browned where it is worn.</summary>
    public static ShaderMaterial GroundMaterial()
    {
        if (_mat != null && GodotObject.IsInstanceValid(_mat)) return _mat;
        return _mat = new ShaderMaterial { Shader = new Shader { Code = $@"
shader_type spatial;
uniform sampler2DArray wear : filter_linear_mipmap_anisotropic, repeat_disable;
uniform bool has_wear = false;
uniform vec3 worn : source_color = vec3(0.60, 0.49, 0.33);
varying vec2 at;
void vertex() {{
	at = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xz;
	COLOR.rgb = mix(pow((COLOR.rgb + vec3(0.055)) / 1.055, vec3(2.4)), COLOR.rgb / 12.92, lessThan(COLOR.rgb, vec3(0.04045)));
}}
void fragment() {{
	vec3 c = COLOR.rgb;
	if (has_wear) {{
		vec2 t = (at + {Half:0.0}) / {Tile * Cell:0.0};
		vec2 dx = dFdx(t) * {Tile}.0 / {Tex}.0, dy = dFdy(t) * {Tile}.0 / {Tex}.0;
		vec2 i = floor(t);
		if (i.x >= 0.0 && i.y >= 0.0 && i.x < {Tiles}.0 && i.y < {Tiles}.0) {{
			vec2 uv = ((t - i) * {Tile}.0 + {Border}.0) / {Tex}.0;
			c = mix(c, worn, textureGrad(wear, vec3(uv, i.y * {Tiles}.0 + i.x), dx, dy).r * 0.85);
		}}
	}}
	ALBEDO = c;
	ROUGHNESS = 1.0;
}}" } };
    }

    /// <summary>How worn the ground at (x,z) is, 0..1.</summary>
    public static float At(float x, float z)
    {
        int i = (int)((x + Half) / Cell), j = (int)((z + Half) / Cell);
        return i < 0 || j < 0 || i >= N || j >= N ? 0f : Get(i, j);
    }
    static float Get(int i, int j)
    {
        if (i < 0 || j < 0 || i >= N || j >= N) return 0f;
        var t = _t[j / Tile * Tiles + i / Tile];
        return t == null ? 0f : t[j % Tile * Tile + i % Tile];
    }

    /// <summary>Everybody who moved this step leaves a little wear.</summary>
    public static void Step(List<Unit> units, SoldierPool pool)
    {
        if (_t == null) return;
        if (_man == null) { _man = new Vector2[pool.X.Length]; Array.Fill(_man, new Vector2(float.MaxValue, 0f)); }
        foreach (var u in units)
        {
            if (u.AliveSoldiers == 0) continue;
            if (u.Stats.GroundWear > 0f)
            {
                var last = _vehicle.TryGetValue(u, out var v) ? v : u.Anchor;
                if (Tread(ref last, u.Anchor, u.Stats.GroundWear) || v == default) _vehicle[u] = last;
            }
            if (u.CrewRides) continue;
            float each = Mathf.Max(ManWear, SmallUnitWear / u.AliveSoldiers);
            foreach (var id in u.Ids) if (pool.Alive[id]) Tread(ref _man[id], new Vector2(pool.X[id], pool.Z[id]), each);
        }
    }

    static bool Tread(ref Vector2 last, Vector2 p, float weight)
    {
        float dx = p.X - last.X, dz = p.Y - last.Y, d2 = dx * dx + dz * dz;
        if (d2 < MoveM * MoveM) return false;
        var mid = (p + last) * 0.5f; last = p;
        if (d2 > JumpM * JumpM) return true;          // put there, not walked
        if (RoadNet.On(mid.X, mid.Y)) return true;
        if (River.Generated ? River.Wading(mid.X, mid.Y) || River.Deep(mid.X, mid.Y) : Terrain.Instance != null && Mathf.Abs(mid.X - Terrain.Instance.StreamCenterX(mid.Y)) < 8f) return true;
        // one pass over a spot adds weight / FullPasses in all, shared between the nearest cells
        float add = weight / FullPasses * Mathf.Sqrt(d2) / Cell;
        float fx = (mid.X + Half) / Cell - 0.5f, fz = (mid.Y + Half) / Cell - 0.5f;
        int i = Mathf.FloorToInt(fx), j = Mathf.FloorToInt(fz); float tx = fx - i, tz = fz - j;
        Add(i, j, add * (1f - tx) * (1f - tz)); Add(i + 1, j, add * tx * (1f - tz));
        Add(i, j + 1, add * (1f - tx) * tz); Add(i + 1, j + 1, add * tx * tz);
        return true;
    }

    static void Add(int i, int j, float v)
    {
        if (i < 0 || j < 0 || i >= N || j >= N) return;
        int ti = i / Tile, tj = j / Tile, li = i % Tile, lj = j % Tile;
        var t = _t[tj * Tiles + ti] ??= new float[Tile * Tile];
        ref float w = ref t[lj * Tile + li];
        int before = (int)(w * 255f);
        w = Mathf.Min(1f, w + v);
        if ((int)(w * 255f) == before) return;
        // the neighbours' textures overlap the edge of this one
        for (int b = lj < Border ? -1 : 0; b <= (lj >= Tile - Border ? 1 : 0); b++)
            for (int a = li < Border ? -1 : 0; a <= (li >= Tile - Border ? 1 : 0); a++)
                if (ti + a >= 0 && tj + b >= 0 && ti + a < Tiles && tj + b < Tiles) _dirty.Add((tj + b) * Tiles + ti + a);
    }

    /// <summary>Send changed tiles to the graphics card, one a frame at most and each change only every half second or so.</summary>
    public static void Push(double delta)
    {
        _pushT -= delta;
        if (_tex == null || _dirty.Count == 0 || _pushT > 0) return;
        int k = -1; foreach (var d in _dirty) { k = d; break; }
        _dirty.Remove(k);
        _pushT = 0.5 / (_dirty.Count + 1);
        var bytes = new byte[Tex * Tex]; int i0 = k % Tiles * Tile - Border, j0 = k / Tiles * Tile - Border;
        for (int j = 0; j < Tex; j++) for (int i = 0; i < Tex; i++) bytes[j * Tex + i] = (byte)(Get(i0 + i, j0 + j) * 255f);
        using var img = Image.CreateFromData(Tex, Tex, false, Image.Format.R8, bytes);
        img.GenerateMipmaps();
        _tex.UpdateLayer(img, k);
    }
}
