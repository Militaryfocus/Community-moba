class_name ArenaGameServer
extends ArenaServerHandler

## Авторитетный сервер матча этапа 0. Фиксированный тик 30 Гц
## (physics_ticks_per_second=30 в project.godot), снимки каждые 2 тика (15 Гц).
## Клиент присылает только ввод; сервер валидирует его (клэмп направления,
## границы номера ввода, допустимые значения умения) и сам считает всю
## симуляцию через ArenaSim. Бот проходит через тот же ввод, что и человек.
## Матч: один человек против бота, победа по разрушению Ядра; после итога
## процесс завершается (в ТЗ: один процесс на матч).
## Наследует ArenaServerHandler (scripts/shared/server_handler.gd) — контракт
## on_hello/on_inputs для net.server_logic проверяется компилятором (блокер 3
## ревью PR #8).

signal match_over(payload: Dictionary)
## Матч начался (первый корректный HELLO): с этого момента идут часы матча.
signal match_started

const MAX_HUMANS: int = ArenaConstants.MAX_CLIENTS
const INPUT_QUEUE_MAX: int = 32
const TICK_STEPS_MAX: int = 64
const KICK_GRACE_FRAMES: int = 2

var _net: ArenaNet = null
var _sim: ArenaSim = null
var _cfg_map: Dictionary = {}
var _cfg_hero: Dictionary = {}
var _cfg_core: Dictionary = {}
var _cfg_bot: Dictionary = {}
var _cfg_signals: Dictionary = {}
var _team_signals: ArenaTeamSignals = null
var _port: int = ArenaConstants.DEFAULT_PORT
var _sim_speed: float = 1.0
var _require_ticket: bool = true
var _match_seed: int = 0
## Режим: "1v1" (сеть, как раньше) или "5v5" (игрок + 4 бота против 5 ботов, решение №19).
var _mode: String = "1v1"
var _player_hero: String = ""
var _local: bool = false
var _lineup: Array[Dictionary] = []
var _bot_ids: Array[int] = []
## Состояние ботов матча (гистерезис отступления, вид команды на тик) — у экземпляра.
var _brain: ArenaBotAI = ArenaBotAI.new()
## Замер производительности сервера: тиков симуляции и затраченные микросекунды.
var perf_ticks: int = 0
var perf_usec: int = 0

var _phase: String = "waiting"  # waiting | running | over
var _tick: int = 0
var _acc: float = 0.0
var _humans: Dictionary = {}        # peer_id -> {"hero_id", "queue", "last_seq", "last_move", "last_aim"}
var _used_tickets: Dictionary = {}  # одноразовые билеты этапа 0 (в памяти процесса)
var _pending_kicks: Array[Dictionary] = []
var _over_reported: bool = false
var _ticks_since_snap: int = 0

func configure(net_node: ArenaNet, opts: Dictionary) -> void:
	_net = net_node
	_port = int(opts.get("port", ArenaConstants.DEFAULT_PORT))
	_sim_speed = maxf(1.0, float(opts.get("sim_speed", 1.0)))
	_require_ticket = bool(opts.get("require_ticket", true))
	_match_seed = int(opts.get("seed", 0))
	_mode = str(opts.get("mode", "1v1"))
	_player_hero = str(opts.get("player_hero", ""))
	_local = bool(opts.get("local", false))
	if _mode == "training" and not _local:
		_mode = "1v1"
	if _match_seed <= 0:
		_match_seed = int(Time.get_unix_time_from_system()) % 1000000
	_load_configs()

