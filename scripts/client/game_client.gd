class_name ArenaGameClient
extends ArenaClientBase

## Настоящий клиент этапа 0: подключение к серверу, клиентское предсказание
## движения и интерполяция чужих сущностей между снимками.
##
## Предсказание — классический «snap + replay»:
##  1. каждый тик ввода (30 Гц) владелец зовёт send_input(): ввод уходит серверу
##     и тут же применяется в локальную ArenaSim (тот же код, что на сервере);
##  2. с каждым снимком локальная сим восстанавливается в авторитетное
##     состояние (ArenaSim.restore_from_snapshot), после чего в ней
##     переигрываются неподтверждённые вводы (seq > last_input_seq);
##  3. позиция своего героя на экране — из переигранной локальной симуляции
##     (отклик мгновенный), HP и статус — авторитетные, из снимка;
##  4. чужие сущности (бот, ядра) — линейная интерполяция между двумя
##     последними снимками (интервал SNAPSHOT_EVERY_TICKS тиков).
##
## Отклонения позиции героя, вызванные оглушением или смертью на сервере,
## исправляются автоматически на следующем снимке (restore стирает локальный
## дрейф). Локальный бот стоит: его настоящий ввод знает только сервер, а
## позицию героя соперника он не меняет.

## Предупреждаем, когда локальная и серверная позиции разошлись сильнее порога
## (на нормальном ходу не случается: расхождение закрывается каждым снимком).
signal prediction_error(units: float)
signal hero_welcomed(seed_value: int, entity_id: int)
signal finished(result: Dictionary)
signal connection_lost(reason: String)

const RENDER_DELAY_MS: float = ArenaConstants.SNAPSHOT_EVERY_TICKS * ArenaConstants.TICK_DT * 1000.0

var _net: ArenaNet = null
var _entity_id: int = ArenaConstants.ENTITY_PLAYER_HERO
var _seq: int = 0
var _pending: Array[Dictionary] = []   # неподтверждённые сервером вводы (для replay)
var _cfg_map: Dictionary = {}
var _cfg_hero: Dictionary = {}
var _cfg_core: Dictionary = {}
var practice_prediction: bool = false
var _sim: ArenaSim = null              # локальная симуляция предсказания
var _snap_cur: Dictionary = {}         # последний снимок
var _render_rows: Array[Dictionary] = []
var _render_start: PackedVector2Array = []
var _render_end: PackedVector2Array = []
var _render_mine: int = -1
var _render_frame: int = -1
var _render_revision: int = -1
var _snap_prev: Dictionary = {}        # предыдущий (для интерполяции)
var _snap_at_ms: int = 0
var _result: Dictionary = {}
var _lost: bool = false
var _signal_request: Dictionary = {}
var _signal_serial: int = 0
var _signal_until_ms: int = 0
var _signal_timeout_ms: int = 0

func attach(net: ArenaNet) -> void:
	_net = net
	net.client_logic = self

## Подключение: 0 — старт успешно, иначе код ошибки ENet.
func connect_to(host: String, port: int, ticket: String) -> int:
	_load_balance()
	var peer := ENetMultiplayerPeer.new()
	var err: int = peer.create_client(host, clampi(port, 1024, 65535))
	if err != OK:
		return err
	var mp: MultiplayerAPI = _net.get_multiplayer()
	mp.multiplayer_peer = peer
	mp.connected_to_server.connect(_on_connected.bind(ticket))
	mp.connection_failed.connect(_lose.bind(tr("MATCH_LOST_REFUSED_CONNECT")))
	mp.server_disconnected.connect(_lose.bind(tr("MATCH_LOST_SERVER_CLOSED")))
	return OK

## Офлайн 5 на 5: сервер в том же процессе, пакеты идут напрямую (ArenaNet.local_link).
## Состав матча клиент получает в WELCOME, как и по сети.
func connect_local(server_net: ArenaNet) -> int:
	_load_balance()
	_net.local_link = server_net
	server_net.local_link = _net
	_on_connected("")
	return OK

