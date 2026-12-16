extends SceneTree
## Natural positions from the actual offline 5v5 server; no teleports or HP edits.
## godot --headless --path . -s tools/team_signal_rally.gd -- --match-offset=0 --matches=18 --seed=100
var _seed: int = 100
var _offset: int = 0
var _matches: int = 18

func _initialize() -> void:
	for a: String in OS.get_cmdline_user_args():
		if a.begins_with("--seed="):
			_seed = int(a.trim_prefix("--seed="))
		elif a.begins_with("--match-offset="):
			_offset = maxi(0, int(a.trim_prefix("--match-offset=")))
		elif a.begins_with("--matches="):
			_matches = maxi(1, int(a.trim_prefix("--matches=")))
	_run.call_deferred()

func _run() -> void:
	var order := ArenaHeroRoster.order()
	var victories := 0
	for i: int in range(_offset, _offset + _matches):
		var seed_value := _seed + i * 37
		var outcome := await _one(seed_value, order[i % order.size()])
		outcome["seed"] = seed_value
		outcome["index"] = i
		print("RALLY ", JSON.stringify(outcome))
		if bool(outcome.get("two", false)):
			victories += 1
	print("RALLY_SUMMARY %d/%d" % [victories, _matches])
	quit(0)

func _one(seed_value: int, role: String) -> Dictionary:
	var net := ArenaNet.new()
	root.add_child(net)
	var client_net := ArenaNet.new()
	root.add_child(client_net)
	var server := ArenaGameServer.new()
	server.configure(net, {"mode": "5v5", "local": true, "require_ticket": false, "seed": seed_value, "player_hero": role})
	net.server_logic = server
	root.add_child(server)
	server.set_physics_process(false)
	var client := ArenaGameClient.new()
	client.attach(client_net)
	client.connect_local(net)
	for i: int in 10:
		if client.welcomed:
			break
		await process_frame
	var outcome: Dictionary = {}
	if client.welcomed:
		outcome = _experiment(server, client)
	net.close_local()
	server.queue_free()
	client_net.queue_free()
	net.queue_free()
	await process_frame
	return outcome

func _experiment(server: ArenaGameServer, client: ArenaGameClient) -> Dictionary:
	var rules: Dictionary = server._cfg_bot.team_signals
	var sim := server.sim()
	var marker: Vector2 = sim.guardian_spawn_hint().get("pos", Vector2.INF)
	var spawn: int = int(sim.guardian_spawn_hint().get("ticks", 0))
	var player := client.entity_id()
	# The 10th bot drives the player only before the call. After the call, the
	# human stays at their real position and follows the ordinary neutral input.
	server._humans.erase(ArenaNet.LOCAL_PEER_ID) # save/reinstate transport below
	server._bot_ids.push_front(player)
	for i: int in spawn:
		server.server_tick()
		if sim.is_finished():
			break
	server._bot_ids.erase(player)
	server._humans[ArenaNet.LOCAL_PEER_ID] = {"hero_id": player, "queue": [], "last_seq": 0, "last_enq_seq": 0}
	if sim.is_finished() or not marker.is_finite() or not bool(sim.get_entity_view(ArenaConstants.STRAZH_ID).get("alive", false)):
		return {"two": false, "reason": "guardian_not_live"}
	server._send_snapshots()
	var queued := client.request_team_signal(ArenaTeamSignalWire.ATTACK, marker)
	client.send_input(Vector2.ZERO, 0, Vector2.ZERO)
	var arrivals := 0
	var ticks := roundi(float(rules.attack_sec) / ArenaConstants.TICK_DT)
	var success_tick := -1
	for elapsed: int in range(ticks + 1):
		var present := 0
		for id: int in server._bot_ids:
			var bot := sim.get_entity_view(id)
			if not bot.is_empty() and int(bot.team) == ArenaConstants.TEAM_PLAYER and bool(bot.alive) and Vector2(bot.pos).distance_to(marker) <= float(rules.arrival_radius):
				present += 1
		arrivals = maxi(arrivals, present)
		if present >= 2:
			success_tick = elapsed
			break
		if elapsed < ticks:
			server.server_tick()
	return {"two": queued and success_tick >= 0, "max_present": arrivals, "queued": queued,
		"assigned": int(server.team_signal_stats().reactions), "arrival_tick": success_tick}
