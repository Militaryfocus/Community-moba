class_name ArenaTeamSignalWire
extends RefCounted

## Optional INPUT suffix and SNAPSHOT tail. Neither changes the base RPC signature.
const TAG := 0xe9
const ATTACK := 1
const RETREAT := 2
const HELP := 3
const MISSING := 4
const REQUEST_BYTES := 9
const HEADER_BYTES := 9
const ROW_BYTES := 10
const ROW_LIMIT := 16
const POS_SCALE := 100.0

static func valid_kind(kind: int) -> bool:
	return kind >= ATTACK and kind <= MISSING

static func encode_request(request: Dictionary) -> PackedByteArray:
	var buf := StreamPeerBuffer.new()
	buf.put_u32(int(request.serial))
	buf.put_u8(int(request.kind))
	_put_pos(buf, request.pos)
	return buf.data_array

static func decode_request(data: PackedByteArray) -> Dictionary:
	if data.size() != REQUEST_BYTES:
		return {}
	var buf := _reader(data)
	var serial := buf.get_u32()
	var kind := buf.get_u8()
	var pos := _get_pos(buf)
	return {"serial": serial, "kind": kind, "pos": pos} if serial > 0 and valid_kind(kind) else {}

static func encode_snapshot(rows: Array, ack: int, ready_tick: int) -> PackedByteArray:
	var buf := StreamPeerBuffer.new()
	buf.put_u32(ack)
	buf.put_u32(ready_tick)
	var count := mini(rows.size(), ROW_LIMIT)
	buf.put_u8(count)
	for i: int in range(rows.size() - count, rows.size()):
		var row: Dictionary = rows[i]
		buf.put_u32(int(row.serial))
		buf.put_u8(int(row.kind))
		buf.put_u8(int(row.sender))
		_put_pos(buf, row.pos)
	return buf.data_array

static func decode_snapshot(data: PackedByteArray, snapshot: Dictionary) -> void:
	if data.size() < HEADER_BYTES:
		return
	var buf := _reader(data)
	var ack := buf.get_u32()
	var ready := buf.get_u32()
	var count := buf.get_u8()
	if count > ROW_LIMIT or buf.get_available_bytes() != count * ROW_BYTES:
		return
	var rows: Array[Dictionary] = []
	for i: int in count:
		var serial := buf.get_u32()
		var kind := buf.get_u8()
		var sender := buf.get_u8()
		var pos := _get_pos(buf)
		if serial == 0 or sender == 0 or not valid_kind(kind):
			return
		rows.append({"serial": serial, "kind": kind, "sender": sender, "pos": pos})
	snapshot["team_signals"] = rows
	snapshot["team_signal_ack"] = ack
	snapshot["team_signal_ready_tick"] = ready

static func _reader(data: PackedByteArray) -> StreamPeerBuffer:
	var buf := StreamPeerBuffer.new()
	buf.data_array = data
	return buf

static func _put_pos(buf: StreamPeerBuffer, pos: Vector2) -> void:
	buf.put_16(clampi(roundi(pos.x * POS_SCALE), -32768, 32767))
	buf.put_16(clampi(roundi(pos.y * POS_SCALE), -32768, 32767))

static func _get_pos(buf: StreamPeerBuffer) -> Vector2:
	return Vector2(buf.get_16(), buf.get_16()) / POS_SCALE
