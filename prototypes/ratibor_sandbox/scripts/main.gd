extends Node3D
## Песочница: тестовая карта, Ратибор и манекен. Здесь ввод и разбор боя;
## цифры и состояния — в scripts/sim/, внешний вид — в scripts/view/ и scripts/ui/.

const MAP_SIZE: float = 60.0
const CAM_DISTANCE: float = 15.0
const CAM_PITCH_DEG: float = 55.0
const HERO_SPAWN: Vector3 = Vector3(0, 0, 4)
const DUMMY_SPAWN: Vector3 = Vector3(0, 0, -3)
const WALL_LAYER: int = 1

var kit: RatiborKit = RatiborKit.new()
var dummy_sim: DummySim = DummySim.new()
var hero: HeroView
var dummy: DummyView
var hud: Hud
var cam: Camera3D
var sun: DirectionalLight3D

var _cam_focus: Vector3 = Vector3.ZERO
var _spears: Array[SpearProjectile] = []
var _queued_skills: Array[int] = []
var _attack_key: bool = false
var _dummy_was_dead: bool = false
var _hero_was_dead: bool = false
var _was_shielded: bool = false

# Режимы для проверки без телефона: -- --selftest и -- --shot=<путь.png>
var _selftest: bool = false
var _shot_path: String = ""
var _tick: int = 0
var _frames: int = 0
var _bot_move: Vector3 = Vector3.ZERO
var _bot_attack: bool = false
var _log: PackedStringArray = PackedStringArray()


func _ready() -> void:
	for arg: String in OS.get_cmdline_user_args():
		if arg == "--selftest":
			_selftest = true
		elif arg.begins_with("--shot="):
			_shot_path = arg.substr(7)
	_build_world()
	hero = HeroView.new()
	add_child(hero)
	hero.position = HERO_SPAWN
	hero.dash_hit.connect(_on_dash_hit)
	dummy = DummyView.new()
	add_child(dummy)
	dummy.position = DUMMY_SPAWN
	hero.dash_target = dummy
	cam = Camera3D.new()
	cam.physics_interpolation_mode = Node.PHYSICS_INTERPOLATION_MODE_OFF
	cam.fov = 50.0
	add_child(cam)
	_cam_focus = HERO_SPAWN
	_update_camera(1.0)
	hud = Hud.new()
	add_child(hud)
	hud.attack_button.pressed.connect(func() -> void: pass)
	for i: int in hud.skill_buttons.size():
		var idx: int = i
		hud.skill_buttons[i].pressed.connect(func() -> void: _queued_skills.append(idx))
	hud.reset_requested.connect(_reset_all)
	hud.shadows_toggled.connect(_set_shadows)
	hud.set_shadows(sun.shadow_enabled)
	hero.reset_physics_interpolation()
	if _shot_path != "" or _selftest:
		hero.position = Vector3(0, 0, -0.6)
		hero.reset_physics_interpolation()
		_cam_focus = hero.position


