extends SceneTree

## Smoke клиентского предсказания. Две части:
##  1) локальная: restore_from_snapshot + переигрывание вводов дают ту же
##     позицию героя, что непрерывная симуляция (детерминизм восстановления);
##  2) сетевая: клиент с вводом движения и кастом против headless-сервера;
##     предсказанная позиция героя сходится с авторитетной (< 0.35 юнита)
##     в 5 снимках подряд.
## Коды: 0 — успех, 1 — провал/таймаут, 2 — не подключился.
##   godot --headless --path . --script res://tests/run_client_pred.gd -- \
##       --host=127.0.0.1 --port=7891 --ticket=SMOKETICKET01

const INPUT_INTERVAL: float = 1.0 / ArenaConstants.TICK_RATE
const INPUTS_TOTAL: int = 45
const CAST_AT_SEQ: int = 20
const TOLERANCE_UNITS: float = 0.35
const OK_STREAK_NEEDED: int = 5

var _net: ArenaNet = null
var _client: ArenaGameClient = null
var _opts: Dictionary = {}
var _ticket: String = "SMOKETICKET01"
var _seq: int = 0
var _cast_sent: bool = false
var _ok_streak: int = 0
var _exit_code: int = -1

func _initialize() -> void:
	_opts = _parse_args()
	_ticket = str(_opts.get("ticket", "SMOKETICKET01"))
	if not _local_restore_test():
		_exit(1)
		return
	create_timer(float(_opts.get("timeout_sec", 40.0))).timeout.connect(_on_timeout)
	create_timer(0.1).timeout.connect(_start_connection)

## Часть 1: детерминизм restore_from_snapshot.
func _local_restore_test() -> bool:
	var map_cfg: Dictionary = _load_json("res://data/balance/map.json")
	var hero_cfg: Dictionary = _load_json("res://data/balance/hero_iskra.json")
	var core_cfg: Dictionary = _load_json("res://data/balance/core.json")
	var seed_value: int = 4242
	var a: ArenaSim = ArenaSim.new()
	a.setup(map_cfg, hero_cfg, core_cfg, seed_value)
	var b: ArenaSim = ArenaSim.new()
	b.setup(map_cfg, hero_cfg, core_cfg, seed_value)
	# 30 тиков одинаковых вводов в обе симуляции
	for i: int in range(30):
		var inp: Dictionary = {
			"id": ArenaConstants.ENTITY_PLAYER_HERO, "seq": i + 1,
			"move": Vector2(0.2, 1.0).normalized() if i % 10 < 7 else Vector2(-0.8, 0.1),
			"cast": ArenaConstants.SKILL_NONE, "aim": Vector2.ZERO,
		}
		var idle: Dictionary = {
			"id": ArenaConstants.ENTITY_BOT_HERO, "seq": 0,
			"move": Vector2.ZERO, "cast": ArenaConstants.SKILL_NONE, "aim": Vector2.ZERO,
		}
		a.tick([inp, idle])
		b.tick([inp, idle])
	# B восстанавливаем из состояния A, A продолжает жить своей жизнью
	b.restore_from_snapshot(a.get_state())
	for i: int in range(10):
		var inp: Dictionary = {
			"id": ArenaConstants.ENTITY_PLAYER_HERO, "seq": 31 + i,
			"move": Vector2(0.0, 1.0),
			"cast": ArenaConstants.SKILL_NONE, "aim": Vector2.ZERO,
		}
		var idle: Dictionary = {
			"id": ArenaConstants.ENTITY_BOT_HERO, "seq": 0,
			"move": Vector2.ZERO, "cast": ArenaConstants.SKILL_NONE, "aim": Vector2.ZERO,
		}
		a.tick([inp, idle])
		b.tick([inp, idle])
	var pa: Dictionary = a.get_entity_view(ArenaConstants.ENTITY_PLAYER_HERO)
	var pb: Dictionary = b.get_entity_view(ArenaConstants.ENTITY_PLAYER_HERO)
	var drift: float = Vector2(pa.pos).distance_to(Vector2(pb.pos))
	if drift > 0.000001:
		print("[pred] FAIL: локальный restore разошёлся на %.6f юнита" % drift)
		return false
	print("[pred] локальный restore: позиция героя совпала (расхождение %.6f)" % drift)
	return true

## Часть 2: сетевая сходимость предсказания.
func _parse_args() -> Dictionary:
	var opts: Dictionary = {
		"host": "127.0.0.1", "port": ArenaConstants.DEFAULT_PORT,
		"ticket": "SMOKETICKET01", "timeout_sec": 40.0,
	}
	for a in OS.get_cmdline_user_args():
		if a.begins_with("--host="):
			opts["host"] = a.get_slice("=", 1)
		elif a.begins_with("--port="):
			opts["port"] = clampi(int(a.get_slice("=", 1)), 1024, 65535)
		elif a.begins_with("--ticket="):
			opts["ticket"] = a.get_slice("=", 1)
		elif a.begins_with("--timeout-sec="):
			opts["timeout_sec"] = clampf(float(a.get_slice("=", 1)), 5.0, 600.0)
	return opts

