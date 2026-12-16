extends SceneTree

## Headless-тесты общей симуляции и протокола (без графики и сети).
## Запуск:
##   godot --headless --path . --import
##   godot --headless --path . --script res://tests/run_tests.gd
## Код возврата 0 — все тесты прошли, 1 — есть провалы.

const BOLT_TRAVEL_TICKS: int = 25
const RESPAWN_WAIT_TICKS: int = 260
const DETERMINISM_TICKS: int = 2000
const MATCH_MAX_TICKS: int = 12000

var _failures: int = 0
var _test_start_failures: int = 0
var _current_test: String = ""

func _init() -> void:
	var map_cfg: Dictionary = _load_json("res://data/balance/map.json")
	var hero_cfg: Dictionary = _load_json("res://data/balance/hero_iskra.json")
	var core_cfg: Dictionary = _load_json("res://data/balance/core.json")
	if map_cfg.is_empty() or hero_cfg.is_empty() or core_cfg.is_empty():
		push_error("Не удалось загрузить конфиги баланса")
		quit(1)
		return
	_test_protocol_roundtrips()
	_test_sim_smoke(map_cfg, hero_cfg, core_cfg)
	_test_determinism(map_cfg, hero_cfg, core_cfg)
	_test_bolt_skill(map_cfg, hero_cfg, core_cfg)
	_test_chain_skill(map_cfg, hero_cfg, core_cfg)
	_test_death_and_respawn(map_cfg, hero_cfg, core_cfg)
	_test_snapshot_waits_for_server_respawn(map_cfg, hero_cfg, core_cfg)
	_test_snapshot_clears_local_finish(map_cfg, hero_cfg, core_cfg)
	_test_late_snapshot_after_result_ignored(map_cfg, hero_cfg, core_cfg)
	_test_creep_waves_spawn(map_cfg, hero_cfg, core_cfg)
	_test_creep_combat(map_cfg, hero_cfg, core_cfg)
	_test_core_targets_creep_first(map_cfg, hero_cfg, core_cfg)
	_test_determinism_with_creeps(map_cfg, hero_cfg, core_cfg)
	_test_full_match_with_creeps(map_cfg, hero_cfg, core_cfg)
	_test_creep_uses_own_attack(map_cfg, hero_cfg, core_cfg)
	_test_chain_ignores_creeps(map_cfg, hero_cfg, core_cfg)
	_test_creep_wave_symmetric_on_pool_limit(map_cfg, hero_cfg, core_cfg)
	_test_creep_stops_at_core_edge(map_cfg, hero_cfg, core_cfg)
	_test_client_loads_creep_cfg()
	_test_projectile_hits_nearest_body()
	_test_map_matches_sandbox_map_world(map_cfg)
	_test_obstacles_block_and_slide(map_cfg, hero_cfg, core_cfg)
	_test_map_bounds_v2(map_cfg, hero_cfg, core_cfg)
	_test_obstacle_move_budget(map_cfg, hero_cfg, core_cfg)
	_test_creep_spawn_outside_obstacles(map_cfg, hero_cfg, core_cfg)
	_test_fountain_regen(map_cfg, hero_cfg, core_cfg)
	_test_full_match(map_cfg, hero_cfg, core_cfg)
	_test_protocol_truncated()
	_test_translations()
	_test_core_attacks_repeatedly(map_cfg, hero_cfg, core_cfg)
	_test_destroyed_core_does_not_fire(map_cfg, hero_cfg, core_cfg)
	_test_projectile_hits_dying_hero(map_cfg, hero_cfg, core_cfg)
	_test_spawn_facing(map_cfg, hero_cfg, core_cfg)
	_test_projectile_ids(map_cfg, hero_cfg, core_cfg)
	_test_aoe_skill(map_cfg, hero_cfg, core_cfg)
	_test_simultaneous_chain(map_cfg, hero_cfg, core_cfg)
	_test_cooldowns_run_while_dead(map_cfg, hero_cfg, core_cfg)
	_test_fountain_does_not_revive(map_cfg, hero_cfg, core_cfg)
	_test_match_timeout(map_cfg, hero_cfg, core_cfg)
	_test_server_queue_cast(map_cfg, hero_cfg, core_cfg)
	_test_server_input_validation(map_cfg, hero_cfg, core_cfg)
	_test_server_rejoin_cancels_kick(map_cfg, hero_cfg, core_cfg)
	_test_auto_attack_range_to_edge(map_cfg, hero_cfg, core_cfg)
	_test_server_queue_cast_skips_cooldown(map_cfg, hero_cfg, core_cfg)
	_test_client_no_lerp_on_reused_id()
	_test_target_grid_matches_scan(map_cfg, hero_cfg, core_cfg)
	_test_kill_credit(map_cfg, hero_cfg, core_cfg)
	_test_towers_shoot(map_cfg, hero_cfg, core_cfg)
	_test_tower_gates(map_cfg, hero_cfg, core_cfg)
	_test_towers_determinism_and_protocol(map_cfg, hero_cfg, core_cfg)
	_test_strazh_boss(map_cfg, hero_cfg, core_cfg)
	_test_strazh_reward_and_respawn(map_cfg, hero_cfg, core_cfg)
	_test_balance_and_strings_in_data(map_cfg, hero_cfg, core_cfg)
	_test_strazh_spawn_after_5min(map_cfg, hero_cfg, core_cfg)
	_test_strazh_period_and_edge(map_cfg, hero_cfg, core_cfg)
	if _failures == 0:
		print("ALL TESTS PASSED")
		quit(0)
	else:
		print("TESTS FAILED: %d" % _failures)
		quit(1)

# ---------- вспомогательное ----------

func _load_json(path: String) -> Dictionary:
	var text: String = FileAccess.get_file_as_string(path)
	var parsed: Variant = JSON.parse_string(text)
	if parsed is Dictionary:
		return parsed
	push_error("Плохой JSON: %s" % path)
	return {}

func _begin(name: String) -> void:
	_current_test = name
	_test_start_failures = _failures

func _check(cond: bool, detail: String) -> void:
	if not cond:
		_failures += 1
		print("  FAIL [%s] %s" % [_current_test, detail])

func _end() -> void:
	var test_failures: int = _failures - _test_start_failures
	print("TEST %s: %s" % [_current_test, "PASS" if test_failures == 0 else "FAIL"])
	_current_test = ""

func _make_sim(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary, seed_value: int) -> ArenaSim:
	var sim: ArenaSim = ArenaSim.new()
	sim.setup(map_cfg, hero_cfg, core_cfg, seed_value)
	return sim

func _state_digest(sim: ArenaSim) -> int:
	var st: Dictionary = sim.get_state()
	var acc: int = 0
	for e: Dictionary in st.entities:
		acc += hash([e.id, e.alive, round(e.pos.x * 1000.0), round(e.pos.y * 1000.0), round(e.hp * 10.0), e.kills, e.deaths, round(e.rot * 1000.0)])
	for p: Dictionary in st.projectiles:
		acc += hash([p.id, round(p.pos.x * 1000.0), round(p.pos.y * 1000.0)])
	return acc + int(st.tick)

func _ent(sim: ArenaSim, entity_id: int) -> Dictionary:
	for e: Dictionary in sim.get_state().entities:
		if int(e.id) == entity_id:
			return e
	return {}

func _hero_pos(sim: ArenaSim, entity_id: int) -> Vector2:
	for e: Dictionary in sim.get_state().entities:
		if int(e.id) == entity_id:
			return Vector2(e.pos)
	return Vector2.ZERO

func _aggressive_player_input(sim: ArenaSim, t: int) -> Dictionary:
	# Сценарий автотеста: идти вверх до z≈20.5, встать и бить Ядро, раз в 4 с кидать шар.
	# Использует только состояние своей сущности, поэтому одинаков для двух одинаковых симуляций.
	var pos: Vector2 = _hero_pos(sim, ArenaConstants.ENTITY_PLAYER_HERO)
	# Карта «Рубеж V2»: логово Стража в центре дороги герой обходит по кромке
	# (скольжение в sim), а после него возвращается на ось x = 0, к Ядру.
	var mx: float = 0.0
	if pos.y > 3.0 and absf(pos.x) > 0.2:
		mx = -signf(pos.x)
	var move: Vector2 = Vector2(mx, 1.0).normalized() if pos.y < 20.5 else Vector2(mx, 0.0)
	var cast: int = 1 if (t % 120 == 100) else 0
	return {"id": ArenaConstants.ENTITY_PLAYER_HERO, "seq": t, "move": move, "cast": cast, "aim": Vector2(0.0, 1.0)}

# ---------- тесты ----------

func _test_protocol_roundtrips() -> void:
	_begin("protocol_roundtrips")
	var hello: PackedByteArray = ArenaProtocol.encode_hello(ArenaConstants.PROTO_VERSION, "tok-123")
	_check(ArenaProtocol.packet_type(hello) == ArenaProtocol.PT_HELLO, "тип HELLO")
	var hello_dec: Dictionary = ArenaProtocol.decode_hello(hello)
	_check(str(hello_dec.get("proto", "")) == ArenaConstants.PROTO_VERSION, "proto roundtrip")
	_check(str(hello_dec.get("ticket", "")) == "tok-123", "ticket roundtrip")

	var welcome: PackedByteArray = ArenaProtocol.encode_welcome(true, 777, ArenaConstants.ENTITY_PLAYER_HERO)
	var welcome_dec: Dictionary = ArenaProtocol.decode_welcome(welcome)
	_check(bool(welcome_dec.get("ok", false)), "welcome ok")
	_check(int(welcome_dec.get("seed", 0)) == 777, "welcome seed")
	_check(int(welcome_dec.get("entity_id", 0)) == ArenaConstants.ENTITY_PLAYER_HERO, "welcome entity")

	var inp: PackedByteArray = ArenaProtocol.encode_input(42, Vector2(0.5, -1.0), 2, Vector2(-1.0, 0.0))
	var inp_dec: Dictionary = ArenaProtocol.decode_input(inp)
	_check(int(inp_dec.get("seq", 0)) == 42, "input seq")
	var mv: Vector2 = inp_dec.get("move", Vector2.ZERO)
	_check(absf(mv.x - 0.5) < 0.01 and absf(mv.y + 1.0) < 0.01, "input move: %s" % str(mv))
	_check(int(inp_dec.get("cast", 0)) == 2, "input cast")

	var snap: Dictionary = {
		"tick": 1234,
		"last_input_seq": 41,
		"entities": [
			{"id": 1, "team": 0, "kind": ArenaConstants.KIND_HERO, "alive": true, "pos": Vector2(1.5, -2.5), "rot": 1.57, "hp": 790.0, "hp_max": 900.0, "level": 1, "kills": 2, "deaths": 1, "stun": 0.6},
			{"id": 4, "team": 1, "kind": ArenaConstants.KIND_CORE, "alive": true, "pos": Vector2(0.0, 27.0), "rot": 0.0, "hp": 1860.0, "hp_max": 2000.0, "level": 1, "kills": 0, "deaths": 0, "stun": 0.0},
		],
		"projectiles": [{"id": 7, "team": 0, "pos": Vector2(0.25, 3.75)}],
	}
	var snap_dec: Dictionary = ArenaProtocol.decode_snapshot(ArenaProtocol.encode_snapshot(snap))
	_check(int(snap_dec.get("tick", 0)) == 1234, "snapshot tick")
	_check(int(snap_dec.get("last_input_seq", 0)) == 41, "snapshot seq")
	var ents: Array = snap_dec.get("entities", [])
	_check(ents.size() == 2, "snapshot entity count")
	if ents.size() == 2:
		var e0: Dictionary = ents[0]
		_check(absf(Vector2(e0.pos).x - 1.5) < 0.02 and absf(Vector2(e0.pos).y + 2.5) < 0.02, "snapshot pos")
		_check(absf(float(e0.hp) - 790.0) < 0.11, "snapshot hp")
		_check(int(e0.kills) == 2 and int(e0.deaths) == 1, "snapshot kills/deaths")
		var e1: Dictionary = ents[1]
		_check(absf(float(e1.hp) - 1860.0) < 0.11, "snapshot core hp")
	var projs: Array = snap_dec.get("projectiles", [])
	_check(projs.size() == 1, "snapshot projectile count")
	if projs.size() == 1:
		var p0: Dictionary = projs[0]
		_check(absf(Vector2(p0.pos).x - 0.25) < 0.02 and absf(Vector2(p0.pos).y - 3.75) < 0.02, "snapshot projectile pos")

	var result: Dictionary = {
		"winner_team": ArenaConstants.TEAM_PLAYER,
		"ticks": 3600,
		"duration_sec": 120,
		"players": [{"id": 1, "kills": 3, "deaths": 1, "dmg_dealt": 12345}, {"id": 2, "kills": 1, "deaths": 3, "dmg_dealt": 2345}],
	}
	var result_dec: Dictionary = ArenaProtocol.decode_result(ArenaProtocol.encode_result(result))
	_check(int(result_dec.get("winner_team", 99)) == ArenaConstants.TEAM_PLAYER, "result winner")
	_check(int(result_dec.get("ticks", 0)) == 3600, "result ticks")
	_check(int(result_dec.get("duration_sec", 0)) == 120, "result duration")
	var players: Array = result_dec.get("players", [])
	_check(players.size() == 2, "result players count")
	if players.size() == 2:
		_check(int(players[0].dmg_dealt) == 12345, "result dmg")

	_check(ArenaProtocol.decode_input(PackedByteArray()).is_empty(), "пустой ввод отбрасывается")
	_check(ArenaProtocol.decode_snapshot(PackedByteArray([1, 2, 3])).is_empty(), "короткий снимок отбрасывается")
	_check(ArenaProtocol.packet_type(PackedByteArray()) == 0, "пустой пакет: тип 0")
	_end()

func _test_sim_smoke(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("sim_smoke")
	var sim: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 1)
	for t: int in range(900):
		var inputs: Array = [
			{"id": ArenaConstants.ENTITY_PLAYER_HERO, "seq": t, "move": Vector2(0.0, 1.0), "cast": 0, "aim": Vector2.ZERO},
			{"id": ArenaConstants.ENTITY_BOT_HERO, "seq": t, "move": Vector2(0.0, -1.0), "cast": 0, "aim": Vector2.ZERO},
		]
		sim.tick(inputs)
	_check(sim.get_tick() == 900, "тик дошёл до 900: %d" % sim.get_tick())
	var ok_finite: bool = true
	for e: Dictionary in sim.get_state().entities:
		ok_finite = ok_finite and Vector2(e.pos).is_finite() and is_finite(float(e.hp)) and float(e.hp) >= -0.001
	_check(ok_finite, "состояние конечное и hp не уходит в минус")
	var core0_hp: float = 0.0
	var core1_hp: float = 0.0
	for e: Dictionary in sim.get_state().entities:
		if int(e.id) == ArenaConstants.ENTITY_CORE_TEAM0:
			core0_hp = float(e.hp)
		if int(e.id) == ArenaConstants.ENTITY_CORE_TEAM1:
			core1_hp = float(e.hp)
	_check(core0_hp > 0.0 and core1_hp > 0.0, "ядра не разрушены за 30 с: %s / %s" % [core0_hp, core1_hp])
	_check(not sim.is_finished(), "матч без умений не завершается")
	_end()

func _test_determinism(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("determinism")
	var sim_a: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 1234)
	var sim_b: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 1234)
	for t: int in range(DETERMINISM_TICKS):
		var inputs: Array = [_aggressive_player_input(sim_a, t)]
		sim_a.tick(inputs)
		var inputs_b: Array = [_aggressive_player_input(sim_b, t)]
		sim_b.tick(inputs_b)
	var digest_a: int = _state_digest(sim_a)
	var digest_b: int = _state_digest(sim_b)
	_check(digest_a == digest_b, "один сид + один ввод = одно состояние (%d != %d)" % [digest_a, digest_b])
	_check(sim_a.get_tick() == sim_b.get_tick(), "тики совпадают")
	_end()

func _test_bolt_skill(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("bolt_skill")
	var sim: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 2)
	sim.debug_place(ArenaConstants.ENTITY_PLAYER_HERO, Vector2(0.0, 0.0))
	sim.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(0.0, 10.0))
	var inputs: Array = [{"id": ArenaConstants.ENTITY_PLAYER_HERO, "seq": 0, "move": Vector2.ZERO, "cast": 1, "aim": Vector2(0.0, 1.0)}]
	sim.tick(inputs)
	var bot_hp: float = 900.0
	for e: Dictionary in sim.get_state().entities:
		if int(e.id) == ArenaConstants.ENTITY_BOT_HERO:
			bot_hp = float(e.hp)
	_check(absf(bot_hp - 900.0) < 0.01, "до подлёта снаряда бот цел: %s" % bot_hp)
	_check(sim.get_skill_cd(ArenaConstants.ENTITY_PLAYER_HERO, 0) > 0.0, "кулаун шара запущен")
	for t: int in range(1, BOLT_TRAVEL_TICKS):
		sim.tick([])
	for e: Dictionary in sim.get_state().entities:
		if int(e.id) == ArenaConstants.ENTITY_BOT_HERO:
			bot_hp = float(e.hp)
	_check(absf(bot_hp - 790.0) < 0.5, "шар нанёс 110 урона: %s" % bot_hp)
	_check(sim.get_state().projectiles.is_empty(), "снаряд погашен после попадания")
	_end()

