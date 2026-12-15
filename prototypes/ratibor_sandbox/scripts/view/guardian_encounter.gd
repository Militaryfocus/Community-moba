class_name GuardianEncounter
extends Node3D
## Local practice. Server decides HP, warnings and hit results in the actual online match.
enum Phase { SLEEP, WAKING, WARNING, RECOVERY, DEFEATED }
enum Pattern { SWEEP, SHOCKWAVE }
## Числа — те же, что у Стража сервера (data/balance/strazh.json), копия в секции
## "guardian" файла balance/sandbox.json; tests/run_balance_strings.gd сверяет их
## с серверными (ревью PR #34 п.4). Кольцевая волна — только тренировка, в
## сетевом матче её нет, поэтому по умолчанию выключена (shockwave=false).
static var WAKE_M: float
static var RETURN_M: float
static var SWEEP_M: float
static var SWEEP_HALF: float
static var MAX_HP: float
static var RESPAWN: float
static var SWEEP_WARN: float
static var RECOVER: float
static var DAMAGE: float
static var SHOCKWAVE: bool
const WAVE_INNER: float = 3.02
const WAVE_OUTER: float = 5.85
const WAVE_WARN: float = 1.12
const WAVE_DAMAGE: float = 285.0
const WAKE_TIME: float = 0.72


static func _static_init() -> void:
	var c: Dictionary = SandboxBalance.section("guardian")
	WAKE_M = SandboxBalance.num(c, "lair_radius")
	SWEEP_M = SandboxBalance.num(c, "attack_range")
	RETURN_M = SWEEP_M
	SWEEP_HALF = deg_to_rad(SandboxBalance.num(c, "attack_half_angle_deg"))
	MAX_HP = SandboxBalance.num(c, "hp_max")
	RESPAWN = SandboxBalance.num(c, "respawn_sec")
	SWEEP_WARN = SandboxBalance.num(c, "attack_windup_sec")
	# Цикл как на сервере: следующий замах через attack_cooldown после начала текущего.
	var impact_sec: float = float(c.get("attack_impact_sec", 0.2))
	assert(SandboxBalance.num(c, "attack_cooldown") >= SWEEP_WARN + impact_sec, "guardian: attack_cooldown < windup + impact")
	RECOVER = maxf(0.05, SandboxBalance.num(c, "attack_cooldown") - SWEEP_WARN)
	DAMAGE = SandboxBalance.num(c, "attack_damage")
	SHOCKWAVE = bool(c.get("shockwave", false))

signal impact(at: Vector3, pattern: int)
signal defeated

var phase: Phase = Phase.SLEEP
var pattern: Pattern = Pattern.SWEEP
var hp: float = MAX_HP
var timer: float = 0.0
var heading: float = 0.0
var _aim: Vector3 = Vector3.BACK
var _lost: float = 0.0
var _skeleton: Skeleton3D
var _art: Node3D
var _warning: MeshInstance3D
var _material: StandardMaterial3D
var _hp_frame: MeshInstance3D
var _hp_fill: MeshInstance3D
var _chest: int = -1
var _head: int = -1
var _left: int = -1
var _right: int = -1
var _facing: int = -1
var _blend: float = 0.0


func setup(art: Node3D) -> void:
	_art = art
	if art != null:
		for n: Node in art.find_children("*", "Skeleton3D", true, false):
			_skeleton = n as Skeleton3D
			break
	if _skeleton != null:
		_facing = _skeleton.find_bone("Facing")
		_chest = _skeleton.find_bone("Chest")
		_head = _skeleton.find_bone("Head")
		_left = _skeleton.find_bone("ArmL")
		_right = _skeleton.find_bone("ArmR")
	_warning = MeshInstance3D.new()
	_warning.name = "GroundWarning"
	_warning.position.y = 0.089
	_warning.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	_material = StandardMaterial3D.new()
	_material.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	_material.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	_material.vertex_color_use_as_albedo = true
	_material.cull_mode = BaseMaterial3D.CULL_DISABLED
	_material.render_priority = 2
	_warning.material_override = _material
	add_child(_warning)
	_warning.hide()
	_hp_frame = _bar(Color("#262d2f"), Vector3(1.63, 0.12, 0.025), Vector3(0, 3.13, 0))
	_hp_fill = _bar(Color("#cf8e5c"), Vector3(1.53, 0.065, 0.03), Vector3(0, 3.13, 0.014))
	_hp_frame.hide()
	_hp_fill.hide()


