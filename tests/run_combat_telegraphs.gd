extends SceneTree

const Telegraphs = preload("res://scripts/client/combat_telegraphs.gd")
const A: int = ArenaConstants.ENTITY_PLAYER_HERO
const B: int = ArenaConstants.ENTITY_BOT_HERO
var failures: int
var checks: int

func _initialize() -> void:
	_run.call_deferred()

func _check(ok: bool, label: String) -> void:
	checks += 1
	print(("PASS: " if ok else "FAIL: ") + label)
	if not ok:
		failures += 1

func _json(id: String) -> Dictionary:
	return JSON.parse_string(FileAccess.get_file_as_string("res://data/balance/" + id + ".json"))

func _intent(id: int, cast: int = 0, aim: Vector2 = Vector2.ZERO) -> Dictionary:
	return {"id": id, "move": Vector2.ZERO, "cast": cast, "aim": aim, "aimed": true, "attack": false}

func _step(sim: ArenaSim, cast: int = 0, aim: Vector2 = Vector2.ZERO) -> void:
	sim.tick([_intent(A, cast, aim), _intent(B)])

func _hp(sim: ArenaSim, id: int) -> float:
	return float(sim.get_entity_view(id).hp)

func _run() -> void:
	var hero: Dictionary = _json("hero_iskra")
	var sim := ArenaSim.new()
	sim.setup(_json("map"), hero, _json("core"), 4188)
	sim.debug_place(A, Vector2(0, -6))
	sim.debug_place(B, Vector2(0, 0))
	var hp: float = _hp(sim, B)
	_step(sim, 3, Vector2(0, 0.6))
	var state: Dictionary = sim.get_state_for_team(ArenaConstants.TEAM_BOT)
	var decoded: Dictionary = ArenaProtocol.decode_snapshot(ArenaProtocol.encode_snapshot(state))
	var zones: Array = decoded.get("telegraphs", [])
	_check(zones.size() == 1 and _hp(sim, B) == hp, "authoritative enemy warning arrives before any damage")
	_check(decoded.has("score") and not ArenaProtocol.decode_snapshot(ArenaProtocol.encode_snapshot({"tick": 1})).has("telegraphs"),
		"warning tail coexists with readout and absent tail is backward compatible")
	if not zones.is_empty():
		var z: Dictionary = zones[0]
		_check(not z.has("owner_id") and not z.has("target") and Vector2(z.pos).distance_to(Vector2.ZERO) < 0.01,
			"wire describes only the hazard, not the caster's identity or position")
		while sim.get_tick() < int(z.start_tick) - 1:
			_step(sim)
		_check(_hp(sim, B) == hp and Telegraphs.progress(float(z.start_tick) - 1, z.cast_tick, z.start_tick) < 1.0,
			"damage withheld for the whole warning and fill is not complete early")
		sim.debug_place(B, Vector2(8, 0))
		_step(sim)
		_check(_hp(sim, B) == hp, "leaving the previewed circle before impact dodges")
		sim.debug_place(B, Vector2.ZERO)
		_step(sim)
		_check(_hp(sim, B) < hp, "crossing into the active circle applies actual damage")
		sim.debug_place(B, Vector2(8, 0))
		while sim.get_tick() < int(z.until_tick) + 1:
			_step(sim)
		_check(sim.get_state().telegraphs.is_empty(), "expired circle removed from authoritative snapshots")
	var sample: Array[Dictionary] = [
		{"id": A, "alive": true, "kind": ArenaConstants.KIND_HERO},
		{"id": 80, "alive": true, "kind": ArenaConstants.KIND_TOWER, "target": A},
		{"id": 81, "alive": true, "kind": ArenaConstants.KIND_TOWER, "target": B},
		{"id": 82, "alive": false, "kind": ArenaConstants.KIND_TOWER, "target": A},
	]
	_check(Telegraphs.tower_marks(sample, A).size() == 1 and Telegraphs.tower_marks(sample, B).is_empty(),
		"only a live tower with an authoritative shot at the living local hero is marked")
	_guardian(hero)
	await _offline()
	print("TELEGRAPHS %d/%d" % [checks - failures, checks])
	quit(0 if failures == 0 else 1)

func _guardian(hero: Dictionary) -> void:
	var cfg: Dictionary = _json("map")
	var boss: Dictionary = _json("strazh")
	boss["spawn_sec"] = 0.0
	cfg["strazh_boss"] = boss
	var sim := ArenaSim.new()
	sim.setup(cfg, hero, _json("core"), 4188)
	sim.debug_place(A, Vector2(0, -3.4))
	sim.debug_place(B, Vector2(10, 20))
	var hp: float = _hp(sim, A)
	_step(sim)
	var decoded: Dictionary = ArenaProtocol.decode_snapshot(ArenaProtocol.encode_snapshot(sim.get_state_for_team(ArenaConstants.TEAM_PLAYER)))
	var deadline: int = int(decoded.get("guardian_windup_end", 0))
	_check(deadline > sim.get_tick() and _hp(sim, A) == hp,
		"Guardian reports its authoritative future impact tick without early damage")
	sim.debug_place(A, Vector2(0, 3.4))
	while sim.get_tick() <= deadline:
		_step(sim)
	_check(_hp(sim, A) == hp and not sim.get_state().has("guardian_windup_end"),
		"Guardian direction stays locked and the warning is cleared after the dodged impact")

func _frames(count: int) -> void:
	for i: int in count:
		await physics_frame
		await process_frame

func _offline() -> void:
	ArenaClientConfig.offline_5v5 = true
	ArenaClientConfig.player_hero = "iskra"
	var world: Node = (load("res://scenes/client_world.tscn") as PackedScene).instantiate()
	root.add_child(world)
	current_scene = world
	await _frames(18)
	var server: ArenaGameServer = world.get("_local_server") as ArenaGameServer
	var client: ArenaGameClient = world.get("_client") as ArenaGameClient
	_check(server != null and client != null and client.lineup().size() == 10, "actual offline match path hosts 5v5")
	if server == null or client == null:
		return
	server.set_physics_process(false)
	var sim: ArenaSim = server.get("_sim")
	var mine: int = client.entity_id()
	sim.debug_place(mine, Vector2(0, -8))
	sim.tick([_intent(mine, 3, Vector2(0, 0.6))])
	server._tick = sim.get_tick()
	server._send_snapshots()
	await _frames(4)
	_check(not client.last_snapshot().get("telegraphs", []).is_empty(),
		"live transport and client receive committed skill ground warning")
	var three_d: ArenaBattleView3D = world.get("_view3d") as ArenaBattleView3D
	if "--require-3d" in OS.get_cmdline_user_args():
		var marks: Array = three_d.get("_zone_marks") if three_d != null else []
		_check(not marks.is_empty() and marks[0].visible and is_equal_approx(marks[0].position.z, 2.0),
			"actual staged 3D battle draws pooled ground mark at correct world point")
	world.queue_free()
	await _frames(2)