func _test_chain_skill(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("chain_skill")
	var sim: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 3)
	sim.debug_place(ArenaConstants.ENTITY_PLAYER_HERO, Vector2(0.0, 0.0))
	sim.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(0.0, 8.0))
	var inputs: Array = [{"id": ArenaConstants.ENTITY_PLAYER_HERO, "seq": 0, "move": Vector2.ZERO, "cast": 2, "aim": Vector2(0.0, 1.0)}]
	sim.tick(inputs)
	var bot_hp: float = 0.0
	var bot_stun: float = 0.0
	for e: Dictionary in sim.get_state().entities:
		if int(e.id) == ArenaConstants.ENTITY_BOT_HERO:
			bot_hp = float(e.hp)
			bot_stun = float(e.stun)
	_check(absf(bot_hp - 750.0) < 0.01, "цепь нанесла 150 урона: %s" % bot_hp)
	_check(bot_stun > 0.5, "цепь оглушила: %s" % bot_stun)
	_check(sim.get_skill_cd(ArenaConstants.ENTITY_PLAYER_HERO, 1) > 6.0, "кулаун цепи запущен")
	# Вне радиуса умение не тратится и не наносит урона.
	var sim2: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 4)
	sim2.debug_place(ArenaConstants.ENTITY_PLAYER_HERO, Vector2(0.0, 0.0))
	sim2.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(0.0, 15.0))
	sim2.tick([{"id": ArenaConstants.ENTITY_PLAYER_HERO, "seq": 0, "move": Vector2.ZERO, "cast": 2, "aim": Vector2(0.0, 1.0)}])
	for e: Dictionary in sim2.get_state().entities:
		if int(e.id) == ArenaConstants.ENTITY_BOT_HERO:
			_check(absf(float(e.hp) - 900.0) < 0.01, "вне радиуса урона нет: %s" % e.hp)
	_check(absf(sim2.get_skill_cd(ArenaConstants.ENTITY_PLAYER_HERO, 1)) < 0.001, "вне радиуса кулдаун не запускается")
	_end()

func _test_death_and_respawn(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("death_and_respawn")
	var sim: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 5)
	sim.debug_damage(ArenaConstants.ENTITY_BOT_HERO, 5000.0)
	sim.tick([]) # смерть обрабатывается на тике после урона
	var alive: bool = true
	var deaths: int = 0
	for e: Dictionary in sim.get_state().entities:
		if int(e.id) == ArenaConstants.ENTITY_BOT_HERO:
			alive = bool(e.alive)
			deaths = int(e.deaths)
	_check(not alive, "герой мёртв после смертельного урона")
	_check(deaths == 1, "смерть посчитана")
	for t: int in range(RESPAWN_WAIT_TICKS):
		sim.tick([])
	var respawned: bool = false
	var hp: float = 0.0
	var pos: Vector2 = Vector2.ZERO
	for e: Dictionary in sim.get_state().entities:
		if int(e.id) == ArenaConstants.ENTITY_BOT_HERO:
			respawned = bool(e.alive)
			hp = float(e.hp)
			pos = Vector2(e.pos)
	_check(respawned, "герой возродился")
	_check(absf(hp - 900.0) < 0.01, "hp полные после возрождения: %s" % hp)
	_check(absf(pos.y - 24.0) < 0.01 and absf(pos.x) < 0.01, "возрождение на точке спавна: %s" % str(pos))
	_end()

func _test_fountain_regen(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("fountain_regen")
	var sim: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 6)
	sim.debug_damage(ArenaConstants.ENTITY_BOT_HERO, 400.0)
	sim.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(0.0, 26.0))
	for t: int in range(60):
		sim.tick([])
	var hp: float = 0.0
	for e: Dictionary in sim.get_state().entities:
		if int(e.id) == ArenaConstants.ENTITY_BOT_HERO:
			hp = float(e.hp)
	_check(absf(hp - 520.0) < 1.0, "регенерация 10 hp/s две секунды: %s" % hp)
	_end()

func _test_full_match(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("full_match")
	# Ядро теперь стреляет весь матч (50 урона/с), и один герой без лечения его не сломает за одну жизнь:
	# полное ядро в 2000 hp = 40 с атаки героя против 18 с жизни героя под огнём ядра.
	# Поэтому ядро врага заранее ослаблено до 150 hp: герой должен дойти, выдержать огонь ядра и добить его.
	var sim: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 42)
	sim.debug_damage(ArenaConstants.ENTITY_CORE_TEAM1, float(core_cfg.get("hp_max", 2000.0)) - 150.0)
	sim.debug_damage(ArenaConstants.ENTITY_BOT_HERO, 5000.0) # бот выбыл: цель героя — ядро
	var finished: bool = false
	var ticks_run: int = 0
	var min_player_hp: float = 99999.0
	for t: int in range(MATCH_MAX_TICKS):
		sim.tick([_aggressive_player_input(sim, t)])
		min_player_hp = minf(min_player_hp, float(_ent(sim, ArenaConstants.ENTITY_PLAYER_HERO).hp))
		ticks_run = t + 1
		if sim.is_finished():
			finished = true
			break
	_check(finished, "матч завершился за %d тиков" % ticks_run)
	_check(sim.get_winner_team() == ArenaConstants.TEAM_PLAYER, "победа игрока, получено: %d" % sim.get_winner_team())
	_check(min_player_hp < 900.0, "ядро бота стреляло в героя (минимум hp героя %s)" % min_player_hp)
	var result: Dictionary = sim.get_result()
	_check(int(result.get("ticks", 0)) == sim.get_tick(), "результат согласован с тиком")
	_check(not bool(_ent(sim, ArenaConstants.ENTITY_CORE_TEAM1).alive), "ядро бота разрушено")
	_check(bool(_ent(sim, ArenaConstants.ENTITY_CORE_TEAM0).alive), "ядро игрока цело")
	_end()

func _test_protocol_truncated() -> void:
	_begin("protocol_truncated")
	var inp: PackedByteArray = ArenaProtocol.encode_input(7, Vector2(1.0, 0.0), 1, Vector2(0.0, 1.0))
	_check(inp.size() == ArenaProtocol.INPUT_SIZE, "INPUT занимает 11 байт: %d" % inp.size())
	_check(not ArenaProtocol.decode_input(inp).is_empty(), "полный INPUT разбирается")
	var cut9: PackedByteArray = inp.slice(0, 9)
	_check(ArenaProtocol.decode_input(cut9).is_empty(), "INPUT в 9 байт отбрасывается")
	var wrong_type: PackedByteArray = inp.duplicate()
	wrong_type[0] = ArenaProtocol.PT_SNAPSHOT
	_check(ArenaProtocol.decode_input(wrong_type).is_empty(), "INPUT с чужим типом отбрасывается")

	var projectiles: Array = []
	for i: int in range(3):
		projectiles.append({"id": 300 + i, "team": 0, "pos": Vector2(1.0 + i, 2.0)})
	var snap: Dictionary = {"tick": 5, "last_input_seq": 1, "entities": [], "projectiles": projectiles}
	var full: PackedByteArray = ArenaProtocol.encode_snapshot(snap)
	var dec: Dictionary = ArenaProtocol.decode_snapshot(full)
	_check(not dec.is_empty() and (dec.projectiles as Array).size() == 3, "снимок с тремя снарядами разбирается")
	if not dec.is_empty() and (dec.projectiles as Array).size() == 3:
		_check(int(dec.projectiles[2].id) == 302, "id снаряда больше 255 не обрезается: %d" % int(dec.projectiles[2].id))
	# Режем по одному байту с конца: любой обрезанный снимок обязан отбрасываться целиком.
	var all_rejected: bool = true
	for cut: int in range(1, ArenaProtocol.PROJECTILE_SIZE * 3 + 1):
		if not ArenaProtocol.decode_snapshot(full.slice(0, full.size() - cut)).is_empty():
			all_rejected = false
			print("  обрезка на %d байт не отброшена" % cut)
	_check(all_rejected, "обрезанный в списке снарядов снимок отбрасывается")
	var no_count: PackedByteArray = full.slice(0, ArenaProtocol.SNAPSHOT_MIN_SIZE - 1)
	_check(ArenaProtocol.decode_snapshot(no_count).is_empty(), "снимок без счётчика снарядов отбрасывается")
	var lying: PackedByteArray = full.duplicate()
	lying[ArenaProtocol.SNAPSHOT_MIN_SIZE - 1] = 200 # счётчик врёт: заявлено 200 снарядов
	_check(ArenaProtocol.decode_snapshot(lying).is_empty(), "счётчик снарядов больше данных отбрасывается")
	var many: Array = []
	for i: int in range(300):
		many.append({"id": 1000 + i, "team": 0, "pos": Vector2.ZERO})
	var many_dec: Dictionary = ArenaProtocol.decode_snapshot(ArenaProtocol.encode_snapshot({"tick": 1, "last_input_seq": 0, "entities": [], "projectiles": many}))
	var kept: Array = many_dec.get("projectiles", [])
	_check(kept.size() == 255 and int(kept[0].id) == 1045 and int(kept[254].id) == 1299, "при переполнении остаются 255 самых новых снарядов")
	var big_ids: Dictionary = ArenaProtocol.decode_snapshot(ArenaProtocol.encode_snapshot({"tick": 1, "last_input_seq": 0, "entities": [], "projectiles": [{"id": 65535, "team": 1, "pos": Vector2.ZERO}]}))
	_check(not big_ids.is_empty() and int(big_ids.projectiles[0].id) == 65535, "id 65535 проходит через снимок")
	_check(ArenaProtocol.decode_welcome(PackedByteArray([ArenaProtocol.PT_WELCOME, 1, 0])).is_empty(), "короткий WELCOME отбрасывается")
	_check(ArenaProtocol.decode_result(PackedByteArray([ArenaProtocol.PT_RESULT, 1, 0, 0, 0, 0, 0, 0, 2])).is_empty(), "RESULT с недостающими игроками отбрасывается")
	_end()

func _test_translations() -> void:
	_begin("translations")
	var expected: Dictionary = {"ru": "Искра", "en": "Iskra", "id": "Iskra", "tl": "Iskra", "zh_CN": "电花"}
	var old_locale: String = TranslationServer.get_locale()
	for locale: String in expected.keys():
		TranslationServer.set_locale(locale)
		var got: String = TranslationServer.translate("HERO_ISKRA_NAME")
		_check(got == str(expected[locale]), "перевод HERO_ISKRA_NAME для %s: «%s»" % [locale, got])
	# Все ключи csv есть в сгенерированных .translation (после правки csv нужен --import и коммит).
	var file: FileAccess = FileAccess.open("res://data/translations/texts.csv", FileAccess.READ)
	var header: PackedStringArray = file.get_csv_line()
	var stale: Array[String] = []
	var rows: Array[PackedStringArray] = []
	while not file.eof_reached():
		var row: PackedStringArray = file.get_csv_line()
		if row.size() == header.size() and not row[0].is_empty():
			rows.append(row)
	_check(header.size() == 6 and rows.size() > 0, "csv переводов читается: колонок %d, строк %d" % [header.size(), rows.size()])
	# Столбцы csv: keys, ru, en, id, tl, zh_CN — проверяем каждый язык по своему столбцу.
	for col: int in range(1, header.size()):
		TranslationServer.set_locale(header[col])
		for row: PackedStringArray in rows:
			if TranslationServer.translate(row[0]) != row[col]:
				stale.append("%s/%s" % [header[col], row[0]])
	_check(stale.is_empty(), "устаревшие .translation: %s" % str(stale))
	TranslationServer.set_locale("en")
	TranslationServer.set_locale("en")
	_check(TranslationServer.translate("SKILL_BOLT_NAME") == "Lightning Orb", "английское имя шара: %s" % TranslationServer.translate("SKILL_BOLT_NAME"))
	TranslationServer.set_locale(old_locale)
	_end()

func _test_core_attacks_repeatedly(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("core_attacks_repeatedly")
	var sim: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 10)
	# Бот-герой далеко от героя игрока: по герою стреляет только ядро бота (60 урона, перезарядка 1.2 с).
	sim.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(0.0, -20.0))
	sim.debug_place(ArenaConstants.ENTITY_PLAYER_HERO, Vector2(0.0, 20.0))
	var hp_by_second: Array[float] = []
	for t: int in range(120):
		sim.tick([])
		if (t + 1) % 30 == 0:
			hp_by_second.append(float(_ent(sim, ArenaConstants.ENTITY_PLAYER_HERO).hp))
	# За 4 с выстрелы приходятся на тики 1, 37, 73, 109: четыре попадания по 60.
	_check(absf(hp_by_second[3] - (900.0 - 4.0 * 60.0)) < 0.01, "ядро нанесло 4 выстрела за 4 с: hp=%s" % hp_by_second[3])
	_check(hp_by_second[0] > hp_by_second[1] and hp_by_second[1] > hp_by_second[2] and hp_by_second[2] > hp_by_second[3], "hp падает каждую секунду, а не только от первого выстрела: %s" % str(hp_by_second))
	_end()

func _test_projectile_hits_dying_hero(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("projectile_hits_dying_hero")
	var sim: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 23)
	# Бот-герой уже добит в этом тике (hp = 0, смерть ещё не обработана). Шар, долетевший до него,
	# должен погаситься о героя, а не пролететь сквозь него дальше (к ядру).
	sim.debug_place(ArenaConstants.ENTITY_PLAYER_HERO, Vector2(0.0, 9.0))
	sim.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(0.0, 11.0))
	sim.debug_damage(ArenaConstants.ENTITY_BOT_HERO, 900.0)
	sim.tick([{"id": ArenaConstants.ENTITY_PLAYER_HERO, "seq": 0, "move": Vector2.ZERO, "cast": 1, "aim": Vector2(0.0, 1.0)}])
	_check(sim.get_state().projectiles.is_empty(), "шар погашен об умирающего героя")
	_check(int(_ent(sim, ArenaConstants.ENTITY_BOT_HERO).deaths) == 1, "смерть героя посчитана один раз")
	_end()

func _test_destroyed_core_does_not_fire(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("destroyed_core_does_not_fire")
	var sim: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 11)
	sim.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(0.0, -20.0))
	sim.debug_place(ArenaConstants.ENTITY_PLAYER_HERO, Vector2(0.0, 20.0))
	sim.debug_damage(ArenaConstants.ENTITY_CORE_TEAM1, 99999.0)
	sim.tick([])
	_check(absf(float(_ent(sim, ArenaConstants.ENTITY_PLAYER_HERO).hp) - 900.0) < 0.01, "разрушенное ядро не стреляет в тик поражения")
	_check(sim.is_finished() and sim.get_winner_team() == ArenaConstants.TEAM_PLAYER, "победа игрока при разрушенном ядре врага")
	_end()

func _test_spawn_facing(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("spawn_facing")
	var sim: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 12)
	var player_rot: float = float(_ent(sim, ArenaConstants.ENTITY_PLAYER_HERO).rot)
	var bot_rot: float = float(_ent(sim, ArenaConstants.ENTITY_BOT_HERO).rot)
	_check(Vector2.from_angle(player_rot).y > 0.99, "игрок смотрит на +Z (к врагу): %s" % str(Vector2.from_angle(player_rot)))
	_check(Vector2.from_angle(bot_rot).y < -0.99, "бот смотрит на -Z (к врагу): %s" % str(Vector2.from_angle(bot_rot)))
	# Каст шара без прицела сразу после спавна летит к врагу.
	var sim_p: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 13)
	sim_p.tick([{"id": ArenaConstants.ENTITY_PLAYER_HERO, "seq": 0, "move": Vector2.ZERO, "cast": 1, "aim": Vector2.ZERO}])
	var p_projectiles: Array[Dictionary] = sim_p.get_state().projectiles
	_check(p_projectiles.size() == 1 and Vector2(p_projectiles[0].pos).y > -24.0, "шар игрока без прицела летит к врагу")
	var sim_b: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 14)
	sim_b.tick([{"id": ArenaConstants.ENTITY_BOT_HERO, "seq": 0, "move": Vector2.ZERO, "cast": 1, "aim": Vector2.ZERO}])
	var b_projectiles: Array[Dictionary] = sim_b.get_state().projectiles
	_check(b_projectiles.size() == 1 and Vector2(b_projectiles[0].pos).y < 24.0, "шар бота без прицела летит к врагу")
	_end()