func _load_configs() -> void:
	_cfg_map = _load_json("res://data/balance/map.json")
	_cfg_hero = _load_json("res://data/balance/hero_iskra.json")
	_cfg_core = _load_json("res://data/balance/core.json")
	_cfg_bot = _load_json("res://data/balance/bot.json")
	_cfg_signals = _load_json("res://data/balance/team_signals.json")
	if _mode != "training":
		_cfg_map["recall"] = _load_json("res://data/balance/recall.json")
		_cfg_map["economy"] = _load_json("res://data/balance/economy.json")
		_cfg_map["items"] = _load_json("res://data/balance/items.json")
		_cfg_map["upgrades"] = _load_json("res://data/balance/upgrades.json")
		_cfg_map["control"] = _load_json("res://data/balance/control.json")
	# Волны крипов (решение Богдана №9): конфиг опционален — нет файла, нет крипов.
	var creep_cfg: Dictionary = _load_json("res://data/balance/creep.json")
	if not creep_cfg.is_empty():
		_cfg_map["creeps"] = creep_cfg
	# Башни стреляют (MAP.md, решение №10): нет файла — башни только препятствия.
	var tower_cfg: Dictionary = _load_json("res://data/balance/tower.json")
	if not tower_cfg.is_empty():
		_cfg_map["tower"] = tower_cfg
	# Страж — нейтральный босс (MAP.md): нет файла — Страж только препятствие.
	var strazh_cfg: Dictionary = _load_json("res://data/balance/strazh.json")
	if not strazh_cfg.is_empty():
		_cfg_map["strazh_boss"] = strazh_cfg
	var river_cfg: Dictionary = _load_json("res://data/balance/river_spirit.json")
	if not river_cfg.is_empty():
		_cfg_map["river_spirit"] = river_cfg
	# Опыт и уровни (dev12): нет файла — все герои на 1 уровне, возрождение из map.json.
	var prog_cfg: Dictionary = _load_json("res://data/balance/progression.json")
	_cfg_map["bounty"] = _load_json("res://data/balance/bounty.json")
	if not prog_cfg.is_empty():
		_cfg_map["progression"] = prog_cfg
	if _cfg_map.is_empty() or _cfg_hero.is_empty() or _cfg_core.is_empty() or _cfg_bot.is_empty():
		push_error("[srv] не удалось загрузить конфиги баланса из data/balance")
		set_physics_process(false)

func _load_json(path: String) -> Dictionary:
	var parsed: Variant = JSON.parse_string(FileAccess.get_file_as_string(path))
	if parsed is Dictionary:
		return parsed
	return {}

func _ready() -> void:
	if _local:
		print("[srv] офлайн-матч в процессе клиента | режим %s | герой %s | сид %d" % [_mode, _player_hero, _match_seed])
		return
	var peer := ENetMultiplayerPeer.new()
	var err: int = peer.create_server(_port, MAX_HUMANS + 2)
	if err != OK:
		push_error("[srv] не удалось занять порт %d, код %d" % [_port, err])
		set_physics_process(false)
		return
	multiplayer.multiplayer_peer = peer
	multiplayer.peer_connected.connect(_on_peer_connected)
	multiplayer.peer_disconnected.connect(_on_peer_disconnected)
	print("[srv] ENet на порту %d | тик %d Гц | снимки %d Гц | сид %d | скорость x%.1f | билет %s" % [
		_port, ArenaConstants.TICK_RATE,
		ArenaConstants.TICK_RATE / ArenaConstants.SNAPSHOT_EVERY_TICKS,
		_match_seed, _sim_speed,
		"обязателен" if _require_ticket else "не обязателен",
	])

func _physics_process(delta: float) -> void:
	_acc += delta * _sim_speed
	var steps: int = 0
	while _acc >= ArenaConstants.TICK_DT and steps < TICK_STEPS_MAX:
		_acc -= ArenaConstants.TICK_DT
		steps += 1
		server_tick()
	# Ревью PR #8: «долг» тиков ограничен, иначе на слабой машине _acc копится
	# без предела — каждый кадр гонит TICK_STEPS_MAX тиков и всё равно не догоняет
	# (спираль смерти). Предел позволяет догонять: 64 тика за кадр — больше,
	# чем 30 тиков, которые набираются за тот же кадр в реальном времени.
	_acc = minf(_acc, ArenaConstants.TICK_DT * float(TICK_STEPS_MAX))
	# Снимки: не чаще одного на физический кадр и не реже каждых
	# SNAPSHOT_EVERY_TICKS тиков симуляции (при ускорении x60 это 30 пакетов/с,
	# а не сотни за кадр).
	_ticks_since_snap += steps
	if _phase == "running" and _ticks_since_snap >= ArenaConstants.SNAPSHOT_EVERY_TICKS:
		_ticks_since_snap = 0
		_send_snapshots()

