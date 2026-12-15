class_name ArenaPracticeSim
extends ArenaSim
## Offline-only sandbox: uses the same cast, hit, collision and status rules.
## No changes to the ranked simulation or network protocol.

const CONFIG := "res://data/balance/training.json"
const DUMMY := ArenaConstants.ENTITY_BOT_HERO
const PLAYER := ArenaConstants.ENTITY_PLAYER_HERO
const DEFAULT_RULES := {"dps_window_sec": 3.0, "start_x": 0.0, "start_z": -10.0, "target_offset": 2.2,
	"patrol_half_width": 2.4, "patrol_input": 0.45, "stuck_ticks": 6}
var _rules: Dictionary = DEFAULT_RULES.duplicate()
var moving: bool = false
# Ревью #47: тики и урон в двух типизированных массивах (без float32 в Vector2.x).
var _hit_ticks: PackedInt32Array = PackedInt32Array()
var _hit_amounts: PackedFloat64Array = PackedFloat64Array()
var _window_ticks: int = 90
var _last_direction: float = 1.0
var _start_x: float = 0.0
var _patrol_half_width: float = 2.4
var _patrol_input: float = 0.45
var _target_offset: float = 2.2
var _stuck_limit: int = 6
var _stuck_for: int = 0
var _last_x: float = 0.0

func setup(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary, seed_value: int) -> void:
	# Ревью #47: битый или пропавший training.json не роняет тренировку — значения по умолчанию.
	var parsed: Variant = JSON.parse_string(FileAccess.get_file_as_string(CONFIG))
	_rules = DEFAULT_RULES.duplicate()
	if parsed is Dictionary:
		_rules.merge(parsed as Dictionary, true)
	else:
		push_warning("training.json missing or invalid; using default practice rules")
	_window_ticks = maxi(1, roundi(float(_rules.get("dps_window_sec", 3.0)) / ArenaConstants.TICK_DT))
	_start_x = float(_rules.get("start_x", 0.0))
	_patrol_half_width = float(_rules.get("patrol_half_width", 2.4))
	_patrol_input = float(_rules.get("patrol_input", 0.45))
	_target_offset = float(_rules.get("target_offset", 2.2))
	_stuck_limit = maxi(1, int(_rules.get("stuck_ticks", 6)))
	var practice_map := map_cfg.duplicate()
	for key: String in ["creeps", "tower", "strazh_boss", "side_camps"]:
		practice_map.erase(key)
	super.setup(practice_map, hero_cfg, core_cfg, seed_value)
	for id: int in [ArenaConstants.ENTITY_CORE_TEAM0, ArenaConstants.ENTITY_CORE_TEAM1]:
		_entities.erase(id)
		_entity_ids.erase(id)
	_collect_hero_ids()
	var start := Vector2(_start_x, float(_rules.get("start_z", -10.0)))
	debug_place(PLAYER, start)
	debug_place(DUMMY, start + Vector2(0, _target_offset))

func tick(inputs: Array) -> void:
	var practice_inputs := inputs.filter(func(i: Dictionary) -> bool: return int(i.id) != DUMMY)
	var movement := Vector2.ZERO
	if moving and not _is_snapshot_prediction:
		var x: float = Vector2(_entities[DUMMY].pos).x
		if x > _start_x + _patrol_half_width:
			_last_direction = -1.0
		elif x < _start_x - _patrol_half_width:
			_last_direction = 1.0
		# Bugbot #47: упёрся в край карты/препятствие до границы патруля — разворот.
		_stuck_for = _stuck_for + 1 if absf(x - _last_x) < 0.001 else 0
		if _stuck_for >= _stuck_limit:
			_last_direction = -_last_direction
			_stuck_for = 0
		_last_x = x
		movement.x = _last_direction * _patrol_input
	practice_inputs.append({"id": DUMMY, "move": movement, "cast": 0, "aim": Vector2.ZERO, "attack": false})
	super.tick(practice_inputs)
	var drop: int = 0
	while drop < _hit_ticks.size() and _tick - _hit_ticks[drop] >= _window_ticks:
		drop += 1
	if drop > 0:
		_hit_ticks = _hit_ticks.slice(drop)
		_hit_amounts = _hit_amounts.slice(drop)

func _check_win() -> void:
	pass

func _apply_damage(target: Dictionary, amount: float, attacker_id: int) -> void:
	if attacker_id == DUMMY:
		return
	if int(target.id) != DUMMY:
		super._apply_damage(target, amount, attacker_id)
		return
	# Give the dummy enough headroom for the normal damage calculation to report
	# the hit without overkill clipping. Never let the death pass see it depleted.
	var full := float(target.hp_max)
	target.hp = maxf(full, amount + full)
	super._apply_damage(target, amount, attacker_id)
	target.hp = full

func _record_readout(target: Dictionary, amount: float, is_heal: bool) -> void:
	super._record_readout(target, amount, is_heal)
	if not _is_snapshot_prediction and int(target.id) == DUMMY and not is_heal and amount > 0.0:
		var last: int = _hit_ticks.size() - 1
		if last >= 0 and _hit_ticks[last] == _tick:
			_hit_amounts[last] += amount
		else:
			_hit_ticks.append(_tick)
			_hit_amounts.append(amount)

## Ревью #47: сумма окна пересчитывается каждый раз (окно короткое) — без накопления ошибки.
func dps() -> float:
	var total: float = 0.0
	for amount: float in _hit_amounts:
		total += amount
	return total / (_window_ticks * ArenaConstants.TICK_DT)

func reset_cooldowns() -> void:
	var cds := PackedFloat32Array()
	cds.resize((_entities[PLAYER].skill_cd as PackedFloat32Array).size())
	_entities[PLAYER].skill_cd = cds
	_entities[PLAYER].attack_cd = 0.0

func place_moving_dummy(player_pos: Vector2, forward: Vector2) -> void:
	var desired := player_pos + forward * _target_offset
	debug_place(DUMMY, _move_body(player_pos, desired - player_pos, body_radius_of(DUMMY)))
	_start_x = Vector2(_entities[DUMMY].pos).x
	_last_x = _start_x
	_stuck_for = 0
	moving = true
