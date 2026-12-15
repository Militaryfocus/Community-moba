extends SceneTree
## Управление и обзор в офлайн-матче 5 на 5 (dev10b): в ландшафте и портрете на экранах телефона
## экранный джойстик, кнопки умений, «В меню», «Обзор» и мини-карта целиком на экране; касание
## джойстика двигает героя, нажатие кнопки умения запускает его; камера 3D показывает всё поле
## по ширине и достаточно вглубь. Нужен 3D-вид (карта песочницы), поэтому тест идёт в
## собранной песочнице (tools/stage_dev5.sh): в корневом проекте он только проверяет 2D.
## Запуск: godot --headless --path <каталог> -s res://tests/run_controls.gd

var checks: int = 0
var fails: int = 0

func _initialize() -> void:
	_run.call_deferred()

func _check(ok: bool, label: String) -> void:
	checks += 1
	if not ok:
		fails += 1
	print(("PASS: " if ok else "FAIL: ") + label)

func _touch(win: Window, pos: Vector2, pressed: bool) -> void:
	var ev := InputEventScreenTouch.new()
	ev.index = 0
	ev.position = win.get_final_transform() * pos
	ev.pressed = pressed
	win.push_input(ev)

func _drag(win: Window, pos: Vector2) -> void:
	var ev := InputEventScreenDrag.new()
	ev.index = 0
	ev.position = win.get_final_transform() * pos
	win.push_input(ev)

## Кнопки Android получают эмулированные из касания события мыши.
func _tap_button(win: Window, b: Control) -> void:
	var c: Vector2 = win.get_final_transform() * b.get_global_rect().get_center()
	var down := InputEventMouseButton.new()
	down.button_index = MOUSE_BUTTON_LEFT
	down.position = c
	down.global_position = c
	down.pressed = true
	win.push_input(down)
	var up := InputEventMouseButton.new()
	up.button_index = MOUSE_BUTTON_LEFT
	up.position = c
	up.global_position = c
	up.pressed = false
	win.push_input(up)

func _inside(vis: Rect2, r: Rect2) -> bool:
	return vis.encloses(r) and r.size.x > 1.0 and r.size.y > 1.0

func _frames(n: int) -> void:
	for _i: int in range(n):
		await physics_frame

