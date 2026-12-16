extends SceneTree
## Tests map contract, per-team snapshots and combat concealment on the authoritative sim.
## godot --headless --path . --script res://tests/run_brush_vision.gd

const MINE: int = ArenaConstants.ENTITY_PLAYER_HERO
const FOE: int = ArenaConstants.ENTITY_BOT_HERO
const HIDE: Vector2 = Vector2(6.5, 7.2)
const OUTSIDE: Vector2 = Vector2(6.5, -0.4)
var _failed: int = 0


func _initialize() -> void:
	_run.call_deferred()


func _run() -> void:
	var map: Dictionary = _json("map")
	var hero: Dictionary = _json("hero_iskra")
	var core: Dictionary = _json("core")
	_geometry(map)
	_visibility(map, hero, core)
	_attacks(map, hero, core)
	_snapshot_client(map, hero, core)
	_team_perception(map, hero, core)
	_telegraph_fog(map, core)
	await _network_with_real_client()
	print("BRUSH VISION %s" % ("PASS" if _failed == 0 else "FAIL (%d)" % _failed))
	quit(0 if _failed == 0 else 1)


func _geometry(map: Dictionary) -> void:
	var zones: Array[ArenaBrush.Zone] = ArenaBrush.zones(map)
	_check(zones.size() == 8 + ArenaSidePaths.paths(map).size() * 2, "original zones plus two brushes per side path")
	for i: int in zones.size():
		var z: ArenaBrush.Zone = zones[i]
		var mirror: Vector2 = Vector2(z.pos.x, -z.pos.y)
		var m: int = ArenaBrush.index_at(zones, mirror)
		_check(m >= 0 and zones[m].radii == z.radii and zones[m].pos == mirror, "mirror %d" % i)
		_check(absf(z.pos.x) - z.radii.x > 3.0 and absf(z.pos.x) + z.radii.x < float(map.half_width), "lane and map edge %d" % i)
		_check(absf(z.pos.y) - z.radii.y > 3.5 and absf(z.pos.y) + z.radii.y < 21.0, "camp and base approaches %d" % i)
		_check(z.contains(z.pos + Vector2(z.radii.x * 0.99, 0.0)) and not z.contains(z.pos + Vector2(0, z.radii.y * 1.01)), "ellipse limits %d" % i)
	var bad: Array = [{"pos": [0, 0], "radii": [0, 1]}, {"pos": ["bad", 0], "radii": [1, 1]}]
	_check(ArenaBrush.zones({"brushes": bad}).is_empty(), "malformed and degenerate brush data are ignored")


func _new_sim(map: Dictionary, hero: Dictionary, core: Dictionary) -> ArenaSim:
	var sim: ArenaSim = ArenaSim.new()
	sim.setup(map, hero, core, 4012)
	sim.debug_place(MINE, OUTSIDE)
	sim.debug_place(FOE, HIDE)
	return sim


func _visibility(map: Dictionary, hero: Dictionary, core: Dictionary) -> void:
	var sim: ArenaSim = _new_sim(map, hero, core)
	_check(_seen(sim, ArenaConstants.TEAM_PLAYER, MINE), "own team's hero is always visible")
	_check(not _seen(sim, ArenaConstants.TEAM_PLAYER, FOE), "outside opponent receives no inset hero row")
	_check(_seen(sim, ArenaConstants.TEAM_BOT, FOE), "hero is present in own-team serialized view")
	sim.debug_place(MINE, HIDE + Vector2(-0.2, 0.1))
	_check(_seen(sim, ArenaConstants.TEAM_PLAYER, FOE), "same brush enemy grants vision")
	sim.debug_place(MINE, Vector2(-6.5, 7.2))
	_check(not _seen(sim, ArenaConstants.TEAM_PLAYER, FOE), "different brush does not grant vision")
	sim.debug_place(FOE, HIDE + Vector2(0, 1.45))
	_check(_seen(sim, ArenaConstants.TEAM_PLAYER, FOE), "exit visibility is immediate")
	sim.debug_place(FOE, HIDE)
	_check(not _seen(sim, ArenaConstants.TEAM_PLAYER, FOE), "entering without firing conceals immediately")
	_check(sim.get_obstacles().size() == 13, "brush adds no map obstacle")


