class_name ArenaBattleView3D
extends Node3D
## 3D-вид боя на карте «Рубеж» V4 (арт Dot из песочницы: рельеф, лес, кусты, башни,
## Ядра, Страж). Состояние берёт у ArenaGameClient (снимки + предсказание своего героя).
## Карта лежит в песочнице (scripts/view/map_world.gd); в сборке APK её кладёт
## tools/stage_dev5.sh. Без неё world.gd остаётся на 2D-виде.

const Telegraphs = preload("res://scripts/client/combat_telegraphs.gd")

const MAP_SCRIPT: String = "res://scripts/view/map_world.gd"
## Три уровня обзора (расстояние камеры до героя). По умолчанию средний: по карте 34 x 64 м
## видно около 25 м вглубь и всю ширину поля. Графика та же, меняется только камера.
const CAM_LEVELS: Array[float] = [20.0, 27.0, 36.0]
const CAM_PITCH_DEG: float = 58.0
const CAM_DEFAULT_LEVEL: int = 1
## Ширина поля: камера в портрете подгоняется по ширине, чтобы поле не обрезалось.
const FIELD_WIDTH: float = 34.0
const COLOR_TEAM: Array[Color] = [Color(0.35, 0.65, 1.0), Color(1.0, 0.42, 0.38)]
const COLOR_CAMP_HEAL := Color(0.53, 0.85, 0.43)
const COLOR_CAMP_HASTE := Color(0.45, 0.75, 1.0)

var _client: ArenaGameClient = null
var _map: Node3D = null
var _cam: Camera3D = null
var _focus: Vector3 = Vector3.ZERO
var _hero_focus: Vector3 = Vector3.ZERO
var _overview_target: Vector3 = Vector3.ZERO
var _overview: bool = false
var _zoom_level: int = CAM_DEFAULT_LEVEL
var _sun: DirectionalLight3D = null
## Портрет: множители расстояния по уровням (все разные, каждое нажатие «Обзор» что-то меняет).
const PORTRAIT_FACTORS: Array[float] = [0.9, 1.0, 1.3]
## Дальность теней: не меньше прежних 40 м, растёт с расстоянием камеры — вблизи тени резче,
## вдали покрывают весь кадр. Тени никогда не выключаются.
const SHADOW_MIN: float = 45.0
const SHADOW_MAX: float = 80.0
var _ratibor_avatars: Dictionary[int, ArenaRatiborAvatar] = {}
var _avatar_cues: Dictionary[int, Vector2i] = {}
var _avatar_hits: Dictionary[int, bool] = {}
var _nodes: Dictionary = {}      # id -> Node3D
var _bars: Dictionary = {}       # id -> MeshInstance3D (заполнение полоски hp)
var _stuns: Dictionary = {}      # id -> MeshInstance3D
var _projectiles: Array[MeshInstance3D] = []
var _mats: Dictionary = {}


static func available() -> bool:
	return ResourceLoader.exists(MAP_SCRIPT)


static func to3(p: Vector2) -> Vector3:
	return Vector3(p.x, 0.0, -p.y)


func setup(client: ArenaGameClient) -> void:
	_client = client


func _ready() -> void:
	var env := Environment.new()
	env.background_mode = Environment.BG_COLOR
	env.background_color = Color(0.55, 0.68, 0.78)
	env.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	env.ambient_light_color = Color(0.72, 0.76, 0.82)
	env.ambient_light_energy = 0.53
	env.tonemap_mode = Environment.TONE_MAPPER_FILMIC
	env.glow_enabled = true
	env.glow_intensity = 0.6
	var we := WorldEnvironment.new()
	we.environment = env
	add_child(we)
	_sun = DirectionalLight3D.new()
	var sun: DirectionalLight3D = _sun
	sun.rotation = Vector3(deg_to_rad(-55.0), deg_to_rad(-35.0), 0.0)
	sun.light_energy = 0.97
	sun.light_color = Color(1.0, 0.95, 0.86)
	# Решение Богдана: графику не облегчаем — тени включены и на телефоне.
	sun.shadow_enabled = true
	sun.directional_shadow_max_distance = 80.0 # камера отъехала, тени на всю видимую часть
	add_child(sun)
	var script: Script = load(MAP_SCRIPT)
	_map = script.new() as Node3D
	var map_cfg: Dictionary = _client.map_cfg()
	var trails: Array[Dictionary] = ArenaSidePaths.paths(map_cfg)
	if not trails.is_empty() and _map.has_method("set_forest_trails"):
		_map.call("set_forest_trails", trails, map_cfg.get("brushes", []))
	add_child(_map)
	_cam = Camera3D.new()
	_cam.fov = 50.0
	add_child(_cam)
	_cam.make_current()
	_focus = to3(Vector2(0.0, -24.0))
	_hero_focus = _focus
	_place_camera()


