extends SceneTree
var fails: int = 0
var checks: int = 0
const A: int = ArenaConstants.ENTITY_PLAYER_HERO
const B: int = ArenaConstants.ENTITY_BOT_HERO
const WEST0: int = ArenaConstants.CAMP_ID_FIRST
const WEST1: int = WEST0 + 1
const EAST0: int = WEST0 + 2
const EAST1: int = WEST0 + 3

func _initialize() -> void:
	_run_all.call_deferred()

func _run_all() -> void:
	_single_source()
	_config_guard()
	_restore_keeps_center()
	_restore_mid_fight()
	_bush_attacker_keeps_aggro()
	_defaults_match_data()
	_reach_and_dodge()
	_rewards()
	_returning()
	await _network_reward()
	print("SIDE CAMPS %d/%d" % [checks - fails, checks])
	quit(0 if fails == 0 else 1)

## Ревью MOBLG №8: числа лагерей в 3D-песочнице совпадают с серверными (map.json).
func _single_source() -> void:
	var path: String = "res://prototypes/ratibor_sandbox/data/visual/side_camps.json"
	if not FileAccess.file_exists(path):
		print("SKIP: копия песочницы не найдена")
		return
	var srv: Dictionary = _load("res://data/balance/map.json").get("side_camps", {})
	var vis: Dictionary = _load(path)
	_check(JSON.stringify(srv, "", true) == JSON.stringify(vis, "", true), "side_camps.json песочницы = map.json side_camps")

## Ревью MOBLG №7: неверный конфиг отключает лагеря при загрузке.
func _config_guard() -> void:
	var m: Dictionary = _load("res://data/balance/map.json")
	m.side_camps.hp = 0.0
	var s: ArenaSim = ArenaSim.new()
	s.setup(m, _load("res://data/balance/hero_iskra.json"), _load("res://data/balance/core.json"), 7)
	_check(_row(s, WEST0).is_empty(), "hp=0 в side_camps отключает лагеря")

## Ревью №34: снимок -> restore даёт тот же центр/дом/фазу лагеря, что на сервере.
func _restore_keeps_center() -> void:
	var srv: ArenaSim = _make()
	var cli: ArenaSim = _make()
	cli.restore_from_snapshot(srv.get_state())
	var ok: bool = true
	for id: int in [WEST0, WEST1, EAST0, EAST1]:
		var a: Dictionary = srv._entities[id]
		var b: Dictionary = cli._entities.get(id, {})
		ok = ok and not b.is_empty() and Vector2(b.camp_center).is_equal_approx(a.camp_center) \
			and Vector2(b.camp_home).is_equal_approx(a.camp_home) and int(b.camp_phase) == int(a.camp_phase) and String(b.camp_reward) == String(a.camp_reward)
	_check(ok, "restore_from_snapshot восстанавливает центр, дом, фазу и награду лагеря")

## Ревью №34: restore в середине боя (CHASE/WINDUP) тоже совпадает с сервером.
func _restore_mid_fight() -> void:
	var srv: ArenaSim = _make()
	srv.debug_place(A, Vector2(-13.0, -1.5))
	srv.debug_damage(WEST0, 40.0, A)
	_run(srv, 12)
	var cli: ArenaSim = _make()
	cli.restore_from_snapshot(ArenaProtocol.decode_snapshot(ArenaProtocol.encode_snapshot(srv.get_state())))
	var a: Dictionary = srv._entities[WEST0]
	var b: Dictionary = cli._entities[WEST0]
	_check(int(a.camp_phase) != ArenaCampRules.State.GUARD and int(b.camp_phase) == int(a.camp_phase)
		and Vector2(b.camp_center).is_equal_approx(a.camp_center),
		"restore в бою: фаза %d и центр лагеря как на сервере" % int(a.camp_phase))
	var hero: Dictionary = cli._entities[A]
	_check(cli._nearest_camp_target(hero, 9.0).get("id", -1) == srv._nearest_camp_target(srv._entities[A], 9.0).get("id", -2),
		"цель автоатаки по лагерю одинакова в предсказании и на сервере")