## Один тик симуляции. Вызывается и напрямую тестами.
func server_tick() -> void:
	_flush_kicks()
	if _phase != "running" or _sim == null:
		return
	_tick += 1
	var inputs: Array = []
	for peer_id: int in _humans.keys():
		var inp: Dictionary = _next_human_input(peer_id)
		# Источник участника записан в авторитетном тике, не принят из INPUT.
		inp["human_controlled"] = true
		inputs.append(inp)
	var t0: int = Time.get_ticks_usec()
	if _team_signals != null:
		for ping: Dictionary in _brain.team_signal_pings(_sim, _bot_ids, _cfg_bot):
			_admit_bot_ping(ping)
	for bot_id: int in _bot_ids:
		_sim.bot_shop(bot_id)
		_sim.bot_skill_upgrade(bot_id, _tick)
		inputs.append(_bot_input_for(bot_id))
	_sim.tick(inputs)
	perf_usec += Time.get_ticks_usec() - t0
	perf_ticks += 1
	if _sim.is_finished():
		_finish(_sim.get_winner_team())

# ---------- RPC-обработчики (вызывает ArenaNet) ----------

func on_hello(peer_id: int, payload: PackedByteArray) -> void:
	# Ревью PR #8 (блокер 2): повторный HELLO от уже вошедшего пира — это ретрай
	# reliable-пакета, а не попытка второго входа. Отвечаем тем же WELCOME
	# и не трогаем матч (кик здесь ронял матч: disconnect -> победа бота).
	if _humans.has(peer_id):
		_send_welcome(peer_id, true)
		return
	var hello: Dictionary = ArenaProtocol.decode_hello(payload)
	if str(hello.get("proto", "")) != ArenaConstants.PROTO_VERSION:
		_kick(peer_id, "версия протокола: ожидалась %s" % ArenaConstants.PROTO_VERSION)
		return
	# Ревью PR #8: все отказы, кроме билета, проверяем ДО ArenaTicketStub.take,
	# чтобы одноразовый билет не сгорал на отказе «сервер занят» или «матч завершён».
	if _humans.size() >= MAX_HUMANS:
		_kick(peer_id, "сервер занят: прототип держит одного человека")
		return
	if _phase == "over":
		_kick(peer_id, "матч завершён, сервер выключается")
		return
	var ticket: String = str(hello.get("ticket", ""))
	if _require_ticket:
		if not ArenaTicketStub.is_well_formed(ticket):
			_kick(peer_id, "билет не распознан: нужно 8..64 символа A-Za-z0-9_-")
			return
		if not ArenaTicketStub.take(_used_tickets, ticket):
			_kick(peer_id, "билет уже использован (одноразовый)")
			return
	if _phase == "waiting":
		_start_match()
	_humans[peer_id] = {
		"hero_id": ArenaConstants.ENTITY_PLAYER_HERO,
		"queue": [],
		"last_seq": 0,
		"last_enq_seq": 0,
		"last_move": Vector2.ZERO,
		"last_aim": Vector2.ZERO,
	}
	# Ревью PR #8 (блокер 2): успешный вход отменяет отложенные кики этого пира.
	# Иначе кик от прошлого отказа (его HELLO отклонили, а новый принят до конца
	# льготного окна) сработает в _flush_kicks и сбросит вошедшего игрока.
	_cancel_kicks(peer_id)
	_send_welcome(peer_id, true)
	print("[srv] игрок %d вошёл (билет ок) — матч пошёл" % peer_id)

func on_inputs(peer_id: int, payload: PackedByteArray) -> void:
	if not _humans.has(peer_id) or _phase != "running":
		return
	var inp: Dictionary = ArenaProtocol.decode_input(payload)
	if inp.is_empty():
		return
	var h: Dictionary = _humans[peer_id]
	var seq: int = int(inp.get("seq", 0))
	# Ревью PR #8 (п.2): дубликат/ретрансляция отсекается по номеру постановки в
	# очередь (last_enq_seq), иначе два пакета одного тика вне порядка уводят
	# last_seq назад и подтверждение ввода клиенту ломается. last_seq двигается
	# только при извлечении из очереди и растёт строго.
	if seq <= int(h.get("last_enq_seq", 0)):
		return
	# Ревью PR #8 (п.1): из байтового протокола NaN/inf прийти не может
	# (ArenaProtocol._get_i8_unit выдаёт значения строго в [-1, 1]), проверка —
	# защита в глубину на случай будущего транспорта. Бракуем весь пакет.
	var mv: Vector2 = inp.get("move", Vector2.ZERO)
	var am: Vector2 = inp.get("aim", Vector2.ZERO)
	if not (Vector2(mv).is_finite() and Vector2(am).is_finite()):
		return
	# сервер авторитетен: клэмпим ввод до допустимых значений
	inp["move"] = Vector2(mv).limit_length(1.0)
	inp["aim"] = Vector2(am).limit_length(1.0)
	var cast: int = clampi(int(inp.get("cast", ArenaConstants.SKILL_NONE)), ArenaConstants.SKILL_NONE, ArenaConstants.SKILL_COUNT)
	inp["cast"] = cast
	var queue: Array = h.get("queue", [])
	queue.append(inp)
	if queue.size() > INPUT_QUEUE_MAX:
		queue.pop_front()
	h["last_enq_seq"] = seq
	h["queue"] = queue
	if _team_signals != null:
		_handle_signal_request(h, inp.get("team_signal", {}))

