extends Node2D

## Клиентская сцена этапа 0: подключение к серверу (ArenaGameClient), рендер
## предсказанного героя и интерполированных чужих сущностей, HUD с виртуальным
## джойстиком, обычной атакой и прицеливанием; кулдауны подтверждаются снимком.
## Координаты: 1 юнит = CAMERA_ZOOM пикселей; 2D-камера следует за героем (или за точкой
## мини-карты в режиме обзора), раньше центр карты был центром экрана.

const CAMERA_ZOOM: float = 11.0
## Размер снаряда на экране (только отрисовка). Радиусы тел — из data/balance
## (hero body_radius, map core_radius, creep body_radius), как в симуляции.
const PROJECTILE_RADIUS: float = 0.3

const COLOR_PLAYER := Color(0.35, 0.65, 1.0)
const COLOR_BOT := Color(1.0, 0.45, 0.4)
const COLOR_CORE0 := Color(0.25, 0.5, 0.9, 0.9)
const COLOR_CORE1 := Color(0.9, 0.4, 0.35, 0.9)
const COLOR_PROJECTILE := Color(1.0, 0.9, 0.5)
const COLOR_CAMP_WEST := Color(0.53, 0.85, 0.43)
const COLOR_CAMP_EAST := Color(0.30, 0.78, 0.84)
const COLOR_CREEP := Color(0.78, 0.72, 0.55)
const COLOR_BORDER := Color(0.45, 0.7, 0.5, 0.9)
const COLOR_OBSTACLE := Color(0.55, 0.55, 0.6, 0.55)
const COLOR_SHOT := Color(1.0, 0.75, 0.3, 0.9)

const COLOR_RUIN := Color(0.4, 0.4, 0.42, 0.5)
const COLOR_STRAZH := Color(0.55, 0.85, 0.75, 0.9)

var _battle_audio: ArenaCombatSound
var _battle_readout: ArenaCombatReadout
var _impact_alive: Dictionary[int, bool] = {}
var _impact_fall: Dictionary[int, float] = {}
var _hero_was_alive: bool = true
var _net: ArenaNet = null
var _client: ArenaGameClient = null
var _move: Vector2 = Vector2.ZERO
var _pending_cast: int = 0
var _pending_aim: Vector2 = Vector2.ZERO
var _pending_aimed: bool = false
var _attack_touch: int = -1
var _attack_latched: bool = false
var _aim_touch: int = -1
var _aim_skill: int = -1
var _aim_origin: Vector2
var _aim_at: Vector2
var _attack_button: Button
var _cancel_aim: Label
var _auto_toggle: CheckButton
var _aim_overlay: Control
var _reject_until: Array[int] = [0, 0, 0]
var _unconfirmed_casts: Array[int] = [0, 0, 0]
var _seen_snapshots: int = 0
# Размеры жестов и время подсветки — только интерфейс, не баланс боя.
const AIM_DEADZONE: float = 14.0
const AIM_FULL_DRAG: float = 136.0
const REJECT_MS: int = 330
var _cds: PackedFloat32Array = PackedFloat32Array([0.0, 0.0, 0.0])
var _over: bool = false
var _story: ArenaMatchStory

var _joystick: ArenaJoystick = null
var _skill_buttons: Array[Button] = []
## Кеш переводов для кнопок умений (обновляются каждый кадр): сбрасывается при смене языка.
var _skill_labels: PackedStringArray = []
var _cooldown_fmt: String = ""
## Кеш радиусов тел (hero, core, creep) из конфигов: x < 0 — ещё не прочитан.
var _radii: Vector3 = Vector3(-1.0, -1.0, -1.0)
var _status: Label = null
var _hp_label: Label = null
var _net_label: Label = null
var _brush_zones: Array[ArenaBrush.Zone] = []
var _trail_shapes: Array[PackedVector2Array] = []
var _local_server: ArenaGameServer = null
## 3D-вид на карте «Рубеж» V4, если карта есть в сборке (APK песочница + клиент); иначе 2D.
var _view3d: ArenaBattleView3D = null
var _local_server_net: ArenaNet = null

var _menu_btn: Button
var _hud_root: Control = null
var _shop: ArenaShopHud
var _upgrade_hud: ArenaSkillUpgradeHud
var _recall_btn: Button
var _recall_progress: ProgressBar
var _recall_queued := false
var _recall_sent_seq := 0
## Отладочный HUD (RTT, снимки): для игрока скрыт, F3 на десктопе включает.
var _debug_hud: bool = false
var _blessing_choice: int = -1
var _blessing_choice_serial: int = -1
var _blessing_notice: Label
var _blessing_last_tick: int = -1
var _blessing_announced: Dictionary[int, int] = {}
## Дополнительные поля безопасной зоны в пикселях окна (вырез камеры, скругления): left, top, right, bottom.
var _extra_insets: Vector4 = Vector4.ZERO
var _minimap: ArenaMinimap = null
var _team_signals: ArenaTeamSignalHud
var _camera_2d: Camera2D = null
var _direction_hud: ArenaOffscreenHeroes = null
var _overview_active: bool = false
var _overview_target: Vector2 = Vector2.ZERO
var _zoom_btn: Button = null
var _leaving: bool = false
var _offline: bool = false
var _training: bool = false
var _training_dps: Label = null
var _training_dps_left: float = 0.0
const TRAINING_DPS_PERIOD := 0.25

func _ready() -> void:
	_camera_2d = Camera2D.new()
	_camera_2d.physics_interpolation_mode = Node.PHYSICS_INTERPOLATION_MODE_OFF
	_camera_2d.zoom = Vector2(CAMERA_ZOOM, CAMERA_ZOOM)
	add_child(_camera_2d)
	_camera_2d.make_current()

	_training = ArenaClientConfig.training and ArenaClientConfig.offline_5v5
	ArenaClientConfig.training = false
	_build_hud()
	if ArenaClientConfig.consume_story_mode():
		_story = ArenaMatchStory.new()
		add_child(_story)
		_story.back_requested.connect(_return_to_lobby)

	# Net обязан лежать на /root/Net — тот же путь, что у серверного узла.
	_net = ArenaNet.new()
	_net.name = "Net"
	get_tree().root.add_child.call_deferred(_net)
	_start_client.call_deferred()

func _start_client() -> void:
	_client = ArenaGameClient.new()
	_shop.set_hero_lookup(_client.hero_cfg_of)
	_client.practice_prediction = _training
	_client.attach(_net)
	_client.hero_welcomed.connect(_on_welcomed)
	_client.finished.connect(_on_finished)
	_client.connection_lost.connect(_on_lost)
	var err: int = OK
	if ArenaClientConfig.offline_5v5:
		# Офлайн 5 на 5 с ботами: сервер матча живёт в этом же процессе (решение №19).
		ArenaClientConfig.offline_5v5 = false
		# Кнопка «В меню» появится после WELCOME: до него в local_link ждут отложенные вызовы.
		_offline = true
		var srv_net: ArenaNet = ArenaNet.new()
		srv_net.name = "NetLocalServer"
		get_tree().root.add_child(srv_net)
		var server: ArenaGameServer = ArenaGameServer.new()
		server.name = "LocalServer"
		srv_net.server_logic = server
		var match_seed: int = int(ProjectSettings.get_setting("arena/perf/seed", 0)) if OS.is_debug_build() else 0
		if match_seed <= 0:
			match_seed = randi_range(1, 999999)
		server.configure(srv_net, {"local": true, "require_ticket": false, "mode": "training" if _training else "5v5",
			"player_hero": ArenaClientConfig.player_hero, "seed": match_seed})
		get_tree().root.add_child(server)
		_local_server = server
		_local_server_net = srv_net
		err = _client.connect_local(srv_net)
		if not _training and OS.is_debug_build() and bool(ProjectSettings.get_setting("arena/perf/enabled", false)):
			var perf := ArenaPerfRecorder.new()
			perf.server = server
			perf.viewport_source = get_viewport()
			perf.match_seed = match_seed
			_hud_root.add_child(perf)
			perf.set_anchors_and_offsets_preset(Control.PRESET_CENTER_TOP)
			perf.offset_left = -140.0
			perf.offset_right = 140.0
			perf.offset_top = 54.0
			perf.offset_bottom = 104.0
	else:
		err = _client.connect_to(
			ArenaClientConfig.host, ArenaClientConfig.port, ArenaClientConfig.consume_ticket())
	_minimap.setup(_client)
	_team_signals = ArenaTeamSignalHud.new()
	_hud_root.add_child(_team_signals)
	_team_signals.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	_team_signals.setup(_client, _minimap, _signal_pixel)
	_direction_hud.setup(_client)
	_brush_zones = ArenaBrush.zones(_client.map_cfg())
	_rebuild_trail_shapes(_client.map_cfg())
	if is_instance_valid(_view3d):
		remove_child(_view3d)
		_view3d.queue_free()
		_view3d = null
	if ArenaBattleView3D.available():
		_view3d = ArenaBattleView3D.new()
		_view3d.name = "BattleView3D"
		_view3d.setup(_client)
		add_child(_view3d)
		_zoom_btn.visible = true
	if err != OK:
		_on_lost(tr("MATCH_STATUS_CONNECT_FAILED") % err)

