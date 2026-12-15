extends SceneTree

var _checks: int = 0
var _fails: int = 0

func _initialize() -> void:
	_run.call_deferred()

func _check(ok: bool, label: String) -> void:
	_checks += 1
	_fails += int(not ok)
	print("%s %s" % ["PASS" if ok else "FAIL", label])

func _frames(count: int) -> void:
	for i: int in count:
		await physics_frame

func _finger(pos: Vector2, index: int, state: int) -> void:
	if state == 2:
		var drag := InputEventScreenDrag.new()
		drag.index = index
		drag.position = root.get_final_transform() * pos
		root.push_input(drag)
	else:
		var touch := InputEventScreenTouch.new()
		touch.index = index
		touch.position = root.get_final_transform() * pos
		touch.pressed = state == 1
		root.push_input(touch)

func _json(name: String) -> Dictionary:
	return JSON.parse_string(FileAccess.get_file_as_string("res://data/balance/%s.json" % name))

func _priority() -> void:
	var sim := ArenaSim.new()
	var map: Dictionary = _json("map")
	map["tower"] = _json("tower")
	map["creeps"] = _json("creep")
	sim.setup(map, _json("hero_iskra"), _json("core"), 42)
	var tower: Dictionary = {}
	for e: Dictionary in sim.get_state().entities:
		if int(e.kind) == ArenaConstants.KIND_TOWER and int(e.team) == ArenaConstants.TEAM_BOT:
			tower = e
			break
	var where: Vector2 = Vector2(tower.pos) + Vector2(3.0, 0)
	sim.debug_place(1, where)
	sim.debug_place(2, where + Vector2(-4.0, 0))
	var creep: int = sim.debug_spawn_creep(ArenaConstants.TEAM_BOT, where + Vector2(0, -2.0))
	var held: Dictionary = {"id": 1, "attack": true}
	var off: Dictionary = {"id": 1, "attack": false}
	var enemy: Dictionary = {"id": 2, "attack": false}
	var hp: float = float(sim.get_entity_view(2).hp)
	sim.tick([off, enemy])
	_check(is_equal_approx(hp, float(sim.get_entity_view(2).hp)), "no automatic hit when off")
	sim.tick([held, enemy])
	_check(float(sim.get_entity_view(2).hp) < hp, "hold prioritizes hero over closer creep/tower")
	sim.debug_place(2, Vector2(0.0, -19.0))
	hp = float(sim.get_entity_view(creep).hp)
	for i: int in 38:
		sim.tick([held, enemy])
	_check(float(sim.get_entity_view(creep).hp) < hp, "hold repeats and creep precedes tower")
	sim.debug_place(creep, Vector2(13.0, -5.0))
	hp = float(sim.get_entity_view(int(tower.id)).hp)
	for i: int in 38:
		sim.tick([held, enemy])
	_check(float(sim.get_entity_view(int(tower.id)).hp) < hp, "tower is attacked when no nearby hero or creep")

func _zone_range() -> void:
	var sim := ArenaSim.new()
	sim.setup(_json("map"), _json("hero_iskra"), _json("core"), 42)
	sim.debug_place(1, Vector2.ZERO)
	sim.tick([{"id": 1, "cast": 3, "aim": Vector2.ONE, "aimed": true, "attack": false}])
	var zones: Array = sim.get("_zones")
	var reach: float = float(_json("hero_iskra").skills[2].range)
	_check(zones.size() == 1 and is_equal_approx(Vector2(zones[0].pos).length(), reach),
		"diagonal drag cannot put a zone beyond its configured reach")