## Ревью №34: удар из куста в зоне лагеря не сбрасывает зверя и не лечит его.
func _bush_attacker_keeps_aggro() -> void:
	var m: Dictionary = _load("res://data/balance/map.json")
	m.brushes.append({"pos": [-10.6, 0.0], "radii": [1.4, 1.4]})
	var s: ArenaSim = ArenaSim.new()
	s.setup(m, _load("res://data/balance/hero_iskra.json"), _load("res://data/balance/core.json"), 11)
	s.debug_place(A, Vector2(-10.6, 0.0))
	s.debug_place(B, Vector2(0, 20))
	s.debug_damage(WEST0, 100.0, A)
	_run(s, 3)
	var hp_after: float = float(s._entities[WEST0].hp)
	for i: int in range(40):
		s._entities[A].pos = Vector2(-10.6, 0.0)
		s.tick([])
	_check(int(s._entities[WEST0].camp_phase) != ArenaCampRules.State.RETURN and float(s._entities[WEST0].hp) <= hp_after + 0.01,
		"удар из куста: зверь держит цель и не лечится (фаза %d)" % int(s._entities[WEST0].camp_phase))

## Ревью №34: значения по умолчанию в коде = числа в map.json.
func _defaults_match_data() -> void:
	var srv: Dictionary = _load("res://data/balance/map.json").side_camps
	var ok: bool = true
	for k: String in ArenaCampRules.DEFAULTS:
		ok = ok and srv.has(k) and is_equal_approx(float(srv[k]), float(ArenaCampRules.DEFAULTS[k]))
	_check(ok, "ArenaCampRules.DEFAULTS совпадают с side_camps в map.json")

func _load(path: String) -> Dictionary:
	return JSON.parse_string(FileAccess.get_file_as_string(path)) as Dictionary

func _make(with_sites: bool = true) -> ArenaSim:
	var m: Dictionary = _load("res://data/balance/map.json")
	# Isolate the camp reward and bite-recovery assertions from nearby stone healing.
	m.erase("stone_effects")
	if not with_sites:
		m.erase("side_camps")
	var s: ArenaSim = ArenaSim.new()
	s.setup(m, _load("res://data/balance/hero_iskra.json"), _load("res://data/balance/core.json"), 137)
	return s

func _check(ok: bool, label: String) -> void:
	checks += 1
	if not ok:
		fails += 1
	print(("PASS: " if ok else "FAIL: ") + label)

func _row(s: ArenaSim, id: int) -> Dictionary:
	for e: Dictionary in s.get_state().entities:
		if e.id == id:
			return e
	return {}

func _run(s: ArenaSim, ticks: int, inputs: Array = []) -> void:
	for i: int in ticks:
		s.tick(inputs)

func _reach_and_dodge() -> void:
	var s: ArenaSim = _make()
	for id: int in range(WEST0, EAST1 + 1):
		_check(_row(s, id).kind == ArenaConstants.KIND_CAMP and _row(s, id).team == ArenaConstants.TEAM_NONE,
			"authoritative neutral slot %d" % id)
	_check(_row(_make(false), WEST0).is_empty(), "old maps don't spawn invisible camps")
	var hp: float = _row(s, A).hp
	s.debug_damage(WEST0, 100.0, A)
	_check(is_equal_approx(float(_row(s, WEST0).hp), 360.0), "cannot farm from outside the site")
	s.debug_place(A, Vector2(-13.0, -1.48))
	for i: int in 10:
		s.tick([])
		if int(_row(s, WEST0).level) == ArenaCampRules.State.WINDUP:
			break
	_check(int(_row(s, WEST0).level) == ArenaCampRules.State.WINDUP, "entering starts visible bite warning")
	_check(is_equal_approx(float(_row(s, A).hp), hp), "warning has react time")
	s.debug_place(A, Vector2(-15.8, -1.8))
	_run(s, 22)
	_check(is_equal_approx(float(_row(s, A).hp), hp), "sidestep from fixed cone dodges first attack")
	var hit: ArenaSim = _make()
	hit.debug_place(A, Vector2(-13, -1.48))
	_run(hit, 24)
	_check(float(_row(hit, A).hp) < hp, "standing in the cone takes damage")
	var bitten: float = _row(hit, A).hp
	_run(hit, 5)
	_check(is_equal_approx(float(_row(hit, A).hp), bitten), "one strike, then recovery")