func _build_world() -> void:
	var env: Environment = Environment.new()
	env.background_mode = Environment.BG_COLOR
	env.background_color = Color(0.42, 0.55, 0.68)
	env.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	env.ambient_light_color = Color(0.75, 0.8, 0.9)
	env.ambient_light_energy = 0.45
	env.tonemap_mode = Environment.TONE_MAPPER_FILMIC
	env.glow_enabled = true
	env.glow_intensity = 0.6
	var we: WorldEnvironment = WorldEnvironment.new()
	we.environment = env
	add_child(we)
	sun = DirectionalLight3D.new()
	sun.rotation = Vector3(deg_to_rad(-55.0), deg_to_rad(-35.0), 0.0)
	sun.light_energy = 1.1
	sun.light_color = Color(1.0, 0.95, 0.85)
	# Тени по умолчанию выключены на телефоне (слабое железо), включаются кнопкой «Тени».
	sun.shadow_enabled = not OS.has_feature("mobile")
	sun.directional_shadow_max_distance = 40.0
	add_child(sun)
	# Земля 60×60 с сеткой 2 м.
	var img: Image = Image.create_empty(64, 64, false, Image.FORMAT_RGB8)
	img.fill(Color(0.27, 0.36, 0.22))
	for y: int in 64:
		for x: int in 64:
			var n: float = float((x * 7 + y * 13) % 5) * 0.006
			img.set_pixel(x, y, Color(0.27 + n, 0.36 + n, 0.22 + n))
	for i: int in 64:
		img.set_pixel(i, 0, Color(0.2, 0.27, 0.17))
		img.set_pixel(0, i, Color(0.2, 0.27, 0.17))
	img.generate_mipmaps()
	var ground_mat: StandardMaterial3D = Fx.mat(Color.WHITE, 0.0, 0.0, 0.95)
	ground_mat.albedo_texture = ImageTexture.create_from_image(img)
	ground_mat.uv1_scale = Vector3(MAP_SIZE / 2.0, MAP_SIZE / 2.0, 1.0)
	ground_mat.texture_filter = BaseMaterial3D.TEXTURE_FILTER_LINEAR_WITH_MIPMAPS_ANISOTROPIC
	var plane: PlaneMesh = PlaneMesh.new()
	plane.size = Vector2(MAP_SIZE, MAP_SIZE)
	add_child(Fx.mesh_node(plane, ground_mat))
	# Центральная площадка-круг для красоты.
	var pad_mesh: CylinderMesh = CylinderMesh.new()
	pad_mesh.top_radius = 6.0
	pad_mesh.bottom_radius = 6.0
	pad_mesh.height = 0.04
	add_child(Fx.mesh_node(pad_mesh, Fx.mat(Color(0.36, 0.33, 0.28), 0.0, 0.0, 0.95), Vector3(0, 0.02, -1)))
	# Стены по краю карты.
	var stone: StandardMaterial3D = Fx.mat(Color(0.5, 0.48, 0.45), 0.0, 0.0, 0.85)
	var half: float = MAP_SIZE / 2.0
	_add_wall(Vector3(0, 0, -half), Vector3(MAP_SIZE, 2.0, 1.0), stone)
	_add_wall(Vector3(0, 0, half), Vector3(MAP_SIZE, 2.0, 1.0), stone)
	_add_wall(Vector3(-half, 0, 0), Vector3(1.0, 2.0, MAP_SIZE), stone)
	_add_wall(Vector3(half, 0, 0), Vector3(1.0, 2.0, MAP_SIZE), stone)
	# Препятствия.
	_add_wall(Vector3(-8, 0, -4), Vector3(1.2, 1.6, 7.0), stone)
	_add_wall(Vector3(8, 0, 4), Vector3(6.0, 1.6, 1.2), stone)
	_add_wall(Vector3(-14, 0, 12), Vector3(8.0, 1.6, 1.2), stone)
	_add_wall(Vector3(16, 0, -6), Vector3(1.2, 1.6, 9.0), stone)
	var rock_mat: StandardMaterial3D = Fx.mat(Color(0.42, 0.4, 0.38), 0.0, 0.0, 1.0)
	for r: Vector4 in [Vector4(5, 0, 10, 1.4), Vector4(-5, 0, 9, 1.0), Vector4(-18, 0, -14, 2.0), Vector4(20, 0, 16, 1.7), Vector4(3, 0, -14, 1.2), Vector4(-22, 0, 2, 1.5)]:
		_add_rock(Vector3(r.x, r.y, r.z), r.w, rock_mat)
	_add_tower(Vector3(12, 0, -14))


func _add_wall(pos: Vector3, size: Vector3, m: Material) -> void:
	var body: StaticBody3D = StaticBody3D.new()
	body.collision_layer = WALL_LAYER
	body.position = pos + Vector3(0, size.y * 0.5, 0)
	var box: BoxMesh = BoxMesh.new()
	box.size = size
	body.add_child(Fx.mesh_node(box, m))
	var shape: CollisionShape3D = CollisionShape3D.new()
	var bs: BoxShape3D = BoxShape3D.new()
	bs.size = size
	shape.shape = bs
	body.add_child(shape)
	add_child(body)


