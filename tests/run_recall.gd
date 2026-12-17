extends SceneTree

var _checks := 0
var _bad := 0
const ID := ArenaConstants.ENTITY_PLAYER_HERO

func _initialize() -> void:
	_run.call_deferred()

func _run() -> void:
	_wire()
	_simulation()
	await _offline()
	await _enet()
	print("RECALL %d/%d" % [_checks - _bad, _checks])
	quit(0 if _bad == 0 else 1)

func _wire() -> void:
	var old := ArenaProtocol.encode_input(1, Vector2.ZERO, 0, Vector2.ZERO)
	var packet := ArenaProtocol.encode_input(1, Vector2.ZERO, 0, Vector2.ZERO, false, false, {}, -1, true)
	_check(packet.slice(0, old.size()) == old, "INPUT prefix unchanged")
	_check(bool(ArenaProtocol.decode_input(packet).get("recall", false)), "recall round-trips")
	_check(not bool(ArenaProtocol.decode_input(packet.slice(0, packet.size() - 1)).get("recall", false)), "truncated request ignored")
	var snap := ArenaProtocol.decode_snapshot(ArenaProtocol.encode_snapshot({"tick": 100,
		"own_recall": {"ready": 200, "duration": 30}, "active_recalls": [{"id": ID, "until": 130}]}))
	_check(int(snap.own_recall.ready) == 200 and int(snap.active_recalls[ID]) == 130, "SNAP deadline and cooldown")

func _new_sim(enabled: bool = true) -> ArenaSim:
	var sim := ArenaSim.new()
	sim.setup({"recall": {"enabled": enabled, "channel_sec": 0.1, "cooldown_sec": 0.4,
		"regen_delay_sec": 0.2, "regen_hp_fraction_per_sec": 0.01}}, {}, {}, 1)
	sim.debug_place(ID, Vector2(-4, -10))
	return sim

func _simulation() -> void:
	var sim := _new_sim()
	var request := {"id": ID, "recall": true}
	var original: Vector2 = sim.get_entity_view(ID).pos
	var foe := ArenaConstants.ENTITY_BOT_HERO
	sim.debug_place(foe, original + Vector2.UP)
	sim.tick([request, {"id": foe, "attack": false}])
	_check(int(sim._entities[ID].shot_tick) < 0, "implicit autoattack cannot fire during channel")
	sim.debug_place(foe, Vector2(18, 19))
	var first := sim.recall_active_until(ID)
	_check(first > sim.get_tick() and Vector2(sim.get_entity_view(ID).pos) == original, "channel begins without teleport")
	sim.tick([{"id": ID, "move": Vector2.RIGHT}])
	_check(sim.recall_active_until(ID) == 0, "movement cancels")
	sim.tick([request])
	_check(sim.recall_active_until(ID) == 0, "cooldown survives interruption")
	while sim.get_tick() < int(sim.recall_state(ID).ready):
		sim.tick([])
	sim.tick([request])
	while sim.get_tick() < sim.recall_active_until(ID):
		sim.tick([])
	var spawn: Vector2 = sim.get_entity_view(ID).pos
	_check(spawn.is_equal_approx(sim._hero_spawn_pos(ArenaConstants.TEAM_PLAYER)), "only deadline moves to own spawn")
	var damaged := _new_sim()
	damaged.tick([request])
	damaged._entities[ID].shield = 50.0
	damaged._entities[ID].shield_until = 100
	var hp := float(damaged.get_entity_view(ID).hp)
	damaged.debug_damage(ID, 30.0)
	_check(damaged.recall_active_until(ID) == 0 and is_equal_approx(float(damaged.get_entity_view(ID).hp), hp), "shield still interrupts")
	damaged._entities[ID].shield = 0.0
	damaged.debug_damage(ID, 100.0)
	hp = float(damaged.get_entity_view(ID).hp)
	for i: int in 5:
		damaged.tick([])
	_check(is_equal_approx(float(damaged.get_entity_view(ID).hp), hp), "no recovery before combat delay")
	damaged.tick([])
	_check(float(damaged.get_entity_view(ID).hp) > hp, "recovers after combat delay")
	damaged.debug_damage(ID, 100000.0)
	damaged.tick([request])
	_check(damaged.recall_active_until(ID) == 0 and not bool(damaged.get_entity_view(ID).alive), "dead hero cannot recall")
	var cast := _new_sim()
	cast.tick([request])
	cast.tick([{"id": ID, "cast": 1}])
	_check(cast.recall_active_until(ID) == 0, "cast request cancels")
	var bot := _new_sim()
	bot._recall["bot_clearance"] = 12.0
	bot._recall["bot_min_fountain_distance"] = 36.0
	_check(not bot.bot_should_recall(ID, INF), "walking wins when own fountain is close")
	bot.debug_place(ID, Vector2(4, 17))
	_check(bot.bot_should_recall(ID, INF) and not bot.bot_should_recall(ID, 4.0),
		"bot may recall far from home only with no nearby visible foe")
	var off := _new_sim(false)
	off.tick([request])
	_check(off.recall_active_until(ID) == 0, "disabled flag preserves behavior")