# ---------- внутренности ----------

## Bot objective warnings are team calls too: allies react to them like to a human call.
## If the preferred sender is on cooldown, the next living bot of the team sends it,
## so an already-announced warning is not silently lost.
func _admit_bot_ping(ping: Dictionary) -> void:
	var team := int(ping.team)
	var senders: Array[int] = [int(ping.sender)]
	for id: int in _bot_ids:
		if not senders.has(id):
			senders.append(id)
	for id: int in senders:
		var sender: Dictionary = _sim.get_entity_view(id)
		if sender.is_empty() or int(sender.team) != team or not bool(sender.alive):
			continue
		if _team_signals.admit(sender, int(ping.kind), ping.pos, _tick):
			# Objective warnings rally allies; an automatic "enemy missing" stays a marker
			# (15 s of lane-wide caution from every vision loss stalls late games).
			if int(ping.kind) == ArenaTeamSignalWire.ATTACK:
				# Only bots already near the objective rally; lane pushers are not pulled back.
				var rally: float = float((_cfg_bot.get("team_signals", {}) as Dictionary).get("auto_rally_radius", INF))
				_team_signals.record_reactions(_brain.accept_team_signal(_sim, _bot_ids, _cfg_bot, team, int(ping.kind), ping.pos, rally))
			return

## Request serials grow by one per tap; a forged huge serial must not lock out later taps.
## The client never resets its counter, so a repeated WELCOME cannot reuse acked serials.
const SIGNAL_SERIAL_WINDOW: int = 64

func _handle_signal_request(h: Dictionary, request: Dictionary) -> void:
	if request.is_empty():
		return
	var request_id := int(request.serial)
	# The first request of a connection adopts the client's counter (a reconnecting
	# client keeps counting); after that only ack+1..ack+window is accepted.
	if h.has("signal_ack"):
		var ack := int(h.signal_ack)
		if request_id <= ack or request_id > ack + SIGNAL_SERIAL_WINDOW:
			return
	elif request_id <= 0:
		return
	# A retry of a rejected request must not come alive at the end of cooldown.
	h["signal_ack"] = request_id
	var hero := _sim.get_entity_view(int(h.hero_id))
	var kind := int(request.kind)
	var pos: Vector2 = request.pos
	if _team_signals.admit(hero, kind, pos, _tick):
		_team_signals.record_reactions(_brain.accept_team_signal(_sim, _bot_ids, _cfg_bot, int(hero.team), kind, pos))

func team_signal_stats() -> Dictionary:
	if _team_signals == null:
		return {}
	var result := _team_signals.stats()
	result["arrivals"] = _brain.team_signal_arrivals()
	return result