func _rebuild_trail_shapes(map_cfg: Dictionary) -> void:
	_trail_shapes.clear()
	for trail: Dictionary in ArenaSidePaths.paths(map_cfg):
		_trail_shapes.append_array(Geometry2D.offset_polyline(trail.points, float(trail.width) * 0.5,
			Geometry2D.JOIN_ROUND, Geometry2D.END_ROUND))

# ---------- ввод (тик 30 Гц = физический тик проекта) ----------

func _physics_process(_delta: float) -> void:
	if _leaving or _client == null or _over or not _client.welcomed:
		return
	_reconcile_skill_cooldowns()
	_move = _joystick.value
	if _overview_active and _move.length_squared() > 0.02:
		_set_map_overview(false, Vector2.ZERO)
		_minimap.release_gesture()
	# Смерть своего героя возвращает камеру к нему: экран смерти и возрождение видны сразу.
	var alive_now: bool = bool(_client.predicted_hero().get("alive", true))
	if _overview_active and _hero_was_alive and not alive_now:
		_set_map_overview(false, Vector2.ZERO)
		_minimap.release_gesture()
	_hero_was_alive = alive_now
	if _view3d != null:
		_move = ArenaBattleView3D.screen_to_sim(_move)
	for i: int in range(_cds.size()):
		_cds[i] = maxf(0.0, _cds[i] - ArenaConstants.TICK_DT)
	var cast: int = _pending_cast
	if cast > 0:
		_pending_cast = 0
		_cds[cast - 1] = _skill_cooldown(cast - 1)
	var snap := _client.last_snapshot()
	var recall_active := int((snap.get("active_recalls", {}) as Dictionary).get(_client.entity_id(), 0)) > int(snap.get("tick", 0))
	if _recall_sent_seq > 0 and int(snap.get("last_input_seq", 0)) >= _recall_sent_seq:
		_recall_sent_seq = 0
		_recall_queued = false
	var attack: bool = _attack_touch >= 0 or _attack_latched
	if not alive_now or not _move.is_zero_approx() or cast > 0 or attack:
		_recall_queued = false
		_recall_sent_seq = 0
	if not recall_active and not _recall_queued:
		attack = attack or _auto_toggle.button_pressed
	var route: int = _blessing_choice if _blessing_choice >= 0 and _blessing_choice_serial == _client.blessing_pending_serial() else -1
	var seq: int = _client.send_input(_move, cast, _pending_aim, attack, cast > 0 and _pending_aimed, route, _recall_queued,
		_shop.pending_purchase() if _shop != null else {}, _upgrade_hud.request() if _upgrade_hud != null else {})
	if _recall_queued and _recall_sent_seq == 0:
		_recall_sent_seq = seq
	if cast > 0:
		_unconfirmed_casts[cast - 1] = seq
	_attack_latched = false
	_refresh_skill_buttons()

func _reconcile_skill_cooldowns() -> void:
	if _seen_snapshots == _client.snapshots:
		return
	_seen_snapshots = _client.snapshots
	var snap: Dictionary = _client.last_snapshot()
	var ack: int = int(snap.get("last_input_seq", 0))
	var cds: PackedFloat32Array = snap.get("own_skill_cds", PackedFloat32Array())
	for i: int in cds.size():
		if _unconfirmed_casts[i] > ack:
			continue
		if _unconfirmed_casts[i] > 0 and cds[i] <= 0.0:
			_reject_until[i] = Time.get_ticks_msec() + REJECT_MS
		_unconfirmed_casts[i] = 0
		_cds[i] = cds[i]

func _input(event: InputEvent) -> void:
	if _attack_button == null or _client == null or _over or not _client.welcomed:
		return
	if event is InputEventScreenDrag:
		var drag: InputEventScreenDrag = event
		if drag.index == _aim_touch:
			_aim_at = drag.position
			_aim_overlay.queue_redraw()
			get_viewport().set_input_as_handled()
		return
	if not event is InputEventScreenTouch:
		return
	var touch: InputEventScreenTouch = event
	if not touch.pressed:
		if touch.index == _attack_touch:
			_attack_touch = -1
		elif touch.index == _aim_touch:
			if not touch.canceled and not _cancel_aim.get_global_rect().has_point(touch.position):
				_request_skill(_aim_skill, _drag_aim(touch.position))
			_clear_aim()
		else:
			return
	elif _attack_button.get_global_rect().has_point(touch.position):
		if _attack_touch < 0:
			_attack_touch = touch.index
			_attack_latched = true
	elif _aim_touch < 0:
		for i: int in _skill_buttons.size():
			if not _skill_buttons[i].get_global_rect().has_point(touch.position):
				continue
			_aim_skill = i
			_aim_touch = touch.index
			_aim_at = touch.position
			_aim_origin = _aim_at
			_cancel_aim.show()
			# Прицел рисуется от героя: камера обзора возвращается к нему сразу (Bugbot Low).
			if _overview_active:
				_set_map_overview(false, Vector2.ZERO)
				_minimap.release_gesture()
			break
		if _aim_touch < 0:
			return
	else:
		return
	get_viewport().set_input_as_handled()

func _clear_aim() -> void:
	_aim_touch = -1
	_aim_skill = -1
	if _cancel_aim != null:
		_cancel_aim.hide()
		_aim_overlay.queue_redraw()

func _drag_aim(at: Vector2) -> Vector2:
	var delta: Vector2 = at - _aim_origin
	if delta.length_squared() < AIM_DEADZONE * AIM_DEADZONE:
		return Vector2.ZERO
	if _view3d != null:
		delta = ArenaBattleView3D.screen_to_sim(delta)
	return delta.limit_length(AIM_FULL_DRAG) / AIM_FULL_DRAG


func _unhandled_input(event: InputEvent) -> void:
	if event is InputEventKey and event.pressed and not event.echo and (event as InputEventKey).keycode == KEY_F3:
		_debug_hud = not _debug_hud
	# Десктопное удобство: умения с клавиш 1..3.
	if event is InputEventKey and event.pressed and not event.echo:
		var key: InputEventKey = event
		if key.keycode >= KEY_1 and key.keycode <= KEY_3:
			_on_skill_pressed(int(key.keycode) - int(KEY_1))

## Безопасная зона экрана: HUD сдвигается от вырезов и скруглённых углов. Поля берутся у
## системы (DisplayServer.get_display_safe_area), плюс _extra_insets (тест, настройки).
func _apply_safe_area() -> void:
	if _hud_root == null or not is_inside_tree():
		return
	var win: Window = get_window()
	if win == null:
		return
	var win_px: Vector2 = Vector2(win.size)
	var ins: Vector4 = _extra_insets
	var safe: Rect2i = DisplayServer.get_display_safe_area()
	var screen: Rect2i = Rect2i(Vector2i.ZERO, DisplayServer.window_get_size())
	if safe.size.x > 0 and safe.size.y > 0 and screen.size.x > 0 and screen.encloses(safe) and win_px.x > 0.0:
		ins += Vector4(float(safe.position.x), float(safe.position.y), float(screen.size.x - safe.end.x), float(screen.size.y - safe.end.y))
	var k: float = maxf(0.0001, win.get_final_transform().x.x) # пиксели окна на единицу холста
	_hud_root.offset_left = ins.x / k
	_hud_root.offset_top = ins.y / k
	_hud_root.offset_right = -ins.z / k
	_hud_root.offset_bottom = -ins.w / k

## Для проверок и настроек: поля безопасной зоны в пикселях окна.
func set_extra_insets(left: float, top: float, right: float, bottom: float) -> void:
	_extra_insets = Vector4(left, top, right, bottom)
	_apply_safe_area()

func _on_minimap_focus(sim_position: Vector2) -> void:
	if _client != null and _client.welcomed and not _over and not _leaving:
		_set_map_overview(true, sim_position)

func _on_blessing_tap(at: Vector2) -> void:
	if _client == null or _over or _leaving:
		return
	var serial: int = _client.blessing_pick_serial()
	if serial < 0 or serial == _blessing_choice_serial:
		return
	_blessing_choice = -1
	var creep_cfg: Dictionary = _client.map_cfg().get("creeps", {})
	var lanes: Array = creep_cfg.get("lanes", [])
	var nearest: float = INF
	for i: int in lanes.size():
		var dx: float = absf(at.x - float(lanes[i]))
		if dx < nearest:
			nearest = dx
			_blessing_choice = i
	if _blessing_choice >= 0:
		_blessing_choice_serial = serial


func _refresh_blessing(snap: Dictionary) -> void:
	var choosing: bool = _client.blessing_pick_serial() >= 0
	if _blessing_choice >= 0 and _client.blessing_pending_serial() != _blessing_choice_serial:
		_blessing_choice = -1
		_blessing_choice_serial = -1
	_blessing_notice.visible = choosing
	var tick: int = int(snap.get("tick", -1))
	if tick == _blessing_last_tick:
		return
	_blessing_last_tick = tick
	for row: Dictionary in snap.get("blessing", []):
		if bool(row.selecting):
			continue
		var side: int = int(row.team)
		if int(row.serial) <= _blessing_announced.get(side, 0):
			continue
		_blessing_announced[side] = int(row.serial)
		if tick - int(row.activated_tick) <= ArenaSoundWire.RETAIN_TICKS:
			_battle_audio.announce("BATTLE_GUARDIAN_BLESS_LEFT" if float(row.lane_x) < 0.0 else "BATTLE_GUARDIAN_BLESS_RIGHT")