func _load_balance() -> void:
	_cfg_map = _load_json("res://data/balance/map.json")
	_cfg_map["items"] = _load_json("res://data/balance/items.json")
	_cfg_map["upgrades"] = _load_json("res://data/balance/upgrades.json")
	_cfg_hero = _load_json("res://data/balance/hero_iskra.json")
	_cfg_core = _load_json("res://data/balance/core.json")
	_signal_timeout_ms = roundi(float(_load_json("res://data/balance/team_signals.json").get("delivery_timeout_sec", 0.0)) * 1000.0)
	# Крипы: тот же creep.json, что и у сервера, иначе предсказание волн и боя
	# крипов шло бы на дефолтах из sim.gd (ревью PR #16).
	var creep_cfg: Dictionary = _load_json("res://data/balance/creep.json")
	if not creep_cfg.is_empty():
		_cfg_map["creeps"] = creep_cfg
	# Башни: тот же tower.json, что у сервера (предсказание ворот и выстрелов).
	var tower_cfg: Dictionary = _load_json("res://data/balance/tower.json")
	if not tower_cfg.is_empty():
		_cfg_map["tower"] = tower_cfg
	var strazh_cfg: Dictionary = _load_json("res://data/balance/strazh.json")
	if not strazh_cfg.is_empty():
		_cfg_map["strazh_boss"] = strazh_cfg
	var river_cfg: Dictionary = _load_json("res://data/balance/river_spirit.json")
	if not river_cfg.is_empty():
		_cfg_map["river_spirit"] = river_cfg
	# Опыт и уровни (dev12): нет файла — все герои на 1 уровне, возрождение из map.json.
	var prog_cfg: Dictionary = _load_json("res://data/balance/progression.json")
	if not prog_cfg.is_empty():
		_cfg_map["progression"] = prog_cfg

func _load_json(path: String) -> Dictionary:
	var parsed: Variant = JSON.parse_string(FileAccess.get_file_as_string(path))
	if parsed is Dictionary:
		return parsed
	return {}

## Queue a single tap. The authoritative SNAP ack ends retries even when rejected.
func request_team_signal(kind: int, pos: Vector2) -> bool:
	if not welcomed or _lost or not _result.is_empty() or not _snap_cur.has("team_signals"):
		return false
	if not ArenaTeamSignalWire.valid_kind(kind) or not pos.is_finite() or _signal_timeout_ms <= 0:
		return false
	var now := Time.get_ticks_msec()
	if (not _signal_request.is_empty() and now < _signal_until_ms) or int(_snap_cur.tick) < int(_snap_cur.team_signal_ready_tick):
		return false
	_signal_serial += 1
	_signal_request = {"serial": _signal_serial, "kind": kind, "pos": pos}
	_signal_until_ms = now + _signal_timeout_ms
	return true

## Тик ввода (зовёт владелец на 30 Гц): отправка + локальное применение.
## attack по умолчанию false: вызов без флага не держит вечную атаку (ревью #38).
func send_input(move: Vector2, cast: int, aim: Vector2, attack: bool = false, aimed: bool = false, blessing_route: int = -1, recall: bool = false, purchase: Dictionary = {}, upgrade: Dictionary = {}) -> int:
	if not welcomed or _result.size() > 0 or _lost:
		return 0
	_seq += 1
	var inp: Dictionary = {
		"seq": _seq,
		"move": Vector2(move).limit_length(1.0),
		"cast": clampi(cast, ArenaConstants.SKILL_NONE, ArenaConstants.SKILL_COUNT),
		# Тот же квант, что уйдёт серверу: предсказанная зона/рывок совпадёт с серверной.
		"aim": ArenaProtocol.quantize_unit(aim),
		"attack": attack,
		"aimed": aimed,
		"id": _entity_id,
	}
	_pending.append(inp)
	note_sent(_seq)
	if not _signal_request.is_empty() and Time.get_ticks_msec() >= _signal_until_ms:
		_signal_request.clear()
	_net.send_inputs(ArenaProtocol.encode_input(int(inp.seq), Vector2(inp.move), int(inp.cast), Vector2(inp.aim), attack, aimed, _signal_request, blessing_route, recall, purchase, upgrade))
	_local_tick(inp)
	return _seq

func _local_tick(inp: Dictionary) -> void:
	if _sim == null:
		return
	# Локальный бот стоит: его ввод знает только сервер. Позицию МОЕГО героя
	# это не искажает (в симуляции нет отбрасываний), HP и статусы берём из снимка.
	var bot_idle: Dictionary = {
		"id": ArenaConstants.ENTITY_BOT_HERO, "seq": 0,
		"move": Vector2.ZERO, "cast": ArenaConstants.SKILL_NONE, "aim": Vector2.ZERO,
	}
	_sim.tick([inp, bot_idle])