func _attacks(map: Dictionary, hero: Dictionary, core: Dictionary) -> void:
	var sim: ArenaSim = _new_sim(map, hero, core)
	var hp: float = float(sim.get_entity_view(FOE).hp)
	sim.tick([_intent(MINE, 2, Vector2.DOWN)])
	_check(float(sim.get_entity_view(FOE).hp) == hp and sim.get_skill_cd(MINE, 1) == 0.0,
		"targeted chain cannot acquire hidden target and does not spend cooldown")
	# Ground effects hit at range even if there is no target to auto-select.
	sim.tick([_intent(MINE, 3, Vector2.DOWN)])
	for i: int in int(round(float(hero.skills[2].get("windup_sec", 0.0)) / ArenaConstants.TICK_DT)) + 7:
		sim.tick([])
	_check(float(sim.get_entity_view(FOE).hp) < hp and not _seen(sim, ArenaConstants.TEAM_PLAYER, FOE),
		"area attack damages hidden hero without granting vision")
	# A deliberately aimed projectile can reveal its shooter even if it misses.
	sim.tick([_intent(FOE, 1, Vector2.RIGHT)])
	_check(_seen(sim, ArenaConstants.TEAM_PLAYER, FOE), "successful projectile cast reveals hidden sender")
	for i: int in 44:
		sim.tick([])
	_check(_seen(sim, ArenaConstants.TEAM_PLAYER, FOE), "reveal lasts until the exact tick")
	sim.tick([])
	_check(not _seen(sim, ArenaConstants.TEAM_PLAYER, FOE), "reveal expires even while staying in brush")
	# Keep the inside hero unable to fire: existence cannot make the outside hero auto-target it.
	sim = _new_sim(map, hero, core)
	sim.debug_place(MINE, HIDE + Vector2(0, -2.0))
	sim._entities[FOE].stun = 2.0
	sim.tick([])
	_check(float(sim.get_entity_view(FOE).hp) == hp and not _seen(sim, ArenaConstants.TEAM_PLAYER, FOE),
		"auto-attack also cannot acquire a hidden hero")
	sim._entities[FOE].stun = 0.0
	sim.tick([])
	_check(_seen(sim, ArenaConstants.TEAM_PLAYER, FOE), "successful auto-attack reveals hidden sender")


func _snapshot_client(map: Dictionary, hero: Dictionary, core: Dictionary) -> void:
	var sim: ArenaSim = _new_sim(map, hero, core)
	var st: Dictionary = sim.get_state_for_team(ArenaConstants.TEAM_PLAYER)
	var wire: Dictionary = ArenaProtocol.decode_snapshot(ArenaProtocol.encode_snapshot(st))
	_check(not _contains(wire.entities, FOE), "encoded packet does not contain hidden enemy row")
	sim.debug_place(FOE, HIDE + Vector2(0.0, 1.8))
	var before: Dictionary = sim.get_state_for_team(ArenaConstants.TEAM_PLAYER)
	sim.debug_place(FOE, HIDE)
	var concealed: Dictionary = sim.get_state_for_team(ArenaConstants.TEAM_PLAYER)
	var cli: ArenaGameClient = ArenaGameClient.new()
	cli._snap_prev = before
	cli._snap_cur = concealed
	_check(not _contains(cli.render_entities(), FOE), "render interpolation does not revive previous visible row")
	sim._entities[MINE].shot_target = FOE
	sim._entities[MINE].shot_tick = sim.get_tick()
	st = sim.get_state_for_team(ArenaConstants.TEAM_PLAYER)
	for row: Dictionary in st.entities:
		if int(row.id) == MINE:
			_check(int(row.target) == 0, "serialized firing reference does not identify hidden target")