func _bar(color: Color, size: Vector3, offset: Vector3) -> MeshInstance3D:
	var part: MeshInstance3D = MeshInstance3D.new()
	var bar_mesh: BoxMesh = BoxMesh.new()
	bar_mesh.size = size
	part.mesh = bar_mesh
	part.position = offset
	part.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	var mat: StandardMaterial3D = StandardMaterial3D.new()
	mat.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	mat.billboard_mode = BaseMaterial3D.BILLBOARD_ENABLED
	mat.albedo_color = color
	part.material_override = mat
	add_child(part)
	return part


func reset() -> void:
	hp = MAX_HP
	phase = Phase.SLEEP
	pattern = Pattern.SWEEP
	timer = 0.0
	_lost = 0.0
	heading = 0.0
	_blend = 0.0
	if _art != null:
		_art.show()
	_visual(0.0)


func active() -> bool:
	return phase != Phase.SLEEP and phase != Phase.DEFEATED


## Все дальности — до кромки героя, как на сервере (решение №14, ревью PR #34):
## кто достаёт Стража ударом, до того достаёт и его сектор (9,0 до кромки).
func _edge(at: Vector3) -> float:
	return _delta(at).length() - RatiborKit.BODY_RADIUS


func can_be_hit(at: Vector3) -> bool:
	return active() and _edge(at) <= RETURN_M


func wounded(amount: float, attacker: Vector3) -> float:
	if not can_be_hit(attacker):
		return 0.0
	var inflicted: float = minf(hp, maxf(0.0, amount))
	hp -= inflicted
	if hp <= 0.0:
		phase = Phase.DEFEATED
		timer = RESPAWN
		if _art != null:
			_art.hide()
		_visual(0.0)
		defeated.emit()
	return inflicted


func _delta(at: Vector3) -> Vector3:
	var d: Vector3 = at - global_position
	d.y = 0.0
	return d


## Advances one fixed simulation step. A resolved attack returns its damage once.
func advance(dt: float, viewer: Vector3, enabled: bool = true) -> float:
	var damage: float = 0.0
	var delta: Vector3 = _delta(viewer)
	if not enabled or not viewer.is_finite():
		if phase != Phase.DEFEATED:
			phase = Phase.SLEEP
			timer = 0.0
			_lost = 0.0
		_visual(dt)
		return 0.0
	if phase == Phase.DEFEATED:
		timer -= dt
		if timer <= 0.0:
			reset()
		_visual(dt)
		return 0.0
	var reach: float = delta.length()
	var edge: float = reach - RatiborKit.BODY_RADIUS
	if edge > RETURN_M and phase != Phase.SLEEP:
		_lost += dt
		if _lost >= 1.22:
			reset()
	else:
		_lost = 0.0
	if reach > 0.01 and phase in [Phase.WAKING, Phase.SLEEP, Phase.RECOVERY]:
		heading = lerp_angle(heading, atan2(delta.x, delta.z), 1.0 - exp(-dt * 5.5))
	match phase:
		Phase.SLEEP:
			if edge <= WAKE_M:
				phase = Phase.WAKING
				timer = WAKE_TIME
		Phase.WAKING, Phase.RECOVERY:
			timer -= dt
			# Проснувшийся Страж замахивается на всех в дальности удара (9,0 до кромки),
			# а не только в логове: иначе с 6,5–9,0 м его можно бить без ответа (ревью PR #34).
			if timer <= 0.0 and edge <= SWEEP_M:
				_aim = delta.normalized() if reach > 0.01 else Vector3.BACK
				heading = atan2(_aim.x, _aim.z)
				phase = Phase.WARNING
				timer = SWEEP_WARN if pattern == Pattern.SWEEP else WAVE_WARN
				_warning.mesh = _ground_mesh()
		Phase.WARNING:
			timer -= dt
			if timer <= 0.0:
				if _would_hit(delta, edge):
					damage = DAMAGE if pattern == Pattern.SWEEP else WAVE_DAMAGE
				impact.emit(global_position, pattern)
				phase = Phase.RECOVERY
				timer = RECOVER
				if SHOCKWAVE:
					pattern = Pattern.SHOCKWAVE if pattern == Pattern.SWEEP else Pattern.SWEEP
	_visual(dt)
	return damage


