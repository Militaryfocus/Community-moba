class_name SideCampPractice
extends Node3D
## Same camp layout and balance data as the test match; owns only local practice.
enum State { GUARD, CHASE, WINDUP, RETURN, DOWN }
const CONFIG: String = "res://data/visual/side_camps.json"

class Mob:
	var art: Node3D
	var home: Vector3
	var center: Vector3
	var hp: float
	var site: int
	var phase: State = State.GUARD
	var timer: float = 0.0
	var cooldown: float = 0.0
	var aim: Vector3 = Vector3.BACK
	var mark: MeshInstance3D
	var gauge: MeshInstance3D

var mobs: Array[Mob] = []
var rules: Dictionary
var haste: float = 0.0
var _fresh: float = 0.0
var _respawn: PackedFloat32Array = [-1.0, -1.0]


func setup(life: MapLife) -> void:
	var decoded: Variant = JSON.parse_string(FileAccess.get_file_as_string(CONFIG))
	if not decoded is Dictionary:
		push_warning("SideCampPractice: missing side camp data")
		return
	rules = decoded
	for c: MapLife.Creature in life.creatures:
		var mob: Mob = Mob.new()
		mob.art = c.art
		mob.home = c.home
		mob.site = 0 if c.home.x < 0.0 else 1
		mob.center = Vector3(c.home.x, 0, 0)
		mob.hp = value("hp")
		c.combat_driven = true
		mob.mark = MeshInstance3D.new()
		mob.mark.material_override = _paint(Color(1.0, 0.26, 0.12, 0.37), true)
		mob.mark.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		mob.mark.mesh = _warning_mesh(Vector3(0, 0, 1))
		add_child(mob.mark)
		mob.mark.hide()
		mob.gauge = MeshInstance3D.new()
		var bar: BoxMesh = BoxMesh.new()
		bar.size = Vector3(0.74, 0.066, 0.026)
		mob.gauge.mesh = bar
		mob.gauge.material_override = _paint(Color("#88b66d") if mob.site == 0 else Color("#5edad5"))
		(mob.gauge.material_override as StandardMaterial3D).billboard_mode = BaseMaterial3D.BILLBOARD_ENABLED
		mob.gauge.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		add_child(mob.gauge)
		mob.gauge.hide()
		mobs.append(mob)


func _paint(col: Color, transparent: bool = false) -> StandardMaterial3D:
	var mat: StandardMaterial3D = StandardMaterial3D.new()
	mat.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	mat.cull_mode = BaseMaterial3D.CULL_DISABLED
	mat.albedo_color = col
	if transparent:
		mat.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	return mat


func value(key: String) -> float:
	return float(rules.get(key, 0.0))


func speed_factor() -> float:
	return value("haste_mult") if haste > 0.0 else 1.0


func reset() -> void:
	haste = 0.0
	_fresh = 0.0
	_respawn = PackedFloat32Array([-1.0,-1.0])
	for m: Mob in mobs:
		_home(m)


func _home(m: Mob) -> void:
	m.hp = value("hp")
	m.phase = State.GUARD
	m.art.position = m.home
	m.art.show()
	m.mark.hide()
	m.gauge.hide()
	m.timer = 0.0
	m.cooldown = 0.0


func reach(from: Vector3, m: Mob) -> float:
	return maxf(0.0, _delta(m.art.global_position, from).length() - value("body_radius"))


func _delta(from: Vector3, to: Vector3) -> Vector3:
	var d: Vector3 = to - from
	d.y = 0.0
	return d


func target(from: Vector3, limit: float) -> Mob:
	var best: Mob = null
	var distance: float = limit + 0.0001
	for m: Mob in mobs:
		if m.phase == State.DOWN or m.phase == State.RETURN or _delta(m.center, from).length() > value("leash_radius"):
			continue
		var d: float = reach(from, m)
		if d < distance:
			best = m
			distance = d
	return best


## Returns applied damage; the final hit receives the individual creature reward.
func hit(m: Mob, amount: float, from: Vector3, player: UnitState) -> float:
	if m == null or amount <= 0.0 or m.phase == State.DOWN or m.phase == State.RETURN or player.is_dead():
		return 0.0
	if _delta(m.center, from).length() > value("leash_radius"):
		return 0.0
	var dmg: float = minf(amount, m.hp)
	m.hp -= dmg
	if m.hp <= 0.0:
		m.phase = State.DOWN
		m.art.hide()
		m.mark.hide()
		m.gauge.hide()
		if m.site == 0:
			player.hp = minf(player.max_hp, player.hp + player.max_hp * value("heal_ratio"))
		else:
			haste = maxf(haste, value("haste_sec"))
		_fresh = 0.62
		var clear: bool = true
		for other: Mob in mobs:
			if other.site == m.site and other.phase != State.DOWN:
				clear = false
		if clear:
			_respawn[m.site] = value("respawn_sec")
	elif m.phase == State.GUARD:
		m.phase = State.CHASE
	return dmg


