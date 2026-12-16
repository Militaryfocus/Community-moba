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
	print("TEAM_SIGNAL_UI %s %d/%d" % ["3D" if have_3d else "2D", checks - failures, checks])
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

	var client: ArenaGameClient = world.get("_client")
	var hud: ArenaTeamSignalHud = world.get("_team_signals")
	_check(client.welcomed and client.lineup().size() == 10, "real offline 5v5")
	_check(hud.visible and client.last_snapshot().has("team_signals"), "real snapshot advertises signals")
	hud._button.pressed.emit()
	_check(hud._options.visible and hud._options.get_child_count() == 4, "four options")
	hud._options.get_child(0).pressed.emit()
	var at: Vector2 = mini.get_global_rect().position + mini.to_px(Vector2(5.0, 16.0))
	_touch(win, at, 4, true)
	_drag(win, at + Vector2(30, 0), 4)
	_touch(win, at + Vector2(30, 0), 4, false)
	_check(client._signal_request.is_empty(), "minimap swipe while armed cannot send")
	_touch(win, at, 4, true)
	_touch(win, at, 4, false)
	_check(int(client._signal_request.get("kind", 0)) == 1 and Vector2(client._signal_request.get("pos", Vector2.ZERO)).distance_to(Vector2(5, 16)) < 0.1, "tap queues selected signal and correct location")
	_check(not bool(world.get("_overview_active")), "signal gesture does not change camera")
	_touch(win, at, 4, true)
	_touch(win, at, 4, false)
	_check(bool(world.get("_overview_active")) and int(client._signal_request.get("serial", 0)) == 1, "camera gesture resumes without sending again")
	await _frames(8)
	var rows: Array = client.last_snapshot().get("team_signals", [])
	_check(rows.size() == 1 and int(rows[0].kind) == 1 and int(rows[0].sender) == client.entity_id()
		and Vector2(rows[0].pos).distance_to(Vector2(5, 16)) < 0.1, "server sent the confirmed marker in an actual offline snapshot")
	_check(not rows.is_empty() and not hud._feed.text.is_empty() and hud._seen.has(int(rows[0].serial)), "authoritative event updates notification feed")
	win.queue_free()
	for node: Node in root.get_children():
		if node is ArenaNet or node is ArenaGameServer:
			node.queue_free()
	await _frames(3)
