extends SceneTree

var _checks := 0
var _bad := 0
const ID := ArenaConstants.ENTITY_PLAYER_HERO
const FOE := ArenaConstants.ENTITY_BOT_HERO

func _initialize() -> void:
	_run.call_deferred()

func _run() -> void:
	var rules: Dictionary = JSON.parse_string(FileAccess.get_file_as_string("res://data/balance/control.json"))
	_simulation(rules)
	_bot_target()
	_real_combos(rules)
	await _enet()
	print("CONTROL DIMINISHING %d/%d" % [_checks - _bad, _checks])
	quit(0 if _bad == 0 else 1)

func _check(ok: bool, label: String) -> void:
	_checks += 1
	_bad += int(not ok)
	print(("PASS: " if ok else "FAIL: ") + label)

func _simulation(rules: Dictionary) -> void:
	var sim := ArenaSim.new()
	sim.setup({"control": rules}, {}, {}, 100)
	var target: Dictionary = sim._entities[ID]
	sim._apply_cc(target, {"stun_sec": 1.0, "root_sec": 1.0})
	_check(is_equal_approx(float(target.stun), 1.0) and int(target.root_until) == 30, "first impact is full, even with multiple effects")
	_check(sim.has_hard_control(target) and sim.bot_should_avoid_control(ID), "next control is reduced and active status is measured")
	target.stun = 0.0
	sim._apply_cc(target, {"stun_sec": 1.0})
	_check(is_equal_approx(float(target.stun), 0.7), "second impact uses 70%, not two tiers")
	target.stun = 0.0
	sim._apply_cc(target, {"taunt_sec": 1.0, "taunt_by": FOE})
	_check(int(target.taunt_until) == 15 and int(target.taunt_by) == FOE, "third hard status shares the 50% chain")
	target.stun = 0.0
	sim._apply_cc(target, {"stun_sec": 0.24})
	_check(is_equal_approx(float(target.stun), float(rules.min_duration_sec)), "minimum duration clamps a shortened control")
	target.root_until = 0
	sim._apply_cc(target, {"root_sec": 0.24})
	_check(int(target.root_until) == 6, "tick-based effects retain the configured 0.20 s minimum")
	target.stun = 0.0
	sim._apply_cc(target, {"stun_sec": 0.1})
	_check(is_equal_approx(float(target.stun), 0.1), "minimum never makes base duration longer")
	sim._tick = int(round(float(rules.window_sec) * ArenaConstants.TICK_RATE))
	sim._apply_cc(target, {"slow_sec": 1.0, "slow_mult": 0.5})
	_check(not sim.bot_should_avoid_control(ID) and is_equal_approx(sim.status_speed_mult(target), 0.5),
		"slow unchanged, cannot restart hard-control chain")
	target.stun = 0.0
	sim._apply_cc(target, {"stun_sec": 1.0})
	_check(is_equal_approx(float(target.stun), 1.0), "window resets at the exact boundary")
	sim.debug_damage(ID, 100000.0, FOE)
	sim.tick([])
	_check(not sim.bot_should_avoid_control(ID), "death clears the chain")
	var off := rules.duplicate(true)
	off.enabled = false
	sim.setup({"control": off}, {}, {}, 100)
	target = sim._entities[ID]
	sim._apply_cc(target, {"stun_sec": 1.0})
	target.stun = 0.0
	sim._apply_cc(target, {"stun_sec": 1.0})
	_check(is_equal_approx(float(target.stun), 1.0) and not sim.bot_should_avoid_control(ID), "feature flag restores full duration")

