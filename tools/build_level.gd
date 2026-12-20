extends SceneTree
# One-off generator for scenes/levels/level_01.tscn and data/*.tres.
# Run (after `dotnet build`):
#   Godot_..._mono_win64_console.exe --headless --path . --script res://tools/build_level.gd
# The generated scene is plain Godot nodes: open it in the editor and tweak anything by hand.

const S := "res://scripts/"
var rng := RandomNumberGenerator.new()
var lvl: Node3D

func _init() -> void:
	rng.seed = 20261217
	DirAccess.make_dir_recursive_absolute("res://data")
	DirAccess.make_dir_recursive_absolute("res://scenes/levels")
	var res := _make_resources()
	_make_level(res)
	quit()

func _cs(path: String) -> Object:
	return load(S + path).new()

func _save(r: Resource, path: String) -> Resource:
	var err := ResourceSaver.save(r, path)
	if err != OK:
		push_error("save failed %s: %d" % [path, err])
	return load(path)

# ---------------------------------------------------------------- data resources
func _make_resources() -> Dictionary:
	var d := {}
	var sp: Object

	# Real-world reference: peak levels at the shooter (CDC / US Army noise tables): rifles ~150-165 dB, M60 155, M249 159.5,
	# 105 mm howitzer 183. Treated here as dB at 1 m. PLACEHOLDER tuning, edit in the inspector.
	sp = _cs("data/SoundProfile.cs")
	sp.set("SourceName", "Squad firing (Gewehr 98)")
	sp.set("LevelDb", 160.0); sp.set("ReferenceDistanceM", 1.0); sp.set("AddCountDb", true)
	sp.set("Note", "Per-rifle peak ~160 dB at 1 m (firearms span 150-165 dB at the shooter). A squad adds 10*log10(N shooters) as a whole activity.")
	d["snd_squad"] = _save(sp, "res://data/sound_squad_firing.tres")

	sp = _cs("data/SoundProfile.cs")
	sp.set("SourceName", "MG08 firing")
	sp.set("LevelDb", 158.0); sp.set("ReferenceDistanceM", 1.0); sp.set("AddCountDb", false)
	sp.set("Note", "Modern MGs measure 153-160 dB at the gunner (M60 155, M249 159.5). Whole-activity source while firing.")
	d["snd_mg"] = _save(sp, "res://data/sound_mg08_firing.tres")

	sp = _cs("data/SoundProfile.cs")
	sp.set("SourceName", "7.7 cm field gun report")
	sp.set("LevelDb", 175.0); sp.set("ReferenceDistanceM", 1.0); sp.set("DurationS", 2.0)
	sp.set("Note", "PLACEHOLDER. 105 mm howitzer measures ~183 dB at crew position, 155 mm ~178; a light 77 mm gun set a little lower. Shot-for-shot event.")
	d["snd_gun"] = _save(sp, "res://data/sound_gun_report.tres")

	sp = _cs("data/SoundProfile.cs")
	sp.set("SourceName", "HE shell burst")
	sp.set("LevelDb", 165.0); sp.set("ReferenceDistanceM", 1.0); sp.set("DurationS", 2.5)
	sp.set("Note", "PLACEHOLDER level for a light HE shell detonating, 1 m reference. Shot-for-shot event at the impact point.")
	d["snd_burst"] = _save(sp, "res://data/sound_shell_burst.tres")

	d["sound_settings"] = _save(_cs("data/SoundSettings.cs"), "res://data/sound_settings.tres")
	d["supply_settings"] = _save(_cs("data/SupplySettings.cs"), "res://data/supply_settings.tres")
	d["zombie_stats"] = _save(_cs("data/ZombieStats.cs"), "res://data/zombie_stats.tres")

	var u: Object = _cs("data/UnitStats.cs")
	u.set("DisplayName", "Rifleman (Gewehr 98)"); u.set("Tint", Color(0.42, 0.45, 0.36))
	u.set("RangeM", 450.0); u.set("ShotsPerMinute", 10.0); u.set("RatePerSoldier", true)
	u.set("HitChanceNear", 0.9); u.set("HitChanceFar", 0.1); u.set("HitFalloff", 1.5); u.set("FireSound", d["snd_squad"])
	u.set("MaxAmmo", 120.0); u.set("AmmoPerSoldier", true); u.set("RoundsPerSupply", 60.0)
	d["stats_rifle"] = _save(u, "res://data/stats_rifleman.tres")

	u = _cs("data/UnitStats.cs")
	u.set("DisplayName", "MG08 team"); u.set("Tint", Color(0.30, 0.33, 0.30))
	u.set("RangeM", 1200.0); u.set("ShotsPerMinute", 450.0); u.set("RatePerSoldier", false)
	u.set("HitChanceNear", 0.7); u.set("HitChanceFar", 0.03); u.set("HitFalloff", 3.0); u.set("FireAreaRadiusM", 60.0); u.set("FireSound", d["snd_mg"])
	u.set("RunnerLoad", 8.0); u.set("MaxAmmo", 5500.0); u.set("AmmoPerSoldier", false); u.set("RoundsPerSupply", 60.0)
	d["stats_mg"] = _save(u, "res://data/stats_mg_team.tres")

	u = _cs("data/UnitStats.cs")
	u.set("DisplayName", "Light field gun"); u.set("Tint", Color(0.34, 0.34, 0.30)); u.set("MoveSpeedMps", 1.3); u.set("RoadSpeed", 1.5); u.set("GroundWear", 25.0)
	u.set("MinRangeM", 300.0); u.set("MaxRangeM", 5500.0); u.set("ReloadS", 6.0); u.set("FlightTimeS", 8.0)
	u.set("ScatterM", 40.0); u.set("ScatterNearShare", 0.4); u.set("BlastRadiusM", 12.0); u.set("BlastKillChance", 0.85)
	u.set("FireSound", d["snd_gun"])   # BurstSound left empty: shell bursts no longer lure zombies (set it to re-enable)
	u.set("RunnerLoad", 2.0); u.set("MaxAmmo", 50.0); u.set("AmmoPerSoldier", false); u.set("RoundsPerSupply", 2.0)
	d["stats_gun"] = _save(u, "res://data/stats_light_gun.tres")

	u = _cs("data/UnitStats.cs")
	u.set("DisplayName", "Supply truck"); u.set("Tint", Color(0.36, 0.37, 0.30)); u.set("MoveSpeedMps", 8.0); u.set("RoadSpeed", 1.6); u.set("GroundWear", 40.0)
	u.set("MaxAmmo", 0.0); u.set("AmmoPerSoldier", false)
	u.set("SupplyCapacity", 1000.0); u.set("ResupplyRangeM", 60.0); u.set("ResupplyRatePerS", 10.0)
	d["stats_truck"] = _save(u, "res://data/stats_supply_truck.tres")

	u = _cs("data/UnitStats.cs")
	u.set("DisplayName", "Distribution team"); u.set("Tint", Color(0.50, 0.42, 0.28))
	u.set("MaxAmmo", 0.0); u.set("AmmoPerSoldier", false)
	u.set("SupplyCapacity", 100.0); u.set("ResupplyRangeM", 15.0)
	u.set("RoadSpeed", 1.5); u.set("GroundWear", 8.0)
	d["stats_team"] = _save(u, "res://data/stats_supply_team.tres")
	return d

