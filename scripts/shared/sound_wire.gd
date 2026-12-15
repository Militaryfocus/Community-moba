class_name ArenaSoundWire
extends RefCounted

# Stable wire IDs, only semantic cues (no positions or hidden kill attribution).
const TAG: int = 0xe7
const ATTACK: int = 1
const SKILL: int = 2
const DEATH: int = 5
const FIRST: int = 6
const STREAK: int = 7
const MIN_STREAK: int = 2
const MAX_STREAK: int = 5
const LIMIT: int = 32
const RETAIN_TICKS: int = 18
const ROW_BYTES: int = 6

static func encode(rows: Array) -> PackedByteArray:
	var buf := StreamPeerBuffer.new()
	for i: int in range(maxi(0, rows.size() - LIMIT), rows.size()):
		var event: Dictionary = rows[i]
		buf.put_u32(int(event.seq))
		buf.put_u8(int(event.actor))
		buf.put_u8(int(event.cue))
	return buf.data_array

static func decode(data: PackedByteArray) -> Array[Dictionary]:
	var rows: Array[Dictionary] = []
	if data.size() % ROW_BYTES != 0 or data.size() > LIMIT * ROW_BYTES:
		return rows
	var buf := StreamPeerBuffer.new()
	buf.data_array = data
	for _i: int in range(0, data.size(), ROW_BYTES):
		var seq: int = buf.get_u32()
		var actor: int = buf.get_u8()
		var cue: int = buf.get_u8()
		if cue < ATTACK or cue > STREAK + MAX_STREAK - MIN_STREAK or (actor == 0) != (cue >= FIRST):
			continue
		rows.append({"seq": seq, "actor": actor, "cue": cue})
	return rows
