class_name ArenaProtocol

## Кодирование и разбор сетевых пакетов. Байтовый формат с фиксированной раскладкой,
## квантование float в целые, чтобы пакеты были компактными и детерминированными.
## Типы: 1 HELLO (клиент→сервер), 2 WELCOME (сервер→клиент), 3 INPUT (клиент→сервер),
## 4 SNAPSHOT (сервер→клиент), 5 RESULT (сервер→клиент).

const PT_HELLO: int = 1
const PT_WELCOME: int = 2
const PT_INPUT: int = 3
const PT_SNAPSHOT: int = 4
const PT_RESULT: int = 5

## Размеры пакетов в байтах (включая байт типа). Любой разбор сначала проверяет длину и тип.
const HELLO_MIN_SIZE: int = 5      # тип + u16 длина версии + u16 длина билета
const WELCOME_SIZE: int = 7        # тип + ok + seed(u32) + entity_id
const INPUT_SIZE: int = 11         # тип + seq(u32) + move(2) + cast + aim(2) + combat flags
const SNAPSHOT_MIN_SIZE: int = 17  # тип + tick(u32) + seq(u32) + 3 КД(u16) + counts(2)
## 20 = 19 полей этапа 0 + байт цели последнего выстрела (0 — нет), протокол 0.3.0.
const ENTITY_SIZE: int = 20
## arena-0.6.0: у героя после общей записи — эффекты умений (решение №19), чтобы
## предсказание своего героя под контролем совпадало с сервером: щит (u16, ×10),
## остаток щита, замедления, пут, ускорения в тиках (u16) и множители ×100 (u8).
## + провокация: остаток в тиках (u16) и id провокатора (u8).
## + снижение урона (u16 тиков, u8 ×100), счётчик автоударов (u8), перезарядка пассивки (u16).
const HERO_STATUS_SIZE: int = 21
## id снаряда — u16, поэтому на снаряд приходится 7 байт: id(2) + team + x(2) + z(2).
## Симуляция гоняет id по кругу 1..65535 (ArenaSim.MAX_PROJECTILE_ID).
const PROJECTILE_SIZE: int = 7
const MAX_SNAPSHOT_PROJECTILES: int = 255  # число снарядов в снимке — u8
const RESULT_MIN_SIZE: int = 9
const RESULT_PLAYER_SIZE: int = 7

const Q_POS: float = 100.0
const Q_ROT: float = 1000.0
const Q_HP: float = 10.0

# ---------- HELLO (клиент → сервер) ----------

static func encode_hello(proto_version: String, ticket: String) -> PackedByteArray:
	var buf := StreamPeerBuffer.new()
	buf.put_u8(PT_HELLO)
	var proto_bytes: PackedByteArray = proto_version.to_utf8_buffer()
	buf.put_u16(proto_bytes.size())
	buf.put_data(proto_bytes)
	var ticket_bytes: PackedByteArray = ticket.to_utf8_buffer()
	buf.put_u16(ticket_bytes.size())
	buf.put_data(ticket_bytes)
	return buf.data_array

static func decode_hello(data: PackedByteArray) -> Dictionary:
	if data.size() < HELLO_MIN_SIZE or data[0] != PT_HELLO:
		return {}
	var buf := _reader(data)
	var proto_len: int = buf.get_u16()
	if buf.get_available_bytes() < proto_len + 2:
		return {}
	var proto: String = buf.get_partial_data(proto_len)[1].get_string_from_utf8()
	var ticket_len: int = buf.get_u16()
	if buf.get_available_bytes() < ticket_len:
		return {}
	var ticket: String = buf.get_partial_data(ticket_len)[1].get_string_from_utf8()
	return {"proto": proto, "ticket": ticket}

# ---------- WELCOME (сервер → клиент) ----------

## roster (5 на 5): [{id, team, slot, hero_id}] — состав матча; клиент берёт данные
## героев по hero_id из своих data/balance/hero_<id>.json. В 1 на 1 пустой.
static func encode_welcome(ok: bool, seed_value: int, entity_id: int, roster: Array = []) -> PackedByteArray:
	var buf := StreamPeerBuffer.new()
	buf.put_u8(PT_WELCOME)
	buf.put_u8(1 if ok else 0)
	buf.put_u32(seed_value)
	buf.put_u8(entity_id)
	buf.put_u8(mini(roster.size(), 16))
	for i: int in range(mini(roster.size(), 16)):
		var r: Dictionary = roster[i]
		buf.put_u8(int(r.get("id", 0)))
		buf.put_8(int(r.get("team", 0)))
		buf.put_8(clampi(int(round(float(r.get("slot", 0.0)))), -100, 100))
		var name: PackedByteArray = str(r.get("hero_id", "")).left(32).to_utf8_buffer()
		buf.put_u8(name.size())
		buf.put_data(name)
	return buf.data_array