func _rewards() -> void:
	var s: ArenaSim = _make()
	s.debug_place(A, Vector2(-13.0, -1.48))
	s.debug_damage(A, 270.0)
	var injury: float = _row(s, A).hp
	s.debug_damage(WEST0, 1000.0, A)
	s.tick([])
	_check(float(_row(s, A).hp) > injury and bool(_row(s, WEST1).alive), "west awards sustain immediately to final hitter")
	_check(not bool(_row(s, WEST0).alive) and int(_row(s, WEST0).level) == 0, "camp timer waits until the pair is cleared")
	var healed: float = _row(s, A).hp
	s.debug_damage(WEST0, 1000.0, A)
	s.tick([])
	_check(float(_row(s, A).hp) <= healed + 0.01, "no repeat payout from the same spawn")
	s.debug_place(B, Vector2(-13.0, 1.48))
	s.debug_damage(WEST1, 1000.0, B)
	s.tick([])
	_check(int(_row(s, WEST0).level) == 48 and int(_row(s, WEST1).level) == 48, "both spawn slots share a timer")
	# Reset path after pair clear; don't stand inside available camps while accelerating.
	s.debug_place(A, Vector2(0, -12))
	s.debug_place(B, Vector2(0, 12))
	_run(s, 1440)
	_check(bool(_row(s, WEST0).alive) and bool(_row(s, WEST1).alive), "whole cleared camp returns")
	s.debug_place(A, Vector2(13.0, -1.46))
	s.debug_place(B, Vector2(13.0, 0.0))
	s.debug_damage(EAST0, 300.0, B)
	s.debug_damage(EAST0, 600.0, A)
	s.tick([])
	_check(s.camp_move_multiplier(A) > 1.0 and is_equal_approx(s.camp_move_multiplier(B), 1.0),
		"east haste belongs to the final hitter, not first attacker")
	_check(int(_row(s, EAST0).target) == A and float(_row(s, EAST0).stun) > 12.9,
		"dead objective carries the haste timer, not the hero position")
	var cloned: ArenaSim = _make()
	var snapshot: Dictionary = ArenaProtocol.decode_snapshot(ArenaProtocol.encode_snapshot(s.get_state()))
	cloned.restore_from_snapshot(snapshot)
	_check(is_equal_approx(cloned.camp_move_multiplier(A), s.camp_move_multiplier(A)),
		"haste restored in local prediction over ordinary snapshot codec")
	s.debug_place(A, Vector2(0, -8))
	cloned.debug_place(A, Vector2(0, -8))
	var cmd: Array[Dictionary] = [{"id":A,"move":Vector2.RIGHT}]
	_run(s, 10, cmd)
	_run(cloned, 10, cmd)
	_check(float(_row(s, A).pos.x) > 1.85 and _row(s, A).pos.is_equal_approx(_row(cloned, A).pos),
		"actual movement speeds up identically on server and prediction")
	s.debug_damage(A, 99999.0)
	s.tick([])
	_check(is_equal_approx(s.camp_move_multiplier(A), 1.0) and int(_row(s, EAST0).target) == 0,
		"death clears speed reward and its snapshot indicator")
	_check(bool(_row(s, EAST1).alive), "no accidental collateral clear in opposite slot")

