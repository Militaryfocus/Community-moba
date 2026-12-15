extends SceneTree
## Offline 5v5 through the match scene. Use -- --require-3d for a staged APK project.

var checks: int = 0
var failures: int = 0

func _initialize() -> void:
	_run.call_deferred()

func _check(condition: bool, label: String) -> void:
	checks += 1
	failures += 0 if condition else 1
	print(("PASS: " if condition else "FAIL: ") + label)

func _frames(count: int) -> void:
	for i: int in count:
		await physics_frame

func _touch(win: Window, at: Vector2, id: int, down: bool) -> void:
	var ev := InputEventScreenTouch.new()
	ev.index = id
	ev.position = win.get_final_transform() * at
	ev.pressed = down
	win.push_input(ev)

func _drag(win: Window, at: Vector2, id: int) -> void:
	var ev := InputEventScreenDrag.new()
	ev.index = id
	ev.position = win.get_final_transform() * at
	win.push_input(ev)

func _run() -> void:
	var have_3d: bool = ArenaBattleView3D.available()
	if "--require-3d" in OS.get_cmdline_user_args() and not have_3d:
		_check(false, "real 3D map must be present in staged project")
		quit(1)
		return
	await _scenario(Vector2i(2340, 1036), have_3d)
	await _scenario(Vector2i(1036, 2340), have_3d)
	_test_indicator_geometry()
	print("COMBAT_CAMERA %s %d/%d" % ["3D" if have_3d else "2D", checks - failures, checks])
	quit(0 if failures == 0 else 1)

func _scenario(display: Vector2i, have_3d: bool) -> void:
	root.gui_embed_subwindows = true
	ArenaClientConfig.offline_5v5 = true
	ArenaClientConfig.player_hero = "ratibor"
	var win := Window.new()
	win.size = display
	win.content_scale_mode = Window.CONTENT_SCALE_MODE_CANVAS_ITEMS
	win.content_scale_aspect = Window.CONTENT_SCALE_ASPECT_EXPAND
	win.content_scale_size = Vector2i(1280, 720)
	root.add_child(win)
	var world: Node = (load("res://scenes/client_world.tscn") as PackedScene).instantiate()
	win.add_child(world)
	await _frames(18)

	var mini: ArenaMinimap = world.get("_minimap")
	var joystick: ArenaJoystick = world.get("_joystick")
	var client: ArenaGameClient = world.get("_client")
	_check(client.welcomed and client.lineup().size() == 10, "%s: real offline 5v5" % display)
	var mini_rect: Rect2 = mini.get_global_rect()
	var at: Vector2 = mini_rect.position + mini.to_px(Vector2(5.0, 16.0))
	_touch(win, at, 4, true)
	await _frames(5)
	_check(bool(world.get("_overview_active")), "%s: tapping minimap detaches the existing camera" % display)
	_check(Vector2(world.get("_overview_target")).distance_to(Vector2(5.0, 16.0)) < 0.1, "%s: tap position uses correct zoom and orientation" % display)

	if have_3d:
		var view: ArenaBattleView3D = world.get("_view3d")
		var target := Vector3(5.0, 0.6, -16.0)
		var projected: Vector2 = view.camera().unproject_position(target)
		_check(projected.distance_to(win.get_visible_rect().get_center()) < 2.0, "%s: 3D aim point moves to the centre of the frame" % display)
	else:
		var fallback: Camera2D = world.get("_camera_2d")
		_check(fallback.get_screen_center_position().distance_to(Vector2(5.0, 16.0)) < 0.2, "%s: 2D camera centres on the actual map point" % display)

	_drag(win, mini_rect.end + Vector2(30, 30), 5)
	_check(Vector2(world.get("_overview_target")).distance_to(Vector2(5.0, 16.0)) < 0.1, "%s: unrelated finger cannot pan" % display)
	_drag(win, mini_rect.end + Vector2(30, 30), 4)
	_check(Vector2(world.get("_overview_target")).distance_to(Vector2(17.0, -32.0)) < 0.1, "%s: captured swipe continues beyond the minimap but clamps within the field" % display)
	_touch(win, mini_rect.end + Vector2(30, 30), 4, false)
	_check(bool(world.get("_overview_active")), "%s: lifting the finger keeps the chosen view" % display)
	var j: Vector2 = joystick.get_global_rect().position + joystick.idle_center()
	_touch(win, j, 0, true)
	_drag(win, j - Vector2(0, 48), 0)
	await _frames(12)
	_check(not bool(world.get("_overview_active")) and joystick.value.length() > 0.5, "%s: moving the joystick restores follow mode without losing movement" % display)
	_touch(win, j - Vector2(0, 48), 0, false)
	await _frames(15)
	if have_3d:
		var view: ArenaBattleView3D = world.get("_view3d")
		var hero: Vector2 = client.predicted_hero().get("pos", Vector2.ZERO)
		var px: Vector2 = view.camera().unproject_position(ArenaBattleView3D.to3(hero))
		_check(win.get_visible_rect().has_point(px), "%s: local hero is in frame after recenter" % display)
	win.queue_free()
	for node: Node in root.get_children():
		if node is ArenaNet or node is ArenaGameServer:
			node.queue_free()
	await _frames(3)

func _test_indicator_geometry() -> void:
	var mine: Dictionary = {"id": 1, "pos": Vector2.ZERO}
	var nearby: Dictionary = {"id": 2, "kind": ArenaConstants.KIND_HERO, "pos": Vector2(9, 0), "alive": true}
	_check(ArenaOffscreenHeroes.eligible(mine, nearby), "nearby live teammate or foe can be marked")
	nearby["id"] = 1
	_check(not ArenaOffscreenHeroes.eligible(mine, nearby), "never mark the controlled hero")
	nearby["id"] = 2
	nearby["alive"] = false
	_check(not ArenaOffscreenHeroes.eligible(mine, nearby), "dead actors never get arrows")
	nearby["alive"] = true
	nearby["pos"] = Vector2(24, 0)
	_check(not ArenaOffscreenHeroes.eligible(mine, nearby), "far-away actors never get arrows")
	var r := Rect2(20, 40, 100, 160)
	_check(ArenaOffscreenHeroes.edge_point(r, Vector2.UP).is_equal_approx(Vector2(70, 40)),
		"vertical arrow meets inset edge")
	_check(ArenaOffscreenHeroes.edge_point(r, Vector2(0.9, 0.1)).is_equal_approx(Vector2(120, 125.55556)),
		"diagonal arrow meets rectangle, not ellipse")