func _mat(c: Color, emissive: bool = false) -> StandardMaterial3D:
	var key: String = c.to_html() + ("e" if emissive else "")
	if _mats.has(key):
		return _mats[key]
	var m := StandardMaterial3D.new()
	m.albedo_color = c
	m.roughness = 0.6
	if emissive:
		m.emission_enabled = true
		m.emission = c
		m.emission_energy_multiplier = 0.8
	_mats[key] = m
	return m


func _mesh(mesh: Mesh, mat: Material, pos: Vector3 = Vector3.ZERO) -> MeshInstance3D:
	var mi := MeshInstance3D.new()
	mi.mesh = mesh
	mi.material_override = mat
	mi.position = pos
	mi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	return mi


func _hp_bar(root: Node3D, id: int, height: float, width: float, color: Color) -> void:
	var bg_mesh := BoxMesh.new()
	bg_mesh.size = Vector3(width + 0.08, 0.16, 0.04)
	root.add_child(_mesh(bg_mesh, _mat(Color(0.08, 0.08, 0.1)), Vector3(0, height, 0)))
	var fill_mesh := BoxMesh.new()
	fill_mesh.size = Vector3(width, 0.11, 0.06)
	var fill: MeshInstance3D = _mesh(fill_mesh, _mat(color, true), Vector3(0, height, 0.01))
	fill.set_meta("w", width)
	root.add_child(fill)
	_bars[id] = fill


## Сектор удара Стража на земле: вдоль локальной +X, поворот по Y = угол из симуляции.
func _strazh_wedge() -> MeshInstance3D:
	var boss: Dictionary = _client.map_cfg().get("strazh_boss", {})
	# + радиус героя: удар засчитывается по кромке тела, подсказка честная (ревью #35).
	var range_m: float = float(boss.get("attack_range", 9.0)) + float(_client.hero_cfg().get("body_radius", 0.6))
	var spread: float = deg_to_rad(float(boss.get("attack_half_angle_deg", 38.0)))
	var verts := PackedVector3Array()
	var steps: int = 24
	for j: int in range(steps):
		var a0: float = lerpf(-spread, spread, float(j) / steps)
		var a1: float = lerpf(-spread, spread, float(j + 1) / steps)
		verts.append(Vector3.ZERO)
		verts.append(Vector3(cos(a1), 0.0, -sin(a1)) * range_m)
		verts.append(Vector3(cos(a0), 0.0, -sin(a0)) * range_m)
	var arrays: Array = []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = verts
	var mesh := ArrayMesh.new()
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	var mat := StandardMaterial3D.new()
	mat.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	mat.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	mat.cull_mode = BaseMaterial3D.CULL_DISABLED
	mat.albedo_color = Color(1.0, 0.68, 0.18, 0.4)
	var mi := MeshInstance3D.new()
	mi.name = "Telegraph"
	mi.mesh = mesh
	mi.material_override = mat
	mi.position = Vector3(0, 0.08, 0)
	mi.visible = false
	var filled := MeshInstance3D.new()
	filled.name = "Fill"
	_strazh_fill = filled
	filled.mesh = mesh
	filled.material_override = mat.duplicate()
	filled.position.y = 0.02
	filled.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	mi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	mi.add_child(filled)
	return mi

# Retired creeps release their nodes by team; reused nodes retain the exact mesh/material.
var _creep_pools: Dictionary[int, Array] = {}
var _creep_teams: Dictionary[int, int] = {}
var _seen_at: Dictionary[int, int] = {}
var _retired: Array[int] = []
var _impact_ages: Dictionary[int, float] = {}
var _fall_ages: Dictionary[int, float] = {}
var _previously_alive: Dictionary[int, bool] = {}
var _kicked: Dictionary[int, bool] = {}
var _kick_snapshot_tick: int = -1
# Ревью #44: узлы отдачи и украшения героя кешируются при _make, без get_node/get_children в кадре.
var _impact_bodies: Dictionary[int, Node3D] = {}
var _hero_decor: Dictionary[int, Array] = {}

var _fill_by_id: Dictionary[int, float] = {}
var _projectile_mesh: SphereMesh
var _projectile_mat: StandardMaterial3D

