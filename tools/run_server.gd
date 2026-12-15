extends SceneTree

## Headless-запуск авторитетного сервера матча (этап 0: один процесс на матч):
##   godot --headless --path . --import
##   godot --headless --path . --script res://tools/run_server.gd -- --server \
##       [--port=7777] [--sim-speed=1] [--allow-no-ticket] [--seed=42] [--timeout-sec=N]
## После итога матча сервер печатает результат и выходит с кодом 0.
## Код 1 — таймаут (матч не дошёл до конца), 2 — ошибка конфигурации.

## Запас к max_match_sec для таймаута по умолчанию, секунды.
const TIMEOUT_MARGIN_SEC: float = 60.0
## Сколько ждать первого игрока, если --timeout-sec не задан, секунды.
const WAIT_SEC: float = 600.0

var _finished: bool = false
var _match_started: bool = false
var _match_budget_sec: float = 0.0

func _initialize() -> void:
	var opts: Dictionary = _parse_args()
	if opts.is_empty():
		return  # мусорный аргумент: quit(2) уже вызван, настройку прерываем
	if not bool(opts.get("server", false)):
		print("[run_server] укажите --server: godot --headless --path . --script res://tools/run_server.gd -- --server --port=7777")
		quit(2)
		return
	if not _check_balance():
		quit(2)
		return
	var net: ArenaNet = ArenaNet.new()
	net.name = "Net"
	root.add_child(net)
	var server: ArenaGameServer = ArenaGameServer.new()
	server.name = "ServerLogic"
	root.add_child(server)
	net.server_logic = server
	server.configure(net, opts)
	server.match_over.connect(_on_match_over)
	# Ревью PR #8 (блокер 3): таймаут по умолчанию выводится из max_match_sec
	# (матч идёт до 900 с). Часы матча стартуют с первого HELLO, а не с запуска
	# процесса (ревью Bugbot PR #18), поэтому по умолчанию два сторожа:
	#  1) ожидание игрока: WAIT_SEC с запуска, пока матч не начался;
	#  2) матч: max_match_sec / sim-speed + запас с момента match_started.
	# Явный --timeout-sec — один сторож на весь процесс с запуска, как раньше.
	var timeout_sec: float = float(opts.get("timeout_sec", -1.0))
	if timeout_sec > 0.0:
		create_timer(timeout_sec).timeout.connect(_on_timeout)
		print("[run_server] сервер поднят, таймаут %.0f с (явный, с запуска)" % timeout_sec)
	else:
		_match_budget_sec = server.get_max_match_sec() / maxf(1.0, float(opts.get("sim_speed", 1.0))) + TIMEOUT_MARGIN_SEC
		create_timer(WAIT_SEC).timeout.connect(_on_wait_timeout)
		server.match_started.connect(_on_match_started)
		print("[run_server] сервер поднят: ждём игрока до %.0f с, затем матч до %.0f с" % [WAIT_SEC, _match_budget_sec])

func _on_match_started() -> void:
	_match_started = true
	create_timer(_match_budget_sec).timeout.connect(_on_timeout)

func _on_wait_timeout() -> void:
	if _match_started:
		return
	_on_timeout()

func _parse_args() -> Dictionary:
	var opts: Dictionary = {
		"server": false, "allow_no_ticket": false,
		"port": ArenaConstants.DEFAULT_PORT, "sim_speed": 1.0,
		"seed": 0, "timeout_sec": -1.0, "require_ticket": true,
	}
	for a in OS.get_cmdline_user_args():
		if a == "--server":
			opts["server"] = true
		elif a == "--allow-no-ticket":
			opts["allow_no_ticket"] = true
		elif a.begins_with("--port="):
			var port_v: Variant = _num(a.get_slice("=", 1), true)
			if port_v == null:
				return _bad_arg(a)
			# Ревью п.4: порт только из рабочего диапазона, иначе код 2.
			opts["port"] = clampi(int(port_v), 1024, 65535)
		elif a.begins_with("--sim-speed="):
			var speed_v: Variant = _num(a.get_slice("=", 1), false)
			if speed_v == null:
				return _bad_arg(a)
			opts["sim_speed"] = clampf(float(speed_v), 1.0, 120.0)
		elif a.begins_with("--seed="):
			var seed_v: Variant = _num(a.get_slice("=", 1), true)
			if seed_v == null:
				return _bad_arg(a)
			opts["seed"] = int(seed_v)
		elif a.begins_with("--timeout-sec="):
			var timeout_v: Variant = _num(a.get_slice("=", 1), false)
			if timeout_v == null:
				return _bad_arg(a)
			opts["timeout_sec"] = clampf(float(timeout_v), 5.0, 3600.0)
	opts["require_ticket"] = not bool(opts.get("allow_no_ticket", false))
	return opts

## Число из аргумента; null — мусор (ревью п.4: мусорный ввод = код 2).
func _num(raw: String, integer: bool) -> Variant:
	var ok: bool = raw.is_valid_int() if integer else raw.is_valid_float()
	if not ok:
		return null
	return int(raw) if integer else float(raw)

func _bad_arg(arg: String) -> Dictionary:
	print("[run_server] FAIL: мусорное значение аргумента %s (код 2)" % arg)
	quit(2)
	return {}

func _check_balance() -> bool:
	for p: String in [
		"res://data/balance/map.json",
		"res://data/balance/hero_iskra.json",
		"res://data/balance/core.json",
		"res://data/balance/bot.json",
	]:
		var parsed: Variant = JSON.parse_string(FileAccess.get_file_as_string(p))
		if not (parsed is Dictionary) or (parsed as Dictionary).is_empty():
			push_error("[run_server] плохой или пустой конфиг: %s" % p)
			return false
	return true

func _on_match_over(payload: Dictionary) -> void:
	if _finished:
		return
	_finished = true
	print("[run_server] матч окончен: победила команда %d, тиков %d — выключаюсь" % [
		int(payload.get("winner_team", -1)), int(payload.get("ticks", 0))])
	# пауза, чтобы reliable-пакет с итогом дошёл клиенту, даже если тот отстаёт на ускоренном матче (dev12: матч до 20 мин)
	create_timer(3.0).timeout.connect(quit.bind(0))

func _on_timeout() -> void:
	if _finished:
		return
	_finished = true
	print("[run_server] FAIL: таймаут, матч не дошёл до итога")
	quit(1)