func _set_map_overview(active: bool, sim_position: Vector2) -> void:
	_overview_active = active
	_overview_target = sim_position
	_minimap.set_camera_focus(active, sim_position)
	if _view3d != null:
		_view3d.set_overview_target(active, sim_position)

func _on_zoom_pressed() -> void:
	if _view3d != null:
		_view3d.cycle_zoom()

func _on_skill_pressed(index: int) -> void:
	_request_skill(index, Vector2.ZERO)

func _request_skill(index: int, drag: Vector2) -> void:
	if _client == null or _over or not _client.welcomed or index < 0 or index >= ArenaConstants.SKILL_COUNT:
		return
	if _cds[index] > 0.0 or _pending_cast > 0:
		return
	var hero: Dictionary = _client.predicted_hero()
	if not bool(hero.get("alive", false)):
		return
	var skill: Dictionary = _skill(index)
	var kind: String = str(skill.get("kind", ""))
	var range_m: float = float(skill.get("range", 0.0))
	var aimed: bool = not drag.is_zero_approx()
	var aim: Vector2 = drag
	var facing: Vector2 = Vector2.from_angle(float(hero.get("rot", 0.0)))
	if _is_self_zone(skill):
		# Зона вокруг себя (землетрясение Гранита): всегда на герое, цель не нужна.
		aim = facing
		aimed = false
	elif kind in ["projectile", "target", "aoe", "dash"]:
		var to: Vector2 = _skill_target(hero, kind, range_m, drag)
		if kind == "dash" and not aimed and not to.is_finite():
			# Рывок без врага рядом — по направлению движения или взгляда (мобильность).
			aim = _move.normalized() if _move.length_squared() > 0.02 else facing
		elif (not aimed or kind == "target") and not to.is_finite():
			_reject_until[index] = Time.get_ticks_msec() + REJECT_MS
			_refresh_skill_buttons()
			return
		elif not aimed:
			aim = to.normalized()
			if kind == "aoe" and range_m > 0.0:
				aim *= minf(1.0, to.length() / range_m)
				aimed = true
	_pending_cast = index + 1
	_pending_aim = aim
	_pending_aimed = aimed
	# Каст из режима обзора возвращает камеру к герою: игрок видит, куда бьёт (ревью #39).
	if _overview_active:
		_set_map_overview(false, Vector2.ZERO)
		_minimap.release_gesture()

## Центр лагеря (side_camps.sites[].center), к которому привязан зверь в точке pos.
func _camp_center(pos: Vector2) -> Vector2:
	var camps: Variant = _client.map_cfg().get("side_camps", {})
	var best: Vector2 = pos
	var best_d: float = INF
	if camps is Dictionary:
		for site: Variant in (camps as Dictionary).get("sites", []):
			if not site is Dictionary:
				continue
			var raw: Variant = (site as Dictionary).get("center", null)
			var c: Vector2 = Vector2(float(raw[0]), float(raw[1])) if raw is Array and (raw as Array).size() >= 2 else (raw if raw is Vector2 else pos)
			if c.distance_squared_to(pos) < best_d:
				best_d = c.distance_squared_to(pos)
				best = c
	return best

func _camp_leash() -> float:
	var camps: Variant = _client.map_cfg().get("side_camps", {})
	var fallback: float = float(ArenaCampRules.DEFAULTS["leash_radius"])
	return float((camps as Dictionary).get("leash_radius", fallback)) if camps is Dictionary else fallback

## Зона умения с place_frac 0 ставится на героя: перетаскивание её не двигает.
func _is_self_zone(skill: Dictionary) -> bool:
	return str(skill.get("kind", "")) == "aoe" and float(skill.get("place_frac", 0.6)) <= 0.0

func _skill(index: int) -> Dictionary:
	return _client.own_skill_view(index)

func _skill_cooldown(index: int) -> float:
	return float(_skill(index).get("cooldown", 0.0)) * _client.predicted_cooldown_factor()

func _skill_target(hero: Dictionary, kind: String, reach: float, aim: Vector2) -> Vector2:
	var here: Vector2 = hero.get("pos", Vector2.ZERO)
	var target: Vector2 = Vector2.INF
	var score: float = INF
	# Кандидаты из той же интерполированной картинки, что на экране (ревью #38).
	for e: Dictionary in _client.frame_render_entities():
		var ek: int = int(e.get("kind", 0))
		if int(e.get("team", -1)) == int(hero.get("team", 0)) or not bool(e.get("alive", false)):
			continue
		if _client.is_protected_target(int(e.get("id", 0))):
			continue
		if ek == ArenaConstants.KIND_CAMP and int(e.get("level", 0)) == ArenaCampRules.State.RETURN:
			continue
		# Как на сервере: лагерь бьётся, только если герой в зоне привязки вокруг центра лагеря.
		if ek == ArenaConstants.KIND_CAMP and _camp_center(Vector2(e.get("pos", Vector2.ZERO))).distance_to(here) > _camp_leash():
			continue
		match kind:
			"target":
				if ek != ArenaConstants.KIND_HERO:
					continue
			"aoe":
				if ek not in [ArenaConstants.KIND_HERO, ArenaConstants.KIND_CAMP, ArenaConstants.KIND_RIVER_SPIRIT]:
					continue
			"dash":
				if ek != ArenaConstants.KIND_HERO and ek != ArenaConstants.KIND_CREEP:
					continue
			"projectile":
				pass # The simulation also allows hits on unprotected structures.
			_:
				continue
		var offset: Vector2 = Vector2(e.get("pos", Vector2.ZERO)) - here
		var dist: float = offset.length()
		if dist > reach:
			continue
		var rank: float = dist
		if not aim.is_zero_approx():
			var alignment: float = aim.normalized().dot(offset.normalized())
			# Целевое умение (как сервер) берёт врага и сбоку/сзади, если по прицелу никого.
			if alignment <= 0.0 and kind != "target":
				continue
			rank = -alignment
		if rank < score:
			score = rank
			target = offset
	return target

func _signal_pixel(p: Vector2) -> Vector2:
	if _view3d != null and _view3d.camera() != null:
		var camera: Camera3D = _view3d.camera()
		var at: Vector3 = ArenaBattleView3D.to3(p) + Vector3.UP * 0.14
		if camera.is_position_behind(at):
			return Vector2.INF
	return _aim_pixel(p)

func _aim_pixel(p: Vector2) -> Vector2:
	if _view3d != null and _view3d.camera() != null:
		return _view3d.camera().unproject_position(ArenaBattleView3D.to3(p) + Vector3.UP * 0.14)
	return get_global_transform_with_canvas() * p

func _draw_skill_aim() -> void:
	if _aim_skill < 0 or _client == null:
		return
	var hero: Dictionary = _client.predicted_hero()
	if not bool(hero.get("alive", false)):
		return
	var drag: Vector2 = _drag_aim(_aim_at)
	var skill: Dictionary = _skill(_aim_skill)
	var kind: String = str(skill.get("kind", ""))
	var reach: float = float(skill.get("range", 0.0))
	var here: Vector2 = hero.get("pos", Vector2.ZERO)
	var target: Vector2 = _skill_target(hero, kind, reach, drag if kind == "target" else Vector2.ZERO)
	var direction: Vector2 = drag.normalized()
	if drag.is_zero_approx():
		direction = target.normalized() if target.is_finite() else Vector2.from_angle(float(hero.get("rot", 0.0)))
	var color: Color = Color("#83def7")
	if _cancel_aim.get_global_rect().has_point(_aim_at) or (kind == "target" and not target.is_finite()):
		color = Color("#ff5a64")
	var end: Vector2 = here + direction * reach
	if kind == "target" and target.is_finite():
		end = here + target
	if kind == "aoe":
		var fraction: float = drag.length()
		if _is_self_zone(skill):
			fraction = 0.0
		elif drag.is_zero_approx():
			fraction = minf(1.0, target.length() / reach) if target.is_finite() and reach > 0.0 else float(skill.get("place_frac", 0.0))
		end = here + direction * reach * fraction
		var m: Dictionary = _client.map_cfg()
		var bounds := Vector2(float(m.get("half_width", 0.0)), float(m.get("half_length", 0.0)))
		end = end.clamp(-bounds, bounds)
	if kind in ["projectile", "target", "dash", "aoe"]:
		_aim_overlay.draw_line(_aim_pixel(here), _aim_pixel(end), color, 3.0, true)
	var radius: float = float(skill.get("radius", 0.0))
	if radius > 0.0 and kind != "projectile":
		var center: Vector2 = end if kind in ["dash", "aoe"] else here
		var points := PackedVector2Array()
		for i: int in 41:
			points.append(_aim_pixel(center + Vector2.from_angle(TAU * float(i) / 40.0) * radius))
		_aim_overlay.draw_polyline(points, color, 3.0, true)