func _add_rock(pos: Vector3, radius: float, m: Material) -> void:
	var body: StaticBody3D = StaticBody3D.new()
	body.collision_layer = WALL_LAYER
	body.position = pos
	var sphere: SphereMesh = SphereMesh.new()
	sphere.radius = radius
	sphere.height = radius * 1.4
	sphere.radial_segments = 10
	sphere.rings = 5
	var mi: MeshInstance3D = Fx.mesh_node(sphere, m, Vector3(0, radius * 0.35, 0))
	mi.rotation.y = radius
	body.add_child(mi)
	var shape: CollisionShape3D = CollisionShape3D.new()
	var cs: CylinderShape3D = CylinderShape3D.new()
	cs.radius = radius * 0.95
	cs.height = 2.0
	shape.shape = cs
	shape.position.y = 1.0
	body.add_child(shape)
	add_child(body)


func _add_tower(pos: Vector3) -> void:
	var body: StaticBody3D = StaticBody3D.new()
	body.collision_layer = WALL_LAYER
	body.position = pos
	var stone: StandardMaterial3D = Fx.mat(Color(0.55, 0.53, 0.6), 0.0, 0.1, 0.7)
	var base: CylinderMesh = CylinderMesh.new()
	base.top_radius = 1.5
	base.bottom_radius = 1.9
	base.height = 1.0
	body.add_child(Fx.mesh_node(base, stone, Vector3(0, 0.5, 0)))
	var pillar: CylinderMesh = CylinderMesh.new()
	pillar.top_radius = 0.8
	pillar.bottom_radius = 1.1
	pillar.height = 5.0
	body.add_child(Fx.mesh_node(pillar, stone, Vector3(0, 3.5, 0)))
	var cap: CylinderMesh = CylinderMesh.new()
	cap.top_radius = 1.3
	cap.bottom_radius = 0.9
	cap.height = 0.6
	body.add_child(Fx.mesh_node(cap, stone, Vector3(0, 6.3, 0)))
	var crystal: SphereMesh = SphereMesh.new()
	crystal.radius = 0.55
	crystal.height = 1.6
	crystal.radial_segments = 6
	crystal.rings = 2
	body.add_child(Fx.mesh_node(crystal, Fx.mat(Color(0.3, 0.7, 1.0), 4.0), Vector3(0, 7.5, 0)))
	var light: OmniLight3D = OmniLight3D.new()
	light.light_color = Color(0.4, 0.75, 1.0)
	light.light_energy = 2.0
	light.omni_range = 8.0
	light.position = Vector3(0, 7.0, 0)
	body.add_child(light)
	var shape: CollisionShape3D = CollisionShape3D.new()
	var cs: CylinderShape3D = CylinderShape3D.new()
	cs.radius = 1.7
	cs.height = 4.0
	shape.shape = cs
	shape.position.y = 2.0
	body.add_child(shape)
	add_child(body)


func _unhandled_input(event: InputEvent) -> void:
	if event is InputEventKey:
		var k: InputEventKey = event as InputEventKey
		if k.echo:
			return
		match k.physical_keycode:
			KEY_J:
				_attack_key = k.pressed
			KEY_1:
				if k.pressed:
					_queued_skills.append(RatiborKit.SKILL_SPEAR)
			KEY_2:
				if k.pressed:
					_queued_skills.append(RatiborKit.SKILL_DASH)
			KEY_3:
				if k.pressed:
					_queued_skills.append(RatiborKit.SKILL_ULT)
			KEY_R:
				if k.pressed:
					_reset_all()
			KEY_T:
				if k.pressed:
					_set_shadows(not sun.shadow_enabled)
					hud.set_shadows(sun.shadow_enabled)


func _read_move() -> Vector3:
	var v: Vector2 = hud.joystick.output
	var kb: Vector2 = Vector2.ZERO
	if Input.is_physical_key_pressed(KEY_W) or Input.is_physical_key_pressed(KEY_UP):
		kb.y -= 1.0
	if Input.is_physical_key_pressed(KEY_S) or Input.is_physical_key_pressed(KEY_DOWN):
		kb.y += 1.0
	if Input.is_physical_key_pressed(KEY_A) or Input.is_physical_key_pressed(KEY_LEFT):
		kb.x -= 1.0
	if Input.is_physical_key_pressed(KEY_D) or Input.is_physical_key_pressed(KEY_RIGHT):
		kb.x += 1.0
	if kb != Vector2.ZERO:
		v = kb.normalized()
	var m: Vector3 = Vector3(v.x, 0.0, v.y)
	if _bot_move != Vector3.ZERO:
		m = _bot_move
	return m.limit_length(1.0)


