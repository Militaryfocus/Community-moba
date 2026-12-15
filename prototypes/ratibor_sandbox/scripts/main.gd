extends Node3D
## Песочница: визуальная карта Рубеж V2, Ратибор и манекен. Здесь ввод и разбор боя;
## цифры и состояния — в scripts/sim/, внешний вид — в scripts/view/ и scripts/ui/.

const CAM_DISTANCE: float = 17.0
const CAM_PITCH_DEG: float = 55.0
## Мир Z = −y из MAP.md (см. MapWorld): спавн (0, −24) перед синим Ядром.
const HERO_SPAWN: Vector3 = Vector3(0, 0, 24)
## Манекен на дороге между синими парами башен, (0, −16) в координатах MAP.md.
const DUMMY_SPAWN: Vector3 = Vector3(0, 0, 16)
const WALL_LAYER: int = MapWorld.WALL_LAYER

var kit: RatiborKit = RatiborKit.new()
var dummy_sim: DummySim = DummySim.new()
var hero: HeroView
var dummy: DummyView
var hud: Hud
var guardian: GuardianEncounter
var stones: SanctuaryStones = SanctuaryStones.new()
var camps: SideCampPractice
var cam: Camera3D
var sun: DirectionalLight3D
var prologue: RatiborPrologue
var map_world: MapWorld

var _cam_focus: Vector3 = Vector3.ZERO
var _spears: Array[SpearProjectile] = []
var _queued_skills: Array[int] = []
var _dummy_was_dead: bool = false
var _hero_was_dead: bool = false
var _was_shielded: bool = false

# Режимы для проверки без телефона: -- --selftest и -- --shot=<путь.png>
var _selftest: bool = false
var _shot_path: String = ""
var _shot_at: Vector2 = Vector2(INF, INF)
var _shot_items: bool = false
var _overview: bool = false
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
		elif arg.begins_with("--at="):
			var xy: PackedStringArray = arg.substr(5).split(",")
			if xy.size() == 2:
				_shot_at = Vector2(xy[0].to_float(), xy[1].to_float())
		elif arg == "--items":
			_shot_items = true
		elif arg == "--overview":
			_overview = true
	_build_world()
	hero = HeroView.new()
	add_child(hero)
	hero.position = HERO_SPAWN
	map_world.life.observer = hero
	map_world.forest_art.set_local_viewer(hero)
	guardian = GuardianEncounter.new()
	guardian.name = "GuardianEncounter"
	add_child(guardian)
	guardian.position = MapWorld.w(MapWorld.STRAZH_POS)
	guardian.setup(map_world.guardian_art)
	camps = SideCampPractice.new()
	add_child(camps)
	camps.setup(map_world.life)
	guardian.impact.connect(_guardian_impact)
	guardian.defeated.connect(func() -> void:
		Fx.burst(self, guardian.global_position + Vector3.UP, Color(0.76, 0.94, 0.69), 24, 5.1, 0.08))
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
	hud.reset_requested.connect(_reset_from_input)
	_add_netplay_button()
	hud.shadows_toggled.connect(_set_shadows)
	hud.set_shadows(sun.shadow_enabled)
	hero.reset_physics_interpolation()
	if _shot_path != "" or _selftest:
		hero.position = DUMMY_SPAWN + Vector3(0, 0, 2.4)
		if _shot_at.x != INF:
			hero.position = MapWorld.w(_shot_at)
		hero.reset_physics_interpolation()
		_cam_focus = hero.position
		_update_camera(1.0)
		if _shot_items:
			hud.open_items.call_deferred()
	else:
		prologue = RatiborPrologue.new()
		add_child(prologue)
		prologue.setup(self, DUMMY_SPAWN + Vector3(0, 0, 2.6), HERO_SPAWN)
		prologue.restart_requested.connect(_reset_all)
		prologue.objective_changed.connect(func(attack: bool, spear: bool) -> void:
			hud.attack_button.highlighted = attack
			hud.skill_buttons[RatiborKit.SKILL_SPEAR].highlighted = spear)
		hud.items_panel.visibility_changed.connect(func() -> void:
			prologue.set_items_open(hud.items_panel.visible))