# ---------- HUD ----------

func _build_hud() -> void:
	var hud := CanvasLayer.new()
	add_child(hud)
	var root_ctl := Control.new()
	root_ctl.set_anchors_preset(Control.PRESET_FULL_RECT)
	root_ctl.mouse_filter = Control.MOUSE_FILTER_IGNORE
	hud.add_child(root_ctl)
	_hud_root = root_ctl
	get_viewport().size_changed.connect(_apply_safe_area)
	_apply_safe_area()

	_direction_hud = ArenaOffscreenHeroes.new()
	root_ctl.add_child(_direction_hud)
	_battle_readout = ArenaCombatReadout.new()
	_battle_readout.name = "BattleReadout"
	root_ctl.add_child(_battle_readout)
	_battle_readout.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	_battle_readout.back_requested.connect(_return_to_lobby)
	_battle_audio = ArenaCombatSound.new()
	root_ctl.add_child(_battle_audio)
	_battle_audio.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	_battle_readout.own_level_increased.connect(_battle_audio.play_level_up)
	_hp_label = _make_corner_label(root_ctl, Control.PRESET_TOP_LEFT, Vector2(54.0, 4.0))
	# Мини-карта: левый край под строкой hp, выше зоны джойстика.
	_minimap = ArenaMinimap.new()
	_minimap.set_anchors_preset(Control.PRESET_TOP_LEFT)
	_minimap.position = Vector2(12.0, 44.0)
	root_ctl.add_child(_minimap)
	_minimap.focus_requested.connect(_on_minimap_focus)
	_minimap.blessing_requested.connect(_on_blessing_tap)
	_blessing_notice = _make_corner_label(root_ctl, Control.PRESET_TOP_LEFT, Vector2(124.0, 48.0))
	_blessing_notice.text = tr("BATTLE_GUARDIAN_PICK")
	_blessing_notice.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_blessing_notice.visible = false
	_upgrade_hud = ArenaSkillUpgradeHud.new()
	root_ctl.add_child(_upgrade_hud)
	_upgrade_hud.set_anchors_preset(Control.PRESET_CENTER_TOP)
	_upgrade_hud.offset_left = -158.0
	_upgrade_hud.offset_right = 158.0
	_upgrade_hud.offset_top = 54.0
	_shop = ArenaShopHud.new()
	root_ctl.add_child(_shop)
	_shop.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	_recall_btn = Button.new()
	_recall_btn.name = "Recall"
	_recall_btn.text = tr("BATTLE_RECALL")
	root_ctl.add_child(_recall_btn)
	_recall_btn.set_anchors_and_offsets_preset(Control.PRESET_CENTER_BOTTOM)
	_recall_btn.offset_left = -62.0
	_recall_btn.offset_right = 62.0
	_recall_btn.offset_top = -76.0
	_recall_btn.offset_bottom = -28.0
	_recall_btn.hide()
	_recall_btn.pressed.connect(func() -> void: _recall_queued = true)
	_recall_progress = ProgressBar.new()
	_recall_progress.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_recall_progress.show_percentage = false
	_recall_progress.max_value = 1.0
	root_ctl.add_child(_recall_progress)
	_recall_progress.set_anchors_and_offsets_preset(Control.PRESET_CENTER_BOTTOM)
	_recall_progress.offset_left = -62.0
	_recall_progress.offset_right = 62.0
	_recall_progress.offset_top = -86.0
	_recall_progress.offset_bottom = -79.0
	_recall_progress.hide()
	# Кнопка «Обзор»: три уровня обзора камеры 3D (под кнопкой «В меню»).
	_zoom_btn = Button.new()
	_zoom_btn.text = tr("MATCH_ZOOM_BTN")
	_zoom_btn.set_anchors_preset(Control.PRESET_TOP_RIGHT)
	_zoom_btn.offset_left = -232.0
	_zoom_btn.offset_right = -16.0
	_zoom_btn.offset_top = 104.0
	_zoom_btn.offset_bottom = 152.0
	_zoom_btn.add_theme_font_size_override("font_size", 18)
	_zoom_btn.visible = false
	_zoom_btn.pressed.connect(_on_zoom_pressed)
	root_ctl.add_child(_zoom_btn)
	_net_label = _make_corner_label(root_ctl, Control.PRESET_TOP_RIGHT, Vector2(-232.0, 10.0))

	_status = Label.new()
	_status.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	root_ctl.add_child(_status)
	_status.set_anchors_and_offsets_preset(Control.PRESET_CENTER_TOP)
	_status.offset_left = -260.0
	_status.offset_right = 260.0
	_status.offset_top = 8.0
	_status.offset_bottom = 38.0
	_status.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_status.add_theme_font_size_override("font_size", 17)
	_show_status(tr("MATCH_STATUS_CONNECTING"), false)

	var settings: Dictionary = ArenaPlayerSettings.load_settings()
	var left_handed: bool = bool(settings["left_handed"])
	var button_scale: float = float(settings["button_scale"])
	_joystick = ArenaJoystick.new()
	_joystick.left_handed = left_handed
	root_ctl.add_child(_joystick)

	# Ревью #35: выход в меню — всегда в офлайн-матче, после итога — в любом.
	_menu_btn = Button.new()
	_menu_btn.text = tr("MATCH_MENU_BTN")
	_menu_btn.set_anchors_preset(Control.PRESET_TOP_RIGHT)
	_menu_btn.offset_left = -232.0
	_menu_btn.offset_right = -16.0
	_menu_btn.offset_top = 48.0
	_menu_btn.offset_bottom = 96.0
	_menu_btn.add_theme_font_size_override("font_size", 18)
	_menu_btn.visible = false
	_menu_btn.pressed.connect(_return_to_lobby)
	root_ctl.add_child(_menu_btn)

	_aim_overlay = Control.new()
	_aim_overlay.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_aim_overlay.draw.connect(_draw_skill_aim)
	hud.add_child(_aim_overlay)
	hud.move_child(_aim_overlay, 0)

	_attack_button = Button.new()
	_attack_button.text = tr("HUD_BASIC_ATTACK")
	_attack_button.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_attack_button.focus_mode = Control.FOCUS_NONE
	# Кнопка атаки в углу под большим пальцем: справа, у левши слева; размер по настройке.
	var attack_size: float = 112.0 * button_scale
	_attack_button.set_anchors_preset(Control.PRESET_BOTTOM_LEFT if left_handed else Control.PRESET_BOTTOM_RIGHT)
	_attack_button.offset_left = 16.0 if left_handed else -16.0 - attack_size
	_attack_button.offset_right = 16.0 + attack_size if left_handed else -16.0
	_attack_button.offset_top = -16.0 - attack_size
	_attack_button.offset_bottom = -16.0
	root_ctl.add_child(_attack_button)

	_cancel_aim = Label.new()
	_cancel_aim.text = tr("HUD_AIM_CANCEL")
	_cancel_aim.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	_cancel_aim.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
	_cancel_aim.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_cancel_aim.add_theme_color_override("font_color", Color("#ff737e"))
	_cancel_aim.add_theme_color_override("font_outline_color", Color.BLACK)
	_cancel_aim.add_theme_constant_override("outline_size", 8)
	# Зона отмены прицела над кнопкой атаки (зеркально для левши).
	_cancel_aim.set_anchors_preset(Control.PRESET_BOTTOM_LEFT if left_handed else Control.PRESET_BOTTOM_RIGHT)
	_cancel_aim.offset_left = 16.0 if left_handed else -16.0 - attack_size
	_cancel_aim.offset_right = 16.0 + attack_size if left_handed else -16.0
	_cancel_aim.offset_top = -16.0 - attack_size - 32.0 - 75.0
	_cancel_aim.offset_bottom = -16.0 - attack_size - 32.0
	_cancel_aim.hide()
	root_ctl.add_child(_cancel_aim)

	_auto_toggle = CheckButton.new()
	_auto_toggle.text = tr("HUD_AUTO_ATTACK")
	_auto_toggle.button_pressed = bool(ArenaPlayerSettings.load_settings().get("auto_attack", false))
	_auto_toggle.toggled.connect(func(enabled: bool) -> void: ArenaPlayerSettings.set_auto_attack(enabled))
	_auto_toggle.set_anchors_preset(Control.PRESET_TOP_RIGHT)
	_auto_toggle.offset_left = -232.0
	_auto_toggle.offset_right = -16.0
	_auto_toggle.offset_top = 159.0
	_auto_toggle.offset_bottom = 200.0
	root_ctl.add_child(_auto_toggle)

	var skills := HBoxContainer.new()
	# Кластер умений рядом с кнопкой атаки: учитывает размер кнопок и раскладку для левши.
	skills.set_anchors_preset(Control.PRESET_BOTTOM_LEFT if left_handed else Control.PRESET_BOTTOM_RIGHT)
	skills.grow_horizontal = Control.GROW_DIRECTION_END if left_handed else Control.GROW_DIRECTION_BEGIN
	var cluster_width: float = 112.0 * button_scale * float(ArenaConstants.SKILL_COUNT) + 12.0 * float(ArenaConstants.SKILL_COUNT - 1)
	var cluster_edge: float = 16.0 + attack_size + 12.0
	skills.offset_left = cluster_edge if left_handed else -cluster_edge - cluster_width
	skills.offset_right = cluster_edge + cluster_width if left_handed else -cluster_edge
	skills.offset_top = -16.0 - 104.0 * button_scale
	skills.offset_bottom = -16.0
	skills.add_theme_constant_override("separation", 12)
	root_ctl.add_child(skills)
	for i: int in range(ArenaConstants.SKILL_COUNT):
		var btn := Button.new()
		btn.text = "%d %s" % [i + 1, _skill_label(i)]
		btn.custom_minimum_size = Vector2(112.0, 104.0) * button_scale
		btn.clip_text = true
		btn.text_overrun_behavior = TextServer.OVERRUN_TRIM_ELLIPSIS
		btn.add_theme_font_size_override("font_size", 16)
		# Касание кнопки обрабатывает _input (тап = цель рядом, перетаскивание = прицел,
		# отпускание над «Отмена» = отмена). Сигнал pressed не подключаем: эмуляция мыши
		# от касания давала второй, «тапный» каст поверх прицела (Bugbot High, #38).
		btn.mouse_filter = Control.MOUSE_FILTER_IGNORE
		btn.focus_mode = Control.FOCUS_NONE
		# Перезарядка — отдельная подпись внутри кнопки (Button рисует одну строку).
		var cd_label := Label.new()
		cd_label.name = "Cooldown"
		cd_label.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
		cd_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
		cd_label.vertical_alignment = VERTICAL_ALIGNMENT_BOTTOM
		cd_label.offset_bottom = -6.0
		cd_label.add_theme_font_size_override("font_size", 20)
		cd_label.mouse_filter = Control.MOUSE_FILTER_IGNORE
		cd_label.visible = false
		btn.add_child(cd_label)
		skills.add_child(btn)
		_skill_buttons.append(btn)