func _bot_target() -> void:
	var server := ArenaGameServer.new()
	server.configure(null, {"mode": "5v5", "player_hero": "iskra", "seed": 100, "local": true})
	server._start_match()
	var sim := server.sim()
	var enemies: Array[int] = []
	for id: int in sim.hero_ids():
		if int(sim._entities[id].team) == ArenaConstants.TEAM_BOT:
			enemies.append(id)
	_check(enemies.size() >= 2, "bot fixture has two enemy targets")
	if enemies.size() >= 2:
		var old := enemies[0]
		var fresh := enemies[1]
		sim.debug_place(ID, Vector2.ZERO)
		sim.debug_place(old, Vector2(0, 2))
		sim.debug_place(fresh, Vector2(1, 2))
		var stale: Dictionary = sim._entities[old]
		var alternative: Dictionary = sim._entities[fresh]
		sim._apply_cc(stale, {"root_sec": 1.0})
		var candidates: Array[Dictionary] = [stale, alternative]
		var cfg: Dictionary = server._cfg_bot
		var hero_cfg := sim.hero_cfg_of(ID)
		var picked := ArenaBotAI._fresh_control_target(sim, ID, cfg, hero_cfg, 2, Vector2.ZERO, 1.0, candidates, [], [], 0.0)
		_check(int(picked.get("id", 0)) == fresh, "bot switches hard control to the fresh visible enemy")
		var limited: Array[Dictionary] = [stale]
		picked = ArenaBotAI._fresh_control_target(sim, ID, cfg, hero_cfg, 2, Vector2.ZERO, 1.0, limited, [], [], 0.0)
		_check(picked.is_empty(), "without a visible alternative, original enemy remains usable")
	server.free()

func _real_combos(rules: Dictionary) -> void:
	var sim := ArenaSim.new()
	sim.setup({"control": rules}, ArenaHeroRoster.load_hero("granit"), {}, 101)
	sim.debug_place(ID, Vector2.ZERO)
	sim.debug_place(FOE, Vector2(6.0, 0.0))
	sim._try_cast(sim._entities[ID], 0, Vector2.RIGHT)
	var target: Dictionary = sim._entities[FOE]
	_check(float(target.stun) > 0.0, "Granit's Ram starts the hard-control chain")
	sim._try_cast(sim._entities[ID], 2, Vector2.RIGHT)
	sim._tick = int(sim._zones[0].start_tick)
	sim._tick_zones()
	_check(sim.status_speed_mult(target) < 1.0 and sim._control_chain[FOE].x == 1,
		"Granit's Earthquake slows without advancing the chain")

	sim.setup({"control": rules}, ArenaHeroRoster.load_hero("omela"), {}, 101)
	sim.debug_place(ID, Vector2.ZERO)
	sim.debug_place(FOE, Vector2(6.0, 0.0))
	sim._try_cast(sim._entities[ID], 1, Vector2.RIGHT)
	sim._try_cast(sim._entities[ID], 2, Vector2.RIGHT)
	sim._tick = int(sim._zones[1].start_tick)
	sim._tick_zones()
	target = sim._entities[FOE]
	_check(sim.is_rooted(target) and sim.status_speed_mult(target) < 1.0 and sim._control_chain[FOE].x == 1,
		"Omela's Vines and Pool apply one hard tier and one soft effect")

class ControlFixture extends ArenaGameServer:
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
	fixture.name = "ControlFixture"
	root.add_child(fixture)
	var fixture_path := fixture.get_path()
	var api := MultiplayerAPI.create_default_interface()
	set_multiplayer(api, fixture_path)
	api.multiplayer_peer = peer
	var net := ArenaNet.new()
	net.name = "Net"
	fixture.add_child(net)
	var server := ControlFixture.new()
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
		var id := client.entity_id()
		var e: Dictionary = sim._entities[id]
		sim._apply_cc(e, {"stun_sec": 0.5})
		sim._apply_cc(e, {"root_sec": 2.0})
		var event_tick := sim.get_tick()
		var duration := int(e.root_until) - event_tick
		_check(duration == 42, "server shortens the second effect to 42 ticks")
		var seen := false
		for i: int in 30:
			var snap := client.last_snapshot()
			for row: Dictionary in snap.get("entities", []):
				if int(row.id) != id or int(row.get("root_t", 0)) <= 0:
					continue
				var left := int(row.root_t)
				seen = left <= duration and left >= duration - 15 and not row.has("control_chain")
			if seen:
				break
			await physics_frame
		_check(seen, "live snapshot carries capped root timer, not private chain state")
	world.queue_free()
	await process_frame
	peer.close()
	api.multiplayer_peer = null
	set_multiplayer(null, fixture_path)
	fixture.queue_free()
	await process_frame