func _team_perception(map: Dictionary, hero: Dictionary, core: Dictionary) -> void:
	var cfg: Dictionary = map.duplicate(true)
	cfg["tower"] = _json("tower")
	var sim: ArenaSim = _new_sim(cfg, hero, core)
	# Южный куст вне радиуса башен команды 1: там вражеский бот героя не видит.
	var hide_s: Vector2 = Vector2(HIDE.x, -HIDE.y)
	sim.debug_place(MINE, hide_s)
	sim.debug_place(FOE, Vector2(4.5, hide_s.y))
	var thought: Dictionary = ArenaBotAI.think(sim, FOE, _json("bot"), hero)
	_check(Vector2(thought.aim).y < -0.5, "bot ignores hidden enemy and aims toward its siege objective")
	sim.debug_place(FOE, hide_s + Vector2(0.3, 0.0))
	thought = ArenaBotAI.think(sim, FOE, _json("bot"), hero)
	_check(Vector2(thought.aim).x < -0.8, "bot in same brush aims at the visible enemy")
	sim.debug_place(FOE, Vector2(0.0, 27.0))
	sim._entities[MINE].attack_cd = 2.0 # Prevent its own auto-attack from revealing it first.
	var hp: float = float(sim.get_entity_view(MINE).hp)
	sim.tick([])
	_check(float(sim.get_entity_view(MINE).hp) == hp, "enemy tower does not fire into a brush outside its radius")
	# DECISIONS №17: башня видит героя в кусте в своём радиусе атаки (куст (6,5; 7,2) у башни (5; 12,5)).
	sim.debug_place(MINE, HIDE)
	_check(not sim.get_state_for_team(ArenaConstants.TEAM_BOT).entities.filter(func(r: Dictionary) -> bool: return int(r.id) == MINE).is_empty(),
		"tower radius reveals a brush hero to the tower's team")
	for _i: int in range(40):
		sim._entities[MINE].attack_cd = 2.0
		sim.tick([])
	_check(float(sim.get_entity_view(MINE).hp) < hp, "enemy tower fires into a brush inside its attack radius")
	sim.tick([_intent(MINE, 1, Vector2.RIGHT)])
	_check(float(sim.get_entity_view(MINE).hp) < hp, "enemy tower shoots after attacker reveals itself")


class NetworkFixture extends ArenaGameServer:
	func _ready() -> void:
		pass

	func _physics_process(_delta: float) -> void:
		pass # Authoritative tick and positions are controlled only by this test.

	func send_at(enemy: Vector2) -> void:
		_sim.debug_place(ArenaConstants.ENTITY_PLAYER_HERO, OUTSIDE)
		_sim.debug_place(ArenaConstants.ENTITY_BOT_HERO, enemy)
		_tick += 2
		_send_snapshots()


func _network_with_real_client() -> void:
	var peer := ENetMultiplayerPeer.new()
	peer.set_bind_ip("127.0.0.1")
	var err: Error = peer.create_server(0, 3)
	_check(err == OK, "network fixture binds ephemeral loopback port")
	if err != OK:
		return
	var srv_root := Node.new()
	srv_root.name = "BrushFixture"
	root.add_child(srv_root)
	var api: MultiplayerAPI = MultiplayerAPI.create_default_interface()
	set_multiplayer(api, srv_root.get_path())
	api.multiplayer_peer = peer
	var srv_net := ArenaNet.new()
	srv_net.name = "Net"
	srv_root.add_child(srv_net)
	var srv := NetworkFixture.new()
	srv.configure(srv_net, {"seed": 42, "require_ticket": false})
	srv_net.server_logic = srv
	srv_root.add_child(srv)
	var cli_net := ArenaNet.new()
	cli_net.name = "Net"
	root.add_child(cli_net)
	var cli := ArenaGameClient.new()
	cli.attach(cli_net)
	err = cli.connect_to("127.0.0.1", peer.get_host().get_local_port(), "")
	_check(err == OK and await _wait_for(func() -> bool: return cli.welcomed), "ordinary network client joins fixture")
	if cli.welcomed:
		srv.send_at(HIDE)
		_check(await _wait_for(func() -> bool: return cli.snapshots >= 1)
			and not _contains(cli.last_snapshot().get("entities", []), FOE), "live ENet snapshot omits hero in brush")
		srv.send_at(HIDE + Vector2(0.0, 1.8))
		_check(await _wait_for(func() -> bool: return cli.snapshots >= 2)
			and _contains(cli.last_snapshot().get("entities", []), FOE), "live ENet snapshot shows hero on exit")
		srv.send_at(HIDE)
		_check(await _wait_for(func() -> bool: return cli.snapshots >= 3)
			and not _contains(cli.render_entities(), FOE), "live ENet client removes hero on re-entry")
	var mp: MultiplayerPeer = cli_net.multiplayer.multiplayer_peer
	if mp != null:
		mp.close()
	cli_net.multiplayer.multiplayer_peer = null
	cli_net.queue_free()
	peer.close()
	set_multiplayer(null, srv_root.get_path())
	srv_root.queue_free()
	await process_frame