## Короткое имя умения для кнопки (из кеша): short_key из hero json, перевод из texts.csv.
func _skill_label(index: int) -> String:
	if _skill_labels.size() != ArenaConstants.SKILL_COUNT:
		var labels: PackedStringArray = []
		for i: int in range(ArenaConstants.SKILL_COUNT):
			labels.append(_skill_label_uncached(i))
		if _client == null or (_client.hero_cfg().get("skills", []) as Array).is_empty():
			return labels[clampi(index, 0, labels.size() - 1)] # конфиг ещё не пришёл — не кешируем
		_skill_labels = labels
	return _skill_labels[clampi(index, 0, _skill_labels.size() - 1)]

func _skill_label_uncached(index: int) -> String:
	var skills: Array = _client.hero_cfg().get("skills", []) if _client != null else []
	if index >= 0 and index < skills.size():
		var sk: Dictionary = skills[index]
		return tr(str(sk.get("short_key", sk.get("name_key", ""))))
	return tr(["SKILL_BOLT_SHORT", "SKILL_CHAIN_SHORT", "SKILL_FIELD_SHORT"][clampi(index, 0, 2)])

func _notification(what: int) -> void:
	if what == NOTIFICATION_WM_WINDOW_FOCUS_OUT:
		_attack_touch = -1
		_attack_latched = false
		_clear_aim()
	if what == NOTIFICATION_TRANSLATION_CHANGED:
		if _attack_button != null:
			_attack_button.text = tr("HUD_BASIC_ATTACK")
			_auto_toggle.text = tr("HUD_AUTO_ATTACK")
			_cancel_aim.text = tr("HUD_AIM_CANCEL")
		_skill_labels = []
		_cooldown_fmt = ""

func _make_corner_label(parent: Control, preset: int, pos: Vector2) -> Label:
	var label := Label.new()
	label.set_anchors_preset(preset)
	label.position = pos
	label.add_theme_font_size_override("font_size", 15)
	parent.add_child(label)
	return label

func _refresh_skill_buttons() -> void:
	for i: int in range(_skill_buttons.size()):
		var cd: float = _cds[i]
		var btn: Button = _skill_buttons[i]
		btn.disabled = cd > 0.0
		btn.modulate = Color("#ff5555") if Time.get_ticks_msec() < _reject_until[i] else Color.WHITE
		# Однострочный текст: Button не переносит строки.
		if _cooldown_fmt.is_empty():
			_cooldown_fmt = tr("HUD_COOLDOWN_SEC")
		# Имя умения в тексте кнопки, остаток перезарядки — своя подпись внизу кнопки.
		var text: String = "%d %s" % [i + 1, _skill_label(i)]
		if btn.text != text: # не дёргаем layout кнопки, если подпись не изменилась
			btn.text = text
		var cd_label: Label = btn.get_node_or_null("Cooldown")
		if cd_label != null:
			cd_label.visible = cd > 0.0
			if cd > 0.0:
				var seconds: String = _cooldown_fmt % ceilf(cd)
				if cd_label.text != seconds:
					cd_label.text = seconds

func _show_status(message: String, is_error: bool) -> void:
	_status.show()
	_status.text = message
	_status.modulate = Color(1.0, 0.55, 0.5) if is_error else Color(1, 1, 1, 0.85)

# ---------- события клиента ----------

func _on_welcomed(_seed_value: int, _entity_id: int) -> void:
	if _over:
		return
	if _offline:
		_menu_btn.visible = true
	_set_own_portrait(str(_client.hero_cfg().get("id", "")))
	if _training:
		_build_training_panel()
	if _story != null:
		_status.hide()
		_story.welcome()
	else:
		# После входа верхнюю строку занимает авторитетное табло.
		_status.hide()

func _set_own_portrait(hero_id: String) -> void:
	_battle_readout.own_portrait = null
	var portrait_path: String = "res://assets/portraits/%s.svg" % hero_id
	if ResourceLoader.exists(portrait_path):
		_battle_readout.own_portrait = load(portrait_path) as Texture2D


func _on_finished(result: Dictionary) -> void:
	var winner: int = int(result.get("winner_team", -2))
	if _over:
		return
	_over = true
	_blessing_choice = -1
	_blessing_choice_serial = -1
	_blessing_notice.hide()
	_clear_aim()
	_menu_btn.visible = _story == null
	if not [ArenaConstants.TEAM_PLAYER, ArenaConstants.TEAM_BOT, ArenaConstants.TEAM_NONE].has(winner):
		# Ревью «Пятого удара» п.3: неожиданный итог не оставляет игрока на заставке.
		push_warning("ArenaMatch: неожиданный winner_team %d, итог не подтверждён" % winner)
		_battle_readout.disable_readout()
		if _battle_audio != null:
			_battle_audio.stop_all()
		if _story != null:
			_story.connection_lost()
		else:
			_show_status(tr("MATCH_STATUS_NO_RESULT"), true)
		return
	var my_team: int = ArenaConstants.TEAM_PLAYER
	for hero: Dictionary in _client.last_snapshot().get("entities", []):
		if int(hero.id) == _client.entity_id():
			my_team = int(hero.team)
			break
	if winner != ArenaConstants.TEAM_NONE:
		_battle_audio.finish("RESULT_WIN" if winner == my_team else "RESULT_LOSE")
	var lines: Array[Dictionary] = ArenaCombatReadout.result_rows(result, _client, _client.entity_id(), my_team)
	if _story != null:
		_status.hide()
		_battle_readout.disable_readout()
		_story.present_result(winner)
		_story.attach_scoreboard(ArenaCombatReadout.make_score_rows(lines))
	else:
		var key: String = "RESULT_DRAW"
		if winner != ArenaConstants.TEAM_NONE:
			key = "RESULT_WIN" if winner == my_team else "RESULT_LOSE"
		_status.hide()
		_menu_btn.hide()
		_battle_readout.show_results(tr(key), result, lines)

func _on_lost(reason: String) -> void:
	if _over:
		return
	_over = true
	_blessing_choice = -1
	_blessing_choice_serial = -1
	_blessing_notice.hide()
	_clear_aim()
	_battle_readout.disable_readout()
	if _battle_audio != null:
		_battle_audio.stop_all()
	_menu_btn.visible = _story == null
	if _story != null:
		_status.hide()
		_story.connection_lost()
	else:
		_show_status(tr("MATCH_STATUS_LOST") % reason, true)

func _format_duration(sec: int) -> String:
	var total: int = maxi(0, sec)
	@warning_ignore("integer_division")
	var minutes: int = total / 60
	return "%d:%02d" % [minutes, total % 60]