func _build_world() -> void:
	# Keeps fine silhouettes readable without forcing the extra pass on phones.
	if not OS.has_feature("mobile") and DisplayServer.get_name() != "headless":
		get_viewport().msaa_3d = Viewport.MSAA_2X
	var env: Environment = Environment.new()
	env.background_mode = Environment.BG_COLOR
	env.background_color = Color(0.05, 0.09, 0.06)
	env.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	env.ambient_light_color = Color(0.79, 0.90, 1.0)
	env.ambient_light_energy = 0.53
	env.tonemap_mode = Environment.TONE_MAPPER_FILMIC
	env.glow_enabled = true
	env.glow_intensity = 0.6
	var we: WorldEnvironment = WorldEnvironment.new()
	we.environment = env
	add_child(we)
	sun = DirectionalLight3D.new()
	sun.rotation = Vector3(deg_to_rad(-55.0), deg_to_rad(-35.0), 0.0)
	sun.light_energy = 0.97
	sun.light_color = Color(1.0, 0.95, 0.86)
	# Тени по умолчанию выключены на телефоне (слабое железо), включаются кнопкой «Тени».
	sun.shadow_enabled = not OS.has_feature("mobile")
	sun.directional_shadow_max_distance = 40.0
	add_child(sun)
	map_world = MapWorld.new()
	add_child(map_world)


func _unhandled_input(event: InputEvent) -> void:
	if event is InputEventKey:
		var k: InputEventKey = event as InputEventKey
		if k.echo:
			return
		# Пока открыта панель предметов, клавиатура героем не управляет: только I и Esc закрывают её.
		if hud.items_panel.visible:
			if k.pressed and (k.physical_keycode == KEY_I or k.physical_keycode == KEY_ESCAPE):
				hud.items_panel.close()
			return
		match k.physical_keycode:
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
					_reset_from_input()
			KEY_I:
				if k.pressed:
					hud.open_items()
			KEY_T:
				if k.pressed:
					_set_shadows(not sun.shadow_enabled)
					hud.set_shadows(sun.shadow_enabled)