func _would_hit(delta: Vector3, reach: float) -> bool:
	if pattern == Pattern.SHOCKWAVE:
		var center: float = reach + RatiborKit.BODY_RADIUS
		return center >= WAVE_INNER and center <= WAVE_OUTER
	return delta.length() > 0.01 and reach <= SWEEP_M and delta.normalized().dot(_aim) >= cos(SWEEP_HALF)


func _ground_mesh() -> ArrayMesh:
	var st: SurfaceTool = SurfaceTool.new()
	st.begin(Mesh.PRIMITIVE_TRIANGLES)
	var start: float = heading - SWEEP_HALF if pattern == Pattern.SWEEP else 0.0
	var end: float = heading + SWEEP_HALF if pattern == Pattern.SWEEP else TAU
	var inner: float = 2.48 if pattern == Pattern.SWEEP else WAVE_INNER
	var outer: float = SWEEP_M if pattern == Pattern.SWEEP else WAVE_OUTER
	for i: int in 38:
		var a: float = lerpf(start, end, float(i) / 38.0)
		var b: float = lerpf(start, end, float(i + 1) / 38.0)
		_sector(st, inner, outer, a, b, Color(1.0, 0.29, 0.14, 0.29))
		_sector(st, outer - 0.12, outer, a, b, Color(1.0, 0.56, 0.29, 0.86))
		_sector(st, inner, inner + 0.10, a, b, Color(1.0, 0.49, 0.25, 0.72))
	var mesh: ArrayMesh = st.commit()
	return mesh


func _sector(st: SurfaceTool, r0: float, r1: float, a: float, b: float, col: Color) -> void:
	var p0: Vector3 = Vector3(sin(a)*r0, 0, cos(a)*r0)
	var p1: Vector3 = Vector3(sin(a)*r1, 0, cos(a)*r1)
	var p2: Vector3 = Vector3(sin(b)*r1, 0, cos(b)*r1)
	var p3: Vector3 = Vector3(sin(b)*r0, 0, cos(b)*r0)
	for p: Vector3 in [p0, p1, p2, p0, p2, p3]:
		st.set_color(col)
		st.set_normal(Vector3.UP)
		st.add_vertex(p)


func _visual(dt: float) -> void:
	if _warning == null:
		return
	_warning.visible = phase == Phase.WARNING
	if _warning.visible:
		var span: float = SWEEP_WARN if pattern == Pattern.SWEEP else WAVE_WARN
		_material.albedo_color.a = lerpf(0.59, 1.0, 1.0 - timer / span)
	var awake: bool = active()
	_hp_frame.visible = awake
	_hp_fill.visible = awake
	_hp_fill.scale.x = maxf(hp / MAX_HP, 0.005)
	_blend = move_toward(_blend, 1.0 if awake else 0.0, dt * 2.25)
	if _skeleton == null:
		return
	var arm: float = 0.0
	if phase == Phase.WARNING:
		var span: float = SWEEP_WARN if pattern == Pattern.SWEEP else WAVE_WARN
		arm = smoothstep(0.0, 0.78, 1.0 - timer / span)
	elif phase == Phase.RECOVERY:
		arm = -0.36 * smoothstep(0.55, RECOVER, timer)
	_pose(_facing, Quaternion(Vector3.UP, heading * _blend))
	_pose(_chest, Quaternion(Vector3.RIGHT, -0.19 * _blend - 0.11 * arm))
	_pose(_head, Quaternion(Vector3.RIGHT, -0.17 * _blend + 0.11 * arm))
	_pose(_left, Quaternion(Vector3.RIGHT, -0.18 * _blend - 0.88 * arm))
	_pose(_right, Quaternion(Vector3.RIGHT, -0.20 * _blend - 1.08 * arm))


func _pose(j: int, rotation: Quaternion) -> void:
	if j >= 0:
		_skeleton.set_bone_pose_rotation(j, rotation)