func _build_training_panel() -> void:
	var panel := PanelContainer.new()
	panel.name = "TrainingPanel"
	_hud_root.add_child(panel)
	panel.set_anchors_preset(Control.PRESET_CENTER_TOP)
	panel.offset_left = -137.0
	panel.offset_right = 137.0
	panel.offset_top = 82.0
	var content := VBoxContainer.new()
	panel.add_child(content)
	_training_dps = Label.new()
	_training_dps.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	content.add_child(_training_dps)
	var reset := Button.new()
	reset.name = "ResetCooldowns"
	reset.text = "TRAINING_RESET"
	reset.pressed.connect(func() -> void:
		if _local_server.practice() != null:
			_local_server.practice().reset_cooldowns()
			_client.reset_practice_cooldowns()
			_unconfirmed_casts.fill(0))
	content.add_child(reset)
	var dummy := Button.new()
	dummy.name = "MovingDummy"
	dummy.text = "TRAINING_MOVING"
	dummy.pressed.connect(func() -> void:
		var hero := _client.predicted_hero()
		if _local_server.practice() != null and not hero.is_empty():
			_local_server.practice().place_moving_dummy(Vector2(hero.pos), Vector2.from_angle(float(hero.rot))))
	content.add_child(dummy)
	var choose := Button.new()
	choose.name = "ChangeHero"
	choose.text = "TRAINING_CHANGE"
	choose.pressed.connect(_return_to_lobby.bind(true))
	content.add_child(choose)

func _return_to_lobby(choose_hero: bool = false) -> void:
	if _leaving:
		return
	_leaving = true
	# Сначала гасим ввод и разрываем локальную пару: до конца кадра узлы ещё в дереве,
	# а отложенные вызовы и _physics_process не должны дойти до освобождаемых узлов.
	set_physics_process(false)
	if is_instance_valid(_net):
		_net.close_local()
	if is_instance_valid(_local_server_net):
		_local_server_net.close_local()
	if is_instance_valid(_net) and _net.is_inside_tree():
		var mp: MultiplayerAPI = _net.get_multiplayer()
		var peer: MultiplayerPeer = mp.multiplayer_peer
		if peer != null:
			peer.close()
			mp.multiplayer_peer = null
		_net.queue_free()
	if is_instance_valid(_local_server):
		_local_server.queue_free()
	if is_instance_valid(_local_server_net):
		_local_server_net.queue_free()
	# Ревью «Пятого удара» п.4: story_mode уже потреблён в _ready, сброс не нужен.
	ArenaClientConfig.training = choose_hero and _training
	var scene_err: Error = get_tree().change_scene_to_file("res://scenes/hero_select.tscn" if ArenaClientConfig.training else "res://scenes/boot.tscn")
	if scene_err != OK:
		push_warning("ArenaMatch: возврат в лобби не удался, код %d" % scene_err)
		# Сцена не открылась: показываем ошибку, иначе игрок останется на эпилоге без связи.
		_status.show()
		_show_status(tr("MATCH_STATUS_LOBBY_FAILED") % scene_err, true)

# ---------- отрисовка мира ----------

func _process(delta: float) -> void:
	# Ревью #47: DPS-строка обновляется 4 раза в секунду, а не каждый кадр (меньше аллокаций).
	_training_dps_left -= delta
	if _training_dps_left <= 0.0 and not _leaving and is_instance_valid(_training_dps) and is_instance_valid(_local_server) and _local_server.practice() != null:
		_training_dps_left = TRAINING_DPS_PERIOD
		var value := tr("TRAINING_DPS") % _local_server.practice().dps()
		if _training_dps.text != value:
			_training_dps.text = value
	if _aim_skill >= 0:
		_aim_overlay.queue_redraw()
	if _attack_button != null:
		_attack_button.modulate = Color("#aadfff") if _attack_touch >= 0 else Color.WHITE
	if _client != null and _client.welcomed:
		if _view3d == null:
			var pos: Vector2 = Vector2(_client.predicted_hero().get("pos", _camera_2d.position))
			_camera_2d.position = _overview_target if _overview_active else _camera_2d.position.lerp(pos, clampf(delta * 8.0, 0.0, 1.0))
		_direction_hud.set_view(_view3d, get_canvas_transform(), not _over and not _leaving)
	_refresh_labels()
	_refresh_recall()
	if _upgrade_hud != null and _client != null:
		var upgrade_snap := _client.last_snapshot()
		var upgrade_offer: Dictionary = upgrade_snap.get("own_upgrade", {})
		_upgrade_hud.refresh(upgrade_snap, _skill(int(upgrade_offer.get("slot", -1))), _client.map_cfg().get("upgrades", {}), not _over and not _leaving)
	if _shop != null and _client != null:
		_shop.refresh(_client.last_snapshot(), _client.entity_id(), not _over and not _leaving)
	if _team_signals != null:
		_team_signals.refresh(not _over and not _leaving)
	if _client != null and _battle_audio != null and not _over and not _leaving:
		_battle_audio.observe(_client.last_snapshot(), _client)
		_refresh_blessing(_client.last_snapshot())
	if _client != null and _battle_readout != null:
		_battle_readout.refresh(_client.last_snapshot(), _client.render_entities(), _client.entity_id(), _battle_point, delta)
		if _view3d == null:
			var visible_ids: Dictionary[int, bool] = {}
			for actor: Dictionary in _client.frame_render_entities():
				if int(actor.kind) != ArenaConstants.KIND_HERO:
					continue
				var actor_id: int = int(actor.id)
				var alive: bool = bool(actor.alive)
				visible_ids[actor_id] = true
				if alive:
					_impact_fall.erase(actor_id)
				elif _impact_alive.get(actor_id, false):
					_impact_fall[actor_id] = 0.0
				if _impact_fall.has(actor_id):
					_impact_fall[actor_id] += delta
				_impact_alive[actor_id] = alive
			for actor_id: int in _impact_alive.keys():
				if not visible_ids.has(actor_id):
					_impact_alive.erase(actor_id)
					_impact_fall.erase(actor_id)
	if _view3d == null:
		queue_redraw()

func _battle_point(point: Vector2, overhead: bool) -> Vector2:
	var pixel: Vector2
	if _view3d != null and _view3d.camera() != null:
		var camera: Camera3D = _view3d.camera()
		var at: Vector3 = ArenaBattleView3D.to3(point) + Vector3(0, 3.2 if overhead else 1.4, 0)
		if camera.is_position_behind(at):
			return Vector2.INF
		pixel = camera.unproject_position(at)
	else:
		var offset: Vector2 = Vector2(0, -1.6) if overhead else Vector2.ZERO
		pixel = get_global_transform_with_canvas() * (point + offset)
	return _battle_readout.get_global_transform_with_canvas().affine_inverse() * pixel

func _refresh_recall() -> void:
	if _client == null or _recall_btn == null:
		return
	var snap := _client.last_snapshot()
	var own: Dictionary = snap.get("own_recall", {})
	var visible := not _over and not _leaving and _client.welcomed and not own.is_empty()
	_recall_btn.visible = visible
	if not visible:
		_recall_progress.hide()
		return
	var now := int(snap.tick)
	var active: Dictionary = snap.get("active_recalls", {})
	var remaining := maxi(0, int(active.get(_client.entity_id(), 0)) - now)
	var cooldown := maxi(0, int(own.ready) - now)
	_recall_btn.disabled = remaining > 0 or cooldown > 0 or _recall_queued or not bool(_client.predicted_hero().get("alive", false))
	_recall_progress.visible = remaining > 0
	if remaining > 0:
		_recall_progress.value = 1.0 - clampf(float(remaining) / maxf(1.0, float(own.duration)), 0.0, 1.0)
	var label := tr("BATTLE_RECALL")
	if cooldown > 0 and remaining == 0:
		label += " %d" % ceili(float(cooldown) * ArenaConstants.TICK_DT)
	if _recall_btn.text != label:
		_recall_btn.text = label


func _refresh_labels() -> void:
	if _client == null:
		return
	for e: Dictionary in _client.last_snapshot().get("entities", []):
		if int(e.get("id", 0)) == _client.entity_id():
			_hp_label.text = "%s: %.0f/%.0f" % [tr("HUD_KIND_HERO"), float(e.get("hp", 0.0)), float(e.get("hp_max", 1.0))]
			break
	_net_label.visible = _debug_hud
	_net_label.text = "%s\n%s" % [tr("HUD_RTT_MS") % _client.avg_rtt_ms(), tr("HUD_SNAPSHOTS") % _client.snapshots]

const Telegraphs = preload("res://scripts/client/combat_telegraphs.gd")

func _draw_combat_telegraphs(entities: Array[Dictionary]) -> void:
	var snap: Dictionary = _client.last_snapshot()
	var mine: int = _client.entity_id()
	var team: int = ArenaConstants.TEAM_PLAYER
	for e: Dictionary in entities:
		if int(e.id) == mine:
			team = int(e.team)
			break
	var now: float = Telegraphs.render_tick(_client, snap)
	for zone: Dictionary in snap.get("telegraphs", []):
		if now >= float(zone.until_tick):
			continue
		var tint: Color = Telegraphs.circle_color(team, zone)
		var fill: float = Telegraphs.progress(now, float(zone.cast_tick), float(zone.start_tick))
		var at: Vector2 = zone.pos
		var radius: float = float(zone.radius)
		draw_circle(at, radius, Color(tint, 0.14))
		draw_circle(at, radius * sqrt(fill), Color(tint, 0.32))
		draw_arc(at, radius, 0.0, TAU, 48, Color(tint, 0.92), 0.12, true)

