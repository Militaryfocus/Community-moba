extends SceneTree

var _bad: int = 0
var _total: int = 0

func _initialize() -> void:
	_run.call_deferred()

func _run() -> void:
	ArenaClientConfig.offline_5v5 = true
	var world: Node = (load("res://scenes/client_world.tscn") as PackedScene).instantiate()
	root.add_child(world)
	for _i: int in 10:
		await physics_frame
	var client: ArenaGameClient = world.get("_client")
	var server: ArenaGameServer = world.get("_local_server")
	var map: ArenaMinimap = world.get("_minimap")
	if client == null or not client.welcomed or server == null:
		push_error("actual 5v5 client is not connected")
		quit(1)
		return
	world.set_physics_process(false)
	server.set_physics_process(false)
	var team: int = int(client.predicted_hero().team)
	var sim: ArenaSim = server.sim()
	var press := InputEventScreenTouch.new()
	press.index = 4
	press.pressed = true
	press.position = Vector2(70.0, 80.0)
	var release := InputEventScreenTouch.new()
	release.index = press.index
	var drag := InputEventScreenDrag.new()
	drag.index = press.index

	map._gui_input(press)
	_check(bool(world.get("_overview_active")), "ordinary minimap press still controls the camera")
	sim.blessing.grant(team, sim.get_tick(), 0, true)
	sim.tick([])
	server._tick = sim.get_tick()
	server._send_snapshots()
	await process_frame
	await process_frame
	_check(client.blessing_pick_serial() >= 0, "server snapshot opens a real choice")
	drag.position = map.get_global_transform_with_canvas() * (press.position + Vector2(20.0, 0.0))
	map._input(drag)
	release.position = drag.position
	map._input(release)
	_check(int(world.get("_blessing_choice")) < 0, "old camera swipe cannot commit a lane")

	map._gui_input(press)
	map._input(drag)
	map._input(release)
	_check(int(world.get("_blessing_choice")) < 0, "drag started during selection is not a tap")

	map._gui_input(press)
	release.position = map.get_global_transform_with_canvas() * press.position
	map._input(release)
	_check(int(world.get("_blessing_choice")) == 1, "new intentional tap chooses the right route")
	client._snap_at_ms -= 8000 # симулируем старый снимок, сервер ещё держит окно
	world.call("_refresh_blessing", client.last_snapshot())
	_check(client.blessing_pick_serial() < 0 and int(world.get("_blessing_choice")) == 1,
		"client cutoff disables new taps but does not erase the accepted choice")
	world.call("_physics_process", ArenaConstants.TICK_DT)
	await process_frame
	await process_frame
	server.server_tick()
	_check(int(sim.blessing.status(team).route) == 1 and bool(sim.blessing.status(team).confirmed),
		"tap travels through local INPUT and is confirmed by the server")

	sim.blessing.grant(team, sim.get_tick(), 0, true)
	sim._tick = int(sim.blessing.status(team).deadline) - 1
	server._tick = sim.get_tick()
	server._send_snapshots()
	await process_frame
	await process_frame
	_check(int(client.last_snapshot().tick) == sim.get_tick() and client.blessing_pick_serial() < 0,
		"last pending snapshot is too late to offer selection")
	world.call("_refresh_blessing", client.last_snapshot())
	map._gui_input(press)
	map._input(release)
	_check(int(world.get("_blessing_choice")) < 0, "late tap cannot queue a lane selection")
	# A fresh snapshot can already be delayed in transit. With 400 ms round-trip
	# and only 12 server ticks left, using half-RTT would incorrectly permit a tap.
	client._snap_cur.tick = int(sim.blessing.status(team).deadline) - 12
	client._rtt_n = 1
	client._rtt_sum = 0.0
	client._snap_at_ms = Time.get_ticks_msec()
	_check(client.blessing_pick_serial() >= 0, "fresh near-deadline snapshot allows a tap with low latency")
	client._rtt_sum = 400.0
	_check(client.blessing_pick_serial() < 0, "round-trip budget covers snapshot download and input upload")
	server.server_tick()
	_check(not bool(sim.blessing.status(team).selecting), "server still falls back at its original deadline")

	world.queue_free()
	await process_frame
	print("STRAZH_INPUT %d/%d" % [_total - _bad, _total])
	quit(0 if _bad == 0 else 1)

func _check(ok: bool, label: String) -> void:
	_total += 1
	if not ok:
		_bad += 1
		push_error(label)
