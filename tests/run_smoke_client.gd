extends SceneTree

## Сетевой smoke-клиент этапа 0: подключается к headless-серверу с билетом,
## получает WELCOME, шлёт нулевой ввод, ждёт снимки и итог матча.
## Обработчики — наследник ArenaClientBase (п.7 ревью issue #1); учёт RTT
## (типизированный Dictionary[int,int] с чисткой старых записей, п.6) живёт в базе.
## Код возврата 0 — успех, 1 — таймаут/обрыв, 2 — не подключился.
##   godot --headless --path . --script res://tests/run_smoke_client.gd -- \
##       --host=127.0.0.1 --port=7891 --ticket=SMOKETICKET01 [--timeout-sec=150] [--quick]

const INPUT_INTERVAL: float = 1.0 / 15.0

var _net: ArenaNet = null
var _opts: Dictionary = {}
var _ticket: String = "SMOKETICKET01"
var _seq: int = 0
var _exit_code: int = -1  # код финального выхода; повторные quit игнорируем

class SmokeHandler extends ArenaClientBase:
	var _tree: SceneTree = null
	var _quick: bool = false

	func _init(tree: SceneTree, quick: bool) -> void:
		_tree = tree
		_quick = quick

	func on_welcome(payload: PackedByteArray) -> void:
		var w: Dictionary = ArenaProtocol.decode_welcome(payload)
		if not bool(w.get("ok", false)):
			print("[smoke] FAIL: вход отклонён сервером (билет/протокол)")
			_tree.call("_exit", 1)
			return
		welcomed = true
		print("[smoke] WELCOME: сид %d, сущность %d" % [int(w.get("seed", 0)), int(w.get("entity_id", 0))])

	func on_snapshot(payload: PackedByteArray) -> void:
		var s: Dictionary = ArenaProtocol.decode_snapshot(payload)
		if s.is_empty():
			return
		snapshots += 1
		note_ack(int(s.get("last_input_seq", 0)))
		if snapshots % 30 == 0:
			print("[smoke] снимков %d, тик сервера %d, средний RTT ~%.0f мс" % [
				snapshots, int(s.get("tick", 0)), avg_rtt_ms()])
		if _quick and snapshots >= 20:
			print("[smoke] PASS (quick): WELCOME + %d снимков" % snapshots)
			_tree.call("_exit", 0)

	func on_result(payload: PackedByteArray) -> void:
		var r: Dictionary = ArenaProtocol.decode_result(payload)
		print("[smoke] PASS: RESULT получен | победила команда %d | %.1f с | тиков %d | снимков %d | средний RTT ~%.0f мс" % [
			int(r.get("winner_team", -1)), float(int(r.get("duration_sec", 0))),
			int(r.get("ticks", 0)), snapshots, avg_rtt_ms()])
		_tree.call("_exit", 0)

func _initialize() -> void:
	_opts = _parse_args()
	_ticket = str(_opts.get("ticket", "SMOKETICKET01"))
	# Сторожевой таймер ставим ДО подключения: любая ошибка старта завершит процесс.
	create_timer(float(_opts.get("timeout_sec", 150.0))).timeout.connect(_on_timeout)
	# Подключение откладываем на следующий кадр: в _initialize корень ещё
	# не в дереве и get_multiplayer() возвращает null.
	create_timer(0.1).timeout.connect(_start_connection)

func _parse_args() -> Dictionary:
	var opts: Dictionary = {
		"host": "127.0.0.1", "port": ArenaConstants.DEFAULT_PORT,
		"ticket": "SMOKETICKET01", "timeout_sec": 150.0, "quick": false,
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
		elif a == "--quick":
			opts["quick"] = true
	return opts

func _start_connection() -> void:
	var host: String = str(_opts.get("host", "127.0.0.1"))
	var port: int = int(_opts.get("port", ArenaConstants.DEFAULT_PORT))
	var peer := ENetMultiplayerPeer.new()
	var err: int = peer.create_client(host, port)
	if err != OK:
		print("[smoke] FAIL: create_client, код %d" % err)
		quit(2)
		return
	_net = ArenaNet.new()
	_net.name = "Net"
	root.add_child(_net)
	_net.client_logic = SmokeHandler.new(self, bool(_opts.get("quick", false)))
	var mp: MultiplayerAPI = _net.get_multiplayer()
	mp.multiplayer_peer = peer
	mp.connected_to_server.connect(_on_connected)
	mp.connection_failed.connect(_on_failed)
	mp.server_disconnected.connect(_on_server_down)
	print("[smoke] подключаюсь к %s:%d" % [host, port])
	_arm_send()

func _arm_send() -> void:
	create_timer(INPUT_INTERVAL).timeout.connect(_send_input)

func _send_input() -> void:
	if _net == null:
		return
	var handler: SmokeHandler = _net.client_logic as SmokeHandler
	if handler != null and handler.welcomed:
		_seq += 1
		handler.note_sent(_seq)
		_net.submit_inputs.rpc(ArenaProtocol.encode_input(_seq, Vector2.ZERO, ArenaConstants.SKILL_NONE, Vector2.ZERO))
	_arm_send()

func _on_connected() -> void:
	_net.hello.rpc(ArenaProtocol.encode_hello(ArenaConstants.PROTO_VERSION, _ticket))
	print("[smoke] соединено, отправляю билет")

# ---------- служебное ----------

## Единственная точка выхода: первый код выигрывает — обрыв связи после
## RESULT не должен перебить PASS-код ревью-логики.
func _exit(code: int) -> void:
	if _exit_code != -1:
		return
	_exit_code = code
	quit(code)

func _on_failed() -> void:
	print("[smoke] FAIL: сервер не принял соединение")
	_exit(2)

func _on_server_down() -> void:
	print("[smoke] FAIL: сервер оборвал связь до итога матча")
	_exit(1)

func _on_timeout() -> void:
	var handler: SmokeHandler = null
	if _net != null and _net.client_logic != null:
		handler = _net.client_logic as SmokeHandler
	var welcomed: bool = handler != null and handler.welcomed
	var snaps: int = handler.snapshots if handler != null else 0
	print("[smoke] FAIL: таймаут (welcome=%s, снимков=%d)" % [str(welcomed), snaps])
	_exit(1)