# ---------------------------------------------------------------- helpers
func _add(parent: Node, n: Node, nm: String, pos := Vector3.ZERO, yaw_deg := 0.0) -> Node:
	n.name = nm
	if n is Node3D:
		n.position = pos
		n.rotation_degrees = Vector3(0, yaw_deg, 0)
	parent.add_child(n)
	n.owner = lvl
	return n

func _curve(pts: Array, smooth := true) -> Curve3D:
	var c := Curve3D.new()
	var n := pts.size()
	for i in n:
		var p: Vector3 = pts[i]
		var prev: Vector3 = pts[max(i - 1, 0)]
		var nxt: Vector3 = pts[min(i + 1, n - 1)]
		var t := (nxt - prev) / 6.0 if smooth else Vector3.ZERO
		c.add_point(p, -t, t)
	return c

func _path(parent: Node, script: String, nm: String, pts: Array, smooth := true) -> Node:
	var p: Node = _cs(script)
	p.curve = _curve(pts, smooth)
	return _add(parent, p, nm)

# ---------------------------------------------------------------- level
# Map: 10 km square, x/z in -5000..5000. The SAFE edge is the west edge (x = -5000): the player's troops start there.
# Layout style follows Steel Division maps: a few highways, secondary roads linking villages and hamlets, woods in big
# irregular blobs, small fields (with hedges) clustered around settlements, open meadow everywhere else.
const HALF := 5000.0
const CELL := 40.0
var roads := {}          # name -> Road node
var road_grid := {}      # Vector2i -> Array[Vector2]: road samples every ~8 m, for cheap proximity tests
var sett := []           # [{pos: Vector2, r: float}]
var houses := []         # Vector2 centres of placed buildings
var woods := []          # [{c: Vector2, hx, hz, yaw}]
var spots: Array[Vector3] = []
var n_house := 0

func _stream_x(z: float) -> float:
	return -650.0 + 450.0 * sin(z / 1900.0) + 0.35 * 450.0 * sin(z / 620.0 + 1.3)