func _test_projectile_ids(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("projectile_ids")
	var sim: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 15)
	sim.debug_place(ArenaConstants.ENTITY_PLAYER_HERO, Vector2(0.0, -10.0))
	sim.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(2.0, 10.0))
	sim.debug_set_next_projectile_id(65535)
	sim.tick([{"id": ArenaConstants.ENTITY_PLAYER_HERO, "seq": 0, "move": Vector2.ZERO, "cast": 1, "aim": Vector2(0.0, 1.0)}])
	# Счётчик на границе: следующий id снова 65535 занят живым снарядом, значит берётся 1.
	sim.debug_set_next_projectile_id(65535)
	sim.tick([{"id": ArenaConstants.ENTITY_BOT_HERO, "seq": 1, "move": Vector2.ZERO, "cast": 1, "aim": Vector2(0.0, -1.0)}])
	var ids: Array[int] = []
	for p: Dictionary in sim.get_state().projectiles:
		ids.append(int(p.id))
	ids.sort()
	_check(ids == [1, 65535], "ids после переполнения: 1 и 65535, получено %s" % str(ids))
	var dec: Dictionary = ArenaProtocol.decode_snapshot(ArenaProtocol.encode_snapshot(sim.get_state()))
	var dec_ids: Array[int] = []
	for p: Dictionary in dec.get("projectiles", []):
		dec_ids.append(int(p.id))
	dec_ids.sort()
	_check(dec_ids == ids, "id снарядов доходят через снимок без искажений: %s" % str(dec_ids))
	_end()

func _test_aoe_skill(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("aoe_skill")
	var sim: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 16)
	# Поле ставится на 0.6 дальности (6 м) перед героем игрока, радиус 3. Бот в 7.5 м: внутри поля,
	# но вне дальности автоатаки (7 м), поэтому весь урон по нему — только от поля.
	sim.debug_place(ArenaConstants.ENTITY_PLAYER_HERO, Vector2(0.0, 0.0))
	sim.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(0.0, 7.5))
	sim.tick([{"id": ArenaConstants.ENTITY_PLAYER_HERO, "seq": 0, "move": Vector2.ZERO, "cast": 3, "aim": Vector2(0.0, 1.0)}])
	_check(sim.get_skill_cd(ArenaConstants.ENTITY_PLAYER_HERO, 2) > 10.0, "кулдаун поля запущен")
	var windup: int = int(round(float(hero_cfg.skills[2].get("windup_sec", 0.0)) / ArenaConstants.TICK_DT))
	var hp_after: Array[float] = []
	for t: int in range(1, 100 + windup):
		sim.tick([])
		if t - windup in [29, 59, 60, 99]:
			hp_after.append(float(_ent(sim, ArenaConstants.ENTITY_BOT_HERO).hp))
	# Урон идёт ровно 60 тиков (2 с) по 80/60: после 30 тиков −40, после 60 тиков −80, потом не меняется.
	_check(absf(hp_after[0] - (900.0 - 40.0)) < 0.05, "через 30 тиков поле нанесло 40: hp=%s" % hp_after[0])
	_check(absf(hp_after[1] - (900.0 - 80.0)) < 0.05, "через 60 тиков поле нанесло ровно 80: hp=%s" % hp_after[1])
	_check(absf(hp_after[2] - hp_after[1]) < 0.001 and absf(hp_after[3] - hp_after[1]) < 0.001, "на 61-м тике урона уже нет: %s" % str(hp_after))
	# Вне поля урона нет.
	var sim2: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 17)
	sim2.debug_place(ArenaConstants.ENTITY_PLAYER_HERO, Vector2(0.0, 0.0))
	sim2.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(3.5, 12.0))
	sim2.tick([{"id": ArenaConstants.ENTITY_PLAYER_HERO, "seq": 0, "move": Vector2.ZERO, "cast": 3, "aim": Vector2(0.0, 1.0)}])
	for t: int in range(70):
		sim2.tick([])
	_check(absf(float(_ent(sim2, ArenaConstants.ENTITY_BOT_HERO).hp) - 900.0) < 0.001, "вне поля урона нет")
	# Статистика урона не теряет дробную часть: 80 за поле.
	var dealt: int = 0
	for p: Dictionary in sim.get_result().players:
		if int(p.id) == ArenaConstants.ENTITY_PLAYER_HERO:
			dealt = int(p.dmg_dealt)
	_check(dealt == 80, "dmg_dealt за поле = 80, получено %d" % dealt)
	_end()

func _test_simultaneous_chain(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("simultaneous_chain")
	var sim: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 18)
	# 9.3 м между героями при дальности цепи 9: после того как оба шагнули навстречу (по ~0.17 м), цепь достаёт.
	# Результат не должен зависеть от порядка id: оба попадают и оба оглушены.
	sim.debug_place(ArenaConstants.ENTITY_PLAYER_HERO, Vector2(0.0, 0.0))
	sim.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(0.0, 9.3))
	sim.tick([
		{"id": ArenaConstants.ENTITY_PLAYER_HERO, "seq": 0, "move": Vector2(0.0, 1.0), "cast": 2, "aim": Vector2(0.0, 1.0)},
		{"id": ArenaConstants.ENTITY_BOT_HERO, "seq": 0, "move": Vector2(0.0, -1.0), "cast": 2, "aim": Vector2(0.0, -1.0)},
	])
	var p: Dictionary = _ent(sim, ArenaConstants.ENTITY_PLAYER_HERO)
	var b: Dictionary = _ent(sim, ArenaConstants.ENTITY_BOT_HERO)
	_check(absf(float(p.hp) - 750.0) < 0.01 and absf(float(b.hp) - 750.0) < 0.01, "оба получили по 150: %s / %s" % [p.hp, b.hp])
	_check(float(p.stun) > 0.5 and float(b.stun) > 0.5, "оба оглушены: %s / %s" % [p.stun, b.stun])
	_end()

func _test_cooldowns_run_while_dead(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("cooldowns_run_while_dead")
	var sim: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 19)
	sim.debug_place(ArenaConstants.ENTITY_PLAYER_HERO, Vector2(0.0, -10.0))
	sim.tick([{"id": ArenaConstants.ENTITY_PLAYER_HERO, "seq": 0, "move": Vector2.ZERO, "cast": 3, "aim": Vector2(0.0, 1.0)}])
	_check(sim.get_skill_cd(ArenaConstants.ENTITY_PLAYER_HERO, 2) > 10.0, "кулдаун поля запущен")
	sim.debug_damage(ArenaConstants.ENTITY_PLAYER_HERO, 5000.0)
	for t: int in range(RESPAWN_WAIT_TICKS):
		sim.tick([])
	_check(bool(_ent(sim, ArenaConstants.ENTITY_PLAYER_HERO).alive), "герой возродился")
	_check(sim.get_skill_cd(ArenaConstants.ENTITY_PLAYER_HERO, 2) < 3.5, "время смерти засчитано в перезарядку: %s" % sim.get_skill_cd(ArenaConstants.ENTITY_PLAYER_HERO, 2))
	_end()

func _test_fountain_does_not_revive(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("fountain_does_not_revive")
	var sim: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 20)
	sim.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(0.0, 26.0))
	# Остаток hp меньше одного тика регенерации фонтана (0.33): без защиты фонтан вернул бы героя в плюс.
	sim.debug_damage(ArenaConstants.ENTITY_BOT_HERO, 900.05)
	sim.tick([])
	var bot: Dictionary = _ent(sim, ArenaConstants.ENTITY_BOT_HERO)
	_check(not bool(bot.alive) and int(bot.deaths) == 1, "герой в фонтане с hp<=0 погибает: alive=%s deaths=%s" % [bot.alive, bot.deaths])
	_end()