## dev13 (ревью #46): круги телеграфов и замах Стража режутся по видимости команды.
func _telegraph_fog(map: Dictionary, core: Dictionary) -> void:
	var granit: Dictionary = _json("hero_granit")
	var quake: int = -1
	for i: int in granit.skills.size():
		if str(granit.skills[i].name_key) == "SKILL_GRANIT_QUAKE_NAME":
			quake = i
	_check(quake >= 0 and float(granit.skills[quake].windup_sec) == 0.5, "granit quake is a 0.5 s damage-zone windup")
	var sim: ArenaSim = _new_sim(map, granit, core)
	# Скрытый владелец, круг ещё в замахе на открытой земле: враг не получает телеграф.
	var probe: Dictionary = {"team": ArenaConstants.TEAM_BOT, "_owner": FOE, "pos": OUTSIDE + Vector2(0, 3), "radius": 3.0,
		"cast_tick": sim.get_tick(), "start_tick": sim.get_tick() + 15, "until_tick": sim.get_tick() + 60}
	_check(not sim.telegraph_visible(ArenaConstants.TEAM_PLAYER, probe), "hidden caster windup circle is not sent to enemies")
	_check(sim.telegraph_visible(ArenaConstants.TEAM_BOT, probe), "own team always sees its telegraph")
	probe.start_tick = sim.get_tick()
	_check(sim.telegraph_visible(ArenaConstants.TEAM_PLAYER, probe), "active zone on open ground is public")
	probe.pos = HIDE
	_check(not sim.telegraph_visible(ArenaConstants.TEAM_PLAYER, probe), "active zone centred in unscouted brush stays hidden")
	# Настоящий каст «Сотрясения» из куста (круг по центру кастера).
	sim.tick([_intent(FOE, quake + 1, Vector2.DOWN)])
	var seen_cast: bool = _seen(sim, ArenaConstants.TEAM_PLAYER, FOE)
	var circles: int = (sim.get_state_for_team(ArenaConstants.TEAM_PLAYER).telegraphs as Array).size()
	_check(circles == (1 if seen_cast else 0), "enemy telegraph only together with the revealed caster (seen=%s, circles=%d)" % [seen_cast, circles])
	_check((sim.get_state_for_team(ArenaConstants.TEAM_BOT).telegraphs as Array).size() == 1, "caster team gets its circle")
	for i: int in 50:
		sim.tick([])
	_check(not _seen(sim, ArenaConstants.TEAM_PLAYER, FOE), "reveal from the cast has expired")
	_check((sim.get_state_for_team(ArenaConstants.TEAM_PLAYER).telegraphs as Array).is_empty(), "after reveal ends the brush-centred circle no longer leaks the caster")
	for row: Dictionary in sim.get_state_for_team(ArenaConstants.TEAM_BOT).telegraphs:
		_check(not row.has("_owner"), "telegraph rows carry no caster id")
	sim.debug_place(MINE, HIDE + Vector2(-0.2, 0.1))
	_check((sim.get_state_for_team(ArenaConstants.TEAM_PLAYER).telegraphs as Array).size() == 1, "scouting the brush shows the circle")


func _wait_for(predicate: Callable) -> bool:
	var deadline: int = Time.get_ticks_msec() + 3000
	while Time.get_ticks_msec() < deadline:
		if bool(predicate.call()):
			return true
		await process_frame
	return bool(predicate.call())

func _intent(id: int, cast_no: int, aim: Vector2) -> Dictionary:
	return {"id": id, "move": Vector2.ZERO, "cast": cast_no, "aim": aim}


func _seen(sim: ArenaSim, team: int, id: int) -> bool:
	return _contains(sim.get_state_for_team(team).entities, id)


func _contains(entities: Array, id: int) -> bool:
	for e: Dictionary in entities:
		if int(e.id) == id:
			return true
	return false


func _json(file: String) -> Dictionary:
	var parsed: Variant = JSON.parse_string(FileAccess.get_file_as_string("res://data/balance/" + file + ".json"))
	return parsed as Dictionary


func _check(ok: bool, label: String) -> void:
	print(("PASS: " if ok else "FAIL: ") + label)
	if not ok:
		_failed += 1