func _read_move() -> Vector3:
	if hud.items_panel.visible:
		return Vector3.ZERO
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
	if hero_alive and prologue != null and not hud.items_panel.visible:
		prologue.check_position(hero.position)
	var in_training: bool = prologue != null and prologue.is_training()
	if kit.tick(delta):
		hud.toast(tr("SB_PASSIVE_SHIELD") % roundi(kit.state.shield))
		Fx.ring(self, hero.global_position, 1.6, Color(0.45, 0.85, 1.0), 0.5)
		_log.append("passive")
	if not in_training and not _selftest:
		if stones.tick(delta, hero.global_position, MapWorld.w(MapWorld.STONE_HEAL), MapWorld.w(MapWorld.STONE_SPEED), kit.state):
			Fx.ring(self, hero.global_position, 1.7, Color(0.41, 0.93, 0.91), 0.52)
	else:
		stones.reset()
	hero.speed = RatiborKit.MOVE_SPEED * maxf(SanctuaryStones.QUICK_MULT if stones.speed_left > 0.0 else 1.0, camps.speed_factor())
	var move: Vector3 = _read_move()
	# J опрашиваем напрямую: так атака не залипнет, если отпускание J пришло, пока была открыта панель.
	var attack_held: bool = (hud.attack_button.is_down or Input.is_physical_key_pressed(KEY_J) or _bot_attack) and not hud.items_panel.visible
	hero.move_dir = Vector3.ZERO
	if hero_alive and kit.can_act() and not hero.dashing:
		hero.move_dir = move
		if attack_held and move == Vector3.ZERO:
			var d: float = _edge_distance_to_dummy() if not dummy_sim.state.is_dead() else INF
			var gd: float = _edge_distance_to_guardian() if guardian.can_be_hit(hero.global_position) and not in_training else INF
			var camp_target: SideCampPractice.Mob = camps.target(hero.global_position, RatiborKit.ACQUIRE_RANGE) if not in_training and not _selftest else null
			var cd: float = camps.reach(hero.global_position, camp_target) if camp_target != null else INF
			var use_guardian: bool = gd < d and gd <= cd
			var edge: float = minf(cd, minf(d, gd))
			var use_camp: bool = cd < minf(d, gd)
			var aim: Vector3 = guardian.global_position if use_guardian else (camp_target.art.global_position if use_camp else dummy.global_position)
			if edge <= RatiborKit.ATTACK_RANGE:
				hero.face_toward(aim)
				var mult: float = kit.try_basic_attack()
				if mult > 0.0:
					if use_camp:
						hero.play_attack(mult > 1.0)
						_hit_camp(camp_target, RatiborKit.ATTACK * mult, aim + Vector3.UP * 0.85)
					elif use_guardian:
						hero.play_attack(mult > 1.0)
						_hit_guardian(RatiborKit.ATTACK * mult, aim + Vector3.UP * 1.7)
					else:
						_basic_attack(mult)
			elif edge <= RatiborKit.ACQUIRE_RANGE:
				var dir: Vector3 = aim - hero.global_position
				dir.y = 0.0
				hero.move_dir = dir.normalized()
	while not _queued_skills.is_empty():
		_cast(_queued_skills.pop_front(), move)
	_step_spears(delta)
	# Манекен.
	var hit: float = dummy_sim.tick(delta, _edge_distance_to_dummy(), hero_alive and not in_training)
	if hit > 0.0:
		var dealt: float = kit.state.take_damage(hit)
		hero.flash_hit()
		Fx.damage_number(self, hero.global_position + Vector3(0, 2.3, 0), dealt, Color(1.0, 0.35, 0.3))
	var slam: float = guardian.advance(delta, hero.global_position, hero_alive and not in_training and not _selftest)
	var bite: float = camps.step(delta, hero.global_position, hero_alive and not in_training and not _selftest)
	if slam + bite > 0.0:
		var received: float = kit.state.take_damage(slam + bite)
		hero.flash_hit()
		Fx.damage_number(self, hero.global_position + Vector3(0, 2.4, 0), received, Color(1.0, 0.45, 0.23))
	_sync_states()



func _edge_distance_to_guardian() -> float:
	var d: Vector3 = guardian.global_position - hero.global_position
	d.y = 0.0
	return d.length() - RatiborKit.BODY_RADIUS - 2.5


func _guardian_impact(at: Vector3, pattern_id: int) -> void:
	var radius: float = 3.2 if pattern_id == GuardianEncounter.Pattern.SWEEP else 5.65
	Fx.ring(self, at, radius, Color(0.95, 0.54, 0.32), 0.36)
	Fx.burst(self, at + Vector3.UP * 0.24, Fx.AMBER, 17, 5.4, 0.063)


func _hit_guardian(amount: float, point: Vector3) -> void:
	var dealt: float = guardian.wounded(amount, hero.global_position)
	if dealt > 0.0:
		Fx.damage_number(self, point, dealt, Color(0.91, 0.79, 0.61))
		Fx.burst(self, point, Color(0.66, 0.82, 0.69), 10, 3.2, 0.042)