## Ввод человека на тик: съедаем всю накопленную очередь, между пакетами держим
## последнее направление (ввод шлётся 30 раз в секунду). Направление — из
## последнего пакета, а каст — из любого пакета очереди: ввод идёт по
## unreliable_ordered и за один тик может прийти несколько пакетов, нажатие
## умения в раннем пакете не должно пропадать (ревью PR #8, блокер 1).
## Из нескольких кастов очереди берётся первый ГОТОВЫЙ (перезарядка 0):
## ранний каст умения на перезарядке не глушит поздний допустимый каст
## другого умения. Если готовых нет — первый каст (сим его просто отбросит).
func _next_human_input(peer_id: int) -> Dictionary:
	var h: Dictionary = _humans[peer_id]
	var inp: Dictionary = {}
	var hero_id: int = int(h.get("hero_id", ArenaConstants.ENTITY_PLAYER_HERO))
	var queued_cast: int = ArenaConstants.SKILL_NONE
	var queued_aim: Vector2 = Vector2.ZERO
	var queued_ready: bool = false
	var queued_aimed: bool = false
	var queued_attack: bool = false
	var blessing_route: int = -1
	var queued_recall := false
	var queue: Array = h.get("queue", [])
	while not queue.is_empty():
		inp = queue.pop_front()
		h["last_seq"] = int(inp.get("seq", 0))
		var upgrade: Dictionary = inp.get("skill_upgrade", {})
		if _sim != null and not upgrade.is_empty():
			_sim.choose_skill_upgrade(hero_id, int(upgrade.level), int(upgrade.choice), _tick)
		var purchase: Dictionary = inp.get("purchase", {})
		var serial := int(purchase.get("serial", 0))
		if _sim != null and _sim.economy.enabled and serial > int(h.get("purchase_ack", 0)):
			h["purchase_ack"] = serial
			h["purchase_success"] = _sim.buy_equipment(hero_id, int(purchase.item))
		queued_attack = queued_attack or bool(inp.get("attack", false))
		queued_recall = queued_recall or bool(inp.get("recall", false))
		if blessing_route < 0:
			blessing_route = int(inp.get("blessing_route", -1))
		var cast: int = int(inp.get("cast", ArenaConstants.SKILL_NONE))
		if cast == ArenaConstants.SKILL_NONE or queued_ready:
			continue
		# Симуляция сначала уменьшает перезарядки на TICK_DT, потом применяет каст —
		# умение, которое дозарядится в этом же тике, считается готовым.
		var ready: bool = _sim == null or maxf(0.0, _sim.get_skill_cd(hero_id, cast - 1) - ArenaConstants.TICK_DT) <= 0.0
		if queued_cast == ArenaConstants.SKILL_NONE or ready:
			queued_cast = cast
			queued_aim = Vector2(inp.get("aim", Vector2.ZERO))
			queued_ready = ready
			queued_aimed = bool(inp.get("aimed", false))
	if inp.is_empty():
		inp = {
			"seq": int(h.get("last_seq", 0)),
			"move": h.get("last_move", Vector2.ZERO),
			"cast": ArenaConstants.SKILL_NONE,
			"aim": h.get("last_aim", Vector2.ZERO),
			"attack": bool(h.get("last_attack", false)) and _tick - int(h.get("last_received_tick", -1000)) <= int(round(ArenaConstants.ATTACK_HOLD_SEC / ArenaConstants.TICK_DT)),
		}
	else:
		h["last_move"] = inp.get("move", Vector2.ZERO)
		h["last_aim"] = inp.get("aim", Vector2.ZERO)
		h["last_attack"] = bool(inp.get("attack", false))
		h["last_received_tick"] = _tick
		# A quick tap followed by a release within the same tick still attacks once.
		inp["attack"] = queued_attack
	if queued_cast != ArenaConstants.SKILL_NONE:
		# Каст из очереди этого тика сильнее отсутствия каста в последнем пакете.
		inp["cast"] = queued_cast
		inp["aim"] = queued_aim
		inp["aimed"] = queued_aimed
	if blessing_route >= 0:
		inp["blessing_route"] = blessing_route
	else:
		inp.erase("blessing_route")
	if queued_recall:
		inp["recall"] = true
	inp["id"] = hero_id
	return inp

func _bot_input() -> Dictionary:
	return _bot_input_for(ArenaConstants.ENTITY_BOT_HERO)

func _bot_input_for(bot_id: int) -> Dictionary:
	var bi: Dictionary = _brain.decide(_sim, bot_id, _cfg_bot, _sim.hero_cfg_of(bot_id), _bot_ids)
	bi["id"] = bot_id
	bi["seq"] = _tick
	return bi