func _reg_road(nm: String, node: Node) -> void:
	roads[nm] = node
	var c: Curve3D = node.curve
	var L := c.get_baked_length()
	var o := 0.0
	while o <= L:
		var v := c.sample_baked(o)
		var k := Vector2i(int(floor(v.x / CELL)), int(floor(v.z / CELL)))
		if not road_grid.has(k): road_grid[k] = []
		road_grid[k].append(Vector2(v.x, v.z))
		o += 8.0

func _road(nm: String, pts: Array, width: float, col: Color, smooth := true) -> Node:
	var p: Node = _path(lvl.get_node("Roads"), "world/Road.cs", nm, pts, smooth)
	p.curve.bake_interval = 4.0
	p.set("WidthM", width); p.set("SurfaceColor", col)
	_reg_road(nm, p)
	return p

func _near_road(p: Vector2, d: float) -> bool:
	var kx := int(floor(p.x / CELL)); var kz := int(floor(p.y / CELL))
	var d2 := d * d
	for i in range(kx - 1, kx + 2):
		for j in range(kz - 1, kz + 2):
			var l = road_grid.get(Vector2i(i, j))
			if l == null: continue
			for q in l:
				if p.distance_squared_to(q) < d2: return true
	return false

func _in_rect(p: Vector2, c: Vector2, hx: float, hz: float, yaw_deg: float, margin: float) -> bool:
	var th := deg_to_rad(yaw_deg); var cs := cos(th); var sn := sin(th)
	var w := p - c
	var lx := w.x * cs - w.y * sn; var lz := w.x * sn + w.y * cs
	return abs(lx) < hx + margin and abs(lz) < hz + margin

func _road_hits_rect(c: Vector2, hx: float, hz: float, yaw_deg: float, margin: float) -> bool:
	var r := sqrt(hx * hx + hz * hz) + margin
	for i in range(int(floor((c.x - r) / CELL)), int(floor((c.x + r) / CELL)) + 1):
		for j in range(int(floor((c.y - r) / CELL)), int(floor((c.y + r) / CELL)) + 1):
			var l = road_grid.get(Vector2i(i, j))
			if l == null: continue
			for q in l:
				if _in_rect(q, c, hx, hz, yaw_deg, margin): return true
	return false

func _near_settlement(p: Vector2, extra: float) -> bool:
	for s in sett:
		if p.distance_to(s.pos) < s.r + extra: return true
	return false

func _in_wood(p: Vector2, margin: float) -> bool:
	for w in woods:
		if (p - w.c).length() > sqrt(w.hx * w.hx + w.hz * w.hz) + margin: continue
		if _in_rect(p, w.c, w.hx, w.hz, w.yaw, margin): return true
	return false

func _pt(spec) -> Vector3:
	if spec is Array:      # [road name, approximate point]: snap onto that road so junctions meet
		return roads[spec[0]].curve.get_closest_point(spec[1])
	return spec

func _yaw_of(t: Vector3) -> float:
	return rad_to_deg(atan2(-t.z, t.x))

func _house(parent: Node, pos: Vector3, yaw: float, big := false) -> bool:
	var p2 := Vector2(pos.x, pos.z)
	if abs(pos.x) > 4900 or abs(pos.z) > 4900 or abs(pos.x - _stream_x(pos.z)) < 55.0: return false
	if _near_road(p2, 11.0): return false
	for h in houses:
		if p2.distance_squared_to(h) < 13.0 * 13.0: return false
	houses.append(p2)
	n_house += 1
	var b: Node = _cs("world/Building.cs")
	b.set("SizeM", Vector3(rng.randf_range(8, 13), rng.randf_range(4.5, 6.5), rng.randf_range(7.5, 10.5)))
	b.set("RoofHeightM", rng.randf_range(2.6, 3.6))
	b.set("WallColor", [Color(0.70, 0.64, 0.52), Color(0.62, 0.58, 0.50), Color(0.72, 0.66, 0.56), Color(0.66, 0.60, 0.54)][rng.randi() % 4])
	b.set("RoofColor", [Color(0.45, 0.20, 0.14), Color(0.38, 0.22, 0.17), Color(0.30, 0.28, 0.30), Color(0.50, 0.26, 0.16)][rng.randi() % 4])
	_add(parent, b, "House_%03d" % n_house, pos, yaw + rng.randf_range(-5, 5))
	return true

# houses on both sides of a road, within half_len of the road point nearest `center`
func _row(parent: Node, rn: String, center: Vector2, half_len: float, spacing: float, fill: float) -> void:
	var c: Curve3D = roads[rn].curve
	var L := c.get_baked_length()
	var off0 := c.get_closest_offset(Vector3(center.x, 0, center.y))
	var off: float = max(4.0, off0 - half_len)
	while off < min(L - 4.0, off0 + half_len):
		var p := c.sample_baked(off)
		var t := (c.sample_baked(min(off + 4.0, L)) - c.sample_baked(max(off - 4.0, 0.0))).normalized()
		var n := Vector3(-t.z, 0, t.x)
		for side in [-1, 1]:
			if rng.randf() > fill: continue
			var sb := rng.randf_range(14, 19)
			_house(parent, p + n * side * sb + t * rng.randf_range(-4, 4), _yaw_of(t))
		off += spacing * rng.randf_range(0.85, 1.25)