# ---------- обработчики (вызывает ArenaNet через ArenaClientBase) ----------

func on_welcome(payload: PackedByteArray) -> void:
	var w: Dictionary = ArenaProtocol.decode_welcome(payload)
	if not bool(w.get("ok", false)):
		_lose(tr("MATCH_LOST_HELLO_REJECTED"))
		return
	_entity_id = int(w.get("entity_id", ArenaConstants.ENTITY_PLAYER_HERO))
	var seed_value: int = int(w.get("seed", 0))
	# Локальная сим предсказания: те же конфиги и сид, что на сервере.
	_sim = ArenaPracticeSim.new() if practice_prediction else ArenaSim.new()
	var roster: Array = w.get("roster", [])
	if not roster.is_empty():
		# Состав из WELCOME: данные героев по hero_id из своих data/balance (как у сервера).
		var lineup: Array[Dictionary] = []
		for r: Dictionary in roster:
			# Ревью #35: hero_id от сервера — только из списка героев heroes.json.
			if not ArenaHeroRoster.order().has(str(r.hero_id)):
				_lose(tr("MATCH_LOST_HELLO_REJECTED"))
				return
			var hero: Dictionary = ArenaHeroRoster.load_hero(str(r.hero_id))
			if hero.is_empty():
				_lose(tr("MATCH_LOST_HELLO_REJECTED"))
				return
			lineup.append({"id": int(r.id), "team": int(r.team), "slot": float(r.slot), "hero_id": str(r.hero_id), "hero": hero})
		_cfg_map["lineup"] = lineup
	else:
		_cfg_map.erase("lineup")
	_sim.setup(_cfg_map, _cfg_hero, _cfg_core, seed_value)
	welcomed = true
	hero_welcomed.emit(seed_value, _entity_id)

func on_snapshot(payload: PackedByteArray) -> void:
	# После RESULT матч окончен: запоздавший ненадёжный снимок не должен
	# перезапускать предсказание (restore_from_snapshot снимает локальный итог;
	# Bugbot, PR #21).
	if _result.size() > 0:
		return
	var s: Dictionary = ArenaProtocol.decode_snapshot(payload)
	if s.is_empty() or (not _snap_cur.is_empty() and int(s.get("tick", 0)) <= int(_snap_cur.get("tick", 0))):
		return
	snapshots += 1
	note_ack(int(s.get("last_input_seq", 0)))
	_snap_prev = _snap_cur
	_snap_cur = s
	if not _signal_request.is_empty() and int(s.get("team_signal_ack", 0)) >= int(_signal_request.serial):
		_signal_request.clear()
	_prepare_render_entities()
	_snap_at_ms = Time.get_ticks_msec()
	if _sim == null:
		return
	# Ревизия предсказания: авторитетное состояние + переигрывание неподтверждённых вводов.
	_sim.restore_from_snapshot(s, _entity_id)
	var ack: int = int(s.get("last_input_seq", 0))
	while not _pending.is_empty() and int(_pending[0].get("seq", 0)) <= ack:
		_pending.pop_front()
	for inp: Dictionary in _pending:
		_local_tick(inp)
	# Диагностика: насколько предсказание ушло от авторитета ДО ревизии мы уже
	# стёрли; порог проверяем на герое после replay — server pos vs replayed pos
	# расходиться не должны (тот же код и те же вводы), предупреждаем на всякий случай.
	var mine: Dictionary = _sim.get_entity_view(_entity_id)
	var srv: Dictionary = _find_entity(_snap_cur, _entity_id)
	if not mine.is_empty() and not srv.is_empty():
		var drift: float = Vector2(mine.pos).distance_to(Vector2(srv.get("pos", mine.pos)))
		if drift > 0.25:
			prediction_error.emit(drift)

func on_result(payload: PackedByteArray) -> void:
	_result = ArenaProtocol.decode_result(payload)
	# Reliable RESULT can arrive without a final unreliable snapshot.
	_snap_cur.erase("blessing")
	var changed: bool = false
	for row: Dictionary in _snap_cur.get("entities", []):
		if int(row.kind) == ArenaConstants.KIND_CREEP and int(row.level) >= ArenaStrazhBlessing.EMPOWERED:
			row.level = 1
			changed = true
	if changed:
		_prepare_render_entities()
	finished.emit(_result)