func _test_match_timeout(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("match_timeout")
	var short_cfg: Dictionary = map_cfg.duplicate()
	short_cfg["max_match_sec"] = 10
	var sim: ArenaSim = _make_sim(short_cfg, hero_cfg, core_cfg, 21)
	sim.debug_damage(ArenaConstants.ENTITY_CORE_TEAM0, 100.0) # у ядра игрока меньше hp: по таймеру выигрывает бот
	for t: int in range(400):
		sim.tick([])
		if sim.is_finished():
			break
	_check(sim.is_finished() and sim.get_tick() == 300, "матч закончился по таймеру на 300-м тике: %d" % sim.get_tick())
	_check(sim.get_winner_team() == ArenaConstants.TEAM_BOT, "по таймеру побеждает команда с большим hp ядра: %d" % sim.get_winner_team())
	var sim_tie: ArenaSim = _make_sim(short_cfg, hero_cfg, core_cfg, 22)
	for t: int in range(400):
		sim_tie.tick([])
		if sim_tie.is_finished():
			break
	_check(sim_tie.get_winner_team() == ArenaConstants.TEAM_NONE, "равные ядра по таймеру — ничья")
	_end()

func _test_server_queue_cast(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("server_queue_cast")
	# Ревью PR #8 (блокер 1): ввод идёт по unreliable_ordered 30 раз в секунду,
	# за один тик сервера может прийти несколько пакетов. Каст из раннего пакета
	# не должен пропадать, если последний пакет того же тика без каста.
	# Тест белый: очередь и тик сервера проверяются без сети, узел не в дереве
	# сцены (ENet из _ready не поднимается, RPC не нужны).
	var srv: ArenaGameServer = ArenaGameServer.new()
	srv._load_configs()
	srv._sim = ArenaSim.new()
	srv._sim.setup(map_cfg, hero_cfg, core_cfg, 24)
	srv._phase = "running"
	srv._humans[1] = {
		"hero_id": ArenaConstants.ENTITY_PLAYER_HERO,
		"queue": [],
		"last_seq": 0,
		"last_enq_seq": 0,
		"last_move": Vector2.ZERO,
		"last_aim": Vector2.ZERO,
	}
	# Пакет 1 — каст шара вверх; пакет 2 (тот же тик) — шаг вправо без каста.
	srv.on_inputs(1, ArenaProtocol.encode_input(1, Vector2.ZERO, 1, Vector2(0.0, 1.0)))
	srv.on_inputs(1, ArenaProtocol.encode_input(2, Vector2(1.0, 0.0), 0, Vector2.ZERO))
	srv.server_tick()
	_check(srv._sim.get_skill_cd(ArenaConstants.ENTITY_PLAYER_HERO, 0) > 0.0, "каст из первого пакета применился (кулаун запущен)")
	# Бот в этом же тике тоже стреляет по ядру, поэтому считаем только снаряды команды игрока.
	var player_bolts: int = 0
	for p: Dictionary in srv._sim.get_state().projectiles:
		if int(p.team) == ArenaConstants.TEAM_PLAYER:
			player_bolts += 1
	_check(player_bolts == 1, "шар игрока из первого пакета в полёте: %d" % player_bolts)
	_check(int(srv._humans[1].last_seq) == 2, "оба пакета очереди обработаны: seq=%s" % str(srv._humans[1].last_seq))
	# Направление держится из последнего пакета (шаг вправо), а не из пакета с кастом.
	var held_move: Vector2 = srv._next_human_input(1).get("move", Vector2.ZERO)
	_check(Vector2(held_move).x > 0.99, "между пакетами держится последнее направление: %s" % str(held_move))
	srv.free()
	_end()

func _test_server_input_validation(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("server_input_validation")
	# Ревью PR #8 (п.1-2): валидация ввода авторитетного сервера.
	var srv: ArenaGameServer = ArenaGameServer.new()
	srv._load_configs()
	srv._sim = ArenaSim.new()
	srv._sim.setup(map_cfg, hero_cfg, core_cfg, 27)
	srv._phase = "running"
	srv._humans[1] = {
		"hero_id": ArenaConstants.ENTITY_PLAYER_HERO,
		"queue": [],
		"last_seq": 0,
		"last_enq_seq": 0,
		"last_move": Vector2.ZERO,
		"last_aim": Vector2.ZERO,
	}
	# Пакеты вне порядка (10, потом 9): второй отбраковывается по last_enq_seq.
	srv.on_inputs(1, ArenaProtocol.encode_input(10, Vector2(1.0, 0.0), 0, Vector2.ZERO))
	srv.on_inputs(1, ArenaProtocol.encode_input(9, Vector2(0.0, 1.0), 0, Vector2.ZERO))
	var queue: Array = srv._humans[1].queue
	_check(queue.size() == 1 and int(queue[0].seq) == 10, "внеочередной пакет отбракован, в очереди только seq=10: %d" % queue.size())
	# aim из двух полных компонент (длина √2) — нормализуется limit_length(1.0).
	srv.on_inputs(1, ArenaProtocol.encode_input(11, Vector2.ZERO, 0, Vector2(1.0, 1.0)))
	_check(int(srv._humans[1].last_enq_seq) == 11, "last_enq_seq двигается при постановке в очередь")
	srv.server_tick()
	var held: Dictionary = srv._next_human_input(1)
	_check(Vector2(held.aim).length() <= 1.0 + 0.001, "aim нормализован: %s" % str(held.aim))
	_check(int(srv._humans[1].last_seq) == 11, "last_seq после тика = 11 и не уходит назад")
	srv.free()
	_end()

func _test_server_rejoin_cancels_kick(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("server_rejoin_cancels_kick")
	# Ревью PR #8 (блокер 2): HELLO отклонён (кик отложен на льготное окно),
	# затем тот же пир шлёт корректный HELLO до истечения окна. После срока
	# старого кика игрок обязан остаться в матче и управлять героем.
	var srv: ArenaGameServer = ArenaGameServer.new()
	srv._load_configs()
	srv._require_ticket = false
	srv._sim = ArenaSim.new()
	srv._sim.setup(map_cfg, hero_cfg, core_cfg, 31)
	srv._phase = "running"
	srv.on_hello(5, ArenaProtocol.encode_hello("arena-0.0.0", ""))
	_check(srv._pending_kicks.size() == 1, "отказ поставил отложенный кик: %d" % srv._pending_kicks.size())
	_check(not srv._humans.has(5), "отклонённый пир не в матче")
	srv.on_hello(5, ArenaProtocol.encode_hello(ArenaConstants.PROTO_VERSION, ""))
	_check(srv._humans.has(5), "корректный HELLO принят")
	_check(srv._pending_kicks.is_empty(), "старый кик снят при входе: %d" % srv._pending_kicks.size())
	# Проходим срок старого кика с запасом: игрок на месте, матч идёт.
	var start: Vector2 = _hero_pos(srv._sim, ArenaConstants.ENTITY_PLAYER_HERO)
	for t: int in range(srv.KICK_GRACE_FRAMES + 8):
		srv.on_inputs(5, ArenaProtocol.encode_input(t + 1, Vector2(1.0, 0.0), 0, Vector2.ZERO))
		srv.server_tick()
	_check(srv._humans.has(5), "после срока старого кика игрок всё ещё в матче")
	_check(srv._phase == "running", "матч не завершён: фаза %s" % srv._phase)
	var moved: Vector2 = _hero_pos(srv._sim, ArenaConstants.ENTITY_PLAYER_HERO)
	_check(moved.x > start.x + 0.1, "герой слушается ввода: x %.2f -> %.2f" % [start.x, moved.x])
	# Кик другого пира при входе первого не отменяется.
	srv.on_hello(6, ArenaProtocol.encode_hello("arena-0.0.0", ""))
	_check(srv._pending_kicks.size() == 1 and int(srv._pending_kicks[0].id) == 6, "кик чужого пира остался")
	srv.free()
	_end()

func _test_snapshot_waits_for_server_respawn(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("snapshot_waits_for_server_respawn")
	var hero_id: int = ArenaConstants.ENTITY_PLAYER_HERO
	var server: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 5)
	var prediction: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 5)
	server.debug_place(hero_id, Vector2.ZERO)
	server.debug_damage(hero_id, 5000.0)
	server.tick([])

	# Имитируем реальный сетевой снимок: respawn_tick по протоколу не передаётся.
	var dead_snapshot: Dictionary = ArenaProtocol.decode_snapshot(ArenaProtocol.encode_snapshot(server.get_state()))
	prediction.restore_from_snapshot(dead_snapshot)
	var dead: Dictionary = _ent(prediction, hero_id)
	_check(not dead.is_empty() and not bool(dead.get("alive", true)), "снимок сообщает о смерти героя")
	var death_pos: Vector2 = dead.get("pos", Vector2.ZERO)
	var move: Dictionary = {
		"id": hero_id, "seq": 1, "move": Vector2(0.0, 1.0),
		"cast": ArenaConstants.SKILL_NONE, "aim": Vector2.ZERO,
	}
	# Возрождение в предсказании запрещено: ждём снимок сервера весь срок.
	for i: int in range(RESPAWN_WAIT_TICKS):
		move["seq"] = i + 1
		prediction.tick([move])
		var predicted: Dictionary = _ent(prediction, hero_id)
		if bool(predicted.get("alive", true)) or Vector2(predicted.get("pos", Vector2.ZERO)) != death_pos:
			_check(false, "герой ожил или сдвинулся без нового снимка (тик %d)" % (i + 1))
			break

	for i: int in range(RESPAWN_WAIT_TICKS):
		server.tick([])
	var alive_snapshot: Dictionary = ArenaProtocol.decode_snapshot(ArenaProtocol.encode_snapshot(server.get_state()))
	prediction.restore_from_snapshot(alive_snapshot)
	var respawned: Dictionary = _ent(prediction, hero_id)
	_check(bool(respawned.get("alive", false)), "герой жив после подтверждения сервера")
	var spawn_pos: Vector2 = respawned.get("pos", Vector2.ZERO)
	_check(Vector2(_ent(server, hero_id).get("pos", Vector2.ZERO)).is_equal_approx(spawn_pos), "позиция возрождения совпадает с сервером")
	prediction.tick([move])
	_check(Vector2(_ent(prediction, hero_id).get("pos", Vector2.ZERO)).distance_to(spawn_pos) > 0.01, "управление возвращается после возрождения")
	_end()

func _test_snapshot_clears_local_finish(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("snapshot_clears_local_finish")
	# Bugbot/Codex PR #9: предсказание «снесло» Ядро раньше сервера, а снимок
	# сервера говорит, что матч идёт. После снимка предсказание обязано
	# снова тикать и двигать героя.
	var hero_id: int = ArenaConstants.ENTITY_PLAYER_HERO
	var server: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 6)
	var prediction: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 6)
	prediction.debug_damage(ArenaConstants.ENTITY_CORE_TEAM1, 100000.0)
	prediction.tick([])
	_check(prediction.is_finished(), "локальное предсказание завершило матч")
	server.tick([])
	var snap: Dictionary = ArenaProtocol.decode_snapshot(ArenaProtocol.encode_snapshot(server.get_state()))
	prediction.restore_from_snapshot(snap)
	_check(not prediction.is_finished(), "снимок сервера снял локальный итог")
	_check(prediction.get_winner_team() == ArenaConstants.TEAM_NONE, "победитель после снимка сброшен: %d" % prediction.get_winner_team())
	var start: Vector2 = _ent(prediction, hero_id).get("pos", Vector2.ZERO)
	for i: int in range(5):
		prediction.tick([{"id": hero_id, "seq": i + 1, "move": Vector2(1.0, 0.0), "cast": ArenaConstants.SKILL_NONE, "aim": Vector2.ZERO}])
	var moved: Vector2 = _ent(prediction, hero_id).get("pos", Vector2.ZERO)
	_check(moved.x > start.x + 0.1, "герой снова двигается после снимка: x %.2f -> %.2f" % [start.x, moved.x])
	_end()

func _test_late_snapshot_after_result_ignored(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("late_snapshot_after_result_ignored")
	# Bugbot PR #21: снимок, пришедший после надёжного RESULT, клиент игнорирует.
	var server: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 7)
	server.tick([])
	var snap_bytes: PackedByteArray = ArenaProtocol.encode_snapshot(server.get_state())
	var client: ArenaGameClient = ArenaGameClient.new()
	client.on_snapshot(snap_bytes)
	_check(client.snapshots == 1, "снимок до итога принят")
	client.on_result(ArenaProtocol.encode_result({"winner_team": ArenaConstants.TEAM_PLAYER, "duration_sec": 60, "ticks": 1800, "players": []}))
	client.on_snapshot(snap_bytes)
	_check(client.snapshots == 1, "снимок после RESULT проигнорирован: %d" % client.snapshots)
	_check(int(client.result_payload().get("winner_team", -9)) == ArenaConstants.TEAM_PLAYER, "итог матча сохранён")

func _creep_cfg(overrides: Dictionary = {}) -> Dictionary:
	var base: Dictionary = {
		"enabled": true, "first_wave_sec": 1.0, "wave_interval_sec": 900.0,
		"per_wave": 3, "hp_max": 300.0, "move_speed": 0.0, "attack_range": 0.9,
		"attack_damage": 22.0, "attack_cooldown": 1.1, "aggro_range": 0.0,
		"body_radius": 0.45, "wave_gap_x": 0.9, "spawn_offset": 1.8,
	}
	for key: String in overrides.keys():
		base[key] = overrides[key]
	return base


func _count_creeps(sim: ArenaSim) -> int:
	var n: int = 0
	for e: Dictionary in sim.get_state().entities:
		if int(e.kind) == ArenaConstants.KIND_CREEP:
			n += 1
	return n


func _test_creep_waves_spawn(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("creep_waves_spawn")
	var cfg: Dictionary = map_cfg.duplicate()
	cfg["creeps"] = _creep_cfg({
		"first_wave_sec": 1.0, "wave_interval_sec": 2.0,
		"per_wave": 2, "move_speed": 0.0, "aggro_range": 0.0,
	})
	var sim: ArenaSim = _make_sim(cfg, hero_cfg, core_cfg, 30)
	sim.tick([])
	_check(_count_creeps(sim) == 0, "до первой волны крипов нет")
	for t: int in range(29):
		sim.tick([])
	_check(_count_creeps(sim) == 4, "первая волна: 2 крипа на сторону, получено %d" % _count_creeps(sim))
	var expected_y: float = -(27.0 - 1.8)
	var pos_ok: bool = true
	for e: Dictionary in sim.get_state().entities:
		if int(e.kind) != ArenaConstants.KIND_CREEP:
			continue
		if int(e.team) == ArenaConstants.TEAM_PLAYER:
			pos_ok = pos_ok and absf(Vector2(e.pos).y - expected_y) < 0.01
	_check(pos_ok, "крипы команды игрока вышли у своего Ядра (y = %.2f)" % expected_y)
	var ids_ok: bool = true
	for e: Dictionary in sim.get_state().entities:
		if int(e.kind) == ArenaConstants.KIND_CREEP:
			ids_ok = ids_ok and int(e.id) >= ArenaConstants.CREEP_ID_FIRST and int(e.id) <= ArenaConstants.CREEP_ID_LAST
	_check(ids_ok, "id крипов в диапазоне %d..%d" % [ArenaConstants.CREEP_ID_FIRST, ArenaConstants.CREEP_ID_LAST])
	# Интервал волны 2.0 c = 60 тиков после первой: вторая выходит на тике 90.
	for t: int in range(60):
		sim.tick([])
	_check(_count_creeps(sim) == 8, "вторая волна по расписанию: 8 крипов, получено %d" % _count_creeps(sim))
	_end()


func _test_creep_combat(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("creep_combat")
	var sim: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 31)
	var a: int = sim.debug_spawn_creep(ArenaConstants.TEAM_PLAYER, Vector2(0.0, 0.0))
	var b: int = sim.debug_spawn_creep(ArenaConstants.TEAM_BOT, Vector2(0.0, 1.2))
	_check(a >= ArenaConstants.CREEP_ID_FIRST and b >= ArenaConstants.CREEP_ID_FIRST and a != b, "крипы получили разные id из пула")
# Симметричная дуэль крипов заканчивается одновременной смертью (урон
# синхронный), поэтому крипу б заранее ослабляем: погибнет только он.
	sim.debug_damage(b, 150.0)
	for t: int in range(120):
		sim.tick([])
	var ent_a: Dictionary = _ent(sim, a)
	var ent_b: Dictionary = _ent(sim, b)
	_check(not ent_a.is_empty() and not ent_b.is_empty(), "оба крипа живы через 8 с боя")
	if not ent_a.is_empty() and not ent_b.is_empty():
		_check(float(ent_a.hp) < 300.0 and float(ent_b.hp) < 300.0, "крипы нанесли урон друг другу: %s / %s" % [ent_a.hp, ent_b.hp])
		_check(Vector2(ent_a.pos).distance_to(Vector2(ent_b.pos)) <= 0.9 + 0.45 + 0.01, "крипы сошлись на дальность удара до края тела: %.2f" % Vector2(ent_a.pos).distance_to(Vector2(ent_b.pos)))
	for t: int in range(700):
		sim.tick([])
		if _count_creeps(sim) == 1:
			break
	_check(_count_creeps(sim) == 1 and _ent(sim, b).is_empty(), "ослабленный крип б погиб и удалён, выжил только один")
	var p_kills: int = int(_ent(sim, ArenaConstants.ENTITY_PLAYER_HERO).kills)
	var b_kills: int = int(_ent(sim, ArenaConstants.ENTITY_BOT_HERO).kills)
	_check(p_kills == 0 and b_kills == 0, "смерти крипов не попадают в K/D героев")
	_end()


func _test_core_targets_creep_first(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("core_targets_creep_first")
	var sim: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 32)
	sim.debug_place(ArenaConstants.ENTITY_PLAYER_HERO, Vector2(2.5, 24.0))
	sim.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(0.0, -20.0))
	var creep_id: int = sim.debug_spawn_creep(ArenaConstants.TEAM_PLAYER, Vector2(0.5, 25.0))
	_check(creep_id > 0, "крип создан у вражеского Ядра")
	sim.tick([])
	# Ядро бота в радиусе выстрела имеет и героя (3.6 м), и крипа (2.1 м):
	# по решению №13 выстрел уходит в крипа, даже если герой ближе по порядку обхода.
	_check(absf(float(_ent(sim, ArenaConstants.ENTITY_PLAYER_HERO).hp) - 900.0) < 0.001, "герой не получил выстрел Ядра при живом крипе в радиусе")
	_check(absf(float(_ent(sim, creep_id).hp) - 240.0) < 0.001, "выстрел Ядра (60) ушёл в крипа: %s" % str(_ent(sim, creep_id).hp))
	_end()


func _test_determinism_with_creeps(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("determinism_with_creeps")
	var cfg: Dictionary = map_cfg.duplicate()
	cfg["creeps"] = _creep_cfg({
		"first_wave_sec": 1.0, "wave_interval_sec": 10.0, "per_wave": 3,
		"move_speed": 3.5, "aggro_range": 7.0,
	})
	var sim_a: ArenaSim = _make_sim(cfg, hero_cfg, core_cfg, 1234)
	var sim_b: ArenaSim = _make_sim(cfg, hero_cfg, core_cfg, 1234)
	for t: int in range(1500):
		sim_a.tick([_aggressive_player_input(sim_a, t)])
		sim_b.tick([_aggressive_player_input(sim_b, t)])
	var digest_a: int = _state_digest(sim_a)
	var digest_b: int = _state_digest(sim_b)
	_check(digest_a == digest_b, "крипы детерминированы: один сид + один ввод = одно состояние (%d != %d)" % [digest_a, digest_b])
	_check(_count_creeps(sim_a) > 0, "крипы реально участвовали в прогоне")
	_end()


func _test_full_match_with_creeps(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("full_match_with_creeps")
	# Решение Богдана №9: крипы принимают выстрелы Ядра на себя, герой с волнами
	# сносит Ядро без предослабления (в отличие от теста full_match без крипов).
	var cfg: Dictionary = map_cfg.duplicate()
	cfg["creeps"] = _creep_cfg({
		"first_wave_sec": 15.0, "wave_interval_sec": 30.0, "per_wave": 3,
		"move_speed": 3.5, "aggro_range": 7.0,
	})
	var sim: ArenaSim = _make_sim(cfg, hero_cfg, core_cfg, 42)
	var finished: bool = false
	var ticks_run: int = 0
	# Карта «Рубеж V2» шире и волны обходят логово Стража, поэтому потолок —
	# весь лимит матча (max_match_sec), а не MATCH_MAX_TICKS узкой карты.
	var limit: int = int(round(float(cfg.get("max_match_sec", 900.0)) / ArenaConstants.TICK_DT))
	for t: int in range(limit):
		sim.tick([_aggressive_player_input(sim, t)])
		ticks_run = t + 1
		if sim.is_finished():
			finished = true
			break
	_check(finished, "матч с крипами завершился за %d тиков" % ticks_run)
	_check(sim.get_winner_team() == ArenaConstants.TEAM_PLAYER, "победа игрока с волнами крипов, получено: %d" % sim.get_winner_team())
	_check(not bool(_ent(sim, ArenaConstants.ENTITY_CORE_TEAM1).alive), "Ядро бота разрушено крипами и героем")
	_end()


func _test_creep_uses_own_attack(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("creep_uses_own_attack")
	# Ревью PR #16 (блокер 1): крип бьёт только ближним боем из creep.json,
	# а не параметрами Ядра (60 урона с 9 м).
	var cfg: Dictionary = map_cfg.duplicate()
	cfg["creeps"] = _creep_cfg({"aggro_range": 7.0, "move_speed": 0.0})
	var sim: ArenaSim = _make_sim(cfg, hero_cfg, core_cfg, 40)
	var creep_id: int = sim.debug_spawn_creep(ArenaConstants.TEAM_PLAYER, Vector2(8.0, -6.0))
	sim.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(8.0, -1.0))
	sim.tick([])
	_check(absf(float(_ent(sim, ArenaConstants.ENTITY_BOT_HERO).hp) - 900.0) < 0.001, "крип не стреляет на 5 м: hp героя %s" % str(_ent(sim, ArenaConstants.ENTITY_BOT_HERO).hp))
	sim.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(8.0, -5.0))
	sim.tick([])
	_check(absf(float(_ent(sim, ArenaConstants.ENTITY_BOT_HERO).hp) - (900.0 - 22.0)) < 0.001, "вплотную крип бьёт на 22 из creep.json: hp героя %s" % str(_ent(sim, ArenaConstants.ENTITY_BOT_HERO).hp))
	_check(creep_id > 0, "крип создан")
	_end()


func _test_chain_ignores_creeps(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("chain_ignores_creeps")
	# Ревью PR #16 (блокер 2): KIND_CREEP не пересекается с битом KIND_HERO,
	# поэтому «Цепь» (цель — только герой) не выбирает крипа, даже если он ближе.
	_check((ArenaConstants.KIND_CREEP & ArenaConstants.KIND_HERO) == 0 and (ArenaConstants.KIND_CREEP & ArenaConstants.KIND_CORE) == 0, "бит крипа не пересекается с героем и Ядром")
	var cfg: Dictionary = map_cfg.duplicate()
	cfg["creeps"] = _creep_cfg({"move_speed": 0.0})
	var sim: ArenaSim = _make_sim(cfg, hero_cfg, core_cfg, 41)
	sim.debug_place(ArenaConstants.ENTITY_PLAYER_HERO, Vector2(0.0, 0.0))
	sim.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(0.0, 8.0))
	var creep_id: int = sim.debug_spawn_creep(ArenaConstants.TEAM_BOT, Vector2(0.0, 3.0))
	var hero_target: Dictionary = sim._nearest_enemy_hero(sim._entities[ArenaConstants.ENTITY_PLAYER_HERO])
	_check(int(hero_target.get("id", 0)) == ArenaConstants.ENTITY_BOT_HERO, "ближайший вражеский герой — бот, а не крип: %s" % str(hero_target.get("id", 0)))
	sim.tick([{"id": ArenaConstants.ENTITY_PLAYER_HERO, "seq": 1, "move": Vector2.ZERO, "cast": 2, "aim": Vector2(0.0, 1.0)}])
	_check(float(_ent(sim, ArenaConstants.ENTITY_BOT_HERO).stun) > 0.0, "«Цепь» оглушила героя-бота")
	_check(float(_ent(sim, creep_id).stun) <= 0.0, "крип не получил оглушение «Цепи»")
	_end()


func _test_creep_wave_symmetric_on_pool_limit(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("creep_wave_symmetric_on_pool_limit")
	# Ревью PR #16: волна выходит только целиком для обеих сторон.
	var cfg: Dictionary = map_cfg.duplicate()
	cfg["creeps"] = _creep_cfg({"first_wave_sec": 1.0, "per_wave": 3, "move_speed": 0.0})
	var sim: ArenaSim = _make_sim(cfg, hero_cfg, core_cfg, 42)
	var pool: int = ArenaConstants.CREEP_ID_LAST - ArenaConstants.CREEP_ID_FIRST + 1
	var prefill: int = pool - 4
	for i: int in range(prefill):
		sim.debug_spawn_creep(ArenaConstants.TEAM_PLAYER, Vector2(float(i % 7) - 3.0, float(i / 7) * 0.5 - 3.0))
	for t: int in range(30):
		sim.tick([])
	var bot_creeps: int = 0
	for e: Dictionary in sim.get_state().entities:
		if int(e.kind) == ArenaConstants.KIND_CREEP and int(e.team) == ArenaConstants.TEAM_BOT:
			bot_creeps += 1
	_check(_count_creeps(sim) == prefill and bot_creeps == 0, "при 4 свободных id волна 2×3 пропущена целиком: крипов %d, у бота %d" % [_count_creeps(sim), bot_creeps])
	_end()


func _test_creep_stops_at_core_edge(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("creep_stops_at_core_edge")
	# Ревью PR #16: дальность до края тела цели, крип встаёт у кромки Ядра.
	var cfg: Dictionary = map_cfg.duplicate()
	cfg["creeps"] = _creep_cfg({"move_speed": 3.5, "aggro_range": 0.0})
	var sim: ArenaSim = _make_sim(cfg, hero_cfg, core_cfg, 43)
	var creep_id: int = sim.debug_spawn_creep(ArenaConstants.TEAM_PLAYER, Vector2(0.0, 22.0))
	var core_pos: Vector2 = _ent(sim, ArenaConstants.ENTITY_CORE_TEAM1).get("pos", Vector2.ZERO)
	for t: int in range(60):
		sim.tick([])
	var creep: Dictionary = _ent(sim, creep_id)
	_check(not creep.is_empty(), "крип жив через 2 с")
	if not creep.is_empty():
		var dist: float = Vector2(creep.pos).distance_to(core_pos)
		_check(dist >= 1.2 + 0.9 - 0.15 and dist <= 1.2 + 0.9 + 0.01, "крип стоит у кромки Ядра, а не в центре: %.2f м" % dist)
	_check(float(_ent(sim, ArenaConstants.ENTITY_CORE_TEAM1).hp) < float(core_cfg.get("hp_max", 2000.0)), "крип бьёт Ядро с кромки")
	_end()


func _test_client_loads_creep_cfg() -> void:
	_begin("client_loads_creep_cfg")
	# Ревью PR #16: клиентское предсказание берёт тот же creep.json, что и сервер.
	var client: ArenaGameClient = ArenaGameClient.new()
	client._load_balance()
	var file_cfg: Dictionary = _load_json("res://data/balance/creep.json")
	var creeps: Dictionary = client._cfg_map.get("creeps", {})
	_check(not file_cfg.is_empty() and creeps == file_cfg, "в _cfg_map[\"creeps\"] клиента лежит data/balance/creep.json")
	_end()


func _test_projectile_hits_nearest_body() -> void:
	_begin("projectile_hits_nearest_body")
	# Bugbot PR #16: при касании двух тел шар бьёт того, чей центр ближе,
	# а не меньший id (герой id 2 не перехватывает шар у крипа id 10+).
	var map_cfg: Dictionary = _load_json("res://data/balance/map.json")
	var cfg: Dictionary = map_cfg.duplicate()
	cfg["creeps"] = _creep_cfg()
	var sim: ArenaSim = _make_sim(cfg, _load_json("res://data/balance/hero_iskra.json"), _load_json("res://data/balance/core.json"), 44)
	sim.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(0.0, 4.8))
	var creep_id: int = sim.debug_spawn_creep(ArenaConstants.TEAM_BOT, Vector2(0.0, 3.7))
	var hit: int = sim._projectile_hit_id({"team": ArenaConstants.TEAM_PLAYER, "pos": Vector2(0.0, 4.0), "radius": 0.3})
	_check(hit == creep_id, "шар попал в крипа (центр ближе), а не в героя: %d" % hit)
	var hit_far: int = sim._projectile_hit_id({"team": ArenaConstants.TEAM_PLAYER, "pos": Vector2(0.0, 5.0), "radius": 0.3})
	_check(hit_far == ArenaConstants.ENTITY_BOT_HERO, "без касания крипа шар бьёт героя: %d" % hit_far)
	# Глубокое касание (Bugbot PR #23): центр шара внутри Ядра (r 1.2), но ближе к центру крипа.
	var core_pos: Vector2 = _ent(sim, ArenaConstants.ENTITY_CORE_TEAM1).get("pos", Vector2.ZERO)
	var deep_creep: int = sim.debug_spawn_creep(ArenaConstants.TEAM_BOT, core_pos + Vector2(0.0, -0.9))
	var deep_hit: int = sim._projectile_hit_id({"team": ArenaConstants.TEAM_PLAYER, "pos": core_pos + Vector2(0.0, -0.8), "radius": 0.3})
	_check(deep_hit == deep_creep, "шар внутри Ядра, но у центра крипа, бьёт крипа: %d (крип %d)" % [deep_hit, deep_creep])
	_end()


func _vec_from_text(txt: String) -> Vector2:
	var parts: PackedStringArray = txt.replace(" ", "").split(",")
	return Vector2(float(parts[0]), float(parts[1]))

func _cfg_vec(src: Variant) -> Vector2:
	var p: Array = (src as Dictionary).get("pos", [0.0, 0.0])
	return Vector2(float(p[0]), float(p[1]))

func _test_map_matches_sandbox_map_world(map_cfg: Dictionary) -> void:
	_begin("map_matches_sandbox_map_world")
	# «Рубеж V2» в сетевом матче: раскладка сервера (data/balance/map.json)
	# совпадает с клиентской картой MapWorld (песочница, MAP.md) — границы,
	# Ядра, башни, Страж, камни и радиусы коллизий.
	var path: String = "res://prototypes/ratibor_sandbox/scripts/view/map_world.gd"
	var src: String = FileAccess.get_file_as_string(path)
	_check(not src.is_empty(), "исходник MapWorld прочитан: %s" % path)
	if src.is_empty():
		_end()
		return
	var re_const: RegEx = RegEx.create_from_string("const (HALF_W|HALF_L): float = ([0-9.]+)")
	var consts: Dictionary = {}
	for m: RegExMatch in re_const.search_all(src):
		consts[m.get_string(1)] = float(m.get_string(2))
	_check(absf(float(consts.get("HALF_W", -1.0)) - float(map_cfg.get("half_width", 0.0))) < 0.001, "half_width = HALF_W (%s)" % str(consts.get("HALF_W")))
	_check(absf(float(consts.get("HALF_L", -1.0)) - float(map_cfg.get("half_length", 0.0))) < 0.001, "half_length = HALF_L (%s)" % str(consts.get("HALF_L")))
	var re_core: RegEx = RegEx.create_from_string("\\{\"pos\": Vector2\\(([-0-9., ]+)\\), \"team\": ([01])\\}")
	var cores_ok: int = 0
	for m: RegExMatch in re_core.search_all(src):
		var p: Vector2 = _vec_from_text(m.get_string(1))
		var expected_y: float = float(map_cfg.get("core_z", 0.0)) * (-1.0 if m.get_string(2) == "0" else 1.0)
		if p.is_equal_approx(Vector2(0.0, expected_y)):
			cores_ok += 1
	_check(cores_ok == 2, "Ядра MapWorld на (0, ∓core_z): совпало %d из 2" % cores_ok)
	var re_tower: RegEx = RegEx.create_from_string("\\{\"pos\": Vector2\\(([-0-9., ]+)\\), \"team\": ([01]), \"inner\": (true|false)\\}")
	var client_towers: Array = []
	for m: RegExMatch in re_tower.search_all(src):
		client_towers.append({"pos": _vec_from_text(m.get_string(1)), "team": int(m.get_string(2)), "inner": m.get_string(3) == "true"})
	var server_towers: Array = map_cfg.get("towers", [])
	_check(client_towers.size() == 8 and server_towers.size() == 8, "по 8 башен: клиент %d, сервер %d" % [client_towers.size(), server_towers.size()])
	var towers_ok: bool = client_towers.size() == server_towers.size()
	for i: int in range(mini(client_towers.size(), server_towers.size())):
		var st: Dictionary = server_towers[i]
		var ct: Dictionary = client_towers[i]
		towers_ok = towers_ok and _cfg_vec(st).is_equal_approx(ct.pos) and int(st.get("team", -1)) == int(ct.team) and bool(st.get("inner", false)) == bool(ct.inner)
	_check(towers_ok, "позиции, стороны и пары башен совпадают")
	var re_v: RegEx = RegEx.create_from_string("const (STRAZH_POS|STONE_HEAL|STONE_SPEED): Vector2 = Vector2\\(([-0-9., ]+)\\)")
	var points: Dictionary = {}
	for m: RegExMatch in re_v.search_all(src):
		points[m.get_string(1)] = _vec_from_text(m.get_string(2))
	_check(points.get("STRAZH_POS", Vector2(99, 99)).is_equal_approx(_cfg_vec(map_cfg.get("strazh", {}))), "логово Стража совпадает")
	var stones: Array = map_cfg.get("stones", [])
	var heal: Vector2 = Vector2(99, 99)
	var speed: Vector2 = Vector2(99, 99)
	for st: Dictionary in stones:
		if str(st.get("kind", "")) == "heal":
			heal = _cfg_vec(st)
		elif str(st.get("kind", "")) == "speed":
			speed = _cfg_vec(st)
	_check(points.get("STONE_HEAL", Vector2(-99, -99)).is_equal_approx(heal), "Живой камень совпадает")
	_check(points.get("STONE_SPEED", Vector2(-99, -99)).is_equal_approx(speed), "Стремительный камень совпадает")
	# Радиусы коллизий MapWorld (_collider) = радиусы препятствий сервера.
	var re_col: RegEx = RegEx.create_from_string("_collider\\((c\\[\"pos\"\\]|t\\[\"pos\"\\]|STRAZH_POS|STONE_HEAL|STONE_SPEED), ([0-9.]+)\\)")
	var radii: Dictionary = {}
	for m: RegExMatch in re_col.search_all(src):
		radii[m.get_string(1)] = float(m.get_string(2))
	_check(absf(float(radii.get("c[\"pos\"]", -1.0)) - float(map_cfg.get("core_radius", 0.0))) < 0.001, "радиус Ядра совпадает")
	_check(absf(float(radii.get("t[\"pos\"]", -1.0)) - float((server_towers[0] as Dictionary).get("radius", 0.0))) < 0.001, "радиус башни совпадает")
	_check(absf(float(radii.get("STRAZH_POS", -1.0)) - float((map_cfg.get("strazh", {}) as Dictionary).get("radius", 0.0))) < 0.001, "радиус Стража совпадает")
	_check(absf(float(radii.get("STONE_HEAL", -1.0)) - float((stones[0] as Dictionary).get("radius", 0.0))) < 0.001 and absf(float(radii.get("STONE_SPEED", -1.0)) - float((stones[1] as Dictionary).get("radius", 0.0))) < 0.001, "радиусы камней совпадают")
	_end()


func _test_obstacles_block_and_slide(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("obstacles_block_and_slide")
	# Коллизии сетевого матча — только из общей симуляции: герой не проходит
	# сквозь башню и Стража, а скользит по кромке и обходит их.
	var sim: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 50)
	_check(sim.get_obstacles().size() == 8 + 1 + 2 + 2, "препятствий 13 (8 башен, Страж, 2 камня, 2 Ядра): %d" % sim.get_obstacles().size())
	var hero_id: int = ArenaConstants.ENTITY_PLAYER_HERO
	sim.debug_place(hero_id, Vector2(5.0, -16.0))
	sim.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(-15.0, 30.0))
	var min_dist: float = 99.0
	for t: int in range(90):
		sim.tick([{"id": hero_id, "seq": t + 1, "move": Vector2(0.0, 1.0), "cast": 0, "aim": Vector2.ZERO}])
		min_dist = minf(min_dist, _hero_pos(sim, hero_id).distance_to(Vector2(5.0, -12.5)))
	_check(min_dist >= 1.5 + 0.6 - 0.01, "герой не заходит в башню: минимум %.2f м" % min_dist)
	_check(_hero_pos(sim, hero_id).y > -12.5, "герой обошёл башню по кромке: y = %.2f" % _hero_pos(sim, hero_id).y)
	# Лобовой упор в Стража: обход детерминирован, герой проходит логово.
	sim.debug_place(hero_id, Vector2(0.0, -6.0))
	var min_s: float = 99.0
	for t: int in range(150):
		sim.tick([{"id": hero_id, "seq": 100 + t, "move": Vector2(0.0, 1.0), "cast": 0, "aim": Vector2.ZERO}])
		min_s = minf(min_s, _hero_pos(sim, hero_id).length())
	_check(min_s >= 2.5 + 0.6 - 0.01, "герой не заходит в Стража: минимум %.2f м" % min_s)
	_check(_hero_pos(sim, hero_id).y > 3.0, "герой обошёл логово Стража: y = %.2f" % _hero_pos(sim, hero_id).y)
	_end()


func _test_map_bounds_v2(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("map_bounds_v2")
	var sim: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 51)
	var hero_id: int = ArenaConstants.ENTITY_PLAYER_HERO
	sim.debug_place(hero_id, Vector2(8.0, -6.0))
	for t: int in range(150):
		sim.tick([{"id": hero_id, "seq": t + 1, "move": Vector2(1.0, 0.0), "cast": 0, "aim": Vector2.ZERO}])
	var hx: float = float(map_cfg.get("half_width", 0.0)) - float(map_cfg.get("move_margin", 0.0))
	_check(absf(_hero_pos(sim, hero_id).x - hx) < 0.01, "герой упирается в реку на x = %.1f: %.2f" % [hx, _hero_pos(sim, hero_id).x])
	_end()


func _test_obstacle_move_budget(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("obstacle_move_budget")
	# Codex PR #24: скольжение по кромке не даёт тела быстрее шага (скорость героя).
	var sim: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 52)
	var step: Vector2 = Vector2(0.866, 0.5).normalized() * 5.2 * ArenaConstants.TICK_DT
	var body: float = 0.6
	var worst: float = 0.0
	for start: Vector2 in [Vector2(0.0, -3.1), Vector2(-3.1, 0.0), Vector2(0.0, -3.2), Vector2(5.0, -14.6), Vector2(0.0, -4.0)]:
		var pos: Vector2 = start
		for _i: int in range(60):
			var nxt: Vector2 = sim._move_body(pos, step, body)
			worst = maxf(worst, nxt.distance_to(pos) / step.length())
			pos = nxt
	_check(worst <= 1.002, "шаг у препятствия не больше бюджета: %.4f от шага" % worst)
	# Все круги препятствий не пересекаются ни друг с другом, ни с телом героя между ними.
	var obs: Array[Vector3] = sim.get_obstacles()
	var gap_ok: bool = true
	for i: int in range(obs.size()):
		for j: int in range(i + 1, obs.size()):
			var dd: float = Vector2(obs[i].x, obs[i].y).distance_to(Vector2(obs[j].x, obs[j].y))
			if dd < obs[i].z + obs[j].z + 2.0 * body:
				gap_ok = false
				print("  зазор мал: %d-%d %.2f" % [i, j, dd])
	_check(gap_ok, "между препятствиями проходит герой (зазор >= диаметра тела)")
	_end()


func _test_creep_spawn_outside_obstacles(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("creep_spawn_outside_obstacles")
	# Bugbot PR #24: крип первой волны не должен появляться внутри Ядра.
	var cfg: Dictionary = map_cfg.duplicate()
	cfg["creeps"] = _load_json("res://data/balance/creep.json")
	var sim: ArenaSim = _make_sim(cfg, hero_cfg, core_cfg, 53)
	var first: float = float(cfg["creeps"].get("first_wave_sec", 15.0))
	for _t: int in range(int(first * 30.0) + 3):
		sim.tick([])
	var creeps: int = 0
	var inside: int = 0
	for id: int in sim._entity_ids:
		var e: Dictionary = sim._entities[id]
		if int(e.get("kind", 0)) != ArenaConstants.KIND_CREEP:
			continue
		creeps += 1
		for o: Vector3 in sim.get_obstacles():
			if Vector2(e.pos).distance_to(Vector2(o.x, o.y)) < o.z + float(cfg["creeps"].get("body_radius", 0.45)) - 0.001:
				inside += 1
	_check(creeps > 0, "волна появилась: %d" % creeps)
	_check(inside == 0, "ни один крип не стоит внутри препятствия: %d" % inside)
	_end()


func _test_auto_attack_range_to_edge(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("auto_attack_range_to_edge")
	# Автоатака героя и Ядра меряется до кромки тела цели, как у крипов (ревью PR #22).
	var hero_reach: float = float(hero_cfg.get("attack_range", 0.0))
	var core_reach: float = float(core_cfg.get("attack_range", 0.0))
	var core_r: float = float(map_cfg.get("core_radius", 1.2))
	var core_pos: Vector2 = Vector2(0.0, float(map_cfg.get("core_z", 27.0)))
	var core_hp: float = float(core_cfg.get("hp_max", 2000.0))
	var hero_dmg: float = float(hero_cfg.get("attack_damage", 0.0))
	# 1) Герой у самой границы досягаемости до кромки Ядра — бьёт.
	var sim: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 51)
	sim.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(0.0, -20.0))
	sim.debug_place(ArenaConstants.ENTITY_PLAYER_HERO, core_pos - Vector2(0.0, hero_reach + core_r - 0.05))
	sim.tick([])
	_check(absf(float(_ent(sim, ArenaConstants.ENTITY_CORE_TEAM1).hp) - (core_hp - hero_dmg)) < 0.01, "герой достаёт кромку Ядра: hp Ядра %s" % _ent(sim, ArenaConstants.ENTITY_CORE_TEAM1).hp)
	# 2) Чуть дальше границы — не бьёт.
	var sim2: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 52)
	sim2.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(0.0, -20.0))
	sim2.debug_place(ArenaConstants.ENTITY_PLAYER_HERO, core_pos - Vector2(0.0, hero_reach + core_r + 0.1))
	sim2.tick([])
	_check(absf(float(_ent(sim2, ArenaConstants.ENTITY_CORE_TEAM1).hp) - core_hp) < 0.01, "за границей досягаемости Ядро цело")
	# 3) Ядро бьёт героя до его кромки (радиус героя 0.6).
	var sim3: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 53)
	sim3.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(0.0, -20.0))
	sim3.debug_place(ArenaConstants.ENTITY_PLAYER_HERO, core_pos - Vector2(0.0, core_reach + 0.6 - 0.05))
	sim3.tick([])
	_check(float(_ent(sim3, ArenaConstants.ENTITY_PLAYER_HERO).hp) < float(hero_cfg.get("hp_max", 900.0)), "Ядро достаёт кромку героя")
	var sim4: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 54)
	sim4.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(0.0, -20.0))
	sim4.debug_place(ArenaConstants.ENTITY_PLAYER_HERO, core_pos - Vector2(0.0, core_reach + 0.6 + 0.1))
	sim4.tick([])
	_check(absf(float(_ent(sim4, ArenaConstants.ENTITY_PLAYER_HERO).hp) - float(hero_cfg.get("hp_max", 900.0))) < 0.01, "за границей Ядро не стреляет")
	# 4) Герой против героя: дальность до кромки (radius 0.6) = старые 7.0 до центра.
	var sim5: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 55)
	sim5.debug_place(ArenaConstants.ENTITY_PLAYER_HERO, Vector2(0.0, 0.0) + Vector2(-8.0, -5.0))
	sim5.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(-8.0, -5.0 + hero_reach + 0.6 - 0.05))
	sim5.tick([])
	_check(float(_ent(sim5, ArenaConstants.ENTITY_BOT_HERO).hp) < float(hero_cfg.get("hp_max", 900.0)), "герой достаёт кромку героя")
	var sim6: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 56)
	sim6.debug_place(ArenaConstants.ENTITY_PLAYER_HERO, Vector2(-8.0, -5.0))
	sim6.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(-8.0, -5.0 + hero_reach + 0.6 + 0.1))
	sim6.tick([])
	_check(absf(float(_ent(sim6, ArenaConstants.ENTITY_BOT_HERO).hp) - float(hero_cfg.get("hp_max", 900.0))) < 0.01, "за границей герой не достаёт героя")
	_end()



