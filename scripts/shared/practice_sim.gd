class_name ArenaPracticeSim
extends ArenaSim
## Offline-only sandbox: uses the same cast, hit, collision and status rules.
## No changes to the ranked simulation or network protocol.

const CONFIG := "res://data/balance/training.json"
const DUMMY := ArenaConstants.ENTITY_BOT_HERO
const PLAYER := ArenaConstants.ENTITY_PLAYER_HERO
var _rules: Dictionary
var moving: bool = false
var _hits: Array[Vector2] = []
var _damage_window: float = 0.0
var _window_ticks: int
var _last_direction: float = 1.0

func setup(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary, seed_value: int) -> void:
	_rules = JSON.parse_string(FileAccess.get_file_as_string(CONFIG))
	_window_ticks = maxi(1, roundi(float(_rules.dps_window_sec) / ArenaConstants.TICK_DT))
	var practice_map := map_cfg.duplicate()
	for key: String in ["creeps", "tower", "strazh_boss", "side_camps"]:
		practice_map.erase(key)
	super.setup(practice_map, hero_cfg, core_cfg, seed_value)
	for id: int in [ArenaConstants.ENTITY_CORE_TEAM0, ArenaConstants.ENTITY_CORE_TEAM1]:
		_entities.erase(id)
		_entity_ids.erase(id)
	_collect_hero_ids()
	var start := Vector2(float(_rules.start_x), float(_rules.start_z))
	debug_place(PLAYER, start)
	debug_place(DUMMY, start + Vector2(0, float(_rules.target_offset)))

func tick(inputs: Array) -> void:
	var practice_inputs := inputs.filter(func(i: Dictionary) -> bool: return int(i.id) != DUMMY)
	var movement := Vector2.ZERO
	if moving and not _is_snapshot_prediction:
		var x: float = Vector2(_entities[DUMMY].pos).x
		var distance: float = float(_rules.patrol_half_width)
		if x > float(_rules.start_x) + distance:
			_last_direction = -1.0
		elif x < float(_rules.start_x) - distance:
			_last_direction = 1.0
		movement.x = _last_direction * float(_rules.patrol_input)
	practice_inputs.append({"id": DUMMY, "move": movement, "cast": 0, "aim": Vector2.ZERO, "attack": false})
	super.tick(practice_inputs)
	while not _hits.is_empty() and _tick - int(_hits.front().x) >= _window_ticks:
		_damage_window -= _hits.pop_front().y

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
		if not _hits.is_empty() and int(_hits.back().x) == _tick:
			_hits[_hits.size() - 1].y += amount
		else:
			_hits.append(Vector2(float(_tick), amount))
		_damage_window += amount

func dps() -> float:
	return maxf(0.0, _damage_window) / (_window_ticks * ArenaConstants.TICK_DT)

func reset_cooldowns() -> void:
	_entities[PLAYER].skill_cd = PackedFloat32Array([0.0, 0.0, 0.0])
	_entities[PLAYER].attack_cd = 0.0

func place_moving_dummy(player_pos: Vector2, forward: Vector2) -> void:
	var desired := player_pos + forward * float(_rules.target_offset)
	debug_place(DUMMY, _move_body(player_pos, desired - player_pos, body_radius_of(DUMMY)))
	_rules.start_x = Vector2(_entities[DUMMY].pos).x
	moving = true
