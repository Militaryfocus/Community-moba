extends SceneTree
## Правки ревью при сборке dev11 (#38–#42): флаг атаки по умолчанию, квант аима
## для предсказания, окно удержания атаки, мини-карта после возврата камеры,
## частота перерисовки стрелок. Запуск: godot --headless --path . -s res://tests/run_dev11_fixes.gd

var failures: int = 0


func _initialize() -> void:
	_run.call_deferred()


func _check(ok: bool, label: String) -> void:
	print(("PASS: " if ok else "FAIL: ") + label)
	if not ok:
		failures += 1


func _run() -> void:
	var plain: Dictionary = ArenaProtocol.decode_input(ArenaProtocol.encode_input(1, Vector2.ZERO, 0, Vector2.ZERO))
	_check(plain.has("attack") and not bool(plain.attack), "input without attack flag does not attack")
	var aim := Vector2(0.333, -0.71)
	var wire: Dictionary = ArenaProtocol.decode_input(ArenaProtocol.encode_input(2, Vector2.ZERO, 1, aim, false, true))
	_check(Vector2(wire.aim).is_equal_approx(ArenaProtocol.quantize_unit(aim)), "prediction uses the same aim quantum as the server")
	_check(int(round(ArenaConstants.ATTACK_HOLD_SEC / ArenaConstants.TICK_DT)) == 6, "server attack hold window is 200 ms")

	# Мини-карта: после release_gesture движения того же пальца не отцепляют камеру.
	var map := ArenaMinimap.new()
	root.add_child(map)
	await process_frame
	var focus: Array[Vector2] = []
	map.focus_requested.connect(func(p: Vector2) -> void: focus.append(p))
	var press := InputEventScreenTouch.new()
	press.index = 3
	press.pressed = true
	press.position = Vector2(10, 10)
	map._gui_input(press)
	map.release_gesture()
	var drag := InputEventScreenDrag.new()
	drag.index = 3
	drag.position = map.get_global_rect().position + Vector2(50, 50)
	map._input(drag)
	var lift := InputEventScreenTouch.new()
	lift.index = 3
	lift.pressed = false
	lift.position = drag.position
	map._input(lift)
	_check(focus.size() == 1, "released minimap finger no longer moves the camera")
	map._gui_input(press)
	_check(focus.size() == 2, "next minimap touch works again")
	map.queue_free()

	# Стрелки за краем экрана: не чаще 10 раз в секунду.
	var arrows := ArenaOffscreenHeroes.new()
	root.add_child(arrows)
	await process_frame
	var started: int = Time.get_ticks_msec()
	var frames: int = 0
	while Time.get_ticks_msec() - started < 500:
		arrows.set_view(null, Transform2D.IDENTITY, true)
		frames += 1
		await process_frame
	_check(frames > 10 and arrows.redraw_count <= 7, "offscreen arrows redraw at ~10 Hz (%d redraws / %d frames)" % [arrows.redraw_count, frames])
	arrows.queue_free()

	# Тап по лагерю: зона привязки считается от центра лагеря, как на сервере.
	var world: Node = (load("res://scenes/client_world.tscn") as PackedScene).instantiate()
	ArenaClientConfig.offline_5v5 = true
	root.add_child(world)
	for i: int in 12:
		await physics_frame
	var client: ArenaGameClient = world.get("_client")
	if client != null and client.welcomed:
		var site_center: Vector2 = world.call("_camp_center", Vector2(-13.5, 2.0))
		_check(site_center.is_equal_approx(Vector2(-13.0, 0.0)), "camp creature maps to its site centre")
	else:
		_check(false, "offline world for camp centre check")
	world.queue_free()
	await process_frame
	print("DEV11 FIXES %s" % ("PASS" if failures == 0 else "FAIL"))
	quit(0 if failures == 0 else 1)