func _test_server_queue_cast_skips_cooldown(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("server_queue_cast_skips_cooldown")
	# game_server._next_human_input: в очереди тика ранний каст умения на
	# перезарядке не должен глушить поздний допустимый каст другого умения.
	var srv: ArenaGameServer = ArenaGameServer.new()
	srv._load_configs()
	srv._sim = ArenaSim.new()
	srv._sim.setup(map_cfg, hero_cfg, core_cfg, 25)
	srv._phase = "running"
	srv._humans[1] = {
		"hero_id": ArenaConstants.ENTITY_PLAYER_HERO,
		"queue": [], "last_seq": 0, "last_enq_seq": 0,
		"last_move": Vector2.ZERO, "last_aim": Vector2.ZERO,
	}
	# Тик 1: шар (умение 1) — перезарядка 4 с.
	srv.on_inputs(1, ArenaProtocol.encode_input(1, Vector2.ZERO, 1, Vector2(0.0, 1.0)))
	srv.server_tick()
	_check(srv._sim.get_skill_cd(ArenaConstants.ENTITY_PLAYER_HERO, 0) > 0.0, "шар на перезарядке")
	# Тик 2: сначала повтор шара (на перезарядке), затем поле (умение 3) — готово.
	srv.on_inputs(1, ArenaProtocol.encode_input(2, Vector2.ZERO, 1, Vector2(0.0, 1.0)))
	srv.on_inputs(1, ArenaProtocol.encode_input(3, Vector2.ZERO, 3, Vector2(0.0, 1.0)))
	srv.on_inputs(1, ArenaProtocol.encode_input(4, Vector2.ZERO, 0, Vector2.ZERO))
	srv.server_tick()
	_check(srv._sim.get_skill_cd(ArenaConstants.ENTITY_PLAYER_HERO, 2) > 0.0, "поздний допустимый каст (поле) применился")
	_check(int(srv._humans[1].last_seq) == 4, "очередь тика разобрана целиком: seq=%s" % str(srv._humans[1].last_seq))
	# Если в очереди только касты на перезарядке, берётся первый (ничего не меняется).
	srv.on_inputs(1, ArenaProtocol.encode_input(5, Vector2.ZERO, 1, Vector2(0.0, 1.0)))
	var inp: Dictionary = srv._next_human_input(1)
	_check(int(inp.get("cast", 0)) == 1, "все касты на перезарядке — остаётся первый: %s" % str(inp.get("cast")))
	# Умение, которое дозарядится в ближайшем тике (cd 0.03 < TICK_DT), считается готовым.
	var hero: Dictionary = srv._sim._entities[ArenaConstants.ENTITY_PLAYER_HERO]
	var cds: PackedFloat32Array = hero.skill_cd
	cds[0] = 0.03
	cds[1] = 5.0
	hero.skill_cd = cds
	srv._humans[1].queue = []
	srv.on_inputs(1, ArenaProtocol.encode_input(6, Vector2.ZERO, 2, Vector2(0.0, 1.0)))
	srv.on_inputs(1, ArenaProtocol.encode_input(7, Vector2.ZERO, 1, Vector2(0.0, 1.0)))
	inp = srv._next_human_input(1)
	_check(int(inp.get("cast", 0)) == 1, "дозаряжающийся в этом тике шар выбран: %s" % str(inp.get("cast")))
	srv.free()
	_end()



func _test_client_no_lerp_on_reused_id() -> void:
	_begin("client_no_lerp_on_reused_id")
	# Bugbot PR #16: погибший крип отдаёт id в пул, новый крип с тем же id не
	# должен «лететь» в интерполяции от позиции старого к точке спавна.
	var client: ArenaGameClient = ArenaGameClient.new()
	var creep_old: Dictionary = {"id": 10, "team": 0, "kind": ArenaConstants.KIND_CREEP, "alive": true, "pos": Vector2(3.0, 5.0), "rot": 0.0, "hp": 10.0, "hp_max": 300.0}
	var creep_new: Dictionary = {"id": 10, "team": 1, "kind": ArenaConstants.KIND_CREEP, "alive": true, "pos": Vector2(0.0, 25.4), "rot": 0.0, "hp": 300.0, "hp_max": 300.0}
	var creep_moved: Dictionary = {"id": 11, "team": 0, "kind": ArenaConstants.KIND_CREEP, "alive": true, "pos": Vector2(1.2, 0.0), "rot": 0.0, "hp": 300.0, "hp_max": 300.0}
	var creep_moved_prev: Dictionary = creep_moved.duplicate()
	creep_moved_prev["pos"] = Vector2(1.0, 0.0)
	# Тот же id и та же команда, но новый крип далеко (спавн у другого Ядра той же стороны после гибели).
	var creep_same_team_far_prev: Dictionary = {"id": 12, "team": 0, "kind": ArenaConstants.KIND_CREEP, "alive": true, "pos": Vector2(0.0, 10.0), "rot": 0.0, "hp": 5.0, "hp_max": 300.0}
	var creep_same_team_far: Dictionary = {"id": 12, "team": 0, "kind": ArenaConstants.KIND_CREEP, "alive": true, "pos": Vector2(0.0, -25.4), "rot": 0.0, "hp": 300.0, "hp_max": 300.0}
	client._snap_prev = {"tick": 10, "entities": [creep_old, creep_moved_prev, creep_same_team_far_prev], "projectiles": []}
	client._snap_cur = {"tick": 12, "entities": [creep_new, creep_moved, creep_same_team_far], "projectiles": []}
	client._snap_at_ms = Time.get_ticks_msec() # alpha ≈ 0: без сброса рисовалась бы старая позиция
	var by_id: Dictionary = {}
	for e: Dictionary in client.render_entities():
		by_id[int(e.id)] = e
	_check(Vector2(by_id[10].pos).is_equal_approx(Vector2(0.0, 25.4)), "переиспользованный id (другая команда) рисуется в точке спавна: %s" % str(by_id[10].pos))
	_check(Vector2(by_id[12].pos).is_equal_approx(Vector2(0.0, -25.4)), "скачок дальше порога — новая сущность, без интерполяции: %s" % str(by_id[12].pos))
	_check(Vector2(by_id[11].pos).distance_to(Vector2(1.0, 0.0)) < 0.05, "обычный крип интерполируется от прошлой позиции: %s" % str(by_id[11].pos))
	_end()


func _test_target_grid_matches_scan(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("target_grid_matches_scan")
	# Bugbot PR #16: поиск целей по сетке вместо перебора всех сущностей
	# на каждого крипа (O(n²)). Результат обязан совпасть с полным перебором.
	var cfg: Dictionary = map_cfg.duplicate()
	cfg["creeps"] = _creep_cfg({"wave_interval_sec": 900.0, "first_wave_sec": 900.0})
	var sim: ArenaSim = _make_sim(cfg, hero_cfg, core_cfg, 61)
	var rng: RandomNumberGenerator = RandomNumberGenerator.new()
	rng.seed = 6161
	for i: int in range(60):
		var team: int = ArenaConstants.TEAM_PLAYER if i % 2 == 0 else ArenaConstants.TEAM_BOT
		sim.debug_spawn_creep(team, Vector2(rng.randf_range(-16.0, 16.0), rng.randf_range(-31.0, 31.0)))
	sim.tick([])
	var mismatches: int = 0
	var checked: int = 0
	for id: int in sim._entity_ids:
		var e: Dictionary = sim._entities[id]
		for reach: float in [0.9, 4.0, 7.0, 9.0]:
			for to_edge: bool in [false, true]:
				var a: Dictionary = sim._nearest_of(e, ArenaConstants.KIND_MASK_ANY, reach, to_edge)
				var b: Dictionary = sim._nearest_of_scan(e, ArenaConstants.KIND_MASK_ANY, reach, to_edge)
				checked += 1
				if int(a.get("id", 0)) != int(b.get("id", 0)):
					mismatches += 1
	_check(checked > 400 and mismatches == 0, "сетка = полный перебор: %d расхождений из %d" % [mismatches, checked])
	_check(sim._query_ids(Vector2(-14.0, -28.0), 1.0).size() < sim._entity_ids.size(), "запрос по сетке не перебирает все сущности")
	_end()


func _test_kill_credit(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("kill_credit")
	# Bugbot PR #16: смерть героя от крипа или Ядра. Смерть считается всегда,
	# убийство — вражескому герою, ударившему за kill_credit_sec, иначе никому.
	var cfg: Dictionary = map_cfg.duplicate()
	cfg["creeps"] = _creep_cfg()
	var sim: ArenaSim = _make_sim(cfg, hero_cfg, core_cfg, 62)
	sim.debug_place(ArenaConstants.ENTITY_PLAYER_HERO, Vector2(-10.0, -5.0))
	sim.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(10.0, 5.0))
	# Бот ударил игрока, через 2 с игрока добивает крип бота.
	sim.debug_damage(ArenaConstants.ENTITY_PLAYER_HERO, 100.0, ArenaConstants.ENTITY_BOT_HERO)
	for t: int in range(60):
		sim.tick([])
	var creep_id: int = sim.debug_spawn_creep(ArenaConstants.TEAM_BOT, Vector2(-14.0, 5.0))
	sim.debug_damage(ArenaConstants.ENTITY_PLAYER_HERO, 5000.0, creep_id)
	sim.tick([])
	_check(int(_ent(sim, ArenaConstants.ENTITY_PLAYER_HERO).deaths) == 1, "смерть от крипа посчитана")
	_check(int(_ent(sim, ArenaConstants.ENTITY_BOT_HERO).kills) == 1, "убийство засчитано герою, ударившему 2 с назад")
	# Окно вышло: удар бота давнее kill_credit_sec — смерть есть, убийства нет.
	var sim2: ArenaSim = _make_sim(cfg, hero_cfg, core_cfg, 63)
	sim2.debug_place(ArenaConstants.ENTITY_PLAYER_HERO, Vector2(-10.0, -5.0))
	sim2.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(10.0, 5.0))
	sim2.debug_damage(ArenaConstants.ENTITY_PLAYER_HERO, 100.0, ArenaConstants.ENTITY_BOT_HERO)
	var window_ticks: int = int(round(float(map_cfg.get("kill_credit_sec", 10.0)) * 30.0))
	for t: int in range(window_ticks + 30):
		sim2.tick([])
	sim2.debug_damage(ArenaConstants.ENTITY_PLAYER_HERO, 5000.0, ArenaConstants.ENTITY_CORE_TEAM1)
	sim2.tick([])
	_check(int(_ent(sim2, ArenaConstants.ENTITY_PLAYER_HERO).deaths) == 1, "смерть от Ядра посчитана")
	_check(int(_ent(sim2, ArenaConstants.ENTITY_BOT_HERO).kills) == 0, "после окна убийство никому не засчитано")
	_check(int(_ent(sim2, ArenaConstants.ENTITY_CORE_TEAM1).kills) == 0, "Ядро не получает убийств")
	_end()



func _towers_map(map_cfg: Dictionary) -> Dictionary:
	var cfg: Dictionary = map_cfg.duplicate()
	cfg["tower"] = _load_json("res://data/balance/tower.json")
	return cfg


func _test_towers_shoot(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("towers_shoot")
	# Башни стреляют (решение №10, MAP.md) по правилу №13: крип, потом герой.
	var tower_cfg: Dictionary = _load_json("res://data/balance/tower.json")
	var cfg: Dictionary = _towers_map(map_cfg)
	var tower_id: int = ArenaConstants.TOWER_ID_FIRST + 5 # внешняя башня бота (5, 12.5)
	var sim: ArenaSim = _make_sim(cfg, hero_cfg, core_cfg, 71)
	var tower: Dictionary = _ent(sim, tower_id)
	_check(int(tower.get("kind", 0)) == ArenaConstants.KIND_TOWER and int(tower.get("team", -1)) == ArenaConstants.TEAM_BOT, "башня — сущность команды бота")
	_check(Vector2(tower.get("pos", Vector2.ZERO)).is_equal_approx(Vector2(5.0, 12.5)), "башня на месте из map.json")
	var tower_count: int = 0
	for e: Dictionary in sim.get_state().entities:
		if int(e.kind) == ArenaConstants.KIND_TOWER:
			tower_count += 1
	_check(tower_count == 8, "8 башен: %d" % tower_count)
	# Башня без team в map.json пропускается (с предупреждением), остальные на своих id.
	var cfg_noteam: Dictionary = cfg.duplicate(true)
	(cfg_noteam.towers[0] as Dictionary).erase("team")
	var sim_nt: ArenaSim = _make_sim(cfg_noteam, hero_cfg, core_cfg, 72)
	_check(_ent(sim_nt, ArenaConstants.TOWER_ID_FIRST).is_empty(), "башня без team не стала сущностью")
	_check(int(_ent(sim_nt, tower_id).get("kind", 0)) == ArenaConstants.KIND_TOWER, "остальные башни на своих id")
	sim.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(0.0, -5.0))
	sim.debug_place(ArenaConstants.ENTITY_PLAYER_HERO, Vector2(9.0, 12.5))
	sim.tick([])
	var hp_max: float = float(hero_cfg.get("hp_max", 900.0))
	var dmg: float = float(tower_cfg.get("attack_damage", 0.0))
	_check(absf(float(_ent(sim, ArenaConstants.ENTITY_PLAYER_HERO).hp) - (hp_max - dmg)) < 0.01, "башня попала по герою: %s" % _ent(sim, ArenaConstants.ENTITY_PLAYER_HERO).hp)
	_check(int(_ent(sim, tower_id).get("target", 0)) == ArenaConstants.ENTITY_PLAYER_HERO, "снимок показывает цель выстрела")
	var cd_ticks: int = int(ceil(float(tower_cfg.get("attack_cooldown", 1.0)) / ArenaConstants.TICK_DT))
	for t: int in range(cd_ticks + 2):
		sim.tick([])
	_check(float(_ent(sim, ArenaConstants.ENTITY_PLAYER_HERO).hp) < hp_max - dmg * 1.5, "башня стреляет повторно по перезарядке: hp %s, цель %s, alive %s" % [_ent(sim, ArenaConstants.ENTITY_PLAYER_HERO).hp, _ent(sim, tower_id).get("target"), _ent(sim, ArenaConstants.ENTITY_PLAYER_HERO).alive])
	# Предсказание клиента (restore_from_snapshot + переигрывание) не обнуляет
	# перезарядку башни: она не стреляет каждый тик по своему герою (Bugbot PR #28).
	var srv_sim: ArenaSim = _make_sim(cfg, hero_cfg, core_cfg, 75)
	var cli_sim: ArenaSim = _make_sim(cfg, hero_cfg, core_cfg, 75)
	var fresh_sim: ArenaSim = _make_sim(cfg, hero_cfg, core_cfg, 75)
	for s_any: ArenaSim in [srv_sim, cli_sim]:
		s_any.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(0.0, -5.0))
		s_any.debug_place(ArenaConstants.ENTITY_PLAYER_HERO, Vector2(9.0, 12.5))
		s_any.tick([])
		s_any.tick([])
	var snap_t: Dictionary = {"tick": srv_sim.get_tick(), "entities": srv_sim.get_state().entities, "projectiles": []}
	var hp_snap: float = float(_ent(srv_sim, ArenaConstants.ENTITY_PLAYER_HERO).hp)
	_check(hp_snap < hp_max - 0.01, "до снимка башня уже выстрелила")
	cli_sim.restore_from_snapshot(snap_t)
	fresh_sim.restore_from_snapshot(snap_t)
	for t: int in range(cd_ticks - 4):
		cli_sim.tick([])
		fresh_sim.tick([])
	_check(absf(float(_ent(cli_sim, ArenaConstants.ENTITY_PLAYER_HERO).hp) - hp_snap) < 0.01, "после restore башня ждёт перезарядку: hp %s / %s" % [_ent(cli_sim, ArenaConstants.ENTITY_PLAYER_HERO).hp, hp_snap])
	_check(absf(float(_ent(fresh_sim, ArenaConstants.ENTITY_PLAYER_HERO).hp) - hp_snap) < 0.01, "новая сущность из снимка — с полной перезарядкой")
	for t: int in range(cd_ticks * 3):
		cli_sim.tick([])
	_check(absf(float(_ent(cli_sim, ArenaConstants.ENTITY_PLAYER_HERO).hp) - hp_snap) < 0.01, "в предсказании башня не стреляет вовсе: hp %s" % _ent(cli_sim, ArenaConstants.ENTITY_PLAYER_HERO).hp)
	# Снаряд проходит сквозь закрытую воротами башню (Bugbot PR #28).
	var sim_p: ArenaSim = _make_sim(cfg, hero_cfg, core_cfg, 76)
	var inner_pos: Vector2 = Vector2(_ent(sim_p, ArenaConstants.TOWER_ID_FIRST + 6).pos)
	_check(sim_p._projectile_hit_id({"team": ArenaConstants.TEAM_PLAYER, "pos": inner_pos, "radius": 0.3}) == 0, "закрытая башня не гасит снаряд")
	var outer_pos: Vector2 = Vector2(_ent(sim_p, ArenaConstants.TOWER_ID_FIRST + 4).pos)
	_check(sim_p._projectile_hit_id({"team": ArenaConstants.TEAM_PLAYER, "pos": outer_pos, "radius": 0.3}) == ArenaConstants.TOWER_ID_FIRST + 4, "открытая башня ловит снаряд")
	# Крип при закрытом Ядре идёт к открытой вражеской башне, а не встаёт у Ядра (Bugbot PR #28).
	var cfg_cr: Dictionary = cfg.duplicate()
	cfg_cr["creeps"] = _creep_cfg({"first_wave_sec": 9999.0, "move_speed": 3.5, "aggro_range": 7.0})
	var sim_cr: ArenaSim = _make_sim(cfg_cr, hero_cfg, core_cfg, 77)
	sim_cr.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(0.0, -20.0))
	sim_cr.debug_place(ArenaConstants.ENTITY_PLAYER_HERO, Vector2(0.0, -25.0))
	sim_cr.debug_damage(tower_id, 5000.0)
	sim_cr.tick([])
	var cr: int = sim_cr.debug_spawn_creep(ArenaConstants.TEAM_PLAYER, Vector2(5.0, 9.0))
	var other: Vector2 = Vector2(_ent(sim_cr, ArenaConstants.TOWER_ID_FIRST + 4).pos)
	var d0: float = Vector2(_ent(sim_cr, cr).pos).distance_to(other)
	for t: int in range(60):
		sim_cr.tick([])
	_check(Vector2(_ent(sim_cr, cr).pos).distance_to(other) < d0 - 5.0, "крип идёт к открытой башне: %s -> %s" % [d0, Vector2(_ent(sim_cr, cr).pos).distance_to(other)])
	# Крип в радиусе важнее героя, даже если герой ближе (решение №13).
	var cfg2: Dictionary = cfg.duplicate()
	cfg2["creeps"] = _creep_cfg()
	var sim2: ArenaSim = _make_sim(cfg2, hero_cfg, core_cfg, 72)
	sim2.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(0.0, -5.0))
	sim2.debug_place(ArenaConstants.ENTITY_PLAYER_HERO, Vector2(8.0, 12.5))
	var creep_id: int = sim2.debug_spawn_creep(ArenaConstants.TEAM_PLAYER, Vector2(5.0, 6.8))
	sim2.tick([])
	_check(absf(float(_ent(sim2, ArenaConstants.ENTITY_PLAYER_HERO).hp) - hp_max) < 0.01, "герой цел, пока рядом крип")
	_check(float(_ent(sim2, creep_id).hp) < 300.0, "башня бьёт крипа первым")
	# Вне радиуса — не стреляет.
	var sim3: ArenaSim = _make_sim(cfg, hero_cfg, core_cfg, 73)
	sim3.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(0.0, -5.0))
	var reach: float = float(tower_cfg.get("attack_range", 7.0))
	sim3.debug_place(ArenaConstants.ENTITY_PLAYER_HERO, Vector2(5.0 + reach + 0.6 + 0.2, 12.5))
	sim3.tick([])
	_check(absf(float(_ent(sim3, ArenaConstants.ENTITY_PLAYER_HERO).hp) - hp_max) < 0.01, "вне радиуса башня молчит")
	_end()