static func decode_welcome(data: PackedByteArray) -> Dictionary:
	if data.size() < WELCOME_SIZE or data[0] != PT_WELCOME:
		return {}
	var buf := _reader(data)
	var w: Dictionary = {
		"ok": buf.get_u8() == 1,
		"seed": int(buf.get_u32()),
		"entity_id": int(buf.get_u8()),
	}
	var roster: Array[Dictionary] = []
	if buf.get_available_bytes() >= 1:
		var count: int = int(buf.get_u8())
		for i: int in range(count):
			if buf.get_available_bytes() < 4:
				return {}
			var id: int = int(buf.get_u8())
			var team: int = int(buf.get_8())
			var slot: int = int(buf.get_8())
			var n: int = int(buf.get_u8())
			if buf.get_available_bytes() < n:
				return {}
			var got: Array = buf.get_data(n)
			roster.append({"id": id, "team": team, "slot": float(slot), "hero_id": (got[1] as PackedByteArray).get_string_from_utf8()})
	w["roster"] = roster
	return w

# ---------- INPUT (клиент → сервер) ----------

static func encode_input(seq: int, move: Vector2, cast: int, aim: Vector2, attack: bool = false, aimed: bool = false, team_signal: Dictionary = {}, blessing_route: int = -1, recall: bool = false, purchase: Dictionary = {}, upgrade: Dictionary = {}) -> PackedByteArray:
	var buf := StreamPeerBuffer.new()
	buf.put_u8(PT_INPUT)
	buf.put_u32(seq)
	_put_i8_unit(buf, move.x)
	_put_i8_unit(buf, move.y)
	buf.put_u8(clampi(cast, 0, ArenaConstants.SKILL_COUNT))
	_put_i8_unit(buf, aim.x)
	_put_i8_unit(buf, aim.y)
	buf.put_u8(int(attack) | (int(aimed) << 1))
	if not team_signal.is_empty():
		_put_tail(buf, ArenaTeamSignalWire.TAG, ArenaTeamSignalWire.encode_request(team_signal))
	# Optional TLV like every other tail: old servers skip unknown tags.
	if blessing_route >= 0 and blessing_route < 255:
		_put_tail(buf, BLESSING_INPUT_TAG, PackedByteArray([blessing_route]))
	if recall:
		_put_tail(buf, RECALL_INPUT_TAG, PackedByteArray([1]))
	var item := int(purchase.get("item", 0))
	var serial := int(purchase.get("serial", 0))
	if item > 0 and item <= 255 and serial > 0 and serial <= 0xffffffff:
		var order := StreamPeerBuffer.new()
		order.put_u32(serial)
		order.put_u8(item)
		_put_tail(buf, ECONOMY_INPUT_TAG, order.data_array)
	var upgrade_level := int(upgrade.get("level", 0))
	var upgrade_choice := int(upgrade.get("choice", 0))
	if upgrade_level > 0 and upgrade_level <= 255 and upgrade_choice in [ArenaSkillUpgrades.Choice.POTENCY, ArenaSkillUpgrades.Choice.TEMPO]:
		_put_tail(buf, UPGRADE_INPUT_TAG, PackedByteArray([upgrade_level, upgrade_choice]))
	return buf.data_array

static func decode_input(data: PackedByteArray) -> Dictionary:
	if data.size() < INPUT_SIZE or data[0] != PT_INPUT:
		return {}
	var buf := _reader(data)
	var flags: int = data[INPUT_SIZE - 1]
	var input: Dictionary = {
		"attack": (flags & 1) != 0,
		"aimed": (flags & 2) != 0,
		"blessing_route": -1,
		"seq": int(buf.get_u32()),
		"move": Vector2(_get_i8_unit(buf), _get_i8_unit(buf)),
		"cast": int(buf.get_u8()),
		"aim": Vector2(_get_i8_unit(buf), _get_i8_unit(buf)),
	}
	if data.size() > INPUT_SIZE:
		buf.seek(INPUT_SIZE)
		var optional: Dictionary = _read_tails(buf)
		if optional.has(ArenaTeamSignalWire.TAG):
			input["team_signal"] = ArenaTeamSignalWire.decode_request(optional[ArenaTeamSignalWire.TAG])
		var route: PackedByteArray = optional.get(BLESSING_INPUT_TAG, PackedByteArray())
		if route.size() == 1 and route[0] < 255:
			input["blessing_route"] = int(route[0])
		var upgrade: PackedByteArray = optional.get(UPGRADE_INPUT_TAG, PackedByteArray())
		if upgrade.size() == 2 and upgrade[0] > 0 and upgrade[1] in [ArenaSkillUpgrades.Choice.POTENCY, ArenaSkillUpgrades.Choice.TEMPO]:
			input["skill_upgrade"] = {"level": int(upgrade[0]), "choice": int(upgrade[1])}
		var order_data: PackedByteArray = optional.get(ECONOMY_INPUT_TAG, PackedByteArray())
		if order_data.size() == 5:
			var order := StreamPeerBuffer.new()
			order.data_array = order_data
			var serial := order.get_u32()
			var item := order.get_u8()
			if serial > 0 and item > 0:
				input["purchase"] = {"serial": serial, "item": item}
		var request: PackedByteArray = optional.get(RECALL_INPUT_TAG, PackedByteArray())
		if request.size() == 1 and request[0] == 1:
			input["recall"] = true
	return input