func _edge_distance_to_dummy() -> float:
	var d: Vector3 = dummy.global_position - hero.global_position
	d.y = 0.0
	return d.length() - RatiborKit.BODY_RADIUS - DummySim.BODY_RADIUS


func _physics_process(delta: float) -> void:
	_tick += 1
	if _selftest or _shot_path != "":
		_run_script()
	var hero_alive: bool = not kit.state.is_dead()
	if kit.tick(delta):
		hud.toast("Стойкость Рубежа: щит %d" % roundi(kit.state.shield))
		Fx.ring(self, hero.global_position, 1.6, Color(0.45, 0.85, 1.0), 0.5)
		_log.append("passive")
	var move: Vector3 = _read_move()
	var attack_held: bool = hud.attack_button.is_down or _attack_key or _bot_attack
	hero.move_dir = Vector3.ZERO
	if hero_alive and kit.can_act() and not hero.dashing:
		hero.move_dir = move
		if attack_held and move == Vector3.ZERO and not dummy_sim.state.is_dead():
			var edge: float = _edge_distance_to_dummy()
			if edge <= RatiborKit.ATTACK_RANGE:
				hero.face_toward(dummy.global_position)
				var mult: float = kit.try_basic_attack()
				if mult > 0.0:
					_basic_attack(mult)
			elif edge <= RatiborKit.ACQUIRE_RANGE:
				var dir: Vector3 = dummy.global_position - hero.global_position
				dir.y = 0.0
				hero.move_dir = dir.normalized()
	while not _queued_skills.is_empty():
		_cast(_queued_skills.pop_front(), move)
	_step_spears(delta)
	# Манекен.
	var hit: float = dummy_sim.tick(delta, _edge_distance_to_dummy(), hero_alive)
	if hit > 0.0:
		var dealt: float = kit.state.take_damage(hit)
		hero.flash_hit()
		Fx.damage_number(self, hero.global_position + Vector3(0, 2.3, 0), dealt, Color(1.0, 0.35, 0.3))
	_sync_states()


func _basic_attack(mult: float) -> void:
	var cone: bool = mult > 1.0
	hero.play_attack(cone)
	var dmg: float = RatiborKit.ATTACK * mult
	if cone:
		Fx.cone_flash(self, hero.global_position, hero.facing, RatiborKit.CONE_RANGE + RatiborKit.BODY_RADIUS, RatiborKit.CONE_HALF_ANGLE_DEG, Fx.AMBER)
		var to_dummy: Vector3 = dummy.global_position - hero.global_position
		to_dummy.y = 0.0
		var in_cone: bool = rad_to_deg(hero.facing.angle_to(to_dummy.normalized())) <= RatiborKit.CONE_HALF_ANGLE_DEG
		if in_cone and _edge_distance_to_dummy() <= RatiborKit.CONE_RANGE:
			_damage_dummy(dmg, Color(1.0, 0.75, 0.2), true)
	else:
		_damage_dummy(dmg, Color.WHITE, false)
	_log.append("attack%s" % ("_cone" if cone else ""))


func _cast(skill: int, move: Vector3) -> void:
	if not kit.can_cast(skill) or hero.dashing:
		return
	kit.start_cooldown(skill)
	match skill:
		RatiborKit.SKILL_SPEAR:
			_cast_spear()
		RatiborKit.SKILL_DASH:
			var dir: Vector3 = move.normalized() if move.length() > 0.2 else hero.facing
			hero.start_dash(dir)
			_log.append("dash")
		RatiborKit.SKILL_ULT:
			_cast_ult()


func _cast_spear() -> void:
	var dir: Vector3 = hero.facing
	if not dummy_sim.state.is_dead():
		var to_dummy: Vector3 = dummy.global_position - hero.global_position
		to_dummy.y = 0.0
		if to_dummy.length() <= RatiborKit.SPEAR_RANGE + DummySim.BODY_RADIUS:
			dir = to_dummy.normalized()
	hero.facing = dir
	hero.play_cast()
	var s: SpearProjectile = SpearProjectile.new()
	s.direction = dir
	add_child(s)
	s.global_position = hero.global_position + Vector3(0, 1.1, 0) + dir * 0.4
	s.look_at(s.global_position + dir, Vector3.UP)
	s.reset_physics_interpolation()
	_spears.append(s)
	_log.append("spear")