func _test_tower_gates(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("tower_gates")
	# Решение №10: внутренняя пара неуязвима, пока стоит внешняя; Ядро — пока стоит внутренняя.
	var cfg: Dictionary = _towers_map(map_cfg)
	# Тест про ворота: укрепление без крипов (dev12) здесь выключено, его проверяет tower_fortify.
	var tcfg: Dictionary = (cfg["tower"] as Dictionary).duplicate()
	tcfg["hero_damage_mult_without_creeps"] = 1.0
	tcfg["early_guard_sec"] = 0.0
	cfg["tower"] = tcfg
	var t_hp: float = float(tcfg.get("hp_max", 1200.0))
	var c_hp: float = float(core_cfg.get("hp_max", 2000.0))
	var sim: ArenaSim = _make_sim(cfg, hero_cfg, core_cfg, 74)
	var outer: Array[int] = [ArenaConstants.TOWER_ID_FIRST + 4, ArenaConstants.TOWER_ID_FIRST + 5]
	var inner: Array[int] = [ArenaConstants.TOWER_ID_FIRST + 6, ArenaConstants.TOWER_ID_FIRST + 7]
	var hero: int = ArenaConstants.ENTITY_PLAYER_HERO
	sim.debug_damage(inner[0], 100.0, hero)
	sim.debug_damage(ArenaConstants.ENTITY_CORE_TEAM1, 100.0, hero)
	_check(absf(float(_ent(sim, inner[0]).hp) - t_hp) < 0.01, "внутренняя башня закрыта, пока стоит внешняя пара")
	_check(absf(float(_ent(sim, ArenaConstants.ENTITY_CORE_TEAM1).hp) - c_hp) < 0.01, "Ядро закрыто")
	sim.debug_damage(outer[0], 100.0, hero)
	_check(absf(float(_ent(sim, outer[0]).hp) - (t_hp - 100.0)) < 0.01, "внешняя башня открыта")
	sim.debug_damage(outer[0], 5000.0)
	sim.tick([])
	_check(not bool(_ent(sim, outer[0]).alive), "внешняя башня снесена")
	sim.debug_damage(inner[0], 100.0, hero)
	_check(absf(float(_ent(sim, inner[0]).hp) - t_hp) < 0.01, "одна снесённая башня пары ворота не открывает")
	sim.debug_damage(outer[1], 5000.0)
	sim.tick([])
	sim.debug_damage(inner[0], 100.0, hero)
	_check(absf(float(_ent(sim, inner[0]).hp) - (t_hp - 100.0)) < 0.01, "после пары внешних внутренняя открыта")
	sim.debug_damage(ArenaConstants.ENTITY_CORE_TEAM1, 100.0, hero)
	_check(absf(float(_ent(sim, ArenaConstants.ENTITY_CORE_TEAM1).hp) - c_hp) < 0.01, "Ядро закрыто, пока стоит внутренняя пара")
	sim.debug_damage(inner[0], 5000.0)
	sim.debug_damage(inner[1], 5000.0)
	sim.tick([])
	sim.debug_damage(ArenaConstants.ENTITY_CORE_TEAM1, 100.0, hero)
	_check(float(_ent(sim, ArenaConstants.ENTITY_CORE_TEAM1).hp) < c_hp, "после внутренней пары Ядро открыто")
	_check(absf(float(_ent(sim, ArenaConstants.TOWER_ID_FIRST).hp) - t_hp) < 0.01, "башни своей стороны ворота соперника не трогают")
	# Снесённая башня не стреляет.
	var sim2: ArenaSim = _make_sim(cfg, hero_cfg, core_cfg, 75)
	sim2.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(0.0, -5.0))
	sim2.debug_damage(outer[1], 5000.0)
	sim2.tick([])
	sim2.debug_place(ArenaConstants.ENTITY_PLAYER_HERO, Vector2(9.0, 12.5))
	sim2.tick([])
	_check(absf(float(_ent(sim2, ArenaConstants.ENTITY_PLAYER_HERO).hp) - 900.0) < 0.01, "руины башни не стреляют")
	_end()