## Необязательные хвосты после основных записей снимка и итога, формат TLV:
## тег u8 + длина u16 + ровно столько байт. Декодер пропускает неизвестные теги
## и битые хвосты, поэтому следующий хвост не выключит боевую информацию у старых
## клиентов, а клиент без хвоста просто не показывает табло.
const READOUT_SNAPSHOT_TAG: int = 0xe1
const READOUT_RESULT_TAG: int = 0xe2
const XP_SNAPSHOT_TAG: int = 0xe3
const LEVEL_RESULT_TAG: int = 0xe4
const TELEGRAPH_SNAPSHOT_TAG: int = 0x54
const BOUNTY_TAG: int = 0xe6
const BLESSING_SNAPSHOT_TAG: int = 0xe5
const BLESSING_INPUT_TAG: int = 0xe8
const RECALL_INPUT_TAG: int = 0xea
const RECALL_SNAPSHOT_TAG: int = 0xeb
const ECONOMY_INPUT_TAG: int = 0xec
const ECONOMY_SNAPSHOT_TAG: int = 0xed
const UPGRADE_INPUT_TAG: int = 0xee
const UPGRADE_SNAPSHOT_TAG: int = 0xef
const BLESSING_ROW_SIZE: int = 18
const READOUT_EVENT_LIMIT: int = 48

# ---------- SNAPSHOT (сервер → клиент) ----------

static func encode_snapshot(snap: Dictionary) -> PackedByteArray:
	var buf := StreamPeerBuffer.new()
	buf.put_u8(PT_SNAPSHOT)
	buf.put_u32(int(snap.get("tick", 0)))
	buf.put_u32(int(snap.get("last_input_seq", 0)))
	var cds: PackedFloat32Array = snap.get("own_skill_cds", PackedFloat32Array())
	for i: int in ArenaConstants.SKILL_COUNT:
		var sec: float = cds[i] if i < cds.size() else 0.0
		buf.put_u16(clampi(int(round(sec / ArenaConstants.TICK_DT)), 0, 65535))
	var entities: Array = snap.get("entities", []).duplicate()
	entities.sort_custom(func(a: Dictionary, b: Dictionary) -> bool: return int(a.id) < int(b.id))
	buf.put_u8(entities.size())
	for e: Dictionary in entities:
		_encode_entity(buf, e)
	var projectiles: Array = snap.get("projectiles", []).duplicate()
	# Порядок — как в симуляции (по времени создания), а не по id: id идут по кругу и после оборота
	# новые снаряды получают маленькие номера. Если снарядов больше 255, остаются самые новые.
	if projectiles.size() > MAX_SNAPSHOT_PROJECTILES:
		push_warning("ArenaProtocol: в снимке %d снарядов, отправляются последние %d" % [projectiles.size(), MAX_SNAPSHOT_PROJECTILES])
		projectiles = projectiles.slice(projectiles.size() - MAX_SNAPSHOT_PROJECTILES)
	buf.put_u8(projectiles.size())
	for p: Dictionary in projectiles:
		buf.put_u16(int(p.id) & 0xFFFF)
		buf.put_8(int(p.team))
		_put_i16_q(buf, Vector2(p.pos).x, Q_POS)
		_put_i16_q(buf, Vector2(p.pos).y, Q_POS)
	if snap.has("score"):
		_encode_readout(buf, snap, entities)
	if snap.has("telegraphs") and (not snap.telegraphs.is_empty() or int(snap.get("guardian_windup_end", 0)) > 0):
		_encode_telegraphs(buf, snap)
	if not snap.get("sound_events", []).is_empty():
		_put_tail(buf, ArenaSoundWire.TAG, ArenaSoundWire.encode(snap.sound_events))
	_encode_bounty(buf, snap, entities)
	var blessed: Array = snap.get("blessing", [])
	if not blessed.is_empty():
		var rows := StreamPeerBuffer.new()
		for row: Dictionary in blessed:
			rows.put_u8(int(row.team))
			rows.put_u32(int(row.serial))
			rows.put_u8(int(bool(row.selecting)))
			rows.put_u8(int(row.route))
			_put_i16_q(rows, float(row.lane_x), Q_POS)
			rows.put_u8(int(row.left))
			rows.put_u32(int(row.deadline))
			rows.put_u32(int(row.activated_tick))
		_put_tail(buf, BLESSING_SNAPSHOT_TAG, rows.data_array)
	if snap.has("own_xp_progress"):
		var xp := StreamPeerBuffer.new()
		xp.put_u16(roundi(clampf(float(snap.own_xp_progress), 0.0, 1.0) * 65535.0))
		_put_tail(buf, XP_SNAPSHOT_TAG, xp.data_array)
	if snap.has("team_signals"):
		_put_tail(buf, ArenaTeamSignalWire.TAG, ArenaTeamSignalWire.encode_snapshot(
			snap.team_signals, int(snap.get("team_signal_ack", 0)), int(snap.get("team_signal_ready_tick", 0))))
	if snap.has("own_recall"):
		var recall := StreamPeerBuffer.new()
		recall.put_u32(int(snap.own_recall.ready))
		recall.put_u16(int(snap.own_recall.duration))
		var active: Array = snap.get("active_recalls", [])
		for row: Dictionary in active:
			recall.put_u16(int(row.id))
			recall.put_u32(int(row.until))
		_put_tail(buf, RECALL_SNAPSHOT_TAG, recall.data_array)
	if snap.has("own_shop"):
		var shop := StreamPeerBuffer.new()
		shop.put_u32(int(snap.own_shop.gold))
		shop.put_u32(int(snap.own_shop.ack))
		shop.put_u8(int(bool(snap.own_shop.available)) | (int(bool(snap.own_shop.success)) << 1))
		for row: Dictionary in snap.get("equipment", []):
			var items: Array = row.items
			if items.is_empty():
				continue
			shop.put_u16(int(row.id))
			shop.put_u8(items.size())
			for item: int in items:
				shop.put_u8(item)
		_put_tail(buf, ECONOMY_SNAPSHOT_TAG, shop.data_array)
	if snap.has("own_upgrade"):
		var offer: Dictionary = snap.own_upgrade
		var upgrades := StreamPeerBuffer.new()
		upgrades.put_u8(int(offer.get("level", 0)))
		upgrades.put_u8(int(offer.get("slot", 0)))
		upgrades.put_u32(int(offer.get("until", 0)))
		for row: Dictionary in snap.get("team_upgrades", []):
			var picks: Dictionary = row.picks
			for slot: int in picks:
				upgrades.put_u16(int(row.id))
				upgrades.put_u8(slot)
				upgrades.put_u8(int(picks[slot]))
		_put_tail(buf, UPGRADE_SNAPSHOT_TAG, upgrades.data_array)
	return buf.data_array