func step(dt: float, player: Vector3, enabled: bool = true) -> float:
	if not enabled:
		for m: Mob in mobs:
			if m.phase in [State.CHASE, State.WINDUP]:
				m.phase = State.RETURN
				m.mark.hide()
		return 0.0
	haste = maxf(0.0, haste - dt)
	_fresh = maxf(0.0, _fresh - dt)
	for i: int in _respawn.size():
		if _respawn[i] < 0.0:
			continue
		_respawn[i] -= dt
		if _respawn[i] <= 0.0:
			_respawn[i] = -1.0
			for m: Mob in mobs:
				if m.site == i:
					_home(m)
	var damage: float = 0.0
	for m: Mob in mobs:
		damage += _tick_mob(m, player, dt)
	return damage


func _tick_mob(m: Mob, player: Vector3, dt: float) -> float:
	if m.phase == State.DOWN:
		return 0.0
	var p: Vector3 = m.art.position
	var d: Vector3 = _delta(p, player)
	var reach_from_center: float = _delta(m.center, player).length()
	m.cooldown = maxf(0.0, m.cooldown - dt)
	m.gauge.visible = m.phase != State.GUARD or m.hp < value("hp")
	m.gauge.position = p + Vector3(0, 1.16, 0)
	m.gauge.scale.x = maxf(0.01, m.hp / value("hp"))
	match m.phase:
		State.RETURN:
			var back: Vector3 = m.home - p
			if back.length() <= 0.13 or m.timer >= value("return_max_sec"):
				_home(m)
			else:
				m.timer += dt
				_advance(m, back, value("return_speed") * dt)
		State.WINDUP:
			m.timer -= dt
			if m.timer <= 0.0:
				m.mark.hide()
				m.phase = State.CHASE
				m.cooldown = value("recovery_sec")
				if d.length() <= value("bite_range") + RatiborKit.BODY_RADIUS and d.normalized().dot(m.aim) >= cos(deg_to_rad(value("attack_half_deg"))):
					return value("damage")
		State.GUARD, State.CHASE:
			if reach_from_center > value("leash_radius"):
				if m.phase == State.CHASE:
					m.phase = State.RETURN
					m.timer = 0.0
				return 0.0
			if m.phase == State.GUARD and reach_from_center > value("engage_radius"):
				return 0.0
			m.phase = State.CHASE
			if d.length() <= value("bite_range") + RatiborKit.BODY_RADIUS:
				if m.cooldown <= 0.0 and d.length_squared() > 0.0004:
					m.aim = d.normalized()
					m.phase = State.WINDUP
					m.timer = value("windup_sec")
					# Сектор собран один раз вдоль +Z, на замахе только поворачивается (ревью №34).
					m.mark.rotation.y = atan2(m.aim.x, m.aim.z)
					m.mark.position = p + Vector3(0,0.07,0)
					m.mark.show()
				if d.length_squared() > 0.0004:
					m.art.rotation.y = atan2(-d.x, -d.z)
			else:
				_advance(m, d, value("chase_speed") * dt)
	return 0.0


func _advance(m: Mob, dir: Vector3, speed: float) -> void:
	if dir.length_squared() < 0.000001:
		return
	var target_pos: Vector3 = m.art.position + dir.limit_length(speed)
	var from_stone: Vector3 = _delta(m.center, target_pos)
	if from_stone.length_squared() < 1.50 * 1.50:
		# Walk along the stone instead of gliding through the crystal.
		var tangent: Vector3 = Vector3(from_stone.z, 0, -from_stone.x).normalized()
		target_pos = m.art.position + tangent * (speed if tangent.dot(dir) >= 0.0 else -speed)
		from_stone = _delta(m.center, target_pos)
	var edge: Vector3 = from_stone.limit_length(value("leash_radius"))
	m.art.position = m.center + edge
	m.art.rotation.y = lerp_angle(m.art.rotation.y, atan2(-dir.x, -dir.z), 0.22)


func _warning_mesh(facing: Vector3) -> ArrayMesh:
	var st: SurfaceTool = SurfaceTool.new()
	st.begin(Mesh.PRIMITIVE_TRIANGLES)
	var theta: float = atan2(facing.x, facing.z)
	var half: float = deg_to_rad(value("attack_half_deg"))
	var radius: float = value("bite_range") + RatiborKit.BODY_RADIUS
	for i: int in 14:
		var a: float = lerpf(theta - half, theta + half, float(i) / 14.0)
		var b: float = lerpf(theta - half, theta + half, float(i + 1) / 14.0)
		for p: Vector3 in [Vector3.ZERO, Vector3(sin(a),0,cos(a))*radius, Vector3(sin(b),0,cos(b))*radius]:
			st.add_vertex(p)
	return st.commit()