func _hit_camp(mob: SideCampPractice.Mob, amount: float, at: Vector3) -> void:
	var hit_hp: float = camps.hit(mob, amount, hero.global_position, kit.state)
	if hit_hp > 0.0:
		Fx.damage_number(self, at, hit_hp, Color(0.90, 0.94, 0.72))
		if mob.phase == SideCampPractice.State.DOWN:
			var c: Color = Color("#91e492") if mob.site == 0 else Color("#6fe3e9")
			Fx.burst(self, at, c, 14, 3.3, 0.061)
			Fx.ring(self, hero.global_position, 1.38, c, 0.38)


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
			_damage_dummy(dmg, Color(1.0, 0.75, 0.2), true, RatiborPrologue.BASIC_HIT)
	else:
		_damage_dummy(dmg, Color.WHITE, false, RatiborPrologue.BASIC_HIT)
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
	# Bugbot PR #34: Страж перехватывает бросок только в досягаемости копья.
	var gd: float = _edge_distance_to_guardian()
	var mob: SideCampPractice.Mob = camps.target(hero.global_position, RatiborKit.SPEAR_RANGE) if not _selftest and (prologue == null or not prologue.is_training()) else null
	if mob != null and camps.reach(hero.global_position, mob) < minf(_edge_distance_to_dummy(), gd if guardian.can_be_hit(hero.global_position) else INF):
		var to_mob: Vector3 = mob.art.global_position - hero.global_position
		to_mob.y = 0.0
		dir = to_mob.normalized()
	elif guardian.can_be_hit(hero.global_position) and gd <= RatiborKit.SPEAR_RANGE and gd < _edge_distance_to_dummy():
		var to_guardian: Vector3 = guardian.global_position - hero.global_position
		to_guardian.y = 0.0
		dir = to_guardian.normalized()
	elif not dummy_sim.state.is_dead():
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
		if not _selftest and (prologue == null or not prologue.is_training()):
			var closest_mob: SideCampPractice.Mob = null
			var score: float = INF
			for mob: SideCampPractice.Mob in camps.mobs:
				if mob.phase in [SideCampPractice.State.DOWN, SideCampPractice.State.RETURN]:
					continue
				var center: Vector3 = mob.art.global_position
				center.y = from.y
				var near_point: Vector3 = Geometry3D.get_closest_point_to_segment(center, from, to)
				if near_point.distance_to(center) <= camps.value("body_radius") + RatiborKit.SPEAR_WIDTH * 0.5 and near_point.distance_squared_to(from) < score:
					closest_mob = mob
					score = near_point.distance_squared_to(from)
			if closest_mob != null and (closest_mob.center - hero.global_position).length_squared() <= pow(camps.value("leash_radius"), 2.0):
				_hit_camp(closest_mob, RatiborKit.spear_damage(), closest_mob.art.global_position + Vector3.UP)
				_remove_spear(s, closest_mob.art.global_position + Vector3.UP * 0.75)
				continue
		# Попадание в манекен: расстояние от (укороченного) отрезка полёта до центра.
		if not dummy_sim.state.is_dead():
			var c: Vector3 = Vector3(dummy.global_position.x, from.y, dummy.global_position.z)
			var closest: Vector3 = Geometry3D.get_closest_point_to_segment(c, from, to)
			if closest.distance_to(c) <= DummySim.BODY_RADIUS + RatiborKit.SPEAR_WIDTH * 0.5:
				_damage_dummy(RatiborKit.spear_damage(), Color(1.0, 0.75, 0.2), true, RatiborKit.SKILL_SPEAR)
				dummy_sim.state.apply_slow(RatiborKit.SPEAR_SLOW, RatiborKit.SPEAR_SLOW_TIME)
				Fx.float_text(self, dummy.global_position + Vector3(0, 3.5, 0), tr("SB_SLOW_FLOAT") % roundi(RatiborKit.SPEAR_SLOW * 100.0), Color(0.5, 0.8, 1.0))
				_log.append("spear_hit")
				_remove_spear(s, closest)
				continue
		if wall_hit:
			if res.get("collider") == map_world.guardian_body and guardian.can_be_hit(hero.global_position):
				_hit_guardian(RatiborKit.spear_damage(), to)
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
	hud.toast(tr("SB_ULT_TOAST") % [roundi(RatiborKit.ULT_DR * 100.0), roundi(RatiborKit.ULT_DR_TIME)])
	if not dummy_sim.state.is_dead() and hero.global_position.distance_to(dummy.global_position) <= RatiborKit.ULT_RADIUS + DummySim.BODY_RADIUS:
		dummy_sim.state.apply_taunt(RatiborKit.ULT_TAUNT)
		Fx.float_text(self, dummy.global_position + Vector3(0, 3.5, 0), tr("SB_TAUNT_FLOAT"), Color(1.0, 0.6, 0.2))
	_log.append("ult")


