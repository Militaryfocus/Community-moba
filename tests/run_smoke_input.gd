extends SceneTree

## Сетевой smoke №2 (п.8 ревью issue #1): клиент шлёт ввод движения и каст,
## проверяется, что позиция героя в снимках уходит от точки спавна — то есть
## ввод реально доходит до сервера и применяется, и протокол не рвётся.
## Код возврата 0 — успех, 1 — таймаут/обрыв, 2 — не подключился.
##   godot --headless --path . --script res://tests/run_smoke_input.gd -- \
##       --host=127.0.0.1 --port=7891 --ticket=SMOKETICKET01 [--timeout-sec=25]

const INPUT_INTERVAL: float = 1.0 / ArenaConstants.TICK_RATE
const INPUTS_TOTAL: int = 45           # 1.5 с ввода на 30 Гц
const MOVE_SIDE_TICKS: int = 15        # первые 15 тиков — вбок (x), дальше — к врагу (y)
const CAST_AT_SEQ: int = 16            # каст умения 1 по направлению к врагу
const MIN_DISPLACEMENT: float = 2.0    # герой обязан уйти от спавна минимум на это

var _net: ArenaNet = null
var _opts: Dictionary = {}
var _ticket: String = "SMOKETICKET01"
var _seq: int = 0
var _cast_sent: bool = false
var _exit_code: int = -1

class InputHandler extends ArenaClientBase:
	var _tree: SceneTree = null
	var hero_id: int = ArenaConstants.ENTITY_PLAYER_HERO
	var first_pos: Vector2 = Vector2.INF
	var last_pos: Vector2 = Vector2.ZERO

	func _init(tree: SceneTree) -> void:
		_tree = tree

	func on_welcome(payload: PackedByteArray) -> void:
		var w: Dictionary = ArenaProtocol.decode_welcome(payload)
		if not bool(w.get("ok", false)):
			print("[smoke_move] FAIL: вход отклонён сервером (билет/протокол)")
			_tree.call("_exit", 1)
			return
		welcomed = true
		hero_id = int(w.get("entity_id", ArenaConstants.ENTITY_PLAYER_HERO))
		print("[smoke_move] WELCOME: сид %d, сущность %d" % [int(w.get("seed", 0)), hero_id])

	func on_snapshot(payload: PackedByteArray) -> void:
		var s: Dictionary = ArenaProtocol.decode_snapshot(payload)
		if s.is_empty():
			return
		snapshots += 1
		note_ack(int(s.get("last_input_seq", 0)))
		for e: Dictionary in s.get("entities", []):
			if int(e.get("id", 0)) == hero_id:
				last_pos = Vector2(e.get("pos", Vector2.ZERO))
				if first_pos == Vector2.INF:
					first_pos = last_pos

	func on_result(_payload: PackedByteArray) -> void:
		# Итог матча этой фазе не нужен: выходим по смещению позиции раньше.
		pass

func _initialize() -> void:
	_opts = _parse_args()
	_ticket = str(_opts.get("ticket", "SMOKETICKET01"))
	create_timer(float(_opts.get("timeout_sec", 25.0))).timeout.connect(_on_timeout)
	create_timer(0.1).timeout.connect(_start_connection)

func _parse_args() -> Dictionary:
	var opts: Dictionary = {
		"host": "127.0.0.1", "port": ArenaConstants.DEFAULT_PORT,
		"ticket": "SMOKETICKET01", "timeout_sec": 25.0,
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

func _start_connection() -> void:
	var host: String = str(_opts.get("host", "127.0.0.1"))
	var port: int = int(_opts.get("port", ArenaConstants.DEFAULT_PORT))
	var peer := ENetMultiplayerPeer.new()
	var err: int = peer.create_client(host, port)
	if err != OK:
		print("[smoke_move] FAIL: create_client, код %d" % err)
		_exit(2)
		return
	_net = ArenaNet.new()
	_net.name = "Net"
	root.add_child(_net)
	_net.client_logic = InputHandler.new(self)
	var mp: MultiplayerAPI = _net.get_multiplayer()
	mp.multiplayer_peer = peer
	mp.connected_to_server.connect(_on_connected)
	mp.connection_failed.connect(_on_failed)
	mp.server_disconnected.connect(_on_server_down)
	print("[smoke_move] подключаюсь к %s:%d" % [host, port])
	_arm_tick()

func _arm_tick() -> void:
	create_timer(INPUT_INTERVAL).timeout.connect(_tick)

func _tick() -> void:
	if _net == null or _exit_code != -1:
		return
	var handler: InputHandler = _net.client_logic as InputHandler
	if handler == null or not handler.welcomed:
		_arm_tick()
		return
	# Ввод: 15 тиков вбок, каст на тике 16, дальше — к врагу (у команды игрока враг в +y).
	var move: Vector2 = Vector2(1.0, 0.0) if _seq < MOVE_SIDE_TICKS else Vector2(0.0, 1.0)
	_seq += 1
	var cast: int = ArenaConstants.SKILL_NONE
	var aim: Vector2 = Vector2.ZERO
	if _seq == CAST_AT_SEQ and not _cast_sent:
		cast = 1
		aim = Vector2(0.0, 1.0)
		_cast_sent = true
	handler.note_sent(_seq)
	_net.submit_inputs.rpc(ArenaProtocol.encode_input(_seq, move, cast, aim))
	# Ввод исчерпан — проверяем смещение героя от спавна по снимкам.
	if _seq >= INPUTS_TOTAL and handler.first_pos != Vector2.INF:
		var displacement: float = handler.first_pos.distance_to(handler.last_pos)
		if displacement >= MIN_DISPLACEMENT:
			print("[smoke_move] PASS: герой сместился на %.2f юнита от спавна (%d снимков, каст отправлен, RTT ~%.0f мс)" % [
				displacement, handler.snapshots, handler.avg_rtt_ms()])
			_exit(0)
			return
		if _seq > INPUTS_TOTAL + 30:
			print("[smoke_move] FAIL: после ввода герой сместился только на %.2f юнита (< %.1f)" % [
				displacement, MIN_DISPLACEMENT])
			_exit(1)
			return
	_arm_tick()

func _on_connected() -> void:
	_net.hello.rpc(ArenaProtocol.encode_hello(ArenaConstants.PROTO_VERSION, _ticket))
	print("[smoke_move] соединено, отправляю билет")

# ---------- служебное ----------

## Единственная точка выхода: первый код выигрывает.
func _exit(code: int) -> void:
	if _exit_code != -1:
		return
	_exit_code = code
	quit(code)

func _on_failed() -> void:
	print("[smoke_move] FAIL: сервер не принял соединение")
	_exit(2)

func _on_server_down() -> void:
	print("[smoke_move] FAIL: сервер оборвал связь до проверки смещения")
	_exit(1)

func _on_timeout() -> void:
	var handler: InputHandler = null
	if _net != null and _net.client_logic != null:
		handler = _net.client_logic as InputHandler
	var welcomed: bool = handler != null and handler.welcomed
	var snaps: int = handler.snapshots if handler != null else 0
	print("[smoke_move] FAIL: таймаут (welcome=%s, снимков=%d)" % [str(welcomed), snaps])
	_exit(1)