static func decode_snapshot(data: PackedByteArray) -> Dictionary:
	if data.size() < SNAPSHOT_MIN_SIZE or data[0] != PT_SNAPSHOT:
		return {}
	var buf := _reader(data)
	var entities: Array[Dictionary] = []
	var projectiles: Array[Dictionary] = []
	var tick: int = int(buf.get_u32())
	var last_seq: int = int(buf.get_u32())
	var cds := PackedFloat32Array()
	for i: int in ArenaConstants.SKILL_COUNT:
		cds.append(float(buf.get_u16()) * ArenaConstants.TICK_DT)
	var ent_count: int = int(buf.get_u8())
	for i: int in range(ent_count):
		var e: Dictionary = _decode_entity(buf)
		if e.is_empty():
			return {}
		entities.append(e)
	# Данные из сети: перед каждым чтением проверяем, что в буфере хватает байт.
	if buf.get_available_bytes() < 1:
		return {}
	var proj_count: int = int(buf.get_u8())
	if buf.get_available_bytes() < proj_count * PROJECTILE_SIZE:
		return {}
	for i: int in range(proj_count):
		var p_id: int = int(buf.get_u16())
		var p_team: int = int(buf.get_8())
		var px: float = _get_i16_q(buf, Q_POS)
		var pz: float = _get_i16_q(buf, Q_POS)
		projectiles.append({"id": p_id, "team": p_team, "pos": Vector2(px, pz)})
	var snap: Dictionary = {
		"tick": tick,
		"last_input_seq": last_seq,
		"own_skill_cds": cds,
		"entities": entities,
		"projectiles": projectiles,
	}
	_decode_readout(buf, snap, entities)
	return snap


## Аим квантуется так же, как в encode_input: предсказание клиента и сервер видят
## один и тот же вектор (длина аима задаёт место зоны и рывка).
static func quantize_unit(v: Vector2) -> Vector2:
	return Vector2(_q_unit(v.x), _q_unit(v.y))

static func _q_unit(value: float) -> float:
	return float(clampi(int(round(clampf(value, -1.0, 1.0) * 127.0)), -127, 127)) / 127.0

static func _put_tail(buf: StreamPeerBuffer, tag: int, payload: PackedByteArray) -> void:
	buf.put_u8(tag)
	buf.put_u16(mini(payload.size(), 65535))
	buf.put_data(payload.slice(0, 65535))

## Все хвосты после основной записи: тег → полезная нагрузка. Неполный хвост обрывает разбор.
static func _read_tails(buf: StreamPeerBuffer) -> Dictionary:
	var tails: Dictionary = {}
	while buf.get_available_bytes() >= 3:
		var tag: int = int(buf.get_u8())
		var size: int = int(buf.get_u16())
		if buf.get_available_bytes() < size:
			break
		var got: Array = buf.get_data(size)
		if int(got[0]) != OK:
			break
		tails[tag] = got[1]
	return tails

# 13 bytes per warning: centimetres for the circle, tick-relative windows.
static func _encode_telegraphs(out: StreamPeerBuffer, snap: Dictionary) -> void:
	var buf := StreamPeerBuffer.new()
	var tick: int = int(snap.tick)
	buf.put_u16(clampi(int(snap.get("guardian_windup_end", 0)) - tick, 0, 65535))
	var zones: Array = snap.telegraphs
	var count: int = mini(64, zones.size())
	buf.put_u8(count)
	for i: int in count:
		var z: Dictionary = zones[i]
		var at: Vector2 = z.pos
		_put_i16_q(buf, at.x, 100.0)
		_put_i16_q(buf, at.y, 100.0)
		_put_u16_q(buf, float(z.radius), 100.0)
		buf.put_u8(int(z.team))
		buf.put_16(clampi(int(z.cast_tick) - tick, -32768, 32767))
		buf.put_16(clampi(int(z.start_tick) - tick, -32768, 32767))
		buf.put_16(clampi(int(z.until_tick) - tick, -32768, 32767))
	_put_tail(out, TELEGRAPH_SNAPSHOT_TAG, buf.data_array)