# ---------- данные для отрисовки (зовёт сцена каждый кадр) ----------

func is_protected_target(id: int) -> bool:
	return _sim != null and _sim.is_protected_id(id)

## Предсказанное состояние своего героя (позиция/поворот — локальная симуляция).
func predicted_hero() -> Dictionary:
	if _sim == null:
		return {}
	return _sim.get_entity_view(_entity_id)

## Доля прогресса между предыдущим и текущим снимками (для интерполяции чужих).
func interp_alpha() -> float:
	if _snap_cur.is_empty() or _snap_prev.is_empty():
		return 1.0
	return clampf(float(Time.get_ticks_msec() - _snap_at_ms) / maxf(1.0, RENDER_DELAY_MS), 0.0, 1.0)

## Все сущности для отрисовки: свой герой — предсказанный, остальные —
## интерполяция между двумя последними снимками. HP/статусы — авторитетные.
## Draw-only borrowed view. Consumers must read and not retain or mutate entries.
## Metadata and prior body matches are prepared only when the server sends a snapshot.
func frame_render_entities() -> Array[Dictionary]:
	var frame: int = Engine.get_process_frames()
	if _render_frame == frame and _render_revision == snapshots:
		return _render_rows
	_render_frame = frame
	_render_revision = snapshots
	var alpha: float = interp_alpha()
	var mine: Dictionary = predicted_hero()
	for i: int in range(_render_rows.size()):
		var row: Dictionary = _render_rows[i]
		var current: Vector2 = _render_end[i]
		if i == _render_mine and not mine.is_empty():
			row["pos"] = Vector2(mine.get("pos", current))
			row["rot"] = float(mine.get("rot", 0.0))
		else:
			row["pos"] = _render_start[i].lerp(current, alpha)
	return _render_rows


func _prepare_render_entities() -> void:
	var prev_by_id: Dictionary[int, Dictionary] = {}
	for row: Dictionary in _snap_prev.get("entities", []):
		prev_by_id[int(row.get("id", 0))] = row
	_render_rows.clear()
	_render_start.clear()
	_render_end.clear()
	_render_mine = -1
	for row: Dictionary in _snap_cur.get("entities", []):
		var id: int = int(row.get("id", 0))
		var pos: Vector2 = Vector2(row.get("pos", Vector2.ZERO))
		var prev: Dictionary = prev_by_id.get(id, {})
		_render_start.append(Vector2(prev.get("pos", pos)) if _same_body(prev, row) else pos)
		_render_end.append(pos)
		if id == _entity_id:
			_render_mine = _render_rows.size()
		_render_rows.append(row.duplicate())
	_render_frame = -1


func render_entities() -> Array[Dictionary]:
	var out: Array[Dictionary] = []
	if _snap_cur.is_empty():
		return out
	var alpha: float = interp_alpha()
	var mine: Dictionary = predicted_hero()
	# Прошлый снимок по id одним проходом (а не поиском на каждую сущность).
	var prev_by_id: Dictionary[int, Dictionary] = {}
	for pe: Dictionary in _snap_prev.get("entities", []):
		prev_by_id[int(pe.get("id", 0))] = pe
	for e: Dictionary in _snap_cur.get("entities", []):
		var id: int = int(e.get("id", 0))
		if id == _entity_id and not mine.is_empty():
			# Predict pose only. HP, alive, shield, level and effects stay authoritative.
			var own: Dictionary = e.duplicate()
			own["pos"] = Vector2(mine.get("pos", e.get("pos", Vector2.ZERO)))
			own["rot"] = float(mine.get("rot", 0.0))
			out.append(own)
			continue
		var pos: Vector2 = Vector2(e.get("pos", Vector2.ZERO))
		var prev: Dictionary = prev_by_id.get(id, {})
		if _same_body(prev, e):
			pos = Vector2(prev.get("pos", pos)).lerp(pos, alpha)
		var d: Dictionary = e.duplicate()
		d["pos"] = pos
		out.append(d)
	return out

func projectiles_view() -> Array:
	return _snap_cur.get("projectiles", [])

func entity_id() -> int:
	return _entity_id

func last_snapshot() -> Dictionary:
	return _snap_cur