func _settlement(nm: String, rn: String, center: Vector2, half_len: float, church: bool, cross: bool, terrain_r: float, fill := 0.9) -> void:
	var parent := _add(lvl.get_node("Village"), Node3D.new(), nm)
	var c: Curve3D = roads[rn].curve
	var off0 := c.get_closest_offset(Vector3(center.x, 0, center.y))
	var p0 := c.sample_baked(off0)
	var t := (c.sample_baked(off0 + 4.0) - c.sample_baked(max(off0 - 4.0, 0.0))).normalized()
	var n := Vector3(-t.z, 0, t.x)
	var ctr := Vector2(p0.x, p0.z)
	sett.append({"pos": ctr, "r": half_len * 0.7 + 30.0})
	if terrain_r > 0.0: spots.append(Vector3(ctr.x, ctr.y, terrain_r))
	var vo: Node = _cs("world/OcclusionArea.cs")
	vo.set("Size", Vector2(half_len * 2.0, 110.0)); vo.set("Db", -8.0)
	_add(parent, vo, "Occlusion", Vector3(p0.x, 0, p0.z), _yaw_of(t))
	if church:
		var ch: Node = _cs("world/Building.cs")
		ch.set("SizeM", Vector3(11, 9, 24)); ch.set("RoofHeightM", 5.0); ch.set("WallColor", Color(0.74, 0.72, 0.66)); ch.set("RoofColor", Color(0.30, 0.30, 0.34))
		var cp := p0 + n * 30.0 + t * 25.0
		houses.append(Vector2(cp.x, cp.z)); houses.append(Vector2(cp.x, cp.z) + Vector2(t.x, t.z) * 14.0); houses.append(Vector2(cp.x, cp.z) - Vector2(t.x, t.z) * 14.0)
		_add(parent, ch, "Church", cp, _yaw_of(t) + 90.0)
	if cross:
		var lane := _road("Lane_" + nm, [p0 - n * 110.0, p0 - n * 40.0 + t * 6.0, p0 + n * 40.0 - t * 6.0, p0 + n * 110.0], 4.5, Color(0.58, 0.51, 0.39))
		_row(parent, "Lane_" + nm, ctr, 100.0, 26.0, fill * 0.85)
	_row(parent, rn, ctr, half_len, 26.0, fill)

func _farm(rn: String, off: float, side: int) -> void:
	var c: Curve3D = roads[rn].curve
	var p := c.sample_baked(off)
	var t := (c.sample_baked(off + 4.0) - c.sample_baked(max(off - 4.0, 0.0))).normalized()
	var n := Vector3(-t.z, 0, t.x) * side
	var pos := p + n * rng.randf_range(38, 55)
	var p2 := Vector2(pos.x, pos.z)
	if _near_settlement(p2, 120.0) or _near_road(p2, 25.0): return
	var parent := lvl.get_node("Village")
	if not _house(parent, pos, _yaw_of(t)): return
	var nb := 1 + rng.randi() % 2
	for k in nb:
		var bp := pos + t * (20.0 + k * 22.0) * (1 if k % 2 == 0 else -1) + n * rng.randf_range(-3, 6)
		var bpv := Vector2(bp.x, bp.z)
		if _near_road(bpv, 12.0): continue
		houses.append(bpv)
		n_house += 1
		var barn: Node = _cs("world/Building.cs")
		barn.set("SizeM", Vector3(rng.randf_range(16, 24), 6.0, rng.randf_range(10, 14))); barn.set("RoofHeightM", 3.5)
		barn.set("WallColor", Color(0.52, 0.34, 0.24)); barn.set("RoofColor", Color(0.32, 0.24, 0.20))
		_add(parent, barn, "Farm_%03d" % n_house, bp, _yaw_of(t) + rng.randf_range(-6, 6))
	_road("Track_%03d" % roads.size(), [pos - n * 9.0, (pos + p) * 0.5 + t * rng.randf_range(-6, 6), p], 3.0, Color(0.50, 0.44, 0.31))

func _wood(parent: Node, c: Vector2, hx: float, hz: float, yaw: float, density: float) -> void:
	var fo: Node = _cs("world/Forest.cs")
	fo.set("Size", Vector2(hx * 2.0, hz * 2.0)); fo.set("Db", -12.0); fo.set("Seed", rng.randi() % 100000)
	fo.set("TreesPer100m2", density)
	woods.append({"c": c, "hx": hx, "hz": hz, "yaw": yaw})
	_add(parent, fo, "Forest_%03d" % woods.size(), Vector3(c.x, 0, c.y), yaw)

