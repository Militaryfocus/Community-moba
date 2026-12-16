class_name ArenaTeamSignals
extends RefCounted

## Accepted events are partitioned by sender's authoritative team, before encoding.
## The rate limit belongs to the entity, not the connection or a client timestamp.
var _rows: Array[Array] = [[], []]
var _ready: Dictionary[int, int] = {}
var _serial: Array[int] = [0, 0]
var _sent: Array[int] = [0, 0]
var _reactions: int = 0
var _cooldown: int
var _duration: int
var _half: Vector2

func setup(cfg: Dictionary, map: Dictionary) -> void:
	_cooldown = maxi(1, ceili(float(cfg.cooldown_sec) / ArenaConstants.TICK_DT))
	_duration = maxi(_cooldown, ceili(float(cfg.marker_sec) / ArenaConstants.TICK_DT))
	_half = Vector2(float(map.half_width), float(map.half_length))

func admit(sender: Dictionary, kind: int, pos: Vector2, tick: int) -> bool:
	if sender.is_empty() or not ArenaTeamSignalWire.valid_kind(kind) or not pos.is_finite():
		return false
	var team := int(sender.team)
	var id := int(sender.id)
	if team < 0 or team >= _rows.size() or id <= 0 or id > 255 or pos.abs().x > _half.x or pos.abs().y > _half.y:
		return false
	if tick < ready_tick(id):
		return false
	_ready[id] = tick + _cooldown
	_serial[team] += 1
	_sent[team] += 1
	var rows: Array = _rows[team]
	_prune(rows, tick)
	rows.append({"serial": _serial[team], "kind": kind, "sender": id, "pos": pos, "until": tick + _duration})
	if rows.size() > ArenaTeamSignalWire.ROW_LIMIT:
		rows.pop_front()
	return true

func ready_tick(id: int) -> int:
	return _ready.get(id, 0)

func for_team(team: int, tick: int) -> Array:
	if team < 0 or team >= _rows.size():
		return []
	var rows: Array = _rows[team]
	_prune(rows, tick)
	return rows

func _prune(rows: Array, tick: int) -> void:
	while not rows.is_empty() and int(rows[0].until) <= tick:
		rows.pop_front()

func record_reactions(count: int) -> void:
	_reactions += count

func stats() -> Dictionary:
	return {"blue": _sent[0], "red": _sent[1], "reactions": _reactions}
