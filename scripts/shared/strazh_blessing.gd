class_name ArenaStrazhBlessing
extends RefCounted
## Server-side schedule. The caller validates player ownership, picks a legal
## route, and applies the returned wave tags only to newly spawned creeps.

const EMPOWERED: int = 2
const BANNER: int = 3

var _cfg: Dictionary = {}
var _states: Dictionary[int, Dictionary] = {}
var _last_serial: int = 0


func configure(config: Dictionary) -> void:
	_cfg = config
	_states.clear()
	_last_serial = 0


func grant(team: int, tick: int, route: int, wait_for_selection: bool) -> void:
	_last_serial += 1
	var duration: int = roundi(float(_cfg.get("blessing_pick_sec", 8.0)) * ArenaConstants.TICK_RATE)
	_states[team] = {
		"serial": _last_serial,
		"grant_tick": tick,
		"left": int(_cfg.get("blessing_waves", 3)),
		"route": route,
		"deadline": tick + duration if wait_for_selection else tick,
		"selecting": wait_for_selection,
		"confirmed": not wait_for_selection,
		"activated_tick": tick,
	}


func choose(team: int, tick: int, route: int, route_count: int) -> bool:
	var state: Dictionary = _states.get(team, {})
	if state.is_empty() or not bool(state.selecting) or tick >= int(state.deadline):
		return false
	if route < 0 or route >= route_count:
		return false
	state.route = route
	_activate(state, tick)
	return true


func advance(team: int, tick: int, fallback_route: int) -> bool:
	var state: Dictionary = _states.get(team, {})
	if state.is_empty() or not bool(state.selecting) or tick < int(state.deadline):
		return false
	state.route = fallback_route
	_activate(state, tick)
	return true


func _activate(state: Dictionary, tick: int) -> void:
	state.selecting = false
	state.confirmed = true
	state.activated_tick = tick


func consume_wave(team: int) -> Dictionary:
	var state: Dictionary = _states.get(team, {})
	if state.is_empty() or not bool(state.confirmed) or int(state.left) <= 0:
		return {}
	state.left = int(state.left) - 1
	return {
		"serial": int(state.serial),
		"route": int(state.route),
		"banner": int(state.left) == 0,
	}


## Волна не вышла на выбранный ряд (нет свободных id): вернуть заряд той же награде.
func refund_wave(team: int, serial: int) -> void:
	var state: Dictionary = _states.get(team, {})
	if state.is_empty() or int(state.serial) != serial:
		return
	state.left = mini(int(state.left) + 1, int(_cfg.get("blessing_waves", 3)))


func is_due(team: int, tick: int) -> bool:
	var state: Dictionary = _states.get(team, {})
	return not state.is_empty() and bool(state.selecting) and tick >= int(state.deadline)


func status(team: int) -> Dictionary:
	return _states.get(team, {}).duplicate()


func finish() -> void:
	_states.clear()