func _make(e: Dictionary) -> Node3D:
	var id: int = int(e.get("id", 0))
	var kind: int = int(e.get("kind", 0))
	var team: int = int(e.get("team", -1))
	var team_color: Color = COLOR_TEAM[team] if team >= 0 and team < 2 else Color(0.8, 0.8, 0.7)
	if kind == ArenaConstants.KIND_CREEP:
		_creep_teams[id] = team
		var pool: Array = _creep_pools.get(team, [])
		if not pool.is_empty():
			var reused: Node3D = pool.pop_back()
			reused.name = "E%d" % id
			_bars[id] = reused.get_meta("arena_pool_bar")
			return reused
	var root := Node3D.new()
	root.name = "E%d" % id
	match kind:
		ArenaConstants.KIND_HERO:
			var cfg: Dictionary = _client.hero_cfg_of(id)
			var r: float = float(cfg.get("body_radius", 0.6))
			var body_color: Color = Color.from_string(str(cfg.get("color", "")), team_color)
			# dev13: манекен (#47) тоже собран под ImpactBody — отдача и падение (#44) работают и для него.
			var body := Node3D.new()
			body.name = "ImpactBody"
			root.add_child(body)
			var dummy: bool = _client.practice_prediction and id == ArenaPracticeSim.DUMMY
			if dummy:
				var wood := BoxMesh.new()
				wood.size = Vector3(0.20, 1.8, 0.20)
				body.add_child(_mesh(wood, _mat(Color("#633f27")), Vector3(0, 0.9, 0)))
				var crossbar := BoxMesh.new()
				crossbar.size = Vector3(1.7, 0.22, 0.22)
				body.add_child(_mesh(crossbar, _mat(Color("#ba834a")), Vector3(0, 1.38, 0)))
				var torso := CapsuleMesh.new()
				torso.radius = r * 0.7
				torso.height = 1.05
				body.add_child(_mesh(torso, _mat(Color("#daac64")), Vector3(0, 1.22, 0)))
				var bullseye := SphereMesh.new()
				bullseye.radius = 0.23
				bullseye.height = 0.46
				body.add_child(_mesh(bullseye, _mat(team_color), Vector3(0, 1.46, -r * 0.65)))
			elif str(cfg.get("id", "")) == "ratibor":
				var avatar := ArenaRatiborAvatar.new()
				avatar.name = "RatiborAvatar"
				body.add_child(avatar)
				_ratibor_avatars[id] = avatar
			else:
				var cap := CapsuleMesh.new()
				cap.radius = r * 0.85
				cap.height = 1.8
				body.add_child(_mesh(cap, _mat(body_color), Vector3(0, 0.9, 0)))
				var nose := BoxMesh.new()
				nose.size = Vector3(0.22, 0.22, r * 0.9)
				body.add_child(_mesh(nose, _mat(body_color.darkened(0.35)), Vector3(0, 1.25, -r * 0.8)))
			_impact_bodies[id] = body
			var decor: Array[Node3D] = []
			var ring := TorusMesh.new()
			ring.inner_radius = r + 0.05
			ring.outer_radius = r + 0.24
			var ring_node: MeshInstance3D = _mesh(ring, _mat(team_color, true), Vector3(0, 0.06, 0))
			root.add_child(ring_node)
			decor.append(ring_node)
			if id == _client.entity_id():
				var own := TorusMesh.new()
				own.inner_radius = r + 0.3
				own.outer_radius = r + 0.4
				var own_node: MeshInstance3D = _mesh(own, _mat(Color.WHITE, true), Vector3(0, 0.05, 0))
				root.add_child(own_node)
				decor.append(own_node)
			var label := Label3D.new()
			label.text = tr("TRAINING_DUMMY") if dummy else tr(str(cfg.get("name_key", "")))
			label.billboard = BaseMaterial3D.BILLBOARD_ENABLED
			label.font_size = 40
			label.pixel_size = 0.012
			label.outline_size = 10
			label.modulate = team_color.lightened(0.4)
			label.position = Vector3(0, 2.75, 0)
			root.add_child(label)
			decor.append(label)
			_hero_decor[id] = decor
			var stun := TorusMesh.new()
			stun.inner_radius = 0.25
			stun.outer_radius = 0.36
			var sm: MeshInstance3D = _mesh(stun, _mat(Color(1.0, 0.95, 0.3), true), Vector3(0, 3.2, 0))
			sm.visible = false
			root.add_child(sm)
			_stuns[id] = sm
		ArenaConstants.KIND_CREEP:
			var s := SphereMesh.new()
			s.radius = 0.42
			s.height = 0.84
			var creep_body: MeshInstance3D = _mesh(s, _mat(team_color.darkened(0.15)), Vector3(0, 0.42, 0))
			root.add_child(creep_body)
			root.set_meta("arena_creep_mesh", creep_body)
			root.set_meta("arena_creep_regular", creep_body.material_override)
			root.set_meta("arena_creep_blessed", _mat(team_color.lerp(Color("#ffe28f"), 0.44), true))
			_hp_bar(root, id, 1.15, 0.7, team_color)
			var circle := TorusMesh.new()
			circle.inner_radius = 0.51
			circle.outer_radius = 0.58
			var aura: MeshInstance3D = _mesh(circle, _mat(Color("#ffe28f"), true), Vector3(0, 0.10, 0))
			aura.visible = false
			root.add_child(aura)
			root.set_meta("arena_blessing_aura", aura)
			var standard := Node3D.new()
			var pole := CylinderMesh.new()
			pole.top_radius = 0.025
			pole.bottom_radius = 0.025
			pole.height = 1.24
			standard.add_child(_mesh(pole, _mat(Color("#7f653e")), Vector3(0.26, 0.93, 0)))
			var cloth := BoxMesh.new()
			cloth.size = Vector3(0.42, 0.30, 0.035)
			standard.add_child(_mesh(cloth, _mat(team_color.lerp(Color("#ffe28f"), 0.20), true), Vector3(0.45, 1.38, 0)))
			standard.visible = false
			root.add_child(standard)
			root.set_meta("arena_creep_standard", standard)
		ArenaConstants.KIND_TOWER:
			_hp_bar(root, id, 4.6, 1.8, team_color)
			var ruin := CylinderMesh.new()
			ruin.top_radius = 1.2
			ruin.bottom_radius = 1.5
			ruin.height = 0.8
			var rm: MeshInstance3D = _mesh(ruin, _mat(Color(0.18, 0.17, 0.17)), Vector3(0, 0.4, 0))
			rm.name = "Ruin"
			rm.visible = false
			root.add_child(rm)
		ArenaConstants.KIND_CORE:
			_hp_bar(root, id, 4.2, 2.4, team_color)
		ArenaConstants.KIND_STRAZH:
			_hp_bar(root, id, 6.4, 3.0, Color(0.55, 0.85, 0.75))
			root.add_child(_strazh_wedge())
		ArenaConstants.KIND_RIVER_SPIRIT:
			var crystal := PrismMesh.new()
			crystal.size = Vector3(0.8, 1.16, 0.7)
			var body: MeshInstance3D = _mesh(crystal, _mat(Color("#56e4df"), true), Vector3(0, 0.85, 0))
			body.rotation.y = TAU / 8.0
			root.add_child(body)
			var halo := TorusMesh.new()
			halo.inner_radius = 0.46
			halo.outer_radius = 0.62
			root.add_child(_mesh(halo, _mat(Color("#254e83"), true), Vector3(0, 0.10, 0)))
			var title := Label3D.new()
			title.text = tr("BATTLE_RIVER_SPIRIT")
			title.billboard = BaseMaterial3D.BILLBOARD_ENABLED
			title.pixel_size = 0.012
			title.position = Vector3(0, 2.15, 0)
			root.add_child(title)
			_hp_bar(root, id, 1.72, 1.12, Color("#81f9ff"))
		ArenaConstants.KIND_CAMP:
			var sites: Array = _client.map_cfg().get("side_camps", {}).get("sites", [])
			var idx: int = (id - ArenaConstants.CAMP_ID_FIRST) / 2
			var reward: String = str(sites[idx].get("reward", ArenaCampRules.DEFAULT_REWARD)) if idx >= 0 and idx < sites.size() else ArenaCampRules.DEFAULT_REWARD
			var cs := SphereMesh.new()
			cs.radius = 0.48
			cs.height = 0.8
			root.add_child(_mesh(cs, _mat(COLOR_CAMP_HEAL if reward == "heal" else COLOR_CAMP_HASTE), Vector3(0, 0.4, 0)))
			_hp_bar(root, id, 1.2, 0.8, Color(0.9, 0.8, 0.4))
	add_child(root)
	return root