func _draw() -> void:
	if _client == null or _view3d != null:
		return # 3D-вид рисует карту и сущности сам; HUD остаётся на CanvasLayer
	var m: Dictionary = _client.map_cfg()
	if _radii.x < 0.0 and not _client.hero_cfg().is_empty() and not m.is_empty():
		# TODO: радиус по герою, когда героев станет больше одного.
		_radii = Vector3(float(_client.hero_cfg().get("body_radius", 0.6)), float(m.get("core_radius", 1.2)),
			float((m.get("creeps", {}) as Dictionary).get("body_radius", 0.45)))
	var hero_r: float = _radii.x if _radii.x >= 0.0 else 0.6
	var core_r: float = _radii.y if _radii.x >= 0.0 else 1.2
	var creep_r: float = _radii.z if _radii.x >= 0.0 else 0.45
	var hx: float = float(m.get("half_width", 4.0))
	var hz: float = float(m.get("half_length", 30.0))
	draw_rect(Rect2(-hx, -hz, hx * 2.0, hz * 2.0), COLOR_BORDER, false, 0.12)
	for shape: PackedVector2Array in _trail_shapes:
		draw_colored_polygon(shape, Color("#88704d"))
	_draw_brush_zones()
	# Фонтаны у ядер
	var core_z: float = float(m.get("core_z", 27.0))
	var fr: float = float(m.get("fountain_radius", 4.0))
	draw_circle(Vector2(0.0, -core_z), fr, Color(COLOR_CORE0.r, COLOR_CORE0.g, COLOR_CORE0.b, 0.10))
	draw_circle(Vector2(0.0, core_z), fr, Color(COLOR_CORE1.r, COLOR_CORE1.g, COLOR_CORE1.b, 0.10))
	# Препятствия «Рубеж V2» из map.json (башни, Страж, камни): те же круги,
	# что считает общая симуляция; клиент ничего не решает, только рисует.
	var ents: Array[Dictionary] = _client.render_entities()
	var pos_by_id: Dictionary[int, Vector2] = {}
	var has_towers: bool = false
	var has_strazh: bool = false
	for e: Dictionary in ents:
		pos_by_id[int(e.get("id", 0))] = Vector2(e.get("pos", Vector2.ZERO))
		if int(e.get("kind", 0)) == ArenaConstants.KIND_TOWER:
			has_towers = true
		elif int(e.get("kind", 0)) == ArenaConstants.KIND_STRAZH:
			has_strazh = true
	_draw_combat_telegraphs(ents)
	var danger_towers: Dictionary[int, bool] = {}
	for tower: Dictionary in Telegraphs.tower_marks(ents, _client.entity_id()):
		danger_towers[int(tower.id)] = true
	# Сервер без tower.json присылает башни только как препятствия карты.
	if not has_towers:
		for t: Variant in m.get("towers", []):
			_draw_obstacle(t, ArenaConstants.OBSTACLE_RADIUS_TOWER)
	if not has_strazh:
		_draw_obstacle(m.get("strazh", {}), ArenaConstants.OBSTACLE_RADIUS_STRAZH)
	else:
		# Логово Стража (MAP.md): кольцо lair_radius.
		var lair: Variant = m.get("strazh", {})
		if lair is Dictionary:
			var lp: Array = (lair as Dictionary).get("pos", [0.0, 0.0])
			draw_arc(Vector2(float(lp[0]), float(lp[1])), float((lair as Dictionary).get("lair_radius", 6.5)), 0.0, TAU, 48, Color(COLOR_STRAZH, 0.35), 0.1, true)
	for st: Variant in m.get("stones", []):
		_draw_obstacle(st, ArenaConstants.OBSTACLE_RADIUS_STONE)
	# Camps contain no new collision shapes. Their floor marks are tactical, not walls.
	var camp_cfg: Dictionary = m.get("side_camps", {})
	var camp_r: float = float(camp_cfg.get("body_radius", 0.48))
	for site: Variant in camp_cfg.get("sites", []):
		if not site is Dictionary:
			continue
		var center: Vector2 = ArenaCampRules.point(site.get("center"))
		if center.is_finite():
			var tint: Color = COLOR_CAMP_WEST if String(site.get("reward", ArenaCampRules.DEFAULT_REWARD)) == "heal" else COLOR_CAMP_EAST
			draw_arc(center, float(camp_cfg.get("leash_radius", 5.2)), 0.0, TAU, 44, Color(tint, 0.25), 0.09, true)
	var hastened: Dictionary[int, bool] = {}
	for e: Dictionary in ents:
		if int(e.get("kind", 0)) == ArenaConstants.KIND_CAMP and not bool(e.get("alive", false)):
			if float(e.get("stun", 0.0)) > 0.0 and int(e.get("target", 0)) > 0:
				hastened[int(e.target)] = true
	for e: Dictionary in ents:
		var pos: Vector2 = Vector2(e.get("pos", Vector2.ZERO))
		var kind: int = int(e.get("kind", 0))
		var team: int = int(e.get("team", 0))
		var color: Color = COLOR_PLAYER if team == ArenaConstants.TEAM_PLAYER else COLOR_BOT
		# Выстрел (башня, Ядро, герой): луч к цели, пока снимок её показывает.
		var shot: int = int(e.get("target", 0))
		if shot != 0 and pos_by_id.has(shot) and bool(e.get("alive", true)):
			var hostile_lock: bool = kind == ArenaConstants.KIND_TOWER and danger_towers.has(int(e.id))
			var beam_color: Color = Color(Telegraphs.HOSTILE, 0.95) if hostile_lock else COLOR_SHOT
			draw_line(pos, pos_by_id[shot], beam_color, 0.2 if hostile_lock else (0.14 if kind != ArenaConstants.KIND_HERO else 0.07), true)
		if kind == ArenaConstants.KIND_CORE:
			color = COLOR_CORE0 if team == ArenaConstants.TEAM_PLAYER else COLOR_CORE1
			draw_circle(pos, core_r, color)
			_draw_hp_bar(e, pos, core_r)
			continue
		if kind == ArenaConstants.KIND_STRAZH:
			var sd: Variant = m.get("strazh", {})
			var sr: float = float((sd as Dictionary).get("radius", ArenaConstants.OBSTACLE_RADIUS_STRAZH)) if sd is Dictionary else ArenaConstants.OBSTACLE_RADIUS_STRAZH
			if not bool(e.get("alive", true)):
				draw_circle(pos, sr, COLOR_RUIN)
				continue
			var phase: int = (int(e.get("level", 0)) >> ArenaConstants.STRAZH_PHASE_SHIFT) & ArenaConstants.STRAZH_PHASE_MASK
			var heading: float = float(e.get("rot", 0.0))
			if phase == ArenaConstants.STRAZH_WINDUP or phase == ArenaConstants.STRAZH_IMPACT:
				var boss: Dictionary = m.get("strazh_boss", {})
				var range_m: float = float(boss.get("attack_range", 9.0))
				var spread: float = deg_to_rad(float(boss.get("attack_half_angle_deg", 38.0)))
				var edge: PackedVector2Array = []
				for j: int in range(25):
					edge.append(pos + Vector2.from_angle(heading + lerpf(-spread, spread, float(j) / 24.0)) * range_m)
				var wedge: PackedVector2Array = PackedVector2Array([pos])
				wedge.append_array(edge)
				var warning: Color = Color(1.0, 0.68, 0.18, 0.35) if phase == ArenaConstants.STRAZH_WINDUP else Color(1.0, 0.29, 0.15, 0.48)
				draw_colored_polygon(wedge, Color(warning, 0.18))
				var fill: float = sqrt(Telegraphs.guardian_progress(_client, _client.last_snapshot())) if phase == ArenaConstants.STRAZH_WINDUP else 1.0
				var inner := PackedVector2Array([pos])
				for point: Vector2 in edge:
					inner.append(pos.lerp(point, fill))
				if fill > 0.001:
					draw_colored_polygon(inner, warning)
				wedge.append(pos)
				draw_polyline(wedge, Color(warning, 0.93), 0.12, true)
			draw_circle(pos, sr, COLOR_STRAZH.darkened(0.43) if phase == ArenaConstants.STRAZH_SLEEP else COLOR_STRAZH)
			if phase != ArenaConstants.STRAZH_SLEEP:
				draw_line(pos, pos + Vector2.from_angle(heading) * sr, Color("#f3dfa0"), 0.19, true)
			_draw_hp_bar(e, pos, sr)
			continue
		if kind == ArenaConstants.KIND_TOWER:
			var tr_r: float = _tower_radius(int(e.get("id", 0)), m)
			if not bool(e.get("alive", true)):
				draw_circle(pos, tr_r, COLOR_RUIN)
				continue
			color = COLOR_CORE0 if team == ArenaConstants.TEAM_PLAYER else COLOR_CORE1
			draw_circle(pos, tr_r, color)
			draw_circle(pos, tr_r * 0.45, Color(0.1, 0.1, 0.12, 0.6))
			_draw_hp_bar(e, pos, tr_r)
			continue
		if kind == ArenaConstants.KIND_RIVER_SPIRIT:
			if bool(e.get("alive", false)):
				var gem := PackedVector2Array([pos + Vector2(0, -0.75), pos + Vector2(0.58, 0), pos + Vector2(0, 0.75), pos + Vector2(-0.58, 0)])
				draw_colored_polygon(gem, Color("#81f9ff"))
				_draw_hp_bar(e, pos, 0.62)
			continue
		if kind == ArenaConstants.KIND_CAMP:
			var idx: int = (int(e.get("id", ArenaConstants.CAMP_ID_FIRST)) - ArenaConstants.CAMP_ID_FIRST) / 2
			var sites: Array = camp_cfg.get("sites", [])
			var reward: String = String(sites[idx].get("reward", ArenaCampRules.DEFAULT_REWARD)) if idx >= 0 and idx < sites.size() and sites[idx] is Dictionary else ArenaCampRules.DEFAULT_REWARD
			# Цвет зверя — по награде его лагеря, как и круг лагеря (ревью №34).
			var tint: Color = COLOR_CAMP_WEST if reward == "heal" else COLOR_CAMP_EAST
			_draw_side_monster(e, pos, camp_cfg, camp_r, tint)
			continue
		if kind == ArenaConstants.KIND_CREEP:
			# Крипы — маленькие нейтральные кружки (арт придёт отдельным PR).
			var rank: int = int(e.get("level", 1))
			var r0: float = creep_r * (1.45 if rank == ArenaStrazhBlessing.BANNER else 1.0)
			if rank >= ArenaStrazhBlessing.EMPOWERED and bool(e.get("alive", true)):
				draw_arc(pos, r0 * 1.4, 0.0, TAU, 20, Color("#ffe28f"), 0.14, true)
			draw_circle(pos, r0, Color(COLOR_CREEP, 0.9 if bool(e.get("alive", true)) else 0.3))
			continue
		# Ревью #35: у каждого героя свой body_radius (как в симуляции).
		var hr: float = float(_client.hero_cfg_of(int(e.get("id", 0))).get("body_radius", hero_r))
		if _training and int(e.id) == ArenaPracticeSim.DUMMY:
			draw_circle(pos, hr, Color("#daac64"))
			draw_circle(pos, hr * 0.60, color)
			draw_circle(pos, hr * 0.28, Color("#daac64"))
			continue
		if not bool(e.get("alive", true)):
			var fall: float = ArenaImpactStyle.value("fall_time")
			var age: float = _impact_fall.get(int(e.id), fall)
			if age < fall:
				var t: float = clampf(age / fall, 0.0, 1.0)
				draw_set_transform(pos, float(e.get("rot", 0.0)), Vector2(1.0 + 0.4 * t, 1.0 - 0.66 * t))
				# Bugbot #44: падающий герой сохраняет свой цвет (как живой в 5 на 5).
				var fall_body: Color = Color.from_string(str(_client.hero_cfg_of(int(e.get("id", 0))).get("color", "")), color) if not _client.lineup().is_empty() else color
				draw_circle(Vector2.ZERO, hr, Color(fall_body, 1.0 - t))
				draw_set_transform(Vector2.ZERO)
			else:
				draw_arc(pos, hr, 0.0, TAU, 24, Color(color, 0.4), 0.1, true)
			continue
		if _battle_readout != null:
			var kick: float = _battle_readout.recoil(int(e.id))
			pos -= Vector2.from_angle(float(e.get("rot", 0.0))) * kick
		# 5 на 5: у каждого героя свой цвет (hero_<id>.json → color), кольцо — цвет команды,
		# свой герой — белое кольцо, сверху первая буква имени.
		var hcfg: Dictionary = _client.hero_cfg_of(int(e.get("id", 0)))
		var body: Color = Color.from_string(str(hcfg.get("color", "")), color) if not _client.lineup().is_empty() else color
		draw_circle(pos, hr, body)
		if not _client.lineup().is_empty():
			draw_arc(pos, hr + 0.1, 0.0, TAU, 24, color, 0.16, true)
			if int(e.get("id", 0)) == _client.entity_id():
				draw_arc(pos, hr + 0.3, 0.0, TAU, 24, Color.WHITE, 0.08, true)
			var name_text: String = tr(str(hcfg.get("name_key", "")))
			if not name_text.is_empty():
				draw_string(ThemeDB.fallback_font, pos + Vector2(-0.35, -hr - 0.25), name_text.left(1), HORIZONTAL_ALIGNMENT_CENTER, 0.7, 1, Color.WHITE)
		if hastened.has(int(e.get("id", 0))):
			draw_arc(pos, hr + 0.32, 0.0, TAU, 24, COLOR_CAMP_EAST, 0.115, true)
		# Направление героя
		var rot: float = float(e.get("rot", 0.0))
		draw_line(pos, pos + Vector2.from_angle(rot) * 0.95, Color(0, 0, 0, 0.6), 0.08, true)
		if float(e.get("stun", 0.0)) > 0.0:
			draw_arc(pos, hr + 0.25, 0.0, TAU, 24, Color(1.0, 0.95, 0.3), 0.09, true)
	for p: Dictionary in _client.projectiles_view():
		draw_circle(Vector2(p.get("pos", Vector2.ZERO)), PROJECTILE_RADIUS, COLOR_PROJECTILE)