func _load_json(path: String) -> Dictionary:
	var parsed: Variant = JSON.parse_string(FileAccess.get_file_as_string(path))
	if parsed is Dictionary:
		return parsed
	return {}

func _start_connection() -> void:
	var host: String = str(_opts.get("host", "127.0.0.1"))
	var port: int = int(_opts.get("port", ArenaConstants.DEFAULT_PORT))
	var peer := ENetMultiplayerPeer.new()
	var err: int = peer.create_client(host, port)
	if err != OK:
		print("[pred] FAIL: create_client, код %d" % err)
		_exit(2)
		return
	_net = ArenaNet.new()
	_net.name = "Net"
	root.add_child(_net)
	_client = ArenaGameClient.new()
	_client.attach(_net)
	_client.hero_welcomed.connect(_on_welcomed)
	_client.prediction_error.connect(_on_prediction_error)
	_client.finished.connect(_on_finished)
	_client.connection_lost.connect(_on_lost)
	var mp: MultiplayerAPI = _net.get_multiplayer()
	mp.multiplayer_peer = peer
	mp.connected_to_server.connect(func() -> void: _net.hello.rpc(ArenaProtocol.encode_hello(ArenaConstants.PROTO_VERSION, _ticket)))
	mp.connection_failed.connect(_on_failed)
	mp.server_disconnected.connect(_on_server_down)
	print("[pred] подключаюсь к %s:%d" % [host, port])
	_arm_tick()

func _arm_tick() -> void:
	create_timer(INPUT_INTERVAL).timeout.connect(_tick)

func _tick() -> void:
	if _exit_code != -1 or _client == null:
		return
	if not _client.welcomed:
		_arm_tick()
		return
	_seq += 1
	var move: Vector2 = Vector2(0.0, 1.0)
	var cast: int = ArenaConstants.SKILL_NONE
	var aim: Vector2 = Vector2.ZERO
	if _seq == CAST_AT_SEQ and not _cast_sent:
		cast = 1
		aim = Vector2(0.0, 1.0)
		_cast_sent = true
	if _seq > INPUTS_TOTAL:
		move = Vector2.ZERO
	_client.send_input(move, cast, aim)
	_check_convergence()
	if _exit_code == -1:
		_arm_tick()

func _check_convergence() -> void:
	var mine: Dictionary = _client.predicted_hero()
	var snap: Dictionary = _client.last_snapshot()
	if mine.is_empty() or snap.is_empty():
		return
	var srv: Dictionary = {}
	for e: Dictionary in snap.get("entities", []):
		if int(e.get("id", 0)) == _client.entity_id():
			srv = e
			break
	if srv.is_empty():
		return
	var drift: float = Vector2(mine.get("pos", Vector2.ZERO)).distance_to(Vector2(srv.get("pos", Vector2.ZERO)))
	if drift <= TOLERANCE_UNITS:
		_ok_streak += 1
	else:
		if _ok_streak > 0:
			print("[pred] сходимость сбилась: расхождение %.3f юнита" % drift)
		_ok_streak = 0
	if _ok_streak >= OK_STREAK_NEEDED:
		print("[pred] PASS: предсказание сошлось с авторитетом (%d снимков подряд, допуск %.2f; снимков %d, RTT ~%.0f мс)" % [
			_ok_streak, TOLERANCE_UNITS, _client.snapshots, _client.avg_rtt_ms()])
		_exit(0)

func _on_welcomed(_seed_value: int, _entity_id: int) -> void:
	print("[pred] WELCOME: сим предсказания засеяна, шлю ввод движения + каст")

func _on_prediction_error(units: float) -> void:
	print("[pred] предупреждение: расхождение предсказания %.3f юнита (> 0.25)" % units)

func _on_finished(result: Dictionary) -> void:
	# До сходимости матч не должен закончиться; если закончился раньше — провал.
	if _exit_code == -1:
		print("[pred] FAIL: матч закончился до проверки сходимости (команда %d)" % int(result.get("winner_team", -1)))
		_exit(1)

func _on_lost(reason: String) -> void:
	if _exit_code == -1:
		print("[pred] FAIL: связь потеряна: %s" % reason)
		_exit(1)

func _on_failed() -> void:
	print("[pred] FAIL: сервер не принял соединение")
	_exit(2)

func _on_server_down() -> void:
	if _exit_code == -1:
		print("[pred] FAIL: сервер оборвал связь до сходимости")
		_exit(1)

func _on_timeout() -> void:
	var welcomed: bool = _client != null and _client.welcomed
	var snaps: int = _client.snapshots if _client != null else 0
	var streak: int = _ok_streak
	print("[pred] FAIL: таймаут (welcome=%s, снимков=%d, серия=%d)" % [str(welcomed), snaps, streak])
	_exit(1)

func _exit(code: int) -> void:
	if _exit_code != -1:
		return
	_exit_code = code
	quit(code)