static func _decode_telegraphs(payload: PackedByteArray, snap: Dictionary) -> void:
	if payload.size() < 3:
		return
	var buf := _reader(payload)
	buf.seek(0)
	var boss_left: int = buf.get_u16()
	var count: int = buf.get_u8()
	if count > 64 or payload.size() != 3 + count * 13:
		return
	var tick: int = int(snap.tick)
	var zones: Array[Dictionary] = []
	for i: int in count:
		var at := Vector2(_get_i16_q(buf, 100.0), _get_i16_q(buf, 100.0))
		var radius: float = _get_u16_q(buf, 100.0)
		var team: int = buf.get_u8()
		var cast_tick: int = tick + buf.get_16()
		var start_tick: int = tick + buf.get_16()
		var until_tick: int = tick + buf.get_16()
		if team in [0, 1] and radius > 0.0 and cast_tick <= tick and start_tick >= cast_tick and until_tick > tick and until_tick > start_tick:
			zones.append({"pos": at, "radius": radius, "team": team, "cast_tick": cast_tick,
				"start_tick": start_tick, "until_tick": until_tick})
	snap["guardian_windup_end"] = tick + boss_left if boss_left > 0 else 0
	snap["telegraphs"] = zones

static func _encode_readout(out: StreamPeerBuffer, snap: Dictionary, entities: Array) -> void:
	var buf := StreamPeerBuffer.new()
	var score: Array = snap.get("score", [0, 0])
	buf.put_u16(clampi(int(score[0]) if score.size() > 0 else 0, 0, 65535))
	buf.put_u16(clampi(int(score[1]) if score.size() > 1 else 0, 0, 65535))
	var guardian: int = int(snap.get("guardian_t", -1))
	buf.put_u16(65535 if guardian < 0 else clampi(guardian, 0, 65534))
	var heroes: Array[Dictionary] = []
	for row: Dictionary in entities:
		if int(row.get("kind", 0)) == ArenaConstants.KIND_HERO:
			heroes.append(row)
	buf.put_u8(heroes.size())
	for hero: Dictionary in heroes:
		buf.put_u8(int(hero.id))
		buf.put_u8(clampi(int(hero.get("assists", 0)), 0, 255))
		buf.put_u16(clampi(int(hero.get("respawn_t", 0)), 0, 65535))
	var all_events: Array = snap.get("combat_events", [])
	var events: Array = all_events.slice(maxi(0, all_events.size() - READOUT_EVENT_LIMIT))
	buf.put_u8(events.size())
	for e: Dictionary in events:
		buf.put_u32(int(e.seq))
		buf.put_u8(int(e.target))
		var amount: int = clampi(int(round(float(e.amount) * 10.0)), 0, 32767)
		buf.put_16(-amount if bool(e.heal) else amount)
	# Optional per-event presentation; legacy decoders ignore bytes after the base rows.
	for e: Dictionary in events:
		buf.put_u8(int(e.get("effect", 0)))
		buf.put_u8(1 if bool(e.get("heavy", false)) else 0)
	_put_tail(out, READOUT_SNAPSHOT_TAG, buf.data_array)


# Optional snapshot TLV: visible hero IDs and public death notices (no positions).
static func _encode_bounty(outer: StreamPeerBuffer, snap: Dictionary, entities: Array) -> void:
	var wanted: Array[int] = []
	for row: Dictionary in entities:
		if int(row.kind) == ArenaConstants.KIND_HERO and bool(row.get("wanted", false)):
			wanted.append(int(row.id))
	var notices: Array = snap.get("bounty_events", [])
	if wanted.is_empty() and notices.is_empty():
		return
	var buf := StreamPeerBuffer.new()
	buf.put_u8(wanted.size())
	for id: int in wanted:
		buf.put_u16(id)
	var count: int = mini(ArenaSoundWire.LIMIT, notices.size())
	buf.put_u8(count)
	for i: int in range(notices.size() - count, notices.size()):
		var event: Dictionary = notices[i]
		buf.put_u32(int(event.seq))
		buf.put_u16(int(event.victim))
	_put_tail(outer, BOUNTY_TAG, buf.data_array)


static func _decode_bounty(payload: PackedByteArray, snap: Dictionary, entities: Array[Dictionary]) -> void:
	if payload.size() < 2:
		return
	var buf := _reader(payload)
	buf.seek(0)
	var count: int = int(buf.get_u8())
	if buf.get_available_bytes() < count * 2 + 1:
		return
	var wanted: Dictionary[int, bool] = {}
	for i: int in count:
		wanted[int(buf.get_u16())] = true
	var notice_count: int = int(buf.get_u8())
	if notice_count > ArenaSoundWire.LIMIT or buf.get_available_bytes() != notice_count * 6:
		return
	for row: Dictionary in entities:
		if int(row.kind) == ArenaConstants.KIND_HERO and bool(row.alive) and wanted.has(int(row.id)):
			row["wanted"] = true
	var notices: Array[Dictionary] = []
	for i: int in notice_count:
		notices.append({"seq": int(buf.get_u32()), "victim": int(buf.get_u16())})
	snap["bounty_events"] = notices