func _scenario(hero: String) -> void:
	ArenaClientConfig.offline_5v5 = true
	ArenaClientConfig.player_hero = hero
	var world: Node = (load("res://scenes/client_world.tscn") as PackedScene).instantiate()
	root.add_child(world)
	await _frames(8)
	var srv: ArenaGameServer = root.get_node("LocalServer")
	var sim: ArenaSim = srv.sim()
	var cl: ArenaGameClient = world.get("_client")
	_check(cl.welcomed and cl.lineup().size() == 10, "%s offline 5v5 connected" % hero)
	var btns: Array[Button] = world.get("_skill_buttons")
	var p: Vector2 = btns[0].get_global_rect().get_center()
	_finger(p, 1, 1)
	_finger(p, 1, 0)
	await _frames(4)
	_check(sim.get_skill_cd(1, 0) <= 0.0 and btns[0].modulate.r > btns[0].modulate.g, "%s tap without target flashes, no cooldown" % hero)
	_finger(p, 1, 1)
	var cancel: Label = world.get("_cancel_aim")
	var dest: Vector2 = cancel.get_global_rect().get_center()
	_finger(dest, 1, 2)
	_finger(dest, 1, 0)
	await _frames(4)
	_check(sim.get_skill_cd(1, 0) <= 0.0 and not cancel.visible, "%s releases on cancel without casting" % hero)
	# Freeze bot input, but leave the real tick and local link in place. Put one foe
	# to the right for Iskra's target-cast and the basic-attack test.
	var bots: Array[int] = []
	srv.set("_bot_ids", bots)
	var attack: Button = world.get("_attack_button")
	var joy: Control = world.get("_joystick")
	var j: Vector2 = joy.get_global_rect().get_center()
	var attack_p: Vector2 = attack.get_global_rect().get_center()
	sim.debug_place(1, Vector2(9.0, 0.0))
	var foe: int = 0
	for e: Dictionary in sim.get_state().entities:
		if int(e.team) == ArenaConstants.TEAM_BOT and int(e.kind) == ArenaConstants.KIND_HERO:
			foe = int(e.id)
			sim.debug_place(foe, Vector2(10.5, 0.0))
			break
	await _frames(6)
	_finger(j, 5, 1)
	_finger(attack_p, 4, 1)
	_finger(j + Vector2(0.0, -20.0), 5, 2)
	var hp: float = float(sim.get_entity_view(foe).hp)
	await _frames(6)
	_check(float(sim.get_entity_view(foe).hp) < hp, "%s basic attack with second finger on joystick" % hero)
	_finger(attack_p, 4, 0)
	_finger(j, 5, 0)
	for i: int in btns.size():
		var a: Vector2 = btns[i].get_global_rect().get_center()
		var b: Vector2 = a + Vector2(70.0, -12.0)
		_finger(a, 2, 1)
		_finger(b, 2, 2)
		await _frames(2)
		_check(cancel.visible, "%s skill %d shows the aim/cancel state" % [hero, i + 1])
		_finger(b, 2, 0)
		await _frames(7)
		_check(sim.get_skill_cd(1, i) > 0.0, "%s drag skill %d is cast on the server" % [hero, i + 1])
	(world.get("_net") as ArenaNet).close_local()
	for n: Node in root.get_children():
		if n is ArenaGameServer or n is ArenaNet or n == world:
			n.queue_free()
	await _frames(4)

func _run() -> void:
	var input: Dictionary = ArenaProtocol.decode_input(ArenaProtocol.encode_input(7, Vector2.LEFT, 2, Vector2.RIGHT * 0.4, false, true))
	_check(not bool(input.attack) and bool(input.aimed) and int(input.cast) == 2 and is_equal_approx(Vector2(input.move).x, -1.0), "input roundtrip carries independent combat flags")
	var snap: Dictionary = ArenaProtocol.decode_snapshot(ArenaProtocol.encode_snapshot({"own_skill_cds": PackedFloat32Array([0.0, 7.0, 50.0])}))
	_check(is_equal_approx(float(snap.own_skill_cds[2]), 50.0), "authoritative cooldown roundtrip")
	_priority()
	_zone_range()
	await _scenario("ratibor")
	await _scenario("iskra")
	print("COMBAT CONTROLS %d/%d" % [_checks - _fails, _checks])
	quit(0 if _fails == 0 else 1)
