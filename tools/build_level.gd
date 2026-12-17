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
	d["zombie_stats"] = _save(_cs("data/ZombieStats.cs"), "res://data/zombie_stats.tres")

	var u: Object = _cs("data/UnitStats.cs")
	u.set("DisplayName", "Rifleman (Gewehr 98)"); u.set("Tint", Color(0.42, 0.45, 0.36))
	u.set("RangeM", 450.0); u.set("ShotsPerMinute", 12.0); u.set("RatePerSoldier", true)
	u.set("HitChanceNear", 0.30); u.set("HitChanceFar", 0.03); u.set("FireSound", d["snd_squad"])
	d["stats_rifle"] = _save(u, "res://data/stats_rifleman.tres")

	u = _cs("data/UnitStats.cs")
	u.set("DisplayName", "MG08 team"); u.set("Tint", Color(0.30, 0.33, 0.30))
	u.set("RangeM", 1200.0); u.set("ShotsPerMinute", 500.0); u.set("RatePerSoldier", false)
	u.set("HitChanceNear", 0.28); u.set("HitChanceFar", 0.05); u.set("FireAreaRadiusM", 60.0); u.set("FireSound", d["snd_mg"])
	d["stats_mg"] = _save(u, "res://data/stats_mg_team.tres")

	u = _cs("data/UnitStats.cs")
	u.set("DisplayName", "Light field gun"); u.set("Tint", Color(0.34, 0.34, 0.30)); u.set("MoveSpeedMps", 1.3)
	u.set("MinRangeM", 300.0); u.set("MaxRangeM", 5500.0); u.set("ReloadS", 6.0); u.set("FlightTimeS", 8.0)
	u.set("ScatterM", 25.0); u.set("BlastRadiusM", 12.0); u.set("BlastKillChance", 0.85)
	u.set("FireSound", d["snd_gun"])   # BurstSound left empty: shell bursts no longer lure zombies (set it to re-enable)
	d["stats_gun"] = _save(u, "res://data/stats_light_gun.tres")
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
func _make_level(res: Dictionary) -> void:
	lvl = load(S + "sim/Battle.cs").new()
	lvl.name = "Level01"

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
	var roads := _add(lvl, Node3D.new(), "Roads")
	var forests := _add(lvl, Node3D.new(), "Forests")
	var fields := _add(lvl, Node3D.new(), "Fields")
	var hedges := _add(lvl, Node3D.new(), "Hedgerows")
	var spawners := _add(lvl, Node3D.new(), "ZombieSpawners")
	var units := _add(lvl, Node3D.new(), "Units")

	# roads
	_path(roads, "world/Road.cs", "Road_Main", [Vector3(-30, 0, -2800), Vector3(10, 0, -1400), Vector3(12, 0, -300), Vector3(0, 0, 0), Vector3(15, 0, 300), Vector3(60, 0, 1400), Vector3(120, 0, 2800)])
	_path(roads, "world/Road.cs", "Road_EastWest", [Vector3(-950, 0, 70), Vector3(-300, 0, 55), Vector3(0, 0, 40), Vector3(300, 0, 70), Vector3(1100, 0, 20), Vector3(2300, 0, -150)])
	_path(roads, "world/Road.cs", "Lane_North", [Vector3(10, 0, -300), Vector3(260, 0, -520), Vector3(700, 0, -740), Vector3(1500, 0, -700)])

	# occlusion for the village itself (negative dB area)
	var vo: Node = _cs("world/OcclusionArea.cs")
	vo.set("Size", Vector2(340, 300)); vo.set("Db", -8.0)
	_add(village, vo, "VillageOcclusion", Vector3(0, 0, 20))

	# houses along the roads
	var house_n := 0
	for z in range(-170, 190, 26):
		for side in [-1, 1]:
			if abs(z) < 20 and side == 1: continue
			house_n += 1
			var b: Node = _cs("world/Building.cs")
			b.set("SizeM", Vector3(rng.randf_range(9, 14), rng.randf_range(4.5, 6.5), rng.randf_range(8, 11)))
			b.set("WallColor", [Color(0.70, 0.64, 0.52), Color(0.62, 0.58, 0.50), Color(0.72, 0.66, 0.56)][rng.randi() % 3])
			_add(village, b, "House_%02d" % house_n, Vector3(side * rng.randf_range(15, 20), 0, z + rng.randf_range(-4, 4)), 90 * (1 if side < 0 else -1) + rng.randf_range(-6, 6))
	for x in range(-140, 130, 28):
		for side in [-1, 1]:
			if abs(x) < 25: continue
			house_n += 1
			var b2: Node = _cs("world/Building.cs")
			b2.set("SizeM", Vector3(rng.randf_range(9, 13), rng.randf_range(4.5, 6.0), rng.randf_range(8, 10)))
			_add(village, b2, "House_%02d" % house_n, Vector3(x, 0, 40 + side * rng.randf_range(15, 19)), rng.randf_range(-5, 5) + (0 if side > 0 else 180))
	var church: Node = _cs("world/Building.cs")
	church.set("SizeM", Vector3(11, 9, 24)); church.set("RoofHeightM", 5.0); church.set("WallColor", Color(0.74, 0.72, 0.66)); church.set("RoofColor", Color(0.30, 0.30, 0.34))
	_add(village, church, "Church", Vector3(48, 0, -45), 90)
	for i in 9:
		var barn: Node = _cs("world/Building.cs")
		barn.set("SizeM", Vector3(rng.randf_range(16, 24), 6.0, rng.randf_range(10, 14))); barn.set("RoofHeightM", 3.5)
		barn.set("WallColor", Color(0.52, 0.34, 0.24))
		var a := rng.randf() * TAU; var r := rng.randf_range(350, 1100)
		_add(village, barn, "Farm_%02d" % i, Vector3(cos(a) * r, 0, sin(a) * r), rng.randf_range(0, 180))

	# forests
	for f in [[Vector3(-260, 0, 430), Vector2(380, 240), 15], [Vector3(420, 0, -360), Vector2(320, 260), -25], [Vector3(-560, 0, -280), Vector2(300, 220), 40], [Vector3(900, 0, 520), Vector2(420, 300), 10]]:
		var fo: Node = _cs("world/Forest.cs")
		fo.set("Size", f[1]); fo.set("Db", -12.0); fo.set("Seed", rng.randi() % 1000)
		_add(forests, fo, "Forest_%d" % forests.get_child_count(), f[0], f[2])

	# fields and hedgerows on a jittered lattice around the village
	var crops := [Color(0.50, 0.62, 0.24), Color(0.68, 0.64, 0.28), Color(0.42, 0.55, 0.22), Color(0.58, 0.46, 0.28), Color(0.74, 0.70, 0.36), Color(0.34, 0.50, 0.24)]
	var fid := 0
	var gz := -1500.0
	while gz < 1500.0:
		var gx := -900.0
		var bh := rng.randf_range(170, 260)
		while gx < 1700.0:
			var bw := rng.randf_range(190, 300)
			var c := Vector2(gx + bw * 0.5, gz + bh * 0.5)
			var near_village := c.length() < 260.0
			var near_road: bool = abs(c.x - 12.0) < 40.0 or abs(c.y - 45.0) < 36.0
			var in_forest := false
			for fo2 in forests.get_children():
				var p: Vector3 = fo2.position
				if abs(c.x - p.x) < 260 and abs(c.y - p.z) < 220: in_forest = true
			if not (near_village or near_road or in_forest) and rng.randf() < 0.88:
				fid += 1
				var w := bw - 18.0; var h := bh - 18.0
				var fp: Node = _cs("world/FieldPatch.cs")
				fp.set("SizeM", Vector2(w, h)); fp.set("CropColor", crops[rng.randi() % crops.size()])
				_add(fields, fp, "Field_%03d" % fid, Vector3(c.x, 0, c.y))
				var cs := [Vector3(c.x - w / 2, 0, c.y - h / 2), Vector3(c.x + w / 2, 0, c.y - h / 2), Vector3(c.x + w / 2, 0, c.y + h / 2), Vector3(c.x - w / 2, 0, c.y + h / 2)]
				var start := rng.randi() % 4
				var pts := []
				for k in 4: pts.append(cs[(start + k) % 4])   # 3 sides: one side is left open as a gate
				_path(hedges, "world/Hedgerow.cs", "Hedge_%03d" % fid, pts, false)
			gx += bw
		gz += bh

	# prepared trenches on the east edge of the village
	var t1 := _path(lvl.get_node("Trenches"), "world/Trench.cs", "Trench_East", [Vector3(235, 0, -270), Vector3(255, 0, -200), Vector3(235, 0, -130), Vector3(255, 0, -60), Vector3(235, 0, 10), Vector3(255, 0, 80), Vector3(235, 0, 150), Vector3(255, 0, 220), Vector3(235, 0, 290)], false)
	t1.set("Depth", 1.0)
	var t2 := _path(lvl.get_node("Trenches"), "world/Trench.cs", "Trench_North", [Vector3(-160, 0, -230), Vector3(-80, 0, -250), Vector3(0, 0, -230), Vector3(80, 0, -250), Vector3(160, 0, -230)], false)
	t2.set("Depth", 1.0)

	# zombie spawners, far from the village
	var sp_i := 0
	for s in [[Vector3(-1600, 0, -2450), 2000], [Vector3(-800, 0, -2300), 2000], [Vector3(0, 0, -2500), 2000], [Vector3(800, 0, -2300), 2000], [Vector3(1600, 0, -2450), 2000]]:
		var zs: Node = _cs("world/ZombieSpawner.cs")
		zs.set("Count", s[1]); zs.set("RadiusM", 160.0); zs.set("Seed", 100 + sp_i)
		_add(spawners, zs, "Spawner_%d" % sp_i, s[0]); sp_i += 1

	# player units. Facing east: yaw -90 degrees.
	for i in 6:
		var sq: Node = _cs("units/RifleSquad.cs")
		sq.set("UnitName", "Squad %d" % (i + 1)); sq.set("Stats", res["stats_rifle"])
		sq.set("SoldierCount", 200); sq.set("Ranks", 4); sq.set("SpacingM", 1.5)
		_add(units, sq, "Squad_%d" % (i + 1), Vector3(175, 0, -250 + i * 100), -90)
	for i in 4:
		var mg: Node = _cs("units/MgTeam.cs")
		mg.set("UnitName", "MG %d" % (i + 1)); mg.set("Stats", res["stats_mg"]); mg.set("SoldierCount", 4)
		_add(units, mg, "MG_%d" % (i + 1), Vector3(205, 0, -190 + i * 125), -90)
	for bi in 2:
		var bat := _add(units, Node3D.new(), "Battery_%s" % ["A", "B"][bi], Vector3(-70, 0, -120 + bi * 240))
		for g in 4:
			var gun: Node = _cs("units/ArtilleryGun.cs")
			gun.set("UnitName", "%s%d" % [["A", "B"][bi], g + 1]); gun.set("Stats", res["stats_gun"]); gun.set("SoldierCount", 6)
			_add(bat, gun, "Gun_%d" % (g + 1), Vector3(0, 0, -30 + g * 20), -90)

	# camera + HUD
	var rig: Node = load(S + "ui/RtsCamera.cs").new()
	_add(lvl, rig, "CameraRig", Vector3(120, 0, 0))
	rig.set("StartYawDeg", -90.0); rig.set("StartDistance", 500.0)
	var cam := Camera3D.new(); cam.far = 30000.0; cam.near = 0.5; cam.current = true
	_add(rig, cam, "Camera3D")
	_add(lvl, load(S + "ui/PlayerController.cs").new(), "Player")

	var ps := PackedScene.new()
	var err := ps.pack(lvl)
	print("pack: ", err)
	err = ResourceSaver.save(ps, "res://scenes/levels/level_01.tscn")
	print("saved level: ", err, "  houses: ", house_n, " fields: ", fid, " nodes: ", lvl.get_child_count())