static func _decode_readout(outer: StreamPeerBuffer, snap: Dictionary, entities: Array[Dictionary]) -> void:
	var tails: Dictionary = _read_tails(outer)
	var upgrade_payload: PackedByteArray = tails.get(UPGRADE_SNAPSHOT_TAG, PackedByteArray())
	if upgrade_payload.size() >= 6 and (upgrade_payload.size() - 6) % 4 == 0:
		var upgrade := StreamPeerBuffer.new()
		upgrade.data_array = upgrade_payload
		var level := upgrade.get_u8()
		var slot := upgrade.get_u8()
		var until := upgrade.get_u32()
		if level > 0 and slot < ArenaConstants.SKILL_COUNT and until > 0:
			snap["own_upgrade"] = {"level": level, "slot": slot, "until": until}
		var picks: Dictionary = {}
		while upgrade.get_available_bytes() >= 4:
			var id := upgrade.get_u16()
			var skill_slot := upgrade.get_u8()
			var choice := upgrade.get_u8()
			if skill_slot >= ArenaConstants.SKILL_COUNT or choice not in [ArenaSkillUpgrades.Choice.POTENCY, ArenaSkillUpgrades.Choice.TEMPO]:
				continue
			var chosen: Dictionary = picks.get(id, {})
			chosen[skill_slot] = choice
			picks[id] = chosen
		snap["skill_upgrades"] = picks
	var shop_payload: PackedByteArray = tails.get(ECONOMY_SNAPSHOT_TAG, PackedByteArray())
	if shop_payload.size() >= 9:
		var shop := StreamPeerBuffer.new()
		shop.data_array = shop_payload
		var gold := shop.get_u32()
		var ack := shop.get_u32()
		var flags := shop.get_u8()
		var equipment: Dictionary = {}
		var valid := (flags & ~3) == 0
		while valid and shop.get_available_bytes() > 0:
			if shop.get_available_bytes() < 3:
				valid = false
				break
			var hero := shop.get_u16()
			var count := shop.get_u8()
			if count < 1 or count > 3 or count > shop.get_available_bytes() or equipment.has(hero):
				valid = false
				break
			var items: Array = []
			for i: int in count:
				var item := shop.get_u8()
				valid = valid and item > 0
				items.append(item)
			equipment[hero] = items
		if valid:
			snap["own_shop"] = {"gold": gold, "ack": ack, "available": (flags & 1) != 0, "success": (flags & 2) != 0}
			var visible_equipment: Dictionary = {}
			for visible: Dictionary in entities:
				if int(visible.kind) == ArenaConstants.KIND_HERO and equipment.has(int(visible.id)):
					visible_equipment[int(visible.id)] = equipment[int(visible.id)]
			snap["equipment"] = visible_equipment
	var recall_payload: PackedByteArray = tails.get(RECALL_SNAPSHOT_TAG, PackedByteArray())
	if recall_payload.size() >= 6 and (recall_payload.size() - 6) % 6 == 0:
		var recall := StreamPeerBuffer.new()
		recall.data_array = recall_payload
		var ready: int = recall.get_u32()
		var duration: int = recall.get_u16()
		if duration > 0:
			snap["own_recall"] = {"ready": ready, "duration": duration}
			var active: Dictionary = {}
			while recall.get_available_bytes() >= 6:
				var id: int = recall.get_u16()
				active[id] = int(recall.get_u32())
			snap["active_recalls"] = active
	var blessed: PackedByteArray = tails.get(BLESSING_SNAPSHOT_TAG, PackedByteArray())
	if blessed.size() in [BLESSING_ROW_SIZE, 2 * BLESSING_ROW_SIZE]:
		var bri := _reader(blessed)
		bri.seek(0)
		var statuses: Array[Dictionary] = []
		while bri.get_available_bytes() >= BLESSING_ROW_SIZE:
			var team: int = int(bri.get_u8())
			var serial: int = int(bri.get_u32())
			var selecting: bool = bri.get_u8() == 1
			var route: int = int(bri.get_u8())
			var x: float = _get_i16_q(bri, Q_POS)
			var left: int = int(bri.get_u8())
			var deadline: int = int(bri.get_u32())
			var activated: int = int(bri.get_u32())
			if team in [0, 1]:
				statuses.append({"team": team, "serial": serial, "selecting": selecting,
					"route": route, "lane_x": x, "left": left, "deadline": deadline, "activated_tick": activated})
		snap["blessing"] = statuses
	if tails.has(ArenaTeamSignalWire.TAG):
		ArenaTeamSignalWire.decode_snapshot(tails[ArenaTeamSignalWire.TAG], snap)
	var xp: PackedByteArray = tails.get(XP_SNAPSHOT_TAG, PackedByteArray())
	if xp.size() == 2:
		snap["own_xp_progress"] = float(xp.decode_u16(0)) / 65535.0
	if tails.has(TELEGRAPH_SNAPSHOT_TAG):
		_decode_telegraphs(tails[TELEGRAPH_SNAPSHOT_TAG], snap)
	if tails.has(ArenaSoundWire.TAG):
		snap["sound_events"] = ArenaSoundWire.decode(tails[ArenaSoundWire.TAG])
	if tails.has(BOUNTY_TAG):
		_decode_bounty(tails[BOUNTY_TAG], snap, entities)
	if not tails.has(READOUT_SNAPSHOT_TAG):
		return
	var buf := _reader(tails[READOUT_SNAPSHOT_TAG])
	buf.seek(0)
	if buf.get_available_bytes() < 8:
		return
	var score: Array[int] = [int(buf.get_u16()), int(buf.get_u16())]
	var guardian: int = int(buf.get_u16())
	var count: int = int(buf.get_u8())
	if buf.get_available_bytes() < count * 4 + 1:
		return
	var stats: Dictionary[int, Vector2i] = {}
	for i: int in count:
		var id: int = int(buf.get_u8())
		stats[id] = Vector2i(int(buf.get_u8()), int(buf.get_u16()))
	var event_count: int = int(buf.get_u8())
	if event_count > READOUT_EVENT_LIMIT or buf.get_available_bytes() < event_count * 7:
		return
	var events: Array[Dictionary] = []
	for i: int in event_count:
		var seq: int = int(buf.get_u32())
		var target: int = int(buf.get_u8())
		var amount: int = int(buf.get_16())
		events.append({"seq": seq, "target": target, "heal": amount < 0, "amount": float(absi(amount)) / 10.0})
	if buf.get_available_bytes() == event_count * 2:
		for event: Dictionary in events:
			event["effect"] = int(buf.get_u8())
			event["heavy"] = buf.get_u8() == 1
	for row: Dictionary in entities:
		if int(row.kind) == ArenaConstants.KIND_HERO and stats.has(int(row.id)):
			var info: Vector2i = stats[int(row.id)]
			row["assists"] = info.x
			row["respawn_t"] = info.y
	snap["combat_events"] = events
	snap["score"] = score
	snap["guardian_t"] = -1 if guardian == 65535 else guardian