func _collect_avatar_cues(events: Array) -> void:
	_avatar_cues.clear()
	for event: Dictionary in events:
		var actor: int = int(event.actor)
		if not _ratibor_avatars.has(actor):
			continue
		var cue: int = int(event.cue)
		if cue < ArenaSoundWire.ATTACK or cue >= ArenaSoundWire.DEATH:
			continue
		var actor_avatar: ArenaRatiborAvatar = _ratibor_avatars[actor]
		var previous: Vector2i = _avatar_cues.get(actor, Vector2i.ZERO)
		var seq: int = int(event.seq)
		if seq > actor_avatar.last_cue() and seq > previous.y:
			_avatar_cues[actor] = Vector2i(cue, seq)


func _process(delta: float) -> void:
	if _client == null:
		return
	var frame: int = Engine.get_process_frames()
	var kick_seconds: float = ArenaImpactStyle.value("kick_time")
	var fall_seconds: float = ArenaImpactStyle.value("fall_time")
	var snap: Dictionary = _client.last_snapshot()
	var snap_tick: int = int(snap.get("tick", -1))
	_avatar_hits.clear()
	if snap_tick != _kick_snapshot_tick:
		_collect_avatar_cues(snap.get("sound_events", []))
		_kick_snapshot_tick = snap_tick
		# Ревью #44: учитываем каждое событие по seq один раз (а не «максимум seq»),
		# чтобы попадание, раскрытое из тумана позже, тоже давало отдачу.
		var still: Dictionary[int, bool] = {}
		for event: Dictionary in snap.get("combat_events", []):
			var seq: int = int(event.seq)
			still[seq] = true
			if _kicked.has(seq):
				continue
			if not bool(event.get("heal", false)) and float(event.amount) > 0.0:
				_avatar_hits[int(event.target)] = true
			if ArenaCombatReadout.kicks(event) and not _impact_ages.has(int(event.target)):
				_impact_ages[int(event.target)] = kick_seconds
		for seq: int in _kicked.keys():
			if not still.has(seq):
				_kicked.erase(seq)
		for seq: int in still.keys():
			_kicked[seq] = true
	var mine: int = _client.entity_id()
	var entities: Array[Dictionary] = _client.frame_render_entities()
	for e: Dictionary in entities:
		var id: int = int(e.get("id", 0))
		var kind: int = int(e.get("kind", 0))
		_seen_at[id] = frame
		var node: Node3D = _nodes.get(id, null)
		var fresh: bool = node == null
		if _creep_teams.has(id) and int(e.get("team", -1)) != _creep_teams[id]:
			_retire_creep(id)
			node = null
			fresh = true
			_seen_at[id] = frame
		if node == null:
			node = _make(e)
			_nodes[id] = node
		var alive: bool = bool(e.get("alive", true))
		var p: Vector3 = to3(Vector2(e.get("pos", Vector2.ZERO)))
		node.position = p
		if kind == ArenaConstants.KIND_CREEP:
			var rank: int = int(e.get("level", 1))
			var aura: MeshInstance3D = node.get_meta("arena_blessing_aura") as MeshInstance3D
			aura.visible = alive and rank >= ArenaStrazhBlessing.EMPOWERED
			var standard: Node3D = node.get_meta("arena_creep_standard") as Node3D
			standard.visible = alive and rank == ArenaStrazhBlessing.BANNER
			var body_mesh: MeshInstance3D = node.get_meta("arena_creep_mesh") as MeshInstance3D
			var material: Material = node.get_meta("arena_creep_blessed" if aura.visible else "arena_creep_regular") as Material
			if body_mesh.material_override != material:
				body_mesh.material_override = material
			var size: Vector3 = Vector3.ONE * (1.45 if rank == ArenaStrazhBlessing.BANNER else 1.0)
			if node.scale != size:
				node.scale = size
		if kind == ArenaConstants.KIND_RIVER_SPIRIT and _refresh_river_life(node, e):
			fresh = true
			_fill_by_id.erase(id)
		if kind != ArenaConstants.KIND_HERO:
			_impact_ages.erase(id)
		if fresh:
			node.reset_physics_interpolation()
		if kind == ArenaConstants.KIND_HERO:
			var a: float = float(e.get("rot", 0.0))
			node.rotation.y = atan2(-cos(a), sin(a))
			var body: Node3D = _impact_bodies[id]
			var kick: float = maxf(0.0, _impact_ages.get(id, 0.0) - delta)
			if kick > 0.0:
				_impact_ages[id] = kick
			else:
				_impact_ages.erase(id)
			if alive:
				_fall_ages.erase(id)
			elif _previously_alive.get(id, false):
				_fall_ages[id] = 0.0
			_previously_alive[id] = alive
			var falling: bool = not alive and _fall_ages.has(id)
			var age: float = _fall_ages.get(id, 0.0)
			var t: float = clampf((age + delta) / fall_seconds, 0.0, 1.0) if falling else 0.0
			if falling:
				_fall_ages[id] = age + delta
			body.rotation.x = -PI * 0.49 * t * t
			body.position.z = sin(PI * kick / kick_seconds) * ArenaImpactStyle.value("kick_distance")
			if _ratibor_avatars.has(id):
				var avatar: ArenaRatiborAvatar = _ratibor_avatars[id]
				var cue: Vector2i = _avatar_cues.get(id, Vector2i.ZERO)
				body.rotation.x = 0.0 # the skeletal clip itself falls; don't rotate twice
				node.visible = avatar.animate(p, alive, delta, cue.x, cue.y, _avatar_hits.has(id))
			else:
				node.visible = alive or (falling and t < 1.0)
			for deco: Node3D in _hero_decor.get(id, []):
				deco.visible = alive
			if _stuns.has(id):
				(_stuns[id] as MeshInstance3D).visible = alive and float(e.get("stun", 0.0)) > 0.0
			if id == mine:
				_hero_focus = p
		elif kind == ArenaConstants.KIND_TOWER:
			var ruin: Node3D = node.get_node_or_null("Ruin")
			if ruin != null:
				ruin.visible = not alive
		elif kind == ArenaConstants.KIND_STRAZH:
			node.visible = alive
			# Телеграф удара Стража (как сектор в 2D): замах — оранжевый, удар — красный.
			var wedge: MeshInstance3D = node.get_node_or_null("Telegraph")
			var phase: int = (int(e.get("level", 0)) >> ArenaConstants.STRAZH_PHASE_SHIFT) & ArenaConstants.STRAZH_PHASE_MASK
			if wedge != null:
				var warn: bool = alive and (phase == ArenaConstants.STRAZH_WINDUP or phase == ArenaConstants.STRAZH_IMPACT)
				wedge.visible = warn
				if warn:
					wedge.rotation.y = float(e.get("rot", 0.0))
					var tint: Color = Telegraphs.GUARDIAN if phase == ArenaConstants.STRAZH_WINDUP else Telegraphs.HOSTILE
					(wedge.material_override as StandardMaterial3D).albedo_color = Color(tint, 0.24)
					var filled: MeshInstance3D = _strazh_fill if _strazh_fill != null else wedge.get_node("Fill")
					var amount: float = sqrt(Telegraphs.guardian_progress(_client, _client.last_snapshot())) if phase == ArenaConstants.STRAZH_WINDUP else 1.0
					filled.visible = amount > 0.001
					filled.scale = Vector3(maxf(amount, 0.001), 1.0, maxf(amount, 0.001))
					(filled.material_override as StandardMaterial3D).albedo_color = Color(tint, 0.55)
			var art: Variant = _map.get("guardian_art")
			if art is Node3D:
				var sculpt: Node3D = art
				sculpt.visible = alive
				var angle: float = float(e.get("rot", 0.0))
				var lean: float = 0.0
				if phase == ArenaConstants.STRAZH_WINDUP:
					lean = -0.22 * Telegraphs.guardian_progress(_client, _client.last_snapshot())
				elif phase == ArenaConstants.STRAZH_IMPACT:
					lean = 0.13
				sculpt.rotation.x = -sin(angle) * lean
				sculpt.rotation.z = -cos(angle) * lean
		else:
			node.visible = alive
		if _bars.has(id):
			var bar: MeshInstance3D = _bars[id]
			var f: float = clampf(float(e.get("hp", 0.0)) / maxf(1.0, float(e.get("hp_max", 1.0))), 0.0, 1.0)
			var wdt: float = float(bar.get_meta("w", 1.0))
			if _fill_by_id.get(id, -1.0) != f:
				bar.scale.x = maxf(0.001, f)
				bar.position.x = -wdt * 0.5 * (1.0 - f)
				_fill_by_id[id] = f
			if fresh:
				# Переиспользованный крип: полоска не тянется от hp прошлого владельца (Bugbot, #41).
				bar.reset_physics_interpolation()
			bar.visible = alive
	# Permanent entities are hidden in fog and restored with the same node later.
	for id: int in _nodes:
		if _seen_at.get(id, -1) == frame:
			continue
		var hidden: Node3D = _nodes[id]
		if hidden.visible and _ratibor_avatars.has(id):
			_ratibor_avatars[id].reset_visibility()
		hidden.visible = false
		_previously_alive.erase(id)
		_fall_ages.erase(id)
		_impact_ages.erase(id)
		if _creep_teams.has(id):
			_retired.append(id)
	for id: int in _retired:
		_retire_creep(id)
	_retired.clear()
	_draw_projectiles()
	_draw_combat_telegraphs(entities, mine)
	_focus = _overview_target if _overview else _focus.lerp(_hero_focus, clampf(delta * 8.0, 0.0, 1.0))
	_place_camera()