func _on_dash_hit(target: Node3D) -> void:
	if target != dummy or dummy_sim.state.is_dead():
		return
	_damage_dummy(RatiborKit.dash_damage(), Color(1.0, 0.75, 0.2), true)
	dummy_sim.state.apply_stun(RatiborKit.DASH_STUN)
	Fx.ring(self, dummy.global_position, 1.3, Color(1.0, 0.95, 0.4), 0.35)
	Fx.float_text(self, dummy.global_position + Vector3(0, 3.8, 0), tr("SB_STUN_FLOAT"), Color(1.0, 0.95, 0.4))
	_log.append("dash_hit")


func _damage_dummy(amount: float, color: Color, big: bool, skill: int = RatiborPrologue.OTHER_HIT) -> void:
	var dealt: float = dummy_sim.damage(amount)
	if dealt <= 0.0:
		return
	if prologue != null:
		prologue.register_hit(skill)
	dummy.flash_hit()
	Fx.burst(self, dummy.global_position + Vector3(0, 1.4, 0), Color(1.0, 0.85, 0.5), 10, 3.5, 0.05)
	Fx.damage_number(self, dummy.global_position + Vector3(0, 2.4, 0), dealt, color, big)


func _sync_states() -> void:
	var d_dead: bool = dummy_sim.state.is_dead()
	if d_dead != _dummy_was_dead:
		dummy.set_alive(not d_dead)
		if d_dead:
			Fx.burst(self, dummy.global_position + Vector3(0, 1.2, 0), Color(0.85, 0.7, 0.35), 40, 6.0, 0.09)
			hud.toast(tr("SB_DUMMY_DOWN") % roundi(DummySim.RESPAWN_TIME))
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
		hud.toast(tr("SB_HERO_DOWN") % roundi(RatiborKit.RESPAWN_TIME))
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


func _reset_from_input() -> void:
	if prologue != null and prologue.is_training():
		prologue.start()
	else:
		_reset_all()


func _reset_all() -> void:
	stones.reset()
	if camps != null:
		camps.reset()
	if guardian != null:
		guardian.reset()
	kit.reset()
	dummy_sim.reset()
	dummy.position = DUMMY_SPAWN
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
	hud.toast(tr("SB_RESET"))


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
			entries.append({"pos": cam.unproject_position(hp_pos), "ratio": kit.state.hp_ratio(), "shield": kit.state.shield / kit.state.max_hp / RatiborKit.PASSIVE_SHIELD, "color": Color(0.25, 0.85, 0.35), "status": tr("SB_DR_STATUS") % roundi(RatiborKit.ULT_DR * 100.0) if kit.state.dr_time > 0.0 else ""})
	if not dummy_sim.state.is_dead():
		var d_pos: Vector3 = dummy.global_position + Vector3(0, 2.75, 0)
		if not cam.is_position_behind(d_pos):
			var st: PackedStringArray = PackedStringArray()
			if dummy_sim.state.is_stunned():
				st.append(tr("SB_ST_STUNNED"))
			if dummy_sim.state.slow_time > 0.0:
				st.append(tr("SB_ST_SLOWED"))
			if dummy_sim.state.taunt_time > 0.0:
				st.append(tr("SB_ST_TAUNTED"))
			entries.append({"pos": cam.unproject_position(d_pos), "ratio": dummy_sim.state.hp_ratio(), "shield": 0.0, "color": Color(0.9, 0.25, 0.2), "status": "%d / %d %s" % [roundi(dummy_sim.state.hp), roundi(dummy_sim.state.max_hp), " · ".join(st)]})
	hud.world_bars.entries = entries
	hud.world_bars.queue_redraw()
	hud.minimap.set_markers(MapWorld.m(hero.interpolated_position()), MapWorld.m(dummy.global_position), not dummy_sim.state.is_dead())
	_frames += 1
	if _shot_path != "" and _tick >= roundi(2.6 * float(Engine.physics_ticks_per_second)):
		_take_shot()