func _send_snapshots() -> void:
	var by_team: Dictionary[int, Dictionary] = {}
	for peer_id: int in _humans.keys():
		var h: Dictionary = _humans[peer_id]
		var hero: Dictionary = _sim.get_entity_view(int(h.get("hero_id", 0)))
		# Ревью live1 п.1: без героя (реконнект, гонка входа) клиент не должен замирать —
		# снимок идёт с видимостью команды игрока по умолчанию.
		var team: int = int(hero.team) if not hero.is_empty() else ArenaConstants.TEAM_PLAYER
		if not by_team.has(team):
			by_team[team] = _sim.get_state_for_team(team)
		var st: Dictionary = by_team[team]
		var cds := PackedFloat32Array()
		for i: int in ArenaConstants.SKILL_COUNT:
			cds.append(_sim.get_skill_cd(int(h.get("hero_id", 0)), i))
		var snap: Dictionary = {
			"own_skill_cds": cds,
			"tick": _tick,
			"last_input_seq": int(h.get("last_seq", 0)),
			"entities": st.entities,
			"projectiles": st.projectiles,
			"score": st.score,
			"guardian_t": st.guardian_t,
			"blessing": st.get("blessing", []),
			"guardian_windup_end": st.get("guardian_windup_end", 0),
			"telegraphs": st.telegraphs,
			"combat_events": st.combat_events,
			"sound_events": st.sound_events,
			"bounty_events": st.bounty_events,
		}
		if _team_signals != null:
			snap["team_signals"] = _team_signals.for_team(team, _tick)
			snap["team_signal_ack"] = int(h.get("signal_ack", 0))
			snap["team_signal_ready_tick"] = _team_signals.ready_tick(int(h.hero_id))
		if not hero.is_empty() and _sim.upgrades.enabled:
			snap["own_upgrade"] = _sim.upgrades.offer(int(h.hero_id))
			var team_upgrades: Array[Dictionary] = []
			for hero_id: int in _sim.hero_ids():
				if int(_sim.get_entity_view(hero_id).get("team", -1)) != team:
					continue
				var picks := _sim.upgrades.choices(hero_id)
				if not picks.is_empty():
					team_upgrades.append({"id": hero_id, "picks": picks})
			snap["team_upgrades"] = team_upgrades
		if not hero.is_empty() and _sim.economy.enabled:
			snap["own_shop"] = {
				"gold": _sim.economy.gold(int(h.hero_id)),
				"available": _sim.shop_available(int(h.hero_id)),
				"ack": int(h.get("purchase_ack", 0)),
				"success": bool(h.get("purchase_success", false)),
			}
			var gear: Array[Dictionary] = []
			for visible: Dictionary in st.entities:
				if int(visible.kind) != ArenaConstants.KIND_HERO:
					continue
				var items := _sim.economy.slots(int(visible.id))
				if not items.is_empty():
					gear.append({"id": int(visible.id), "items": items})
			snap["equipment"] = gear
		if _sim.recall_enabled():
			snap["own_recall"] = _sim.recall_state(int(h.hero_id))
			var active: Array[Dictionary] = []
			for visible: Dictionary in st.entities:
				if int(visible.kind) != ArenaConstants.KIND_HERO or not bool(visible.alive):
					continue
				var until := _sim.recall_active_until(int(visible.id))
				if until > 0:
					active.append({"id": int(visible.id), "until": until})
			snap["active_recalls"] = active
		# Private progression of the local recipient, never added to shared team rows.
		if not hero.is_empty() and _sim.progression_enabled():
			var level: int = int(hero.level)
			var floor_xp: float = _sim.xp_for_level(level)
			var next_xp: float = _sim.xp_for_level(level + 1)
			snap["own_xp_progress"] = 1.0 if level >= _sim.max_level() else clampf(
				inverse_lerp(floor_xp, next_xp, _sim.hero_xp(int(hero.id))), 0.0, 1.0)
		_net.send_snapshot(peer_id, ArenaProtocol.encode_snapshot(snap))

func _start_match() -> void:
	_sim = ArenaPracticeSim.new() if _mode == "training" and _local else ArenaSim.new()
	_brain = ArenaBotAI.new()
	_bot_ids = [ArenaConstants.ENTITY_BOT_HERO]
	var cfg_map: Dictionary = _cfg_map
	if _sim is ArenaPracticeSim:
		var choice := _player_hero if ArenaHeroRoster.order().has(_player_hero) else ArenaHeroRoster.default_player()
		var dummy := ArenaHeroRoster.default_player()
		_lineup.assign([
			{"id": ArenaConstants.ENTITY_PLAYER_HERO, "team": ArenaConstants.TEAM_PLAYER, "slot": 0, "hero_id": choice, "hero": ArenaHeroRoster.load_hero(choice)},
			{"id": ArenaConstants.ENTITY_BOT_HERO, "team": ArenaConstants.TEAM_BOT, "slot": 0, "hero_id": dummy, "hero": ArenaHeroRoster.load_hero(dummy)},
		])
		cfg_map = _cfg_map.duplicate()
		cfg_map["lineup"] = _lineup
		_bot_ids.clear()
	elif _mode == "5v5":
		_lineup = ArenaHeroRoster.lineup_5v5(_player_hero, _match_seed)
		cfg_map = _cfg_map.duplicate()
		cfg_map["lineup"] = _lineup
		_bot_ids.clear()
		for row: Dictionary in _lineup:
			if bool(row.get("bot", true)):
				_bot_ids.append(int(row.id))
	_sim.setup(cfg_map, _cfg_hero, _cfg_core, _match_seed)
	_team_signals = null
	if _mode == "5v5" and not _cfg_signals.is_empty():
		_team_signals = ArenaTeamSignals.new()
		_team_signals.setup(_cfg_signals, cfg_map)
	_phase = "running"
	_ticks_since_snap = 0
	match_started.emit()