func _step_spears(delta: float) -> void:
	var space: PhysicsDirectSpaceState3D = get_world_3d().direct_space_state
	for s: SpearProjectile in _spears.duplicate():
		var from: Vector3 = s.global_position
		var step: float = minf(RatiborKit.SPEAR_SPEED * delta, RatiborKit.SPEAR_RANGE - s.traveled)
		var to: Vector3 = from + s.direction * step
		var done: bool = s.traveled + step >= RatiborKit.SPEAR_RANGE - 0.001
		# Сначала стены: копьё не пролетает сквозь них, даже если манекен стоит за стеной.
		var q: PhysicsRayQueryParameters3D = PhysicsRayQueryParameters3D.create(from, to, WALL_LAYER)
		var res: Dictionary = space.intersect_ray(q)
		var wall_hit: bool = not res.is_empty()
		if wall_hit:
			to = res["position"]
		# Попадание в манекен: расстояние от (укороченного) отрезка полёта до центра.
		if not dummy_sim.state.is_dead():
			var c: Vector3 = Vector3(dummy.global_position.x, from.y, dummy.global_position.z)
			var closest: Vector3 = Geometry3D.get_closest_point_to_segment(c, from, to)
			if closest.distance_to(c) <= DummySim.BODY_RADIUS + RatiborKit.SPEAR_WIDTH * 0.5:
				_damage_dummy(RatiborKit.spear_damage(), Color(1.0, 0.75, 0.2), true)
				dummy_sim.state.apply_slow(RatiborKit.SPEAR_SLOW, RatiborKit.SPEAR_SLOW_TIME)
				Fx.float_text(self, dummy.global_position + Vector3(0, 3.5, 0), "Замедление −30%", Color(0.5, 0.8, 1.0))
				_log.append("spear_hit")
				_remove_spear(s, closest)
				continue
		if wall_hit:
			_log.append("spear_wall")
			_remove_spear(s, to)
			continue
		s.global_position = to
		s.traveled += step
		if done:
			_remove_spear(s, to)


func _remove_spear(s: SpearProjectile, at: Vector3) -> void:
	_spears.erase(s)
	Fx.burst(self, at, Fx.AMBER, 16, 4.0, 0.06)
	s.trail.emitting = false
	s.global_position = at
	for child: Node in s.get_children():
		if child != s.trail:
			child.queue_free()
	get_tree().create_timer(0.5).timeout.connect(s.queue_free)


func _set_shadows(on: bool) -> void:
	sun.shadow_enabled = on


func _cast_ult() -> void:
	hero.play_ult()
	kit.state.apply_damage_reduction(RatiborKit.ULT_DR, RatiborKit.ULT_DR_TIME)
	Fx.ring(self, hero.global_position, RatiborKit.ULT_RADIUS, Fx.AMBER, 0.45)
	Fx.ring(self, hero.global_position, RatiborKit.ULT_RADIUS * 0.7, Color(1.0, 0.85, 0.4), 0.6)
	hud.toast("Клич Рубежа! −35% урона на 4 с")
	if not dummy_sim.state.is_dead() and hero.global_position.distance_to(dummy.global_position) <= RatiborKit.ULT_RADIUS + DummySim.BODY_RADIUS:
		dummy_sim.state.apply_taunt(RatiborKit.ULT_TAUNT)
		Fx.float_text(self, dummy.global_position + Vector3(0, 3.5, 0), "Провокация!", Color(1.0, 0.6, 0.2))
	_log.append("ult")


func _on_dash_hit(target: Node3D) -> void:
	if target != dummy or dummy_sim.state.is_dead():
		return
	_damage_dummy(RatiborKit.dash_damage(), Color(1.0, 0.75, 0.2), true)
	dummy_sim.state.apply_stun(RatiborKit.DASH_STUN)
	Fx.ring(self, dummy.global_position, 1.3, Color(1.0, 0.95, 0.4), 0.35)
	Fx.float_text(self, dummy.global_position + Vector3(0, 3.8, 0), "Оглушение", Color(1.0, 0.95, 0.4))
	_log.append("dash_hit")


