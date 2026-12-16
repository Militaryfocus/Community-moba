extends SceneTree

var failures: int
var checks: int
var level_sounds: int

func _initialize() -> void:
	_run.call_deferred()

func _check(ok: bool, label: String) -> void:
	checks += 1
	print(("PASS: " if ok else "FAIL: ") + label)
	if not ok:
		failures += 1

func _send(server: ArenaGameServer, client: ArenaGameClient) -> void:
	var seen: int = client.snapshots
	server.server_tick()
	server._send_snapshots()
	for _i: int in 24:
		if client.snapshots > seen:
			return
		await process_frame

func _run() -> void:
	var previous: Dictionary = ArenaProtocol.decode_snapshot(ArenaProtocol.encode_snapshot({"tick": 1}))
	_check(not previous.has("own_xp_progress"), "old snapshot does not invent private XP")
	var previous_result: Dictionary = ArenaProtocol.decode_result(ArenaProtocol.encode_result({"players": [{"id": 1, "assists": 2}]}))
	_check(not previous_result.players[0].has("level") and int(previous_result.players[0].assists) == 2, "legacy KDA preserves assists without invented level")
	ArenaClientConfig.offline_5v5 = true
	ArenaClientConfig.player_hero = "ratibor"
	var world: Node = (load("res://scenes/client_world.tscn") as PackedScene).instantiate()
	root.add_child(world)
	current_scene = world
	for _i: int in 30:
		await physics_frame
		await process_frame
	var server: ArenaGameServer = world.get("_local_server")
	var client: ArenaGameClient = world.get("_client")
	var hud: ArenaCombatReadout = world.get("_battle_readout")
	if server == null or client == null or not client.welcomed or hud == null:
		_check(false, "real local 5v5 initialized")
		quit(1)
		return
	server.set_physics_process(false)
	hud.own_level_increased.connect(func() -> void: level_sounds += 1)
	var sim: ArenaSim = server.sim()
	var id: int = client.entity_id()
	_check(hud.own_portrait != null and not hud.level_up_showing(), "hero portrait cached; welcome does not fire the effect")
	world.call("_set_own_portrait", "__missing_portrait__")
	_check(hud.own_portrait == null, "hero without a portrait clears the previously cached texture")
	world.call("_set_own_portrait", "ratibor")
	_check(hud.own_portrait != null, "a later welcome can restore a valid portrait")
	_check(client.last_snapshot().has("own_xp_progress"), "authoritative progress reaches the owner's HUD")
	var threshold: float = sim.xp_for_level(2)
	sim.debug_give_xp(id, threshold * 0.5 - sim.hero_xp(id))
	await _send(server, client)
	await process_frame
	_check(absf(float(client.last_snapshot().get("own_xp_progress", -1.0)) - 0.5) < 0.001, "server delivers half of next-level progress")
	sim.debug_give_xp(id, threshold + 0.0001 - sim.hero_xp(id))
	await _send(server, client)
	await process_frame
	_check(level_sounds == 1 and hud.level_up_showing(), "crossing the threshold triggers one presentation signal")
	await _send(server, client)
	await process_frame
	_check(level_sounds == 1 and float(client.last_snapshot().own_xp_progress) < 0.001, "same level neither repeats sound nor retains old fill")
	sim.debug_give_xp(id, sim.xp_for_level(sim.max_level()))
	await _send(server, client)
	await process_frame
	_check(level_sounds == 2 and is_equal_approx(float(client.last_snapshot().own_xp_progress), 1.0), "multi-level grant plays once and max level fills bar")
	var result: Dictionary = ArenaProtocol.decode_result(ArenaProtocol.encode_result(sim.get_result()))
	var rows: Array[Dictionary] = ArenaCombatReadout.result_rows(result, client, id, ArenaConstants.TEAM_PLAYER)
	var own: Array[Dictionary] = rows.filter(func(row: Dictionary) -> bool: return bool(row.mine))
	var labels: VBoxContainer = ArenaCombatReadout.make_score_rows(rows)
	_check(rows.size() == 10 and own.size() == 1 and int(own[0].level) == sim.max_level() and labels.get_child_count() == 11, "final scoreboard shows exact server level for all ten heroes")
	labels.free()
	var original_locale: String = TranslationServer.get_locale()
	var demo_rows: Array[Dictionary] = [
		{"id": 1, "key": "", "mine": true, "ally": true, "level": 1, "stats": "1 / 2 / 3"},
		{"id": 2, "key": "", "mine": false, "ally": false, "level": 15, "stats": "10 / 20 / 30"},
		{"id": 3, "key": "", "mine": false, "ally": false, "level": 0, "stats": "0 / 0 / 0"},
	]
	for locale: String in ["ru", "en", "id", "tl", "zh_CN"]:
		TranslationServer.set_locale(locale)
		var grid: VBoxContainer = ArenaCombatReadout.make_score_rows(demo_rows)
		root.add_child(grid)
		await process_frame
		await process_frame
		var first: HBoxContainer = grid.get_child(1) as HBoxContainer
		var reference: Label = first.get_child(1) as Label
		var stats: Label = first.get_child(2) as Label
		var aligned: bool = true
		for row_index: int in range(1, grid.get_child_count()):
			var row: HBoxContainer = grid.get_child(row_index) as HBoxContainer
			var level_label: Label = row.get_child(1) as Label
			var kda: Label = row.get_child(2) as Label
			aligned = aligned and is_equal_approx(level_label.size.x, reference.size.x)
			aligned = aligned and is_equal_approx(kda.position.x, stats.position.x)
			aligned = aligned and level_label.horizontal_alignment == HORIZONTAL_ALIGNMENT_CENTER
		_check(aligned, "level and KDA columns align in %s" % locale)
		grid.free()
	TranslationServer.set_locale(original_locale)
	world.queue_free()
	await process_frame
	print("LEVEL FEEDBACK %d/%d" % [checks - failures, checks])
	quit(0 if failures == 0 else 1)