## This is a local object reference; no RPC path exposes practice controls.
func practice() -> ArenaPracticeSim:
	return _sim as ArenaPracticeSim

## Завершение матча: победа по ядру или уход игрока (тогда побеждает бот).
func _finish(winner_team: int) -> void:
	if _over_reported:
		return
	_over_reported = true
	_phase = "over"
	var result: Dictionary = _sim.get_result()
	result["winner_team"] = winner_team
	print("[srv] матч окончен: победила команда %d, %.1f с симуляции, тиков %d" % [
		winner_team, float(int(result.get("duration_sec", 0))), int(result.get("ticks", 0))])
	for peer_id: int in _humans.keys():
		_net.send_result(peer_id, ArenaProtocol.encode_result(result))
	match_over.emit(result)

func _on_peer_connected(peer_id: int) -> void:
	print("[srv] подключился peer %d, жду hello с билетом" % peer_id)

func _on_peer_disconnected(peer_id: int) -> void:
	if not _humans.has(peer_id):
		return
	_humans.erase(peer_id)
	print("[srv] игрок %d отключился" % peer_id)
	if _phase == "running":
		_finish(ArenaConstants.TEAM_BOT)

## WELCOME пиру. Без сети (_net == null, белые тесты) молча ничего не шлёт.
func _send_welcome(peer_id: int, ok: bool) -> void:
	if _net == null:
		return
	if ok:
		var roster: Array = []
		for row: Dictionary in _lineup:
			roster.append({"id": row.id, "team": row.team, "slot": row.slot, "hero_id": row.hero_id})
		_net.send_welcome(peer_id, ArenaProtocol.encode_welcome(true, _match_seed, ArenaConstants.ENTITY_PLAYER_HERO, roster))
	else:
		_net.send_welcome(peer_id, ArenaProtocol.encode_welcome(false, 0, 0))

## Снимает отложенные кики пира (вход принят — старый кик уже не нужен).
func _cancel_kicks(peer_id: int) -> void:
	var keep: Array[Dictionary] = []
	for k: Dictionary in _pending_kicks:
		if int(k.get("id", 0)) != peer_id:
			keep.append(k)
	_pending_kicks = keep

## Состав 5 на 5 (пусто в 1 на 1) — клиент офлайн-матча берёт его для своей симуляции.
func lineup() -> Array[Dictionary]:
	return _lineup

func brain() -> ArenaBotAI:
	return _brain

func sim() -> ArenaSim:
	return _sim

## Средняя стоимость тика симуляции с ботами, мкс.
func avg_tick_usec() -> float:
	return float(perf_usec) / maxf(1.0, float(perf_ticks))

## Потолок длительности матча из конфига, секунды (для таймаута run_server).
func get_max_match_sec() -> float:
	return float(_cfg_map.get("max_match_sec", 900.0))

func _kick(peer_id: int, reason: String) -> void:
	print("[srv] отказ %d: %s" % [peer_id, reason])
	_send_welcome(peer_id, false)
	_pending_kicks.append({"id": peer_id, "grace": KICK_GRACE_FRAMES})

## Отключение отброшенных пиров с задержкой на флеш reliable-пакетов.
func _flush_kicks() -> void:
	var keep: Array[Dictionary] = []
	for k: Dictionary in _pending_kicks:
		var grace: int = int(k.get("grace", 0)) - 1
		if grace <= 0:
			var mp_peer: MultiplayerPeer = multiplayer.multiplayer_peer
			if mp_peer != null and not _local:
				mp_peer.disconnect_peer(int(k.get("id", 0)), true)
		else:
			k["grace"] = grace
			keep.append(k)
	_pending_kicks = keep