## Номер появления отличает смену берега, даже когда клиент пропустил смерть.
static func _refresh_river_life(node: Node3D, row: Dictionary) -> bool:
	var serial: int = int(row.get("level", 0))
	if int(node.get_meta(&"river_life", -1)) == serial:
		return false
	node.set_meta(&"river_life", serial)
	return true


func _retire_creep(id: int) -> void:
	var team: int = _creep_teams[id]
	if not _creep_pools.has(team):
		_creep_pools[team] = []
	var node: Node3D = _nodes[id]
	node.visible = false
	node.set_meta("arena_pool_bar", _bars[id])
	_creep_pools[team].append(node)
	_nodes.erase(id)
	_bars.erase(id)
	_fill_by_id.erase(id)
	_seen_at.erase(id)
	_creep_teams.erase(id)


func _draw_projectiles() -> void:
	var list: Array = _client.projectiles_view()
	if _projectile_mesh == null and not list.is_empty():
		_projectile_mesh = SphereMesh.new()
		_projectile_mesh.radius = 0.28
		_projectile_mesh.height = 0.56
		_projectile_mat = _mat(Color(1.0, 0.85, 0.35), true)
	while _projectiles.size() < list.size():
		var mi: MeshInstance3D = _mesh(_projectile_mesh, _projectile_mat)
		add_child(mi)
		_projectiles.append(mi)
	for i: int in range(_projectiles.size()):
		var mi: MeshInstance3D = _projectiles[i]
		if i < list.size():
			mi.visible = true
			mi.position = to3(Vector2((list[i] as Dictionary).get("pos", Vector2.ZERO))) + Vector3(0, 1.0, 0)
		else:
			mi.visible = false