func _damage_dummy(amount: float, color: Color, big: bool) -> void:
	var dealt: float = dummy_sim.damage(amount)
	if dealt <= 0.0:
		return
	dummy.flash_hit()
	Fx.burst(self, dummy.global_position + Vector3(0, 1.4, 0), Color(1.0, 0.85, 0.5), 10, 3.5, 0.05)
	Fx.damage_number(self, dummy.global_position + Vector3(0, 2.4, 0), dealt, color, big)


func _sync_states() -> void:
	var d_dead: bool = dummy_sim.state.is_dead()
	if d_dead != _dummy_was_dead:
		dummy.set_alive(not d_dead)
		if d_dead:
			Fx.burst(self, dummy.global_position + Vector3(0, 1.2, 0), Color(0.85, 0.7, 0.35), 40, 6.0, 0.09)
			hud.toast("Манекен повержен! Вернётся через 3 с")
			_log.append("dummy_dead")
		else:
			Fx.ring(self, dummy.global_position, 1.5, Color.WHITE, 0.4)
			_log.append("dummy_respawn")
		_dummy_was_dead = d_dead
	dummy.set_status(dummy_sim.state.is_stunned(), dummy_sim.state.slow_time > 0.0)
	# Герой: смерть и возрождение.
	var h_dead: bool = kit.state.is_dead()
	if h_dead and not _hero_was_dead:
		hero.cancel_dash()
		hero.set_alive(false)
		hud.toast("Ратибор пал. Возрождение через 3 с")
	if kit.respawned:
		_respawn_hero()
		_log.append("hero_respawn")
	_hero_was_dead = h_dead
	hero.set_aura(kit.state.dr_time > 0.0)
	var shielded: bool = kit.state.shield > 0.0
	if shielded != _was_shielded:
		hero.set_bubble(shielded)
		_was_shielded = shielded


func _respawn_hero() -> void:
	hero.set_alive(true)
	hero.position = HERO_SPAWN
	hero.reset_physics_interpolation()


func _reset_all() -> void:
	kit.reset()
	dummy_sim.reset()
	hero.cancel_dash()
	hero.set_alive(true)
	hero.position = HERO_SPAWN
	hero.facing = Vector3.FORWARD
	hero.reset_physics_interpolation()
	for s: SpearProjectile in _spears:
		s.queue_free()
	_spears.clear()
	_queued_skills.clear()
	_hero_was_dead = false
	_sync_states()
	hud.toast("Сброс")


func _process(delta: float) -> void:
	_update_camera(delta)
	hud.set_fps(Engine.get_frames_per_second())
	hud.set_hero(kit.state.hp, kit.state.max_hp, kit.state.shield)
	for i: int in hud.skill_buttons.size():
		hud.skill_buttons[i].set_cooldown(kit.cooldown_ratio(i), kit.cd_left[i])
	var entries: Array[Dictionary] = []
	if not kit.state.is_dead():
		var hp_pos: Vector3 = hero.interpolated_position() + Vector3(0, 2.5, 0)
		if not cam.is_position_behind(hp_pos):
			entries.append({"pos": cam.unproject_position(hp_pos), "ratio": kit.state.hp_ratio(), "shield": kit.state.shield / kit.state.max_hp / RatiborKit.PASSIVE_SHIELD, "color": Color(0.25, 0.85, 0.35), "status": "−35% урона" if kit.state.dr_time > 0.0 else ""})
	if not dummy_sim.state.is_dead():
		var d_pos: Vector3 = dummy.global_position + Vector3(0, 2.75, 0)
		if not cam.is_position_behind(d_pos):
			var st: PackedStringArray = PackedStringArray()
			if dummy_sim.state.is_stunned():
				st.append("Оглушён")
			if dummy_sim.state.slow_time > 0.0:
				st.append("Замедлен")
			if dummy_sim.state.taunt_time > 0.0:
				st.append("Провокация")
			entries.append({"pos": cam.unproject_position(d_pos), "ratio": dummy_sim.state.hp_ratio(), "shield": 0.0, "color": Color(0.9, 0.25, 0.2), "status": "%d / %d %s" % [roundi(dummy_sim.state.hp), roundi(dummy_sim.state.max_hp), " · ".join(st)]})
	hud.world_bars.entries = entries
	hud.world_bars.queue_redraw()
	_frames += 1
	if _shot_path != "" and _tick >= roundi(2.6 * float(Engine.physics_ticks_per_second)):
		_take_shot()


