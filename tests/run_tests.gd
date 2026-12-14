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
	_test_fountain_regen(map_cfg, hero_cfg, core_cfg)
	_test_full_match(map_cfg, hero_cfg, core_cfg)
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

func _hero_pos(sim: ArenaSim, entity_id: int) -> Vector2:
	for e: Dictionary in sim.get_state().entities:
		if int(e.id) == entity_id:
			return Vector2(e.pos)
	return Vector2.ZERO

func _aggressive_player_input(sim: ArenaSim, t: int) -> Dictionary:
	# Сценарий автотеста: идти вверх до z≈20.5, встать и бить Ядро, раз в 4 с кидать шар.
	# Использует только состояние своей сущности, поэтому одинаков для двух одинаковых симуляций.
	var pos: Vector2 = _hero_pos(sim, ArenaConstants.ENTITY_PLAYER_HERO)
	var move: Vector2 = Vector2(0.0, 1.0) if pos.y < 20.5 else Vector2.ZERO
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
	var sim: ArenaSim = _make_sim(map_cfg, hero_cfg, core_cfg, 42)
	var finished: bool = false
	var ticks_run: int = 0
	for t: int in range(MATCH_MAX_TICKS):
		sim.tick([_aggressive_player_input(sim, t)])
		ticks_run = t + 1
		if sim.is_finished():
			finished = true
			break
	_check(finished, "матч завершился за %d тиков" % ticks_run)
	_check(sim.get_winner_team() == ArenaConstants.TEAM_PLAYER, "победа игрока, получено: %d" % sim.get_winner_team())
	var result: Dictionary = sim.get_result()
	_check(int(result.get("ticks", 0)) == sim.get_tick(), "результат согласован с тиком")
	var core1_alive: bool = true
	for e: Dictionary in sim.get_state().entities:
		if int(e.id) == ArenaConstants.ENTITY_CORE_TEAM1:
			core1_alive = bool(e.alive)
	_check(not core1_alive, "ядро бота разрушено")
	_end()