func _test_towers_determinism_and_protocol(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("towers_determinism_and_protocol")
	var cfg: Dictionary = _towers_map(map_cfg)
	cfg["creeps"] = _load_json("res://data/balance/creep.json")
	var a: ArenaSim = _make_sim(cfg, hero_cfg, core_cfg, 76)
	var b: ArenaSim = _make_sim(cfg, hero_cfg, core_cfg, 76)
	for t: int in range(1500):
		a.tick([_aggressive_player_input(a, t)])
		b.tick([_aggressive_player_input(b, t)])
	_check(_state_digest(a) == _state_digest(b), "башни и крипы детерминированы")
	var towers_hit: bool = false
	for e: Dictionary in a.get_state().entities:
		if int(e.kind) == ArenaConstants.KIND_TOWER and float(e.hp) < float(e.hp_max):
			towers_hit = true
	_check(towers_hit, "за 50 с крипы и герой задели башни")
	var snap: Dictionary = {"tick": 5, "last_input_seq": 0, "entities": a.get_state().entities, "projectiles": []}
	var dec: Dictionary = ArenaProtocol.decode_snapshot(ArenaProtocol.encode_snapshot(snap))
	_check(dec.get("entities", []).size() == a.get_state().entities.size(), "снимок с башнями декодируется целиком")
	var src_e: Dictionary = {"id": ArenaConstants.TOWER_ID_FIRST, "team": 0, "kind": ArenaConstants.KIND_TOWER, "alive": true, "pos": Vector2(-5.0, -12.5), "rot": 0.0, "hp": 1200.0, "hp_max": 1200.0, "level": 1, "kills": 0, "deaths": 0, "stun": 0.0, "target": 57}
	var dec2: Dictionary = ArenaProtocol.decode_snapshot(ArenaProtocol.encode_snapshot({"tick": 1, "last_input_seq": 0, "entities": [src_e], "projectiles": []}))
	var e2: Dictionary = dec2.get("entities", [{}])[0]
	_check(int(e2.get("target", 0)) == 57 and int(e2.get("kind", 0)) == ArenaConstants.KIND_TOWER, "байт цели выстрела в снимке: %s" % str(e2.get("target")))
	_end()



## Конфиг со Стражем. awake = true: Страж с первого тика (spawn_sec 0) — для
## тестов поведения; пробуждение после 5-й минуты проверяет strazh_spawn_after_5min.
func _strazh_map(map_cfg: Dictionary, awake: bool = true) -> Dictionary:
	var cfg: Dictionary = map_cfg.duplicate()
	var sc: Dictionary = _load_json("res://data/balance/strazh.json")
	if awake:
		sc["spawn_sec"] = 0.0
	cfg["strazh_boss"] = sc
	return cfg


func _test_strazh_boss(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("strazh_boss")
	var sc: Dictionary = _load_json("res://data/balance/strazh.json")
	var cfg: Dictionary = _strazh_map(map_cfg)
	var sid: int = ArenaConstants.STRAZH_ID
	var hero: int = ArenaConstants.ENTITY_PLAYER_HERO
	var hp_max: float = float(hero_cfg.get("hp_max", 900.0))
	var sim: ArenaSim = _make_sim(cfg, hero_cfg, core_cfg, 81)
	var b: Dictionary = _ent(sim, sid)
	_check(int(b.get("kind", 0)) == ArenaConstants.KIND_STRAZH and int(b.get("team", 0)) == ArenaConstants.TEAM_NONE, "Страж — нейтральная сущность")
	_check(Vector2(b.get("pos", Vector2.ONE)).is_equal_approx(Vector2.ZERO) and absf(float(b.get("hp", 0.0)) - float(sc.get("hp_max", 0.0))) < 0.01, "Страж в центре с hp из strazh.json")
	# За логовом босс спит, вход начинает фиксированный замах без мгновенного урона.
	var opponent: int = ArenaConstants.ENTITY_BOT_HERO
	sim.debug_place(opponent, Vector2(10.0, 20.0))
	sim.debug_place(hero, Vector2(0.0, -8.0))
	for t: int in range(12):
		sim.tick([])
	_check(int(sim._entities[sid].get("boss_phase", 0)) == ArenaConstants.STRAZH_SLEEP, "за логовом Страж спит")
	sim.debug_place(hero, Vector2(0.0, -3.4))
	sim.tick([])
	_check(int(sim._entities[sid].get("boss_phase", 0)) == ArenaConstants.STRAZH_WINDUP, "подход начинает замах")
	_check(absf(float(_ent(sim, hero).hp) - hp_max) < 0.01, "замах не наносит мгновенный урон")
	# Искусственный куст внутри логова проверяет интеграцию независимо от текущего дизайна карты.
	var cover_cfg: Dictionary = cfg.duplicate(true)
	cover_cfg["brushes"] = [{"pos": [0.0, -3.4], "radii": [0.75, 0.75]}]
	var sim_cover: ArenaSim = _make_sim(cover_cfg, hero_cfg, core_cfg, 87)
	sim_cover.debug_place(opponent, Vector2(10.0, 20.0))
	sim_cover.debug_place(hero, Vector2(0.0, -3.4))
	sim_cover.tick([])
	_check(int(sim_cover._entities[sid].get("boss_phase", 0)) == ArenaConstants.STRAZH_SLEEP,
		"скрытый в кусте герой не начинает замах Стража")
	sim_cover._reveal_brush_hero(sim_cover._entities[hero])
	sim_cover.tick([])
	_check(int(sim_cover._entities[sid].get("boss_phase", 0)) == ArenaConstants.STRAZH_WINDUP,
		"раскрывшийся в кусте герой Cтражу виден")
	var aim: float = float(_ent(sim, sid).rot)
	var state: Dictionary = ArenaProtocol.decode_snapshot(ArenaProtocol.encode_snapshot(sim.get_state()))
	var decoded_phase: int = 0
	for row: Dictionary in state.get("entities", []):
		if int(row.id) == sid:
			decoded_phase = (int(row.level) >> ArenaConstants.STRAZH_PHASE_SHIFT) & ArenaConstants.STRAZH_PHASE_MASK
	_check(decoded_phase == ArenaConstants.STRAZH_WINDUP, "замах передаётся по прежнему формату снимка")
	sim.debug_place(hero, Vector2(3.4, 0.0))
	var windup: int = int(ceil(float(sc.get("attack_windup_sec", 0.80)) * ArenaConstants.TICK_RATE))
	for t: int in range(windup):
		sim.tick([])
	_check(absf(float(_ent(sim, sid).rot) - aim) < 0.001, "сектор не следует за ушедшим героем")
	_check(absf(float(_ent(sim, hero).hp) - hp_max) < 0.01, "шаг в сторону уклоняется от удара")
	var sim_area: ArenaSim = _make_sim(cfg, hero_cfg, core_cfg, 86)
	sim_area.debug_place(hero, Vector2(0.0, -3.4))
	sim_area.debug_place(opponent, Vector2(0.65, -4.7))
	sim_area.tick([])
	var hp_a: float = float(_ent(sim_area, hero).hp)
	var hp_b: float = float(_ent(sim_area, opponent).hp)
	for t: int in range(windup - 1):
		sim_area.tick([])
	_check(int(sim_area._entities[sid].get("boss_phase", 0)) == ArenaConstants.STRAZH_WINDUP, "замах занимает весь интервал")
	sim_area.tick([])
	_check(int(sim_area._entities[sid].get("boss_phase", 0)) == ArenaConstants.STRAZH_IMPACT, "сервер фиксирует удар после замаха")
	# Источник последнего попадания отделяет урон Стража от автоатак героев.
	_check(int(sim_area._entities[hero].last_hit_by) == sid and int(sim_area._entities[opponent].last_hit_by) == sid,
		"один удар поражает героев обеих команд")
	_check(float(_ent(sim_area, hero).hp) < hp_a and float(_ent(sim_area, opponent).hp) < hp_b, "обоим нанесён урон")
	var credited: float = float(sim_area._entities[sid].dmg_dealt)
	for t: int in range(8):
		sim_area.tick([])
	_check(is_equal_approx(float(sim_area._entities[sid].dmg_dealt), credited), "урон не дублируется после удара")
	sim = _make_sim(cfg, hero_cfg, core_cfg, 81)
	sim.debug_place(opponent, Vector2(10.0, 20.0))
	# 1б) Издалека Стража бесплатно не убить: удар из-за радиуса его ответа не проходит и не будит.
	sim.debug_place(hero, Vector2(0.0, -16.0))
	sim.debug_damage(sid, 100.0, hero)
	_check(absf(float(_ent(sim, sid).hp) - float(sc.get("hp_max", 0.0))) < 0.01, "удар издалека по Стражу не проходит")
	_check(int(sim._entities[sid].get("aggro_id", 0)) == 0, "удар издалека не начинает бой")
	# 1в) Герой на предельной дальности автоатаки до кромки Стража — Страж достаёт его в ответ.
	var lair_r: float = float(map_cfg.get("strazh", {}).get("radius", 2.5))
	var far_y: float = -(float(hero_cfg.get("attack_range", 6.4)) + lair_r - 0.05)
	var simk: ArenaSim = _make_sim(cfg, hero_cfg, core_cfg, 85)
	simk.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(10.0, 20.0))
	simk.debug_place(hero, Vector2(0.0, far_y))
	simk.debug_damage(sid, 100.0, hero)
	for t: int in range(60):
		simk.tick([])
	_check(float(_ent(simk, sid).hp) < float(sc.get("hp_max", 0.0)) - 100.0 - 1.0, "герой с предельной дальности бьёт Стража")
	_check(float(_ent(simk, hero).hp) <= hp_max - float(sc.get("attack_damage", 0.0)) + 0.01, "Страж достаёт кайтящего героя: hp %s" % _ent(simk, hero).hp)
	_check(float(sc.get("attack_range", 0.0)) + 0.6 >= float(hero_cfg.get("attack_range", 6.4)) + lair_r, "дальность Стража не меньше дальности героя до его кромки")
	sim.debug_place(hero, Vector2(0.0, -3.05))
	# 2) Бой начат ударом героя: Страж бьёт обидчика, герой добивает автоатакой.
	sim.debug_damage(sid, 100.0, hero)
	for t: int in range(46):
		sim.tick([])
	_check(float(_ent(sim, hero).hp) <= hp_max - float(sc.get("attack_damage", 0.0)) + 0.01, "Страж бьёт обидчика: hp героя %s" % _ent(sim, hero).hp)
	_check(float(_ent(sim, sid).hp) < float(sc.get("hp_max", 0.0)) - 100.0 - 1.0, "в начатом бою герой бьёт Стража автоатакой")
	# 3) Обидчик ушёл: через leash_sec бой сброшен, Страж лечится.
	sim.debug_place(hero, Vector2(0.0, -16.0))
	var hp_before: float = float(_ent(sim, sid).hp)
	for t: int in range(int(round(float(sc.get("leash_sec", 6.0)) * 30.0)) + 60):
		sim.tick([])
	_check(float(_ent(sim, sid).hp) > hp_before, "без боя Страж восстанавливается: %s -> %s" % [hp_before, _ent(sim, sid).hp])
	_end()


func _test_strazh_spawn_after_5min(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("strazh_spawn_after_5min")
	# ТЗ/MAP.md: Страж просыпается после 5-й минуты (strazh.json spawn_sec).
	var sc: Dictionary = _load_json("res://data/balance/strazh.json")
	var cfg: Dictionary = _strazh_map(map_cfg, false)
	var sid: int = ArenaConstants.STRAZH_ID
	var hero: int = ArenaConstants.ENTITY_PLAYER_HERO
	var sim: ArenaSim = _make_sim(cfg, hero_cfg, core_cfg, 86)
	_check(not bool(_ent(sim, sid).get("alive", true)), "на старте Стража нет")
	sim.debug_place(hero, Vector2(0.0, -5.0))
	sim.debug_damage(sid, 100.0, hero)
	_check(absf(float(_ent(sim, sid).hp) - float(sc.get("hp_max", 0.0))) < 0.01, "спящий Страж урон не получает")
	var spawn_ticks: int = int(round(float(sc.get("spawn_sec", 300.0)) * 30.0))
	_check(spawn_ticks >= 300 * 30, "spawn_sec не раньше 5-й минуты")
	for t: int in range(spawn_ticks - 2):
		sim.tick([])
	_check(not bool(_ent(sim, sid).get("alive", true)), "за тик до 5-й минуты Страж спит")
	for t: int in range(3):
		sim.tick([])
	_check(bool(_ent(sim, sid).get("alive", false)), "после 5-й минуты Страж проснулся")
	_end()


func _test_strazh_reward_and_respawn(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("strazh_legacy_reward_and_respawn")
	var sc: Dictionary = _load_json("res://data/balance/strazh.json")
	var cfg: Dictionary = _strazh_map(map_cfg)
	# Keep legacy rules and compatibility coverage; the new wave rules have their own integration test.
	(cfg["strazh_boss"] as Dictionary).erase("blessing_waves")
	var sid: int = ArenaConstants.STRAZH_ID
	var hero: int = ArenaConstants.ENTITY_PLAYER_HERO
	var bot: int = ArenaConstants.ENTITY_BOT_HERO
	var sim: ArenaSim = _make_sim(cfg, hero_cfg, core_cfg, 82)
	sim.debug_place(hero, Vector2(-10.0, -6.0))
	sim.debug_place(bot, Vector2(10.0, 6.0))
	sim.debug_place(hero, Vector2(0.0, -5.0))
	sim.debug_damage(hero, 500.0)
	sim.debug_damage(sid, 5000.0, hero)
	sim.tick([])
	_check(not bool(_ent(sim, sid).alive), "Страж повержен")
	_check(absf(float(_ent(sim, hero).hp) - 400.0) < 0.01, "героев награда не лечит: %s" % _ent(sim, hero).hp)
	_check(sim.has_strazh_buff(ArenaConstants.TEAM_PLAYER) and not sim.has_strazh_buff(ArenaConstants.TEAM_BOT), "усиление только у команды убившего")
	sim.debug_place(hero, Vector2(-10.0, -6.0))
	sim.debug_damage(bot, 100.0, hero)
	_check(absf(float(_ent(sim, bot).hp) - 800.0) < 0.01, "урон героя не усилен: hp бота %s" % _ent(sim, bot).hp)
	# Миньоны команды убившего: урон и hp (у новых крипов) x reward_creep_*.
	var creep_cfg: Dictionary = _load_json("res://data/balance/creep.json")
	var cfg_c: Dictionary = cfg.duplicate()
	cfg_c["creeps"] = creep_cfg.duplicate()
	cfg_c["creeps"]["enabled"] = false
	var simc: ArenaSim = _make_sim(cfg_c, hero_cfg, core_cfg, 84)
	simc.debug_place(hero, Vector2(0.0, -5.0))
	simc.debug_damage(sid, 5000.0, hero)
	simc.tick([])
	var my_creep: int = simc.debug_spawn_creep(ArenaConstants.TEAM_PLAYER, Vector2(-14.0, 0.0))
	var foe_creep: int = simc.debug_spawn_creep(ArenaConstants.TEAM_BOT, Vector2(14.0, 0.0))
	var base_hp: float = float(creep_cfg.get("hp_max", 300.0))
	_check(absf(float(_ent(simc, my_creep).hp_max) - base_hp * float(sc.get("reward_creep_hp_mult", 1.0))) < 0.01, "крип команды убившего крепче: %s" % _ent(simc, my_creep).hp_max)
	_check(absf(float(_ent(simc, foe_creep).hp_max) - base_hp) < 0.01, "крип врага без усиления")
	simc.debug_damage(bot, 20.0, my_creep)
	_check(absf(float(_ent(simc, bot).hp) - (900.0 - 20.0 * float(sc.get("reward_creep_damage_mult", 1.0)))) < 0.01, "урон крипа усилен: hp бота %s" % _ent(simc, bot).hp)
	simc.debug_damage(hero, 20.0, foe_creep)
	_check(absf(float(_ent(simc, hero).hp) - 880.0) < 0.01, "урон вражеского крипа обычный")
	sim.debug_damage(hero, 100.0, bot)
	var respawn_ticks: int = int(round(float(sc.get("respawn_sec", 120.0)) * 30.0))
	for t: int in range(respawn_ticks + 2):
		sim.tick([])
	# dev12: Страж крепнет с минутой матча (power_per_minute_frac) — hp полный и не меньше базового.
	_check(bool(_ent(sim, sid).alive) and absf(float(_ent(sim, sid).hp) - float(_ent(sim, sid).hp_max)) < 0.01 and float(_ent(sim, sid).hp_max) >= float(sc.get("hp_max", 0.0)) - 0.01, "Страж возродился с полным hp")
	_check(not sim.has_strazh_buff(ArenaConstants.TEAM_PLAYER), "усиление закончилось через reward_sec")
	# Детерминизм с башнями, Стражем и крипами.
	var full: Dictionary = _towers_map(cfg)
	full["creeps"] = _load_json("res://data/balance/creep.json")
	var a: ArenaSim = _make_sim(full, hero_cfg, core_cfg, 83)
	var c: ArenaSim = _make_sim(full, hero_cfg, core_cfg, 83)
	for t: int in range(1200):
		var ia: Dictionary = _aggressive_player_input(a, t)
		var ic: Dictionary = _aggressive_player_input(c, t)
		a.tick([ia])
		c.tick([ic])
	_check(_state_digest(a) == _state_digest(c), "Страж детерминирован")
	var snap: Dictionary = {"tick": 1, "last_input_seq": 0, "entities": a.get_state().entities, "projectiles": []}
	var dec: Dictionary = ArenaProtocol.decode_snapshot(ArenaProtocol.encode_snapshot(snap))
	var found: bool = false
	for e: Dictionary in dec.get("entities", []):
		if int(e.id) == sid and int(e.team) == ArenaConstants.TEAM_NONE and int(e.kind) == ArenaConstants.KIND_STRAZH:
			found = true
	_check(found, "Страж проходит через снимок (команда -1)")
	# Награда идёт в снимок (маска в байте level Стража) и восстанавливается в предсказании.
	var sim_b: ArenaSim = _make_sim(cfg, hero_cfg, core_cfg, 87)
	sim_b.debug_place(hero, Vector2(0.0, -5.0))
	sim_b.debug_damage(sid, 5000.0, hero)
	sim_b.tick([])
	var snap_b: Dictionary = {"tick": sim_b.get_tick(), "last_input_seq": 0, "entities": sim_b.get_state().entities, "projectiles": []}
	var dec_b: Dictionary = ArenaProtocol.decode_snapshot(ArenaProtocol.encode_snapshot(snap_b))
	var pred: ArenaSim = _make_sim(cfg, hero_cfg, core_cfg, 87)
	pred.restore_from_snapshot(dec_b)
	_check(pred.has_strazh_buff(ArenaConstants.TEAM_PLAYER) and not pred.has_strazh_buff(ArenaConstants.TEAM_BOT), "награда за Стража восстановлена из снимка")
	var snap_none: Dictionary = {"tick": a.get_tick(), "last_input_seq": 0, "entities": _make_sim(cfg, hero_cfg, core_cfg, 88).get_state().entities, "projectiles": []}
	pred.restore_from_snapshot(ArenaProtocol.decode_snapshot(ArenaProtocol.encode_snapshot(snap_none)))
	_check(not pred.has_strazh_buff(ArenaConstants.TEAM_PLAYER), "снимок без награды её снимает")
	_end()



func _test_balance_and_strings_in_data(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("balance_and_strings_in_data")
	# Числа баланса и тексты клиента — в data/, а не в коде (Codex PR #9/#16).
	var sim: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 91)
	_check(is_equal_approx(sim._body_radius(sim._entities[ArenaConstants.ENTITY_PLAYER_HERO]), float(hero_cfg.get("body_radius", -1.0))), "радиус героя из hero json")
	var big: Dictionary = hero_cfg.duplicate(true)
	big["body_radius"] = 0.9
	var sim2: ArenaSim = _make_sim(map_cfg, big, core_cfg, 92)
	_check(is_equal_approx(sim2._body_radius(sim2._entities[ArenaConstants.ENTITY_PLAYER_HERO]), 0.9), "радиус героя меняется из данных")
	# Поведение прежнее: шар появляется в 0.8 перед героем (spawn_offset из json).
	sim.debug_place(ArenaConstants.ENTITY_PLAYER_HERO, Vector2(-8.0, -5.0))
	sim.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(8.0, 20.0))
	sim.tick([{"id": ArenaConstants.ENTITY_PLAYER_HERO, "seq": 1, "move": Vector2.ZERO, "cast": 1, "aim": Vector2(0.0, 1.0)}])
	var bolt_y: float = -999.0
	for p: Dictionary in sim.get_state().projectiles:
		if int(p.team) == ArenaConstants.TEAM_PLAYER:
			bolt_y = Vector2(p.pos).y
	var skill0: Dictionary = (hero_cfg.get("skills", []) as Array)[0]
	var expect_y: float = -5.0 + float(skill0.get("spawn_offset", 0.0)) + float(skill0.get("speed", 0.0)) * ArenaConstants.TICK_DT
	_check(absf(bolt_y - expect_y) < 0.001 and is_equal_approx(float(skill0.get("spawn_offset", 0.0)), 0.8), "шар стартует в spawn_offset = 0.8: y=%s" % bolt_y)
	var bot_cfg: Dictionary = _load_json("res://data/balance/bot.json")
	_check(bot_cfg.has("fountain_stop_dist") and bot_cfg.has("too_close_frac"), "числа бота в bot.json")
	# Короткие имена умений — ключи переводов, на всех языках.
	for sk: Variant in hero_cfg.get("skills", []):
		var key: String = str((sk as Dictionary).get("short_key", ""))
		_check(not key.is_empty() and TranslationServer.translate(key) != StringName(key), "short_key умения переведён: %s" % key)
	var old_locale: String = TranslationServer.get_locale()
	TranslationServer.set_locale("ru")
	_check(TranslationServer.translate("SKILL_BOLT_SHORT") == "Молния" and TranslationServer.translate("HUD_KIND_CORE") == "Ядро", "русские тексты кнопок и HUD прежние")
	TranslationServer.set_locale(old_locale)
	# В клиенте не осталось пользовательских строк кириллицей (логи разработчика — можно).
	var cyr: RegEx = RegEx.create_from_string("\"[^\"]*[\\x{0400}-\\x{04FF}][^\"]*\"")
	for path: String in ["res://scripts/client/world.gd", "res://scripts/client/game_client.gd"]:
		var lines: PackedStringArray = FileAccess.get_file_as_string(path).split("\n")
		for i: int in range(lines.size()):
			var ln: String = lines[i].strip_edges()
			if ln.begins_with("#") or ln.contains("push_warning") or ln.contains("push_error") or ln.begins_with("print"):
				continue
			_check(cyr.search(ln) == null, "%s:%d строка в коде: %s" % [path, i + 1, ln])
	_end()



## Ревью PR #34: цикл удара Стража = attack_cooldown (замах входит в него), а дальность
## удара — до кромки героя: герой на предельной дальности своей автоатаки до кромки
## Стража (6,4 + 2,5 от центра) попадает под ответный сектор.
func _test_strazh_period_and_edge(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary) -> void:
	_begin("strazh_period_and_edge")
	var sc: Dictionary = _load_json("res://data/balance/strazh.json")
	var cfg: Dictionary = _strazh_map(map_cfg)
	var sid: int = ArenaConstants.STRAZH_ID
	var hero: int = ArenaConstants.ENTITY_PLAYER_HERO
	var lair_r: float = float(map_cfg.get("strazh", {}).get("radius", 2.5))
	var far: float = float(hero_cfg.get("attack_range", 6.4)) + lair_r - 0.02
	var sim: ArenaSim = _make_sim(cfg, hero_cfg, core_cfg, 91)
	sim.debug_place(ArenaConstants.ENTITY_BOT_HERO, Vector2(10.0, 20.0))
	sim.debug_place(hero, Vector2(0.0, -far))
	sim.debug_damage(sid, 10.0, hero)
	_check(int(sim._entities[sid].get("aggro_id", 0)) == hero, "удар с предельной дальности будит Стража")
	var strikes: Array[int] = []
	var hp: float = float(_ent(sim, hero).hp)
	for t: int in range(200):
		sim._entities[hero].pos = Vector2(0.0, -far)
		sim.tick([])
		var now: float = float(_ent(sim, hero).hp)
		if int(sim._entities[hero].last_hit_by) == sid and now < hp - 1.0:
			strikes.append(sim.get_tick())
		hp = now
		sim._entities[hero].last_hit_by = 0
	_check(strikes.size() >= 3, "герой на предельной дальности автоатаки попадает под сектор (%d ударов)" % strikes.size())
	_check(float(sc.get("attack_cooldown", 0.0)) >= float(sc.get("attack_windup_sec", 0.0)) + float(sc.get("attack_impact_sec", 0.0)),
		"strazh.json: attack_cooldown >= attack_windup_sec + attack_impact_sec")
	var period: int = int(round(float(sc.get("attack_cooldown", 1.5)) * ArenaConstants.TICK_RATE))
	if strikes.size() >= 3:
		_check(strikes[1] - strikes[0] == period and strikes[2] - strikes[1] == period,
			"период удара Стража %d тиков (attack_cooldown), получено %d и %d" % [period, strikes[1] - strikes[0], strikes[2] - strikes[1]])
	_end()
