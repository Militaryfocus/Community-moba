extends SceneTree

var _checks := 0
var _bad := 0
const ID := ArenaConstants.ENTITY_PLAYER_HERO

func _initialize() -> void:
	_run.call_deferred()

func _run() -> void:
	_simulation()
	_bot_visit()
	await _enet()
	print("SANCTUARY STONES %d/%d" % [_checks - _bad, _checks])
	quit(0 if _bad == 0 else 1)

func _check(ok: bool, label: String) -> void:
	_checks += 1
	_bad += int(not ok)
	print(("PASS: " if ok else "FAIL: ") + label)

func _simulation() -> void:
	var cfg: Dictionary = JSON.parse_string(FileAccess.get_file_as_string("res://data/balance/map.json"))
	var rules: Dictionary = cfg.stone_effects
	var sim := ArenaSim.new()
	sim.setup(cfg, {}, {}, 100)
	var hero: Dictionary = sim._entities[ID]
	hero.hp = 700.0
	sim.debug_place(ID, Vector2(-13.0, 3.0))
	sim._tick_stones(hero)
	_check(is_equal_approx(float(hero.hp), 700.0), "out of radius: no healing")
	sim.debug_place(ID, Vector2(-13.0, 2.0))
	sim._tick_stones(hero)
	_check(is_equal_approx(float(hero.hp), 700.0 + float(rules.heal_hp_per_sec) * ArenaConstants.TICK_DT),
		"healing rate is data driven")
	hero.hp = float(hero.hp_max) - 0.1
	sim._tick_stones(hero)
	_check(is_equal_approx(float(hero.hp), float(hero.hp_max)), "healing does not exceed maximum")
	sim.debug_place(ID, Vector2(13.0, 2.0))
	sim._tick_stones(hero)
	_check(is_equal_approx(sim.status_speed_mult(hero), float(rules.speed_multiplier)), "speed turns on when entering")
	sim._tick = int(hero.haste_until)
	sim._tick_stones(hero)
	_check(sim.stone_speed_activations == 1 and is_equal_approx(sim.status_speed_mult(hero), 1.0), "standing does not refresh speed")
	sim.debug_place(ID, Vector2(13.0, 4.0))
	sim._tick_stones(hero)
	sim.debug_place(ID, Vector2(13.0, 2.0))
	sim._tick_stones(hero)
	_check(sim.stone_speed_activations == 1, "early re-entry does not bypass cooldown")
	sim._tick = sim._speed_stone_ready[ID]
	sim._tick_stones(hero)
	_check(sim.stone_speed_activations == 1, "remaining inside after cooldown does not activate")
	sim.debug_place(ID, Vector2(13.0, 4.0))
	sim._tick_stones(hero)
	sim.debug_place(ID, Vector2(13.0, 2.0))
	sim._tick_stones(hero)
	_check(sim.stone_speed_activations == 2, "leaving and re-entering after cooldown activates again")
	sim.debug_damage(ID, 100000.0)
	sim.tick([])
	_check(not bool(hero.alive) and not sim._speed_stone_ready.has(ID), "death clears stone state")
	sim._tick_stones(hero)
	_check(sim.stone_speed_activations == 2, "dead hero gets no effects")
	var disabled := cfg.duplicate(true)
	disabled.stone_effects.enabled = false
	sim.setup(disabled, {}, {}, 100)
	hero = sim._entities[ID]
	sim.debug_place(ID, Vector2(13.0, 2.0))
	sim._tick_stones(hero)
	_check(sim.stone_speed_activations == 0, "feature flag disables bonuses")

func _bot_visit() -> void:
	var server := ArenaGameServer.new()
	server.configure(null, {"mode": "5v5", "player_hero": "iskra", "seed": 100, "local": true})
	server._start_match()
	var sim := server.sim()
	var hero := server._bot_ids[0]
	sim.debug_place(hero, Vector2(-13.0, -3.1))
	var e: Dictionary = sim._entities[hero]
	e.hp = float(e.hp_max) * 0.53
	var choice := server._brain.decide(sim, hero, server._cfg_bot, sim.hero_cfg_of(hero), server._bot_ids)
	_check(server._brain.last_branch[hero] == "heal_stone" and Vector2(choice.move).y > 0.0,
		"wounded bot visits nearby public stone when safe")
	var rules := sim.stone_rules()
	var end := sim.get_tick() + ceili(float(rules.bot_max_visit_sec) / ArenaConstants.TICK_DT) + 1
	sim._tick = end
	server._brain.decide(sim, hero, server._cfg_bot, sim.hero_cfg_of(hero), server._bot_ids)
	_check(server._brain.last_branch[hero] != "heal_stone", "bot does not camp at a stone indefinitely")
	server.free()

class StonesFixture extends ArenaGameServer:
	func _ready() -> void:
		pass

func _enet() -> void:
	var peer := ENetMultiplayerPeer.new()
	peer.set_bind_ip("127.0.0.1")
	var err := peer.create_server(0, 3)
	_check(err == OK, "ENet binds loopback")
	if err != OK:
		return
	var fixture := Node.new()
	fixture.name = "StonesFixture"
	root.add_child(fixture)
	var fixture_path := fixture.get_path()
	var api := MultiplayerAPI.create_default_interface()
	set_multiplayer(api, fixture_path)
	api.multiplayer_peer = peer
	var net := ArenaNet.new()
	net.name = "Net"
	fixture.add_child(net)
	var server := StonesFixture.new()
	server.configure(net, {"seed": 100, "mode": "5v5", "require_ticket": false})
	net.server_logic = server
	fixture.add_child(server)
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
		var sim := server.sim()
		var id := 0
		for candidate: int in sim.hero_ids():
			if candidate != client.entity_id() and int(sim._entities[candidate].team) == ArenaConstants.TEAM_PLAYER:
				id = candidate
				break
		_check(id > 0, "client has a visible allied hero")
		if id > 0:
			sim.debug_place(id, Vector2(13.0, 2.0))
			var seen := false
			for i: int in 60:
				for row: Dictionary in client.last_snapshot().get("entities", []):
					if int(row.id) == id and int(row.get("haste_t", 0)) > 0:
						seen = is_equal_approx(float(row.haste_mult), 1.10)
				if seen:
					break
				await physics_frame
			_check(seen, "live snapshot carries stone haste to another observer")
	world.queue_free()
	await process_frame
	peer.close()
	api.multiplayer_peer = null
	set_multiplayer(null, fixture_path)
	fixture.queue_free()
	await process_frame