## Следующий уровень обзора (кнопка «Обзор»); возвращает номер уровня.
func cycle_zoom() -> int:
	_zoom_level = (_zoom_level + 1) % CAM_LEVELS.size()
	return _zoom_level

func shadow_distance() -> float:
	return _sun.directional_shadow_max_distance if _sun != null else 0.0

func shadows_on() -> bool:
	return _sun != null and _sun.shadow_enabled

func zoom_level() -> int:
	return _zoom_level

func set_overview_target(active: bool, sim_position: Vector2) -> void:
	_overview = active
	_overview_target = to3(sim_position)

func project_hero(sim_position: Vector2, edge_rect: Rect2) -> Vector2:
	var target: Vector3 = to3(sim_position) + Vector3.UP
	if _cam.is_position_behind(target):
		# Perspective projection flips points behind the camera. Use the actual
		# camera-space direction; keep the indicator beyond the inset rectangle.
		var local: Vector3 = _cam.to_local(target)
		var heading: Vector2 = Vector2(local.x, -local.y)
		if heading.is_zero_approx():
			heading = Vector2.DOWN
		return edge_rect.get_center() + heading.normalized() * edge_rect.size.length()
	return _cam.unproject_position(target)

func camera() -> Camera3D:
	return _cam

func _place_camera() -> void:
	if _cam == null:
		return
	# В портрете fov считается по ширине окна, иначе поле 34 м обрезается по бокам.
	var vp: Vector2 = get_viewport().get_visible_rect().size
	_cam.keep_aspect = Camera3D.KEEP_WIDTH if vp.y > vp.x else Camera3D.KEEP_HEIGHT
	var dist: float = CAM_LEVELS[_zoom_level]
	if vp.y > vp.x:
		# Портрет: расстояние, при котором ширина кадра у героя = ширина поля, × PORTRAIT_FACTORS[уровень].
		dist = FIELD_WIDTH / (2.0 * tan(deg_to_rad(_cam.fov * 0.5))) * PORTRAIT_FACTORS[_zoom_level]
	if _sun != null:
		var shadow_dist: float = SHADOW_MAX if vp.y > vp.x else clampf(dist * 2.0, SHADOW_MIN, SHADOW_MAX)
		if not is_equal_approx(_sun.directional_shadow_max_distance, shadow_dist):
			_sun.directional_shadow_max_distance = shadow_dist # только при смене уровня или ориентации
	var pitch: float = deg_to_rad(CAM_PITCH_DEG)
	_cam.position = _focus + Vector3(0, sin(pitch), cos(pitch)) * dist
	_cam.look_at(_focus + Vector3(0, 0.6, 0), Vector3.UP)