func _scenario(label: String, size: Vector2i, leave: bool = false) -> void:
	root.gui_embed_subwindows = true
	ArenaClientConfig.offline_5v5 = true
	ArenaClientConfig.player_hero = "ratibor"
	var win := Window.new()
	win.size = size
	win.content_scale_mode = Window.CONTENT_SCALE_MODE_CANVAS_ITEMS
	win.content_scale_aspect = Window.CONTENT_SCALE_ASPECT_EXPAND
	win.content_scale_size = Vector2i(1280, 720)
	root.add_child(win)
	var world: Node = (load("res://scenes/client_world.tscn") as PackedScene).instantiate()
	win.add_child(world)
	await _frames(90)
	var vis: Rect2 = win.get_visible_rect()
	var cl: ArenaGameClient = world.get("_client")
	_check(cl.welcomed, "%s: матч начался (WELCOME получен)" % label)
	var joy: Control = world.get("_joystick")
	_check(_inside(vis, joy.get_global_rect()), "%s: зона джойстика на экране %s в %s" % [label, joy.get_global_rect(), vis])
	var idle: Vector2 = joy.get_global_rect().position + joy.idle_center()
	_check(vis.has_point(idle) and idle.x < vis.size.x * 0.5 and idle.y > vis.size.y * 0.5, "%s: джойстик нарисован в левой нижней части (%s)" % [label, idle])
	var all_ok: bool = world.get("_skill_buttons").size() == 3
	for b: Button in world.get("_skill_buttons"):
		all_ok = all_ok and b.is_visible_in_tree() and _inside(vis, b.get_global_rect())
	_check(all_ok, "%s: три кнопки умений на экране" % label)
	var menu_btn: Button = world.get("_menu_btn")
	var zoom_btn: Button = world.get("_zoom_btn")
	var mini: Control = world.get("_minimap")
	# Худший случай подписей: у всех трёх идёт перезарядка. Кнопки не растут и не вылезают за экран.
	var before: Array[Vector2] = []
	for b: Button in world.get("_skill_buttons"):
		before.append(b.size)
	world.set_physics_process(false) # isolate the layout fixture from real server cooldowns
	world.set("_cds", [9.5, 9.5, 14.5])
	world.call("_refresh_skill_buttons")
	await _frames(3)
	var stable: bool = true
	var bi: int = 0
	var rects: Array[Rect2] = []
	for b: Button in world.get("_skill_buttons"):
		stable = stable and b.size.is_equal_approx(before[bi]) and _inside(vis, b.get_global_rect())
		for o: Rect2 in rects:
			stable = stable and not o.intersects(b.get_global_rect())
		rects.append(b.get_global_rect())
		bi += 1
	_check(stable, "%s: кнопки умений с перезарядкой не растут, не пересекаются и не уходят за экран" % label)
	# Остаток перезарядки виден: подпись внутри кнопки, текст помещается по ширине.
	var cd_ok: bool = true
	for b: Button in world.get("_skill_buttons"):
		var cdl: Label = b.get_node("Cooldown")
		cd_ok = cd_ok and cdl.visible and cdl.text.length() > 0 and b.get_global_rect().encloses(cdl.get_global_rect()) and cdl.get_minimum_size().x <= b.size.x
	_check(cd_ok, "%s: остаток перезарядки виден отдельной подписью внутри каждой кнопки" % label)
	world.set("_cds", [0.0, 0.0, 0.0])
	world.call("_refresh_skill_buttons")
	var cd_hidden: bool = true
	for b: Button in world.get("_skill_buttons"):
		cd_hidden = cd_hidden and not (b.get_node("Cooldown") as Label).visible
	_check(cd_hidden, "%s: без перезарядки подпись скрыта" % label)
	world.set_physics_process(true)
	var attack: Button = world.get("_attack_button")
	_check(_inside(vis, attack.get_global_rect()) and not attack.get_global_rect().intersects(rects[2]),
		"%s: обычная атака целиком на экране и не накрывает умения" % label)
	_check(not (world.get("_status") as Label).visible and not (world.get("_net_label") as Label).visible, "%s: «Матч пошёл» и счётчики RTT/снимков скрыты" % label)
	var snap_hp: String = ""
	for se: Dictionary in cl.render_entities(): # сверка с тем, что рисуют полоски
		if int(se.get("id", 0)) == cl.entity_id():
			snap_hp = "%.0f/%.0f" % [float(se.get("hp", 0.0)), float(se.get("hp_max", 1.0))]
	world.call("_refresh_labels")
	_check((world.get("_hp_label") as Label).text.ends_with(snap_hp) and not snap_hp.is_empty(), "%s: hp в углу берётся из снимка сервера (%s)" % [label, snap_hp])
	_check((world.get("_hp_label") as Label).text.count("\n") == 0, "%s: вместо списка из 10 героев и крипов — одна строка hp" % label)
	_check(menu_btn.visible and _inside(vis, menu_btn.get_global_rect()), "%s: кнопка «В меню» на экране" % label)
	_check(zoom_btn.visible and _inside(vis, zoom_btn.get_global_rect()), "%s: кнопка «Обзор» на экране" % label)
	_check(_inside(vis, mini.get_global_rect()) and not mini.get_global_rect().intersects(joy.get_global_rect()), "%s: мини-карта на экране и не накрывает джойстик" % label)
	# Безопасная зона: вырез 120 px справа и 60 px снизу — HUD сдвигается внутрь.
	world.call("set_extra_insets", 0.0, 0.0, 120.0, 60.0)
	await _frames(3)
	var k: float = win.get_final_transform().x.x
	var safe_rect: Rect2 = Rect2(Vector2.ZERO, vis.size - Vector2(120.0 / k, 60.0 / k))
	var safe_ok: bool = true
	for b: Button in world.get("_skill_buttons"):
		safe_ok = safe_ok and safe_rect.encloses(b.get_global_rect())
	safe_ok = safe_ok and safe_rect.encloses(attack.get_global_rect())
	safe_ok = safe_ok and safe_rect.encloses(menu_btn.get_global_rect()) and safe_rect.encloses(zoom_btn.get_global_rect()) and safe_rect.encloses(joy.get_global_rect())
	_check(safe_ok, "%s: при вырезе 120 px справа и 60 px снизу кнопки, джойстик и меню внутри безопасной зоны" % label)
	world.call("set_extra_insets", 0.0, 0.0, 0.0, 0.0)
	await _frames(3)
	# Мини-карта перерисовывается около 10 раз в секунду.
	var mm: ArenaMinimap = mini
	var n0: int = mm.redraw_count
	var t0: int = Time.get_ticks_msec()
	await _frames(45)
	var rate: float = float(mm.redraw_count - n0) / (float(Time.get_ticks_msec() - t0) / 1000.0)
	_check(rate > 4.0 and rate < 14.0, "%s: мини-карта перерисовывается ~10 Гц (%.1f)" % [label, rate])
	# Движение: касание зоны джойстика и сдвиг вверх (к врагу).
	var p0: Vector2 = Vector2(cl.predicted_hero().get("pos", Vector2.ZERO))
	_touch(win, idle, true)
	_drag(win, idle + Vector2(0.0, -50.0))
	await _frames(40)
	var p1: Vector2 = Vector2(cl.predicted_hero().get("pos", Vector2.ZERO))
	var server: ArenaGameServer = null
	for n: Node in root.get_children():
		if n is ArenaGameServer:
			server = n
	var srv: ArenaSim = server.sim()
	var sp: Vector2 = Vector2(srv.get_entity_view(1).pos)
	_check(p1.y - p0.y > 2.0 and absf(p1.x - p0.x) < 0.5 and sp.distance_to(p1) < 1.5, "%s: джойстик ведёт героя к врагу (+%.1f м, сервер видит его там же)" % [label, p1.y - p0.y])
	_touch(win, idle + Vector2(0.0, -50.0), false)
	# Прицельный бросок работает даже без цели; тап вне дальности проверяется отдельно.
	var spear: Button = world.get("_skill_buttons")[0]
	var start: Vector2 = spear.get_global_rect().get_center()
	_touch(win, start, true)
	_drag(win, start + Vector2(30.0, -70.0))
	_touch(win, start + Vector2(30.0, -70.0), false)
	await _frames(6)
	_check(srv.get_skill_cd(1, 0) > 0.0, "%s: кнопка умения 1 запускает умение (перезарядка %.1f)" % [label, srv.get_skill_cd(1, 0)])
	# Камера: видно всё поле по ширине и вглубь.
	await _frames(60)
	var view: ArenaBattleView3D = world.get("_view3d")
	var cam: Camera3D = view.camera()
	var me: Vector2 = Vector2(cl.predicted_hero().get("pos", Vector2.ZERO))
	var shadow_prev: float = 0.0
	var cam_prev: Vector3 = cam.global_position
	var changed_all: bool = true
	var shadows_ok: bool = true
	for lvl: int in range(3):
		shadows_ok = shadows_ok and view.shadows_on() and view.shadow_distance() >= 40.0
		var depth: float = [10.0, 16.0, 22.0][view.zoom_level()]
		var half_w: float = [14.0, 17.0, 17.0][view.zoom_level()]
		var wide_ok: bool = true
		for sx: float in [-half_w, half_w]:
			wide_ok = wide_ok and vis.grow(2.0).has_point(cam.unproject_position(ArenaBattleView3D.to3(Vector2(sx, me.y)))) 
		var ahead: Vector2 = cam.unproject_position(ArenaBattleView3D.to3(Vector2(me.x, me.y + depth)))
		var behind: Vector2 = cam.unproject_position(ArenaBattleView3D.to3(Vector2(me.x, me.y - 6.0)))
		var self_px: Vector2 = cam.unproject_position(ArenaBattleView3D.to3(me))
		_check(wide_ok and vis.has_point(ahead) and vis.has_point(behind) and vis.has_point(self_px),
			"%s: обзор уровня %d: ширина ±%.0f м, %.0f м вперёд, 6 м назад, герой в кадре" % [label, view.zoom_level(), half_w, depth])
		if lvl < 2:
			cam_prev = cam.global_position
			zoom_btn.pressed.emit()
			await _frames(3)
			# Каждое нажатие «Обзор» меняет расстояние камеры (в портрете тоже).
			changed_all = changed_all and cam.global_position.distance_to(cam_prev) > 0.5
	_check(changed_all, "%s: каждое нажатие «Обзор» меняет камеру" % label)
	_check(shadows_ok, "%s: тени включены на всех уровнях, дальность не меньше 40 м (сейчас %.0f)" % [label, view.shadow_distance()])
	_check(view.zoom_level() == 0, "%s: кнопка «Обзор» переключает уровни" % label)
	# Выход: сервер и пара освобождаются (в тесте окно и серверные узлы убираем сами).
	if leave:
		menu_btn.pressed.emit()
		await _frames(5)
		_check(bool(world.get("_leaving")), "%s: кнопка «В меню» нажимается" % label)
	else:
		(world.get("_net") as ArenaNet).close_local()
	win.queue_free()
	for n: Node in root.get_children():
		if n is ArenaGameServer or (n is ArenaNet and n.name == "NetLocalServer"):
			n.queue_free()
	await _frames(3)

func _run() -> void:
	if not ArenaBattleView3D.available():
		print("SKIP: нет карты песочницы (3D-вид недоступен), тест управления идёт в собранной песочнице")
		quit(0)
		return
	await _scenario("ландшафт 2340x1036", Vector2i(2340, 1036))
	await _scenario("ландшафт 2400x1080", Vector2i(2400, 1080))
	await _scenario("ландшафт 1920x1080", Vector2i(1920, 1080))
	await _scenario("портрет 1080x2400", Vector2i(1080, 2400))
	await _scenario("портрет 1036x2340", Vector2i(1036, 2340), true)
	print("CONTROLS %d/%d" % [checks - fails, checks])
	quit(0 if fails == 0 else 1)