func _offline() -> void:
	ArenaClientConfig.offline_5v5 = true
	var world: Node = (load("res://scenes/client_world.tscn") as PackedScene).instantiate()
	root.add_child(world)
	for i: int in 10:
		await physics_frame
	var client: ArenaGameClient = world.get("_client")
	var server: ArenaGameServer = world.get("_local_server")
	_check(client != null and server != null and client.welcomed, "actual client connects")
	if client == null or server == null or not client.welcomed:
		world.queue_free()
		await process_frame
		return
	world.set_physics_process(false)
	server.set_physics_process(false)
	server._bot_ids.clear()
	var sim := server.sim()
	sim.debug_place(client.entity_id(), Vector2(-4, -10))
	var btn: Button = world.get("_recall_btn")
	world._refresh_recall()
	_check(btn.visible and not btn.disabled, "HUD reads capability from server")
	btn.pressed.emit()
	world._physics_process(ArenaConstants.TICK_DT)
	client.send_input(Vector2.ZERO, 0, Vector2.ZERO)
	await process_frame
	await process_frame
	server.server_tick()
	server._send_snapshots()
	await process_frame
	var active: Dictionary = client.last_snapshot().get("active_recalls", {})
	_check(int(active.get(client.entity_id(), 0)) == sim.recall_active_until(client.entity_id()) and sim.recall_active_until(client.entity_id()) > 0,
		"button -> INPUT queue -> authoritative SNAP, even with subsequent ordinary INPUT")
	world._refresh_recall()
	_check(bool(world.get("_recall_progress").visible), "progress only after authoritative snapshot")
	client.send_input(Vector2.RIGHT, 0, Vector2.ZERO)
	await process_frame
	server.server_tick()
	server._send_snapshots()
	await process_frame
	_check((client.last_snapshot().get("active_recalls", {}) as Dictionary).is_empty(), "ordinary movement cancels across transport")
	world.get("_net").close_local()
	world.get("_net").queue_free()
	world.get("_local_server_net").queue_free()
	server.queue_free()
	world.queue_free()
	await process_frame

class RecallFixture extends ArenaGameServer:
	func _ready() -> void:
		pass


func _enet() -> void:
	var peer := ENetMultiplayerPeer.new()
	peer.set_bind_ip("127.0.0.1")
	var err := peer.create_server(0, 3)
	_check(err == OK, "ENet binds loopback")
	if err != OK:
		return
	var fixture_root := Node.new()
	fixture_root.name = "RecallFixture"
	root.add_child(fixture_root)
	var fixture_path := fixture_root.get_path()
	var api := MultiplayerAPI.create_default_interface()
	set_multiplayer(api, fixture_path)
	api.multiplayer_peer = peer
	var net := ArenaNet.new()
	net.name = "Net"
	fixture_root.add_child(net)
	var server := RecallFixture.new()
	server.configure(net, {"seed": 100, "require_ticket": false})
	net.server_logic = server
	fixture_root.add_child(server)
	ArenaClientConfig.offline_5v5 = false
	ArenaClientConfig.host = "127.0.0.1"
	ArenaClientConfig.port = peer.get_host().get_local_port()
	ArenaClientConfig.ticket = ""
	var world: Node = (load("res://scenes/client_world.tscn") as PackedScene).instantiate()
	root.add_child(world)
	var client: ArenaGameClient
	for i: int in 120:
		client = world.get("_client")
		if client != null and client.welcomed:
			break
		await physics_frame
	_check(client != null and client.welcomed, "real ENet WELCOME")
	if client != null and client.welcomed:
		server._bot_ids.clear()
		server.sim().debug_place(client.entity_id(), Vector2(4, -10))
		var btn: Button = world.get("_recall_btn")
		for i: int in 30:
			if btn.visible and not btn.disabled:
				break
			await physics_frame
		btn.pressed.emit()
		for i: int in 90:
			if int((client.last_snapshot().get("active_recalls", {}) as Dictionary).get(client.entity_id(), 0)) > 0:
				break
			await physics_frame
		_check(server.sim().recall_active_until(client.entity_id()) > 0 and
			int((client.last_snapshot().get("active_recalls", {}) as Dictionary).get(client.entity_id(), 0)) == server.sim().recall_active_until(client.entity_id()),
			"real ENet: player INPUT accepted, deadline returned to HUD")
		var foe := ArenaConstants.ENTITY_BOT_HERO
		var sim := server.sim()
		var hidden := false
		for row: Dictionary in server._cfg_map.brushes:
			sim.debug_place(foe, Vector2(float(row.pos[0]), float(row.pos[1])))
			if not sim._team_can_see(ArenaConstants.TEAM_PLAYER, sim.get_entity_view(foe)):
				hidden = true
				break
		_check(hidden, "fixture finds hidden enemy")
		sim._recall_until[foe] = sim.get_tick() + 180
		var before := client.snapshots
		server._send_snapshots()
		for i: int in 30:
			if client.snapshots > before:
				break
			await physics_frame
		_check(client.snapshots > before and not (client.last_snapshot().get("active_recalls", {}) as Dictionary).has(foe),
			"real ENet: hidden enemy's recall is not serialized")
		sim.debug_place(foe, Vector2(0, 0))
		for i: int in 30:
			if (client.last_snapshot().get("active_recalls", {}) as Dictionary).has(foe):
				break
			await physics_frame
		_check((client.last_snapshot().get("active_recalls", {}) as Dictionary).has(foe) and int(client.last_snapshot().own_recall.ready) == int(sim.recall_state(client.entity_id()).ready),
			"visible actor's channel is replicated but owner cooldown remains private")
	world.set_physics_process(false)
	var client_net: ArenaNet = world.get("_net")
	var client_peer := client_net.multiplayer.multiplayer_peer
	if client_peer != null:
		client_peer.close()
	client_net.queue_free()
	world.queue_free()
	await process_frame
	peer.close()
	set_multiplayer(null, fixture_path)
	fixture_root.queue_free()
	await process_frame


func _check(ok: bool, label: String) -> void:
	_checks += 1
	if ok:
		print("PASS: ", label)
	else:
		_bad += 1
		push_error(label)