func _returning() -> void:
	var s: ArenaSim = _make()
	s.debug_place(A, Vector2(-8.3, -1.50))
	s.debug_damage(WEST0, 130.0, A)
	_run(s, 20)
	s.debug_place(A, Vector2(-6.5, 0.0))
	s.tick([])
	_check(int(_row(s, WEST0).level) == ArenaCampRules.State.RETURN, "leaving leash starts reset")
	var pre: float = _row(s, WEST0).hp
	s.debug_place(A, Vector2(-13.0, -1.48))
	s.debug_damage(WEST0, 300.0, A)
	_check(is_equal_approx(pre, float(_row(s, WEST0).hp)), "returning monster cannot be dragged or farmed")
	s.debug_place(A, Vector2(0, -20))
	_run(s, 124)
	var row: Dictionary = _row(s, WEST0)
	_check(row.pos.is_equal_approx(Vector2(-13,-3)) and is_equal_approx(float(row.hp), float(row.hp_max)),
		"return restores home and health")

class CampServerFixture extends ArenaGameServer:
	func _ready() -> void:
		pass

	func _physics_process(_dt: float) -> void:
		pass

	func clear_one(camp_id: int) -> void:
		_sim.debug_place(ArenaConstants.ENTITY_PLAYER_HERO, Vector2(13.0,-1.47))
		_sim.debug_damage(camp_id, 999.0, ArenaConstants.ENTITY_PLAYER_HERO)
		_sim.tick([])
		_tick += 2
		_send_snapshots()

	func remove_reward() -> void:
		_sim.debug_damage(ArenaConstants.ENTITY_PLAYER_HERO, 99999.0)
		_sim.tick([])
		_tick += 2
		_send_snapshots()


func _network_reward() -> void:
	var peer: ENetMultiplayerPeer = ENetMultiplayerPeer.new()
	peer.set_bind_ip("127.0.0.1")
	var err: Error = peer.create_server(0, 3)
	_check(err == OK, "ENet side-camp fixture binds its own loopback port")
	if err != OK:
		return
	var server_root: Node = Node.new()
	server_root.name = "CampFixture"
	root.add_child(server_root)
	var api: MultiplayerAPI = MultiplayerAPI.create_default_interface()
	set_multiplayer(api, server_root.get_path())
	api.multiplayer_peer = peer
	var srv_net: ArenaNet = ArenaNet.new()
	srv_net.name = "Net"
	server_root.add_child(srv_net)
	var srv: CampServerFixture = CampServerFixture.new()
	srv.configure(srv_net, {"seed": 137, "require_ticket": false})
	srv_net.server_logic = srv
	server_root.add_child(srv)
	var cli_net: ArenaNet = ArenaNet.new()
	cli_net.name = "Net"
	root.add_child(cli_net)
	var cli: ArenaGameClient = ArenaGameClient.new()
	cli.attach(cli_net)
	err = cli.connect_to("127.0.0.1", peer.get_host().get_local_port(), "")
	_check(err == OK and await _wait_for(func() -> bool: return cli.welcomed), "stock client joins real camp server")
	if cli.welcomed:
		srv.clear_one(EAST0)
		_check(await _wait_for(func() -> bool: return float(cli.predicted_hero().get("camp_move_multiplier", 1.0)) > 1.0),
			"ordinary ENet camp snapshot restores haste in live client prediction")
		srv.remove_reward()
		_check(await _wait_for(func() -> bool: return cli.snapshots >= 2 and is_equal_approx(float(cli.predicted_hero().get("camp_move_multiplier", 0.0)), 1.0)),
			"authoritative death over ENet removes prediction buff immediately")
	var client_peer: MultiplayerPeer = cli_net.multiplayer.multiplayer_peer
	if client_peer != null:
		client_peer.close()
	cli_net.multiplayer.multiplayer_peer = null
	cli_net.queue_free()
	peer.close()
	set_multiplayer(null, server_root.get_path())
	server_root.queue_free()
	await process_frame


func _wait_for(pred: Callable) -> bool:
	var until: int = Time.get_ticks_msec() + 3000
	while Time.get_ticks_msec() < until:
		if bool(pred.call()):
			return true
		await process_frame
	return bool(pred.call())