func _make_level(res: Dictionary) -> void:
	lvl = load(S + "sim/Battle.cs").new()
	lvl.name = "Level01"
	lvl.set("SupplySettingsRes", res["supply_settings"])

	# environment and light
	var we := WorldEnvironment.new()
	var env := Environment.new()
	var sky := Sky.new(); sky.sky_material = ProceduralSkyMaterial.new()
	env.background_mode = Environment.BG_SKY; env.sky = sky
	env.ambient_light_source = Environment.AMBIENT_SOURCE_SKY
	env.tonemap_mode = Environment.TONE_MAPPER_FILMIC; env.ambient_light_energy = 0.45
	env.fog_enabled = true; env.fog_light_color = Color(0.70, 0.76, 0.82); env.fog_density = 0.00003
	we.environment = env
	_add(lvl, we, "WorldEnvironment")
	var sun := DirectionalLight3D.new()
	sun.shadow_enabled = true; sun.directional_shadow_max_distance = 500.0; sun.light_energy = 0.9
	_add(lvl, sun, "Sun", Vector3(0, 300, 0)); sun.rotation_degrees = Vector3(-48, -35, 0)

	# core nodes (Battle looks these up by name)
	var terr: Node = _add(lvl, _cs("world/Terrain.cs"), "Terrain"); terr.set("HillAmplitudeM", 58.0); terr.set("ValleyDepthM", 55.0)
	var snd: Node = _add(lvl, load(S + "sim/SoundSystem.cs").new(), "SoundSystem")
	snd.set("Settings", res["sound_settings"])
	var horde: Node = _add(lvl, load(S + "sim/Horde.cs").new(), "Horde")
	horde.set("Stats", res["zombie_stats"])
	_add(lvl, Node3D.new(), "Trenches")

	var village := _add(lvl, Node3D.new(), "Village")
	var roads_n := _add(lvl, Node3D.new(), "Roads")
	var forests := _add(lvl, Node3D.new(), "Forests")
	var fields := _add(lvl, Node3D.new(), "Fields")
	var hedges := _add(lvl, Node3D.new(), "Hedgerows")
	var spawners := _add(lvl, Node3D.new(), "ZombieSpawners")
	var units := _add(lvl, Node3D.new(), "Units")

	# ---- highways (A: west-east, B: north-south) and secondary roads
	var HW := Color(0.62, 0.55, 0.42); var SEC := Color(0.58, 0.51, 0.39)
	_road("Hwy_A_EastWest", [Vector3(-5000, 0, -320), Vector3(-4400, 0, -250), Vector3(-3800, 0, -120), Vector3(-3100, 0, 40), Vector3(-2400, 0, 150), Vector3(-1700, 0, 110), Vector3(-1000, 0, 70), Vector3(-300, 0, 55), Vector3(0, 0, 40), Vector3(300, 0, 70), Vector3(1100, 0, 20), Vector3(1900, 0, -110), Vector3(2600, 0, -250), Vector3(3300, 0, -190), Vector3(3900, 0, -100), Vector3(4500, 0, 60), Vector3(5000, 0, 200)], 7.0, HW)
	_road("Hwy_B_NorthSouth", [Vector3(-90, 0, -5000), Vector3(-60, 0, -4400), Vector3(-30, 0, -3600), Vector3(20, 0, -2900), Vector3(40, 0, -2200), Vector3(10, 0, -1400), Vector3(12, 0, -300), Vector3(0, 0, 0), Vector3(15, 0, 300), Vector3(40, 0, 900), Vector3(60, 0, 1400), Vector3(90, 0, 2100), Vector3(120, 0, 2800), Vector3(60, 0, 3600), Vector3(-20, 0, 4300), Vector3(-80, 0, 5000)], 7.0, HW)
	var A := "Hwy_A_EastWest"; var B := "Hwy_B_NorthSouth"
	_road("S1_Lindenau", [_pt([A, Vector3(-3000, 0, 60)]), Vector3(-3300, 0, 900), Vector3(-3050, 0, 1800), Vector3(-2900, 0, 2300), Vector3(-2500, 0, 3000), Vector3(-2400, 0, 3900), Vector3(-2350, 0, 5000)], 5.5, SEC)
	_road("S2_Nordburg_West", [_pt([B, Vector3(20, 0, -2900)]), Vector3(-700, 0, -2800), Vector3(-1500, 0, -2500), Vector3(-2300, 0, -2300), Vector3(-3000, 0, -1700), Vector3(-3600, 0, -1000), _pt([A, Vector3(-3800, 0, -120)])], 5.5, SEC)
	_road("S3_Ostend_North", [_pt([A, Vector3(3300, 0, -190)]), Vector3(3150, 0, -900), Vector3(2900, 0, -1500), Vector3(2900, 0, -2100), Vector3(3200, 0, -2900), Vector3(3700, 0, -3700), Vector3(3750, 0, -4300), Vector3(3800, 0, -5000)], 5.5, SEC)
	_road("S4_South_East", [_pt([B, Vector3(90, 0, 2100)]), Vector3(900, 0, 2000), Vector3(1700, 0, 1900), Vector3(2500, 0, 1600), Vector3(3300, 0, 1900), Vector3(3900, 0, 2500), Vector3(4400, 0, 3400), Vector3(5000, 0, 3800)], 5.5, SEC)
	_road("S5_Central_NorthEast", [_pt([B, Vector3(10, 0, -1400)]), Vector3(600, 0, -1800), Vector3(1300, 0, -2200), Vector3(1800, 0, -3000), Vector3(1700, 0, -3600), Vector3(1900, 0, -4300), Vector3(1700, 0, -5000)], 5.5, SEC)
	_road("S6_Southwest", [_pt([B, Vector3(60, 0, 1400)]), Vector3(-700, 0, 1900), Vector3(-1300, 0, 2400), Vector3(-1400, 0, 2750), Vector3(-1900, 0, 3500), Vector3(-1700, 0, 4200), Vector3(-2000, 0, 5000)], 5.5, SEC)
	_road("S7_Alder_South", [_pt([A, Vector3(-2400, 0, 150)]), Vector3(-2200, 0, 700), Vector3(-1800, 0, 1300), _pt(["S6_Southwest", Vector3(-1300, 0, 2400)])], 4.5, SEC)
	_road("S8_West_North", [_pt([A, Vector3(-4400, 0, -250)]), Vector3(-4200, 0, -1200), Vector3(-4100, 0, -2200), Vector3(-4200, 0, -2600), Vector3(-4500, 0, -3600), Vector3(-4400, 0, -5000)], 4.5, SEC)
	_road("S10_Ostend_South", [_pt([A, Vector3(3900, 0, -100)]), Vector3(4100, 0, 600), Vector3(4150, 0, 1600), Vector3(4100, 0, 2500), _pt(["S4_South_East", Vector3(4000, 0, 2650)])], 4.5, SEC)
	_road("S11_North_Link", [_pt([B, Vector3(-30, 0, -3600)]), Vector3(900, 0, -3900), _pt(["S5_Central_NorthEast", Vector3(1700, 0, -3600)])], 4.5, SEC)
	_road("S13_South_Link", [_pt([B, Vector3(120, 0, 2800)]), Vector3(1000, 0, 3300), Vector3(1900, 0, 3600), Vector3(2100, 0, 4250), Vector3(2300, 0, 5000)], 4.5, SEC)

	# ---- settlements: villages (cross lane + church) and hamlets
	_settlement("Central", B, Vector2(0, 40), 190.0, true, false, 0.0)
	_row(village.get_node("Central"), A, Vector2(0, 40), 170.0, 26.0, 0.9)
	_settlement("Westheim", A, Vector2(-3900, -110), 150.0, true, true, 240.0)
	_settlement("Alder", A, Vector2(-2400, 150), 130.0, false, true, 220.0)
	_settlement("Nordburg", B, Vector2(30, -2550), 150.0, true, true, 240.0)
	_settlement("Sudhof", B, Vector2(90, 2400), 150.0, true, true, 240.0)
	_settlement("Ostend", A, Vector2(3500, -190), 150.0, true, true, 240.0)
	_settlement("Kreuz", "S3_Ostend_North", Vector2(2900, -2100), 140.0, true, true, 230.0)
	_settlement("Lindenau", "S1_Lindenau", Vector2(-2900, 2300), 140.0, true, true, 230.0)
	var hamlets := [["Hamlet_1", "S2_Nordburg_West", Vector2(-1500, -2500)], ["Hamlet_2", "S4_South_East", Vector2(1700, 1900)], ["Hamlet_3", "S6_Southwest", Vector2(-1400, 2750)], ["Hamlet_4", "S5_Central_NorthEast", Vector2(1700, -3600)], ["Hamlet_5", "S10_Ostend_South", Vector2(4100, 2500)], ["Hamlet_6", "S8_West_North", Vector2(-4200, -2600)], ["Hamlet_7", "S3_Ostend_North", Vector2(3750, -4000)], ["Hamlet_8", "S13_South_Link", Vector2(2100, 4250)]]
	for h in hamlets:
		_settlement(h[0], h[1], h[2], 75.0, false, false, 130.0, 0.75)
	var n_settle_houses := n_house

	# ---- isolated farmsteads along the secondary roads
	var sec_names := []
	for k in roads.keys():
		if k.begins_with("S"): sec_names.append(k)
	for i in 70:
		var rn: String = sec_names[rng.randi() % sec_names.size()]
		var L: float = roads[rn].curve.get_baked_length()
		_farm(rn, rng.randf_range(80.0, L - 80.0), 1 if rng.randf() < 0.5 else -1)

	# ---- woods: irregular blobs made of overlapping rotated rectangles
	var centers := []
	var tries := 0
	while centers.size() < 38 and tries < 600:
		tries += 1
		var c := Vector2(rng.randf_range(-4600, 4700), rng.randf_range(-4700, 4700))
		if c.x < -4000 and abs(c.y) < 900: continue          # keep the landing zone open
		if _near_settlement(c, 260.0): continue
		var ok := true
		for o in centers:
			if c.distance_to(o) < 650.0: ok = false
		if not ok: continue
		centers.append(c)
		var massif := centers.size() <= 4
		var lobes := (6 + rng.randi() % 4) if massif else (2 + rng.randi() % 4)
		for l in lobes:
			var sc := 1.4 if massif else 1.0
			var hx := rng.randf_range(80, 200) * sc; var hz := rng.randf_range(55, 130) * sc
			var lc := c + Vector2(rng.randf_range(-1, 1), rng.randf_range(-1, 1)) * (350.0 if massif else 200.0)
			var yaw := rng.randf_range(0, 180)
			if abs(lc.x) > 4850 or abs(lc.y) > 4850: continue
			if lc.x - hx < -4000 and abs(lc.y) < 950: continue
			if _near_settlement(lc, hx + 40.0): continue
			if _road_hits_rect(lc, hx, hz, yaw, 14.0): continue
			_wood(forests, lc, hx, hz, yaw, 1.7)

	# ---- tree lines beside secondary roads
	var lines := 0
	tries = 0
	while lines < 26 and tries < 400:
		tries += 1
		var rn2: String = sec_names[rng.randi() % sec_names.size()]
		var cv: Curve3D = roads[rn2].curve
		var Lr := cv.get_baked_length()
		var off := rng.randf_range(100.0, Lr - 100.0)
		var p := cv.sample_baked(off)
		var t := (cv.sample_baked(off + 4.0) - cv.sample_baked(off - 4.0)).normalized()
		var n := Vector3(-t.z, 0, t.x) * (1 if rng.randf() < 0.5 else -1)
		var len := rng.randf_range(90, 220)
		var c2 := p + n * 10.0 + t * len * 0.5
		var c2v := Vector2(c2.x, c2.z)
		if _near_settlement(c2v, len * 0.5) or _road_hits_rect(c2v, len * 0.5, 4.5, _yaw_of(t), 3.0) or abs(c2.x) > 4900 or abs(c2.z) > 4900: continue
		_wood(forests, c2v, len * 0.5, 4.5, _yaw_of(t), 1.8)
		lines += 1

	# ---- fields and hedgerows, thick around settlements and thinning out with distance
	var crops := [Color(0.50, 0.62, 0.24), Color(0.68, 0.64, 0.28), Color(0.42, 0.55, 0.22), Color(0.58, 0.46, 0.28), Color(0.74, 0.70, 0.36), Color(0.34, 0.50, 0.24), Color(0.64, 0.52, 0.30)]
	var fid := 0
	var gz := -4950.0
	while gz < 4950.0:
		var gx := -4950.0
		var bh := rng.randf_range(170, 260)
		while gx < 4950.0:
			var bw := rng.randf_range(190, 300)
			var c := Vector2(gx + bw * 0.5, gz + bh * 0.5)
			gx += bw
			var dmin := 1e9
			for s in sett:
				dmin = min(dmin, c.distance_to(s.pos) - s.r)
			if dmin < 40.0: continue
			var prob: float = clamp(0.9 - (dmin - 120.0) / 1000.0, 0.03, 0.9)
			if rng.randf() > prob: continue
			if c.x < -4300 and abs(c.y) < 1000: continue
			var w := bw - 18.0; var h := bh - 18.0
			if _road_hits_rect(c, w * 0.5, h * 0.5, 0.0, 8.0): continue
			var bad := false
			for q in [c, c + Vector2(w * 0.5, h * 0.5), c + Vector2(-w * 0.5, h * 0.5), c + Vector2(w * 0.5, -h * 0.5), c + Vector2(-w * 0.5, -h * 0.5)]:
				if _in_wood(q, 14.0) or abs(q.x - _stream_x(q.y)) < 30.0: bad = true
			if bad: continue
			fid += 1
			var fp: Node = _cs("world/FieldPatch.cs")
			fp.set("SizeM", Vector2(w, h)); fp.set("CropColor", crops[rng.randi() % crops.size()])
			_add(fields, fp, "Field_%03d" % fid, Vector3(c.x, 0, c.y))
			var cs := [Vector3(c.x - w / 2, 0, c.y - h / 2), Vector3(c.x + w / 2, 0, c.y - h / 2), Vector3(c.x + w / 2, 0, c.y + h / 2), Vector3(c.x - w / 2, 0, c.y + h / 2)]
			var start := rng.randi() % 4
			var pts := []
			for k in 4: pts.append(cs[(start + k) % 4])   # 3 sides: one side is left open as a gate
			_path(hedges, "world/Hedgerow.cs", "Hedge_%03d" % fid, pts, false)
		gz += bh

	terr.set("FlatSpots", spots)

	# ---- zombies: spread over the map east of x = -3000 spaced evenly, awake, wandering (a slight lean toward the safe west edge), with more walking in from the north, south and east edges
	var zs: Node = _cs("world/ZombieSpawner.cs")
	zs.set("Shape", 1); zs.set("RectSizeM", Vector2(8000, 10000)); zs.set("Count", 50000); zs.set("Seed", 100)
	zs.set("Trickle", false); zs.set("Clustered", false)
	zs.set("DistortM", 130.0); zs.set("WestFadeM", 1600.0)
	zs.set("InflowPerMinute", 1000.0)
	_add(spawners, zs, "Spawner_Map", Vector3(1000, 0, 0))

	# ---- player units start at the safe (west) edge, facing east (yaw -90 degrees), and have to be advanced inward
	for i in 6:
		var sq: Node = _cs("units/RifleSquad.cs")
		sq.set("UnitName", "Squad %d" % (i + 1)); sq.set("Stats", res["stats_rifle"])
		sq.set("SoldierCount", 200); sq.set("Ranks", 4); sq.set("SpacingM", 1.5)
		_add(units, sq, "Squad_%d" % (i + 1), Vector3(-4700, 0, -250 + i * 100), -90)
	for i in 4:
		var mg: Node = _cs("units/MgTeam.cs")
		mg.set("UnitName", "MG %d" % (i + 1)); mg.set("Stats", res["stats_mg"]); mg.set("SoldierCount", 4)
		_add(units, mg, "MG_%d" % (i + 1), Vector3(-4670, 0, -190 + i * 125), -90)
	for bi in 2:
		var bat := _add(units, Node3D.new(), "Battery_%s" % ["A", "B"][bi], Vector3(-4930, 0, -120 + bi * 240))
		for g in 4:
			var gun: Node = _cs("units/ArtilleryGun.cs")
			gun.set("UnitName", "%s%d" % [["A", "B"][bi], g + 1]); gun.set("Stats", res["stats_gun"]); gun.set("SoldierCount", 6)
			_add(bat, gun, "Gun_%d" % (g + 1), Vector3(0, 0, -30 + g * 20), -90)
	var truck_at := [Vector3(-4890, 0, -20), Vector3(-4890, 0, 20), Vector3(-4890, 0, -40), Vector3(-4890, 0, 40), Vector3(-4906, 0, -20), Vector3(-4906, 0, 20)]
	for i in truck_at.size():
		var truck: Node = _cs("units/SupplyTruck.cs")
		truck.set("UnitName", "Truck %d" % (i + 1)); truck.set("Stats", res["stats_truck"]); truck.set("SoldierCount", 2)
		_add(units, truck, "Truck_%d" % (i + 1), truck_at[i], -90)
	for i in 6:
		var team: Node = _cs("units/SupplyTeam.cs")
		team.set("UnitName", "Team %d" % (i + 1)); team.set("Stats", res["stats_team"]); team.set("SoldierCount", 6)
		_add(units, team, "Team_%d" % (i + 1), Vector3(-4860, 0, -50 + i * 20), -90)

	# ---- supply depot between the batteries, at the safe edge; trucks start within its reach
	_add(lvl, _cs("world/SupplyDepot.cs"), "SupplyDepot", Vector3(-4930, 0, 0), -90)

	# camera + HUD
	var rig: Node = load(S + "ui/RtsCamera.cs").new()
	_add(lvl, rig, "CameraRig", Vector3(-4600, 0, 0))
	rig.set("StartYawDeg", -90.0); rig.set("StartDistance", 500.0)
	var cam := Camera3D.new(); cam.far = 30000.0; cam.near = 0.5; cam.current = true
	_add(rig, cam, "Camera3D")
	_add(lvl, load(S + "ui/PlayerController.cs").new(), "Player")

	var ps := PackedScene.new()
	var err := ps.pack(lvl)
	print("pack: ", err)
	err = ResourceSaver.save(ps, "res://scenes/levels/level_01.tscn")
	print("saved level: ", err, "  buildings: ", n_house, " (settlements ", n_settle_houses, ")  roads: ", roads.size(), "  woods: ", woods.size(), "  fields: ", fid)