func _update_camera(delta: float) -> void:
	var target: Vector3 = hero.interpolated_position() if hero != null else Vector3.ZERO
	_cam_focus = _cam_focus.lerp(target, 1.0 - exp(-7.0 * delta))
	var pitch: float = deg_to_rad(CAM_PITCH_DEG)
	var offset: Vector3 = Vector3(0, sin(pitch), cos(pitch)) * CAM_DISTANCE
	if _overview:
		# Только для проверки: вся карта сверху.
		_cam_focus = Vector3.ZERO
		offset = Vector3(0, 72.0, 0.01)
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
		hero.position = DUMMY_SPAWN + Vector3(0, 0, 6)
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
	# Копьё в башню: манекен за башней (−5, −12,5) не должен получить урон.
	if _frames_at(11.0):
		hero.position = Vector3(-8.9, 0, 12.5)
		hero.reset_physics_interpolation()
		dummy.position = Vector3(-2.6, 0, 12.5)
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
	if map_world.from_baked and MapWorld.baked_is_stale(map_world.map_mesh):
		missing.append("baked map is stale (rebake: tools/bake_map.gd)")
	print("SELFTEST events: ", _log)
	print("SELFTEST map vertices=%d load_ms=%d baked=%s" % [map_world.batch_vertices, map_world.load_ms, map_world.from_baked])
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


## Вход в сетевой клиент (экран подключения «Первый бой: Пятый удар»).
## Кнопка есть только в сборке, куда вместе с песочницей положен клиент
## (tools/stage_dev5.sh): в обычной песочнице сцены boot.tscn нет.
const NETPLAY_SCENE: String = "res://scenes/boot.tscn"
const NETPLAY_TEXTS: Dictionary = {
	"ru": "Сетевой бой",
	"en": "Online match",
	"id": "Pertandingan online",
	"tl": "Online na laban",
	"zh": "联机对战",
}


func _add_netplay_button() -> void:
	if _shot_path != "" or _selftest or not ResourceLoader.exists(NETPLAY_SCENE):
		return
	var button: Button = Button.new()
	var lang: String = OS.get_locale_language()
	button.text = String(NETPLAY_TEXTS.get(lang, NETPLAY_TEXTS["en"]))
	button.name = "NetplayButton"
	button.focus_mode = Control.FOCUS_NONE
	button.add_theme_font_size_override("font_size", 18)
	button.position = Vector2(12, 124)
	button.size = Vector2(200, 44)
	button.pressed.connect(func() -> void: get_tree().change_scene_to_file(NETPLAY_SCENE))
	hud.add_child(button)
	_add_offline_5v5_button()


## «5 на 5 с ботами»: выбор героя и офлайн-матч (сервер в процессе, решение №19).
const OFFLINE_5V5_SCENE: String = "res://scenes/hero_select.tscn"
const OFFLINE_5V5_TEXTS: Dictionary = {
	"ru": "5 на 5 с ботами",
	"en": "5v5 vs bots",
	"id": "5 lawan 5 dengan bot",
	"tl": "5 laban 5 kasama ang bot",
	"zh": "5对5 人机",
}


func _add_offline_5v5_button() -> void:
	if not ResourceLoader.exists(OFFLINE_5V5_SCENE):
		return
	var button: Button = Button.new()
	button.text = String(OFFLINE_5V5_TEXTS.get(OS.get_locale_language(), OFFLINE_5V5_TEXTS["en"]))
	button.name = "Offline5v5Button"
	button.focus_mode = Control.FOCUS_NONE
	button.add_theme_font_size_override("font_size", 18)
	button.position = Vector2(12, 176)
	button.size = Vector2(200, 44)
	button.pressed.connect(func() -> void: get_tree().change_scene_to_file(OFFLINE_5V5_SCENE))
	hud.add_child(button)