func _update_camera(delta: float) -> void:
	var target: Vector3 = hero.interpolated_position() if hero != null else Vector3.ZERO
	_cam_focus = _cam_focus.lerp(target, 1.0 - exp(-7.0 * delta))
	var pitch: float = deg_to_rad(CAM_PITCH_DEG)
	var offset: Vector3 = Vector3(0, sin(pitch), cos(pitch)) * CAM_DISTANCE
	cam.global_position = _cam_focus + offset
	cam.look_at(_cam_focus + Vector3(0, 0.6, 0), Vector3.UP)


# --- Проверка без телефона -------------------------------------------------

func _run_script() -> void:
	_bot_move = Vector3.ZERO
	_bot_attack = false
	if _shot_path != "":
		# Для скриншота: пара ударов, копьё и ульта, чтобы были видны эффекты.
		_bot_attack = _tick < roundi(2.0 * float(Engine.physics_ticks_per_second))
		if _frames_at(1.0):
			_queued_skills.append(RatiborKit.SKILL_SPEAR)
		if _frames_at(2.2):
			_queued_skills.append(RatiborKit.SKILL_ULT)
		return
	# Самопроверка: удары, копьё, рывок, ульта, пассивка, убийство и возрождение манекена.
	if _tick < roundi(5.0 * float(Engine.physics_ticks_per_second)):
		_bot_attack = true
	if _frames_at(1.0):
		_queued_skills.append(RatiborKit.SKILL_SPEAR)
	if _frames_at(5.2):
		hero.position = Vector3(0, 0, 3)
		hero.facing = Vector3.FORWARD
		_queued_skills.append(RatiborKit.SKILL_DASH)
	if _frames_at(6.2):
		_queued_skills.append(RatiborKit.SKILL_ULT)
	if _frames_at(6.5):
		kit.state.hp = kit.state.max_hp * 0.39
	if _frames_at(7.0):
		dummy_sim.damage(99999.0)
	if _frames_at(7.5):
		_bot_move = Vector3(1, 0, 0)
	# Копьё в стену: манекен за стеной не должен получить урон.
	if _frames_at(11.0):
		hero.position = Vector3(-11.0, 0, -3)
		hero.reset_physics_interpolation()
		dummy.position = Vector3(-6.85, 0, -3)
		_queued_skills.append(RatiborKit.SKILL_SPEAR)
	if _frames_at(12.0):
		if dummy_sim.state.hp < dummy_sim.state.max_hp:
			_log.append("spear_through_wall")
		dummy.position = DUMMY_SPAWN
	# Смерть и возрождение героя.
	if _frames_at(12.5):
		kit.state.take_damage(99999.0)
	if _frames_at(17.0):
		_finish_selftest()


## Срабатывает ровно в одном физическом тике: целочисленный счётчик, без накопленного float.
func _frames_at(t: float) -> bool:
	return _tick == roundi(t * float(Engine.physics_ticks_per_second))


func _finish_selftest() -> void:
	var need: PackedStringArray = PackedStringArray(["attack", "attack_cone", "spear", "spear_hit", "dash", "dash_hit", "ult", "passive", "dummy_dead", "dummy_respawn", "spear_wall", "hero_respawn"])
	var missing: PackedStringArray = PackedStringArray()
	if _log.has("spear_through_wall"):
		missing.append("NOT spear_through_wall")
	for n: String in need:
		if not _log.has(n):
			missing.append(n)
	print("SELFTEST events: ", _log)
	print("SELFTEST hero hp=%d shield=%d dummy hp=%d frames=%d" % [roundi(kit.state.hp), roundi(kit.state.shield), roundi(dummy_sim.state.hp), _frames])
	if missing.is_empty():
		print("SELFTEST OK")
		get_tree().quit(0)
	else:
		print("SELFTEST FAIL missing: ", missing)
		get_tree().quit(1)


func _take_shot() -> void:
	var path: String = _shot_path
	_shot_path = ""
	await RenderingServer.frame_post_draw
	var img: Image = get_viewport().get_texture().get_image()
	img.save_png(path)
	print("SHOT saved ", path)
	get_tree().quit(0)