static func _encode_entity(buf: StreamPeerBuffer, e: Dictionary) -> void:
	var pos: Vector2 = e.get("pos", Vector2.ZERO)
	buf.put_u8(int(e.get("id", 0)))
	buf.put_8(int(e.get("team", 0)))
	buf.put_u8(int(e.get("kind", 0)))
	buf.put_u8(1 if bool(e.get("alive", false)) else 0)
	_put_i16_q(buf, pos.x, Q_POS)
	_put_i16_q(buf, pos.y, Q_POS)
	_put_i16_q(buf, float(e.get("rot", 0.0)), Q_ROT)
	_put_u16_q(buf, float(e.get("hp", 0.0)), Q_HP)
	_put_u16_q(buf, float(e.get("hp_max", 0.0)), Q_HP)
	buf.put_u8(int(e.get("level", 1)))
	buf.put_u8(int(e.get("kills", 0)))
	buf.put_u8(int(e.get("deaths", 0)))
	buf.put_u16(clampi(int(round(float(e.get("stun", 0.0)) * 1000.0)), 0, 65535))
	buf.put_u8(clampi(int(e.get("target", 0)), 0, 255))
	if int(e.get("kind", 0)) == ArenaConstants.KIND_HERO:
		_put_u16_q(buf, float(e.get("shield", 0.0)), Q_HP)
		buf.put_u16(clampi(int(e.get("shield_t", 0)), 0, 65535))
		buf.put_u16(clampi(int(e.get("slow_t", 0)), 0, 65535))
		buf.put_u8(clampi(int(round(float(e.get("slow_mult", 1.0)) * 100.0)), 0, 255))
		buf.put_u16(clampi(int(e.get("root_t", 0)), 0, 65535))
		buf.put_u16(clampi(int(e.get("haste_t", 0)), 0, 65535))
		buf.put_u8(clampi(int(round(float(e.get("haste_mult", 1.0)) * 100.0)), 0, 255))
		buf.put_u16(clampi(int(e.get("taunt_t", 0)), 0, 65535))
		buf.put_u8(clampi(int(e.get("taunt_by", 0)), 0, 255))
		buf.put_u16(clampi(int(e.get("dr_t", 0)), 0, 65535))
		buf.put_u8(clampi(int(round(float(e.get("dr_mult", 1.0)) * 100.0)), 0, 255))
		buf.put_u8(clampi(int(e.get("attack_count", 0)), 0, 255)) # сервер держит его по модулю every
		buf.put_u16(clampi(int(e.get("passive_t", 0)), 0, 65535))

static func _decode_entity(buf: StreamPeerBuffer) -> Dictionary:
	if buf.get_available_bytes() < ENTITY_SIZE:
		return {}
	var id: int = int(buf.get_u8())
	var team: int = int(buf.get_8())
	var kind: int = int(buf.get_u8())
	var alive: bool = buf.get_u8() == 1
	var pos: Vector2 = Vector2(_get_i16_q(buf, Q_POS), _get_i16_q(buf, Q_POS))
	var rot: float = _get_i16_q(buf, Q_ROT)
	var hp: float = _get_u16_q(buf, Q_HP)
	var hp_max: float = _get_u16_q(buf, Q_HP)
	var row: Dictionary = {
		"id": id,
		"team": team,
		"kind": kind,
		"alive": alive,
		"pos": pos,
		"rot": rot,
		"hp": hp,
		"hp_max": hp_max,
		"level": int(buf.get_u8()),
		"kills": int(buf.get_u8()),
		"deaths": int(buf.get_u8()),
		"stun": float(int(buf.get_u16())) / 1000.0,
		"target": int(buf.get_u8()),
	}
	if kind == ArenaConstants.KIND_HERO:
		if buf.get_available_bytes() < HERO_STATUS_SIZE:
			return {}
		row["shield"] = _get_u16_q(buf, Q_HP)
		row["shield_t"] = int(buf.get_u16())
		row["slow_t"] = int(buf.get_u16())
		row["slow_mult"] = float(buf.get_u8()) / 100.0
		row["root_t"] = int(buf.get_u16())
		row["haste_t"] = int(buf.get_u16())
		row["haste_mult"] = float(buf.get_u8()) / 100.0
		row["taunt_t"] = int(buf.get_u16())
		row["taunt_by"] = int(buf.get_u8())
		row["dr_t"] = int(buf.get_u16())
		row["dr_mult"] = float(buf.get_u8()) / 100.0
		row["attack_count"] = int(buf.get_u8())
		row["passive_t"] = int(buf.get_u16())
	return row