## Competitive client is currently 2D; canonical footprint markers stay legible until 3D client migration.
func _draw_brush_zones() -> void:
	for zone: ArenaBrush.Zone in _brush_zones:
		var outline := PackedVector2Array()
		for i: int in 24:
			outline.append(zone.pos + Vector2.from_angle(TAU * float(i) / 24.0) * zone.radii)
		draw_colored_polygon(outline, Color(0.16, 0.33, 0.18, 0.78))
		outline.append(outline[0])
		draw_polyline(outline, Color(0.39, 0.62, 0.32, 0.91), 0.095, true)
		for j: int in 6:
			var offset: Vector2 = Vector2.from_angle(float(j) * 2.399963) * zone.radii * 0.54
			var p: Vector2 = zone.pos + offset
			draw_polyline(PackedVector2Array([p + Vector2(-0.15, -0.15), p, p + Vector2(0.09, -0.22)]),
				Color(0.52, 0.73, 0.36, 0.90), 0.055, true)



func _draw_side_monster(e: Dictionary, pos: Vector2, cfg: Dictionary, radius: float, tint: Color) -> void:
	var phase: int = int(e.get("level", 0))
	if not bool(e.get("alive", false)):
		draw_arc(pos, radius + 0.2, 0.0, TAU, 24, Color(tint, 0.32), 0.10, true)
		if phase > 0:
			var until: float = (float(phase) / maxf(float(cfg.get("respawn_sec", 48.0)), 1.0))
			draw_arc(pos, radius + 0.28, -PI * 0.5, -PI * 0.5 + TAU * until, 22,
				Color(tint, 0.76), 0.10, true)
		return
	var angle: float = float(e.get("rot", 0.0))
	if phase == ArenaCampRules.State.WINDUP:
		var half: float = deg_to_rad(float(cfg.get("attack_half_deg", 42.0)))
		var reach: float = float(cfg.get("bite_range", 1.55))
		var fan: PackedVector2Array = [pos]
		for i: int in 15:
			fan.append(pos + Vector2.from_angle(lerpf(angle - half, angle + half, float(i)/14.0)) * reach)
		draw_colored_polygon(fan, Color(1.0, 0.47, 0.22, 0.39))
		fan.append(pos)
		draw_polyline(fan, Color(1.0, 0.65, 0.34, 0.92), 0.065, true)
	var fill: Color = tint.darkened(0.36 if phase == ArenaCampRules.State.RETURN else 0.12)
	draw_circle(pos, radius, fill)
	draw_line(pos, pos + Vector2.from_angle(angle) * radius * 1.28, Color(0.12, 0.24, 0.19), 0.10, true)
	_draw_hp_bar(e, pos, radius)

func _tower_radius(id: int, m: Dictionary) -> float:
	var towers: Array = m.get("towers", [])
	var i: int = id - ArenaConstants.TOWER_ID_FIRST
	if i >= 0 and i < towers.size() and towers[i] is Dictionary:
		return float((towers[i] as Dictionary).get("radius", ArenaConstants.OBSTACLE_RADIUS_TOWER))
	return ArenaConstants.OBSTACLE_RADIUS_TOWER

## Полоска hp над зданием или боссом.
func _draw_hp_bar(e: Dictionary, pos: Vector2, radius: float) -> void:
	var frac: float = clampf(float(e.get("hp", 0.0)) / maxf(1.0, float(e.get("hp_max", 1.0))), 0.0, 1.0)
	var w: float = radius * 2.0
	var top: Vector2 = pos + Vector2(-radius, -radius - 0.6)
	draw_rect(Rect2(top, Vector2(w, 0.28)), Color(0, 0, 0, 0.6))
	draw_rect(Rect2(top, Vector2(w * frac, 0.28)), Color(0.4, 0.95, 0.45, 0.9))

func _draw_obstacle(src: Variant, default_radius: float) -> void:
	if not (src is Dictionary) or (src as Dictionary).is_empty():
		return
	var d: Dictionary = src
	var p: Array = d.get("pos", [0.0, 0.0])
	draw_circle(Vector2(float(p[0]), float(p[1])), float(d.get("radius", default_radius)), COLOR_OBSTACLE)