## Экранное направление джойстика (x вправо, y вниз) → направление в координатах симуляции:
## камера смотрит от своей базы к врагу, «вверх» на экране = к врагу (+y симуляции).
static func screen_to_sim(v: Vector2) -> Vector2:
	return Vector2(v.x, -v.y)


# Grow-on-demand pools: no meshes are allocated per frame and ground effects
# are separate from the art and its material/shadows.
var _zone_marks: Array[Node3D] = []
# Ревью #49: Fill/Rim кругов и заливка сектора Стража кешируются, без get_node в кадре.
var _zone_fills: Array[MeshInstance3D] = []
var _zone_rims: Array[MeshInstance3D] = []
var _strazh_fill: MeshInstance3D = null
var _tower_beams: Array[MeshInstance3D] = []
var _mark_disc: CylinderMesh
var _mark_rim: TorusMesh
var _beam_mesh: BoxMesh

func _warning_material() -> StandardMaterial3D:
	var m := StandardMaterial3D.new()
	m.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	m.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	return m

func _new_zone_mark() -> Node3D:
	if _mark_disc == null:
		_mark_disc = CylinderMesh.new()
		_mark_disc.top_radius = 1.0
		_mark_disc.bottom_radius = 1.0
		_mark_disc.height = 0.01
		_mark_rim = TorusMesh.new()
		_mark_rim.inner_radius = 0.96
		_mark_rim.outer_radius = 1.0
	var root := Node3D.new()
	root.name = "AreaTelegraph"
	add_child(root)
	var fill := _mesh(_mark_disc, _warning_material(), Vector3.ZERO)
	fill.name = "Fill"
	var rim := _mesh(_mark_rim, _warning_material(), Vector3.ZERO)
	rim.name = "Rim"
	for mark: MeshInstance3D in [fill, rim]:
		mark.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		root.add_child(mark)
	_zone_fills.append(fill)
	_zone_rims.append(rim)
	return root