# ---------- RESULT (сервер → клиент) ----------

static func encode_result(result: Dictionary) -> PackedByteArray:
	var buf := StreamPeerBuffer.new()
	buf.put_u8(PT_RESULT)
	buf.put_8(int(result.get("winner_team", ArenaConstants.TEAM_NONE)))
	buf.put_u32(int(result.get("ticks", 0)))
	buf.put_u16(clampi(int(result.get("duration_sec", 0)), 0, 65535))
	var players: Array = result.get("players", [])
	buf.put_u8(players.size())
	for p: Dictionary in players:
		buf.put_u8(int(p.get("id", 0)))
		buf.put_u8(int(p.get("kills", 0)))
		buf.put_u8(int(p.get("deaths", 0)))
		buf.put_u32(int(p.get("dmg_dealt", 0)))
	if not players.is_empty() and (players[0] as Dictionary).has("assists"):
		# В основной записи игрока команды нет: хвост несёт команду и ассисты.
		var tail := StreamPeerBuffer.new()
		tail.put_u8(players.size())
		for p: Dictionary in players:
			tail.put_8(int(p.get("team", -1)))
			tail.put_u8(clampi(int(p.get("assists", 0)), 0, 255))
		_put_tail(buf, READOUT_RESULT_TAG, tail.data_array)
	if not players.is_empty() and (players[0] as Dictionary).has("level"):
		var levels := PackedByteArray()
		for p: Dictionary in players:
			levels.append(clampi(int(p.get("level", 0)), 0, 255))
		_put_tail(buf, LEVEL_RESULT_TAG, levels)
	return buf.data_array

static func decode_result(data: PackedByteArray) -> Dictionary:
	if data.size() < RESULT_MIN_SIZE or data[0] != PT_RESULT:
		return {}
	var buf := _reader(data)
	var winner: int = int(buf.get_8())
	var ticks: int = int(buf.get_u32())
	var duration: int = int(buf.get_u16())
	var players: Array[Dictionary] = []
	var count: int = int(buf.get_u8())
	for i: int in range(count):
		if buf.get_available_bytes() < RESULT_PLAYER_SIZE:
			return {}
		players.append({
			"id": int(buf.get_u8()),
			"kills": int(buf.get_u8()),
			"deaths": int(buf.get_u8()),
			"dmg_dealt": int(buf.get_u32()),
		})
	var tails: Dictionary = _read_tails(buf)
	var levels: PackedByteArray = tails.get(LEVEL_RESULT_TAG, PackedByteArray())
	if levels.size() == players.size():
		for i: int in players.size():
			if levels[i] > 0:
				players[i]["level"] = int(levels[i])
	if tails.has(READOUT_RESULT_TAG):
		var tail: PackedByteArray = tails[READOUT_RESULT_TAG]
		if tail.size() >= 1 and int(tail[0]) == players.size() and tail.size() >= 1 + players.size() * 2:
			for i: int in players.size():
				var team_byte: int = int(tail[1 + i * 2])
				players[i]["team"] = team_byte - 256 if team_byte > 127 else team_byte
				players[i]["assists"] = int(tail[2 + i * 2])
	return {
		"winner_team": winner,
		"ticks": ticks,
		"duration_sec": duration,
		"players": players,
	}

# ---------- служебное ----------

static func packet_type(data: PackedByteArray) -> int:
	if data.size() < 1:
		return 0
	return int(data[0])

static func _reader(data: PackedByteArray) -> StreamPeerBuffer:
	var buf := StreamPeerBuffer.new()
	buf.data_array = data
	buf.big_endian = false
	buf.seek(1)
	return buf

static func _put_i8_unit(buf: StreamPeerBuffer, value: float) -> void:
	buf.put_8(clampi(int(round(clampf(value, -1.0, 1.0) * 127.0)), -127, 127))

static func _get_i8_unit(buf: StreamPeerBuffer) -> float:
	return float(buf.get_8()) / 127.0

static func _put_i16_q(buf: StreamPeerBuffer, value: float, scale: float) -> void:
	buf.put_16(clampi(int(round(value * scale)), -32768, 32767))

static func _get_i16_q(buf: StreamPeerBuffer, scale: float) -> float:
	return float(buf.get_16()) / scale

static func _put_u16_q(buf: StreamPeerBuffer, value: float, scale: float) -> void:
	buf.put_u16(clampi(int(round(value * scale)), 0, 65535))

static func _get_u16_q(buf: StreamPeerBuffer, scale: float) -> float:
	return float(buf.get_u16()) / scale