func _pending_blessing() -> Dictionary:
	if not welcomed or _snap_cur.is_empty() or not _result.is_empty() or _lost:
		return {}
	var team: int = int(predicted_hero().get("team", -1))
	for row: Dictionary in _snap_cur.get("blessing", []):
		if bool(row.selecting) and int(row.team) == team:
			return row
	return {}


## Номер благословения не даёт поставленному в очередь выбору попасть в следующее
## окно; повтор пакета не зависит от клиентской отсечки новых касаний.
func blessing_pending_serial() -> int:
	return int(_pending_blessing().get("serial", -1))


## Настоящий срок проверяет сервер. Здесь заранее закрываем новые касания.
func blessing_pick_serial() -> int:
	var row: Dictionary = _pending_blessing()
	if row.is_empty():
		return -1
	# Возраст снимка считаем с получения: RTT покрывает путь снимка к клиенту
	# и нового ввода обратно на сервер. Серверное окно не продлеваем.
	var arrival_ms: float = float(Time.get_ticks_msec() - _snap_at_ms) + avg_rtt_ms()
	var arrival_tick: int = int(_snap_cur.tick) + ceili(arrival_ms / (ArenaConstants.TICK_DT * 1000.0)) + ArenaConstants.SNAPSHOT_EVERY_TICKS + 1
	return int(row.serial) if arrival_tick < int(row.deadline) else -1


func hero_cfg() -> Dictionary:
	return _sim.hero_cfg_of(_entity_id) if _sim != null else _cfg_hero

## Конфиг героя любой сущности (цвет, имя в офлайн 5 на 5).
func hero_cfg_of(id: int) -> Dictionary:
	return _sim.hero_cfg_of(id) if _sim != null else _cfg_hero

## Ревью #47: «Сбросить кулдауны» в тренировке сбрасывает и предсказание клиента (без мигания).
func reset_practice_cooldowns() -> void:
	if _sim is ArenaPracticeSim:
		(_sim as ArenaPracticeSim).reset_cooldowns()


func lineup() -> Array[Dictionary]:
	return _sim.lineup() if _sim != null else ([] as Array[Dictionary])

func map_cfg() -> Dictionary:
	return _cfg_map

func result_payload() -> Dictionary:
	return _result

func is_lost() -> bool:
	return _lost

# ---------- внутренности ----------

## Скачок дальше этого за один интервал снимков — новая сущность, а не движение.
const MAX_LERP_DIST: float = 3.0

## Можно ли интерполировать сущность между снимками. id крипов переиспользуются
## (погибший отдаёт id в пул), герой возрождается у фонтана: в этих случаях
## интерполяция сбрасывается, иначе тело «летит» через карту (Bugbot PR #16).
func _same_body(prev: Dictionary, cur: Dictionary) -> bool:
	if prev.is_empty():
		return false
	if int(prev.get("team", 0)) != int(cur.get("team", 0)) or int(prev.get("kind", 0)) != int(cur.get("kind", 0)):
		return false
	if not bool(prev.get("alive", true)) and bool(cur.get("alive", true)):
		return false
	if int(cur.get("kind", 0)) == ArenaConstants.KIND_RIVER_SPIRIT and int(prev.get("level", 0)) != int(cur.get("level", 0)):
		return false
	return Vector2(prev.get("pos", Vector2.ZERO)).distance_to(Vector2(cur.get("pos", Vector2.ZERO))) <= MAX_LERP_DIST

func _find_entity(snap: Dictionary, id: int) -> Dictionary:
	for e: Dictionary in snap.get("entities", []):
		if int(e.get("id", 0)) == id:
			return e
	return {}

func _on_connected(ticket: String) -> void:
	_net.send_hello(ArenaProtocol.encode_hello(ArenaConstants.PROTO_VERSION, ticket))

func _lose(reason: String) -> void:
	if _lost or _result.size() > 0:
		return
	_lost = true
	connection_lost.emit(reason)



func predicted_cooldown_factor() -> float:
	if _sim == null:
		return 1.0
	return _sim.economy.cooldown_factor(_entity_id)


func own_skill_view(slot: int) -> Dictionary:
	if _sim != null:
		return _sim.skill_view(_entity_id, slot)
	var skills: Array = _cfg_hero.get("skills", [])
	return skills[slot] if slot >= 0 and slot < skills.size() else {}