func _draw_combat_telegraphs(entities: Array[Dictionary], mine: int) -> void:
	var snap: Dictionary = _client.last_snapshot()
	var at: float = Telegraphs.render_tick(_client, snap)
	var team: int = ArenaConstants.TEAM_PLAYER
	var hero_alive: bool = false
	for e: Dictionary in entities:
		if int(e.id) == mine:
			team = int(e.team)
			hero_alive = bool(e.alive)
			break
	var i: int = 0
	for zone: Dictionary in snap.get("telegraphs", []):
		if at >= float(zone.until_tick):
			continue
		if i >= _zone_marks.size():
			_zone_marks.append(_new_zone_mark())
		var mark: Node3D = _zone_marks[i]
		var point: Vector2 = zone.pos
		var radius: float = float(zone.radius)
		mark.position = to3(point) + Vector3.UP * 0.10
		mark.visible = true
		var amount: float = sqrt(Telegraphs.progress(at, float(zone.cast_tick), float(zone.start_tick)))
		var tint: Color = Telegraphs.circle_color(team, zone)
		var fill: MeshInstance3D = _zone_fills[i]
		var rim: MeshInstance3D = _zone_rims[i]
		var fill_r: float = maxf(radius * amount, 0.001)
		fill.scale = Vector3(fill_r, 1.0, fill_r)
		rim.scale = Vector3(radius, 1.0, radius)
		(fill.material_override as StandardMaterial3D).albedo_color = Color(tint, 0.40)
		(rim.material_override as StandardMaterial3D).albedo_color = Color(tint, 0.95)
		i += 1
	for extra: int in range(i, _zone_marks.size()):
		_zone_marks[extra].hide()
	i = 0
	if hero_alive:
		for tower: Dictionary in Telegraphs.tower_marks(entities, mine):
			var point: Vector2 = tower.pos
			var from := to3(point) + Vector3.UP * 2.8
			var to := Vector3(_hero_focus.x, 0.6, _hero_focus.z)
			if i >= _tower_beams.size():
				if _beam_mesh == null:
					_beam_mesh = BoxMesh.new()
					_beam_mesh.size = Vector3(0.07, 0.07, 1.0)
				var beam := _mesh(_beam_mesh, _warning_material(), Vector3.ZERO)
				beam.name = "TowerTargetBeam"
				beam.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
				(beam.material_override as StandardMaterial3D).albedo_color = Color(Telegraphs.HOSTILE, 0.82)
				add_child(beam)
				_tower_beams.append(beam)
			var beam: MeshInstance3D = _tower_beams[i]
			beam.position = (from + to) * 0.5
			beam.look_at(to, Vector3.FORWARD if absf((to - from).normalized().y) > 0.95 else Vector3.UP)
			beam.scale = Vector3(1.0, 1.0, from.distance_to(to))
			beam.show()
			i += 1
	for extra: int in range(i, _tower_beams.size()):
		_tower_beams[extra].hide()
