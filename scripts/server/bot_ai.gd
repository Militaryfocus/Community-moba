class_name ArenaBotAI
extends RefCounted
## Бот героя (только на сервере). Видит то же, что его команда (get_state_for_team).
## 1 на 1 — как раньше: бой с героем в engage_range, иначе осада ближайшего строения.
## 5 на 5 (решение №19): у бота своя линия по месту в строю, он идёт с крипами, не лезет
## под вражескую башню без своих крипов, обходит логово Стража, отступает при малом hp
## (гистерезис retreat_hp_frac / return_hp_frac) и применяет умения по их виду.

## Состояние ботов одного матча (экземпляр у ArenaGameServer): кто отступает (гистерезис).
var _retreating: Dictionary = {}
var _stone_visit_until: Dictionary[int, int] = {}
var _stone_visit_ready: Dictionary[int, int] = {}
var _side_orders: Dictionary[int, Dictionary] = {}
var _side_ready_at: Dictionary[int, int] = {}
var _side_last_foe: Dictionary[int, int] = {}
var _side_completed: int = 0

var _blessing_escort_ticks: int = 0
var _blessing_rally_ticks: int = 0
var _escort_seats: Dictionary[int, Array] = {}
var _escort_guards: Dictionary[int, Dictionary] = {}


## Team-local requests. Reactions are intents, not teleports; server simulation still owns movement.
const SIGNAL_ATTACK: int = ArenaTeamSignalWire.ATTACK
const SIGNAL_RETREAT: int = ArenaTeamSignalWire.RETREAT
const SIGNAL_HELP: int = ArenaTeamSignalWire.HELP
const SIGNAL_MISSING: int = ArenaTeamSignalWire.MISSING
var _signal_orders: Dictionary[int, Dictionary] = {}
var _signal_seen: Dictionary = {}
var _signal_objective_announced: Dictionary = {}
var _signal_auto_after: Dictionary = {}
var _signal_poll_at: int = 0
var _signal_arrivals: int = 0

func team_signal_arrivals() -> int:
	return _signal_arrivals


func _store_signal_order(id: int, kind: int, pos: Vector2, tick: int, sec: float) -> void:
	_signal_orders[id] = {"kind": kind, "pos": pos, "until": tick + roundi(sec / ArenaConstants.TICK_DT), "arrived": false}


func accept_team_signal(sim: ArenaSim, bot_ids: Array[int], cfg: Dictionary, team: int, kind: int, pos: Vector2, max_dist: float = INF) -> int:
	var rules: Dictionary = cfg.get("team_signals", {})
	if rules.is_empty() or sim.lineup().is_empty() or not pos.is_finite() or not [SIGNAL_ATTACK, SIGNAL_RETREAT, SIGNAL_HELP, SIGNAL_MISSING].has(kind):
		return 0
	_team_view(sim, team) # Initialize/reset state before saving orders.
	var candidates: Array[Dictionary] = []
	for id: int in bot_ids:
		var b: Dictionary = sim.get_entity_view(id)
		if b.is_empty() or int(b.team) != team or not bool(b.alive):
			continue
		var distance: float = Vector2(b.pos).distance_to(pos)
		if distance > max_dist:
			continue
		if kind == SIGNAL_ATTACK and (float(b.hp) <= float(b.hp_max) * float(rules.attack_min_hp_frac) or is_retreating(id)):
			continue
		if kind == SIGNAL_RETREAT and distance > float(rules.retreat_radius):
			continue
		if kind == SIGNAL_HELP and distance > float(rules.get("help_radius", rules.hold_radius)):
			continue
		if kind == SIGNAL_MISSING and not _missing_concerns(sim, id, cfg, pos):
			continue
		candidates.append({"id": id, "d": distance})
	candidates.sort_custom(func(a: Dictionary, b: Dictionary) -> bool:
		return int(a.id) < int(b.id) if is_equal_approx(float(a.d), float(b.d)) else float(a.d) < float(b.d))
	var limit: int = mini(int(rules.attack_limit), candidates.size()) if kind == SIGNAL_ATTACK or kind == SIGNAL_HELP else candidates.size()
	var seconds: float = float(rules.attack_sec)
	match kind:
		SIGNAL_RETREAT: seconds = float(rules.retreat_sec)
		SIGNAL_HELP: seconds = float(rules.help_sec)
		SIGNAL_MISSING: seconds = float(rules.caution_sec)
	for i: int in limit:
		_store_signal_order(int(candidates[i].id), kind, pos, sim.get_tick(), seconds)
	return limit


## Optional integrations supply only PUBLIC objectives (id, pos, remaining ticks).
## Live guardian/river decisions below still use the team-filtered entity list.
func team_signal_pings(sim: ArenaSim, bot_ids: Array[int], cfg: Dictionary, objectives: Array[Dictionary] = []) -> Array[Dictionary]:
	var out: Array[Dictionary] = []
	var rules: Dictionary = cfg.get("team_signals", {})
	if rules.is_empty() or sim.lineup().is_empty():
		return out
	var now: int = sim.get_tick()
	if _view_sim == sim.get_instance_id() and now < _signal_poll_at:
		return out
	_team_view(sim, ArenaConstants.TEAM_PLAYER)
	_signal_poll_at = now + maxi(1, roundi(float(rules.poll_sec) / ArenaConstants.TICK_DT))
	var public_objectives := objectives.duplicate()
	var guardian := sim.guardian_spawn_hint()
	if not guardian.is_empty():
		public_objectives.append(guardian)
	for team: int in [ArenaConstants.TEAM_PLAYER, ArenaConstants.TEAM_BOT]:
		var state: Dictionary = _team_view(sim, team)
		var visible: Dictionary = {}
		for e: Dictionary in state.entities:
			if int(e.kind) == ArenaConstants.KIND_HERO and int(e.team) != team:
				var key := Vector2i(team, int(e.id))
				visible[key] = true
				if bool(e.alive):
					_signal_seen[key] = {"tick": now, "pos": e.pos}
				else:
					_signal_seen.erase(key)
		var sender: int = 0
		for id: int in bot_ids:
			var bot: Dictionary = sim.get_entity_view(id)
			if not bot.is_empty() and int(bot.team) == team and bool(bot.alive):
				sender = id
				break
		if sender == 0 or now < int(_signal_auto_after.get(team, 0)):
			continue
		for objective: Dictionary in public_objectives:
			var key := Vector2i(team, int(objective.id))
			var left: int = int(objective.ticks)
			var spawn_at := now + left
			if left > 0 and float(left) * ArenaConstants.TICK_DT <= float(rules.objective_lead_sec) and int(_signal_objective_announced.get(key, -1)) != spawn_at:
				_signal_objective_announced[key] = spawn_at
				out.append({"team": team, "sender": sender, "kind": SIGNAL_ATTACK, "pos": objective.pos})
				break
		if out.is_empty() or int(out.back().team) != team:
			for key: Vector2i in _signal_seen.keys():
				if key.x != team or visible.has(key):
					continue
				var last: Dictionary = _signal_seen[key]
				if float(now - int(last.tick)) * ArenaConstants.TICK_DT >= float(rules.missing_after_sec):
					_signal_seen.erase(key)
					out.append({"team": team, "sender": sender, "kind": SIGNAL_MISSING, "pos": last.pos})
					break
		if not out.is_empty() and int(out.back().team) == team:
			_signal_auto_after[team] = now + roundi(float(rules.auto_gap_sec) / ArenaConstants.TICK_DT)
	return out


func _signal_input(sim: ArenaSim, id: int, me: Dictionary, cfg: Dictionary, support: int,
		own_towers: Array[Dictionary], own_core: Dictionary, foe_towers: Array[Dictionary],
		my_creeps: Array[Dictionary], boss: Dictionary, tower_range: float) -> Dictionary:
	var order: Dictionary = _signal_orders.get(id, {})
	if order.is_empty():
		return {}
	if sim.get_tick() >= int(order.until):
		_signal_orders.erase(id)
		return {}
	var kind: int = int(order.kind)
	if kind == SIGNAL_MISSING:
		return {}
	var rules: Dictionary = cfg.team_signals
	var pos: Vector2 = me.pos
	var goal: Vector2 = order.pos
	var dist: float = float(rules.hold_radius)
	if kind == SIGNAL_RETREAT:
		var nearest: Dictionary = own_core
		var best: float = INF
		for tower: Dictionary in own_towers:
			var d: float = pos.distance_squared_to(tower.pos)
			if d < best:
				best = d
				nearest = tower
		if nearest.is_empty():
			return {}
		goal = nearest.pos
		dist = float(rules.secure_radius)
	elif kind == SIGNAL_ATTACK:
		dist = float(rules.arrival_radius)
		if pos.distance_to(goal) <= dist and not bool(order.arrived):
			order.arrived = true
			_signal_arrivals += 1
	var dir: Vector2 = (goal - pos).normalized() if pos.distance_to(goal) > dist else Vector2.ZERO
	dir = _respect_towers(pos, dir, foe_towers, my_creeps, tower_range, cfg)
	# Intentional approach to an objective is not routed around its lair.
	if kind != SIGNAL_ATTACK or boss.is_empty() or goal.distance_to(Vector2(boss.pos)) > sim.lair_radius():
		dir = _avoid_lair(sim, pos, dir, cfg, boss)
	if _side_orders.has(id) and not (cfg.get("side_path", {}) as Dictionary).is_empty():
		_cancel_side_order(id, sim.get_tick(), cfg.side_path)
	last_branch[id] = "team_signal"
	return {"move": dir, "cast": support, "aim": (goal - pos).normalized(), "attack": true}


func blessing_escort_bot_ticks() -> int:
	return _blessing_escort_ticks


func blessing_rally_bot_ticks() -> int:
	return _blessing_rally_ticks


func side_path_completed_count() -> int:
	return _side_completed


func side_path_reservations(team: int) -> int:
	var count: int = 0
	for order: Dictionary in _side_orders.values():
		if int(order.team) == team and not bool(order.retreat):
			count += 1
	return count


## Вид команды на текущий тик: 10 ботов одной команды не собирают состояние заново.
var _view_tick: int = -1
var _view_sim: int = 0
var _views: Dictionary = {}
## Замеченные позиции героев по командам: team*256+id → [тик, позиция, скорость] (упреждение умений).
var _track: Dictionary = {}
## Последняя ветка решения бота (для статистики и тестов): retreat, boss, camp, fight, push, idle.
var last_branch: Dictionary = {}


func is_retreating(id: int) -> bool:
	return bool(_retreating.get(id, false))


## Разовое решение без памяти матча (тесты 1 на 1): новый экземпляр на вызов.
static func think(sim: ArenaSim, self_id: int, cfg: Dictionary, hero_cfg: Dictionary) -> Dictionary:
	return ArenaBotAI.new().decide(sim, self_id, cfg, hero_cfg)


func _team_view(sim: ArenaSim, team: int) -> Dictionary:
	if _view_tick != sim.get_tick() or _view_sim != sim.get_instance_id():
		_views.clear()
		_escort_seats.clear()
		_escort_guards.clear()
		if _view_sim != sim.get_instance_id():
			_track.clear() # новый матч: прежние замеры скоростей не нужны
			_side_orders.clear()
			_stone_visit_until.clear()
			_stone_visit_ready.clear()
			_side_ready_at.clear()
			_side_last_foe.clear()
			_side_completed = 0
			_signal_orders.clear()
			_signal_seen.clear()
			_signal_objective_announced.clear()
			_signal_auto_after.clear()
			_signal_poll_at = 0
			_signal_arrivals = 0
			_blessing_escort_ticks = 0
			_blessing_rally_ticks = 0
		_view_tick = sim.get_tick()
		_view_sim = sim.get_instance_id()
	if not _views.has(team):
		_views[team] = sim.get_state_for_team(team, false)
		_update_track(team, _views[team], sim.get_tick())
	return _views[team]


static func _idle() -> Dictionary:
	return {"move": Vector2.ZERO, "cast": ArenaConstants.SKILL_NONE, "aim": Vector2.ZERO}


func decide(sim: ArenaSim, self_id: int, cfg: Dictionary, hero_cfg: Dictionary, bot_ids: Array[int] = []) -> Dictionary:
	var me: Dictionary = sim.get_entity_view(self_id)
	if me.is_empty() or not bool(me.alive):
		_retreating.erase(self_id)
		_stone_visit_until.erase(self_id)
		_stone_visit_ready.erase(self_id)
		_signal_orders.erase(self_id)
		_side_orders.erase(self_id)
		_side_last_foe.erase(self_id)
		last_branch[self_id] = "dead"
		return _idle()
	var own_cfg: Dictionary = sim.hero_cfg_of(self_id)
	if not own_cfg.is_empty():
		hero_cfg = own_cfg
	var five: bool = not sim.lineup().is_empty()
	var my_team: int = int(me.team)
	var my_pos: Vector2 = Vector2(me.pos)
	var state: Dictionary = _team_view(sim, my_team) if five else sim.get_state_for_team(my_team, false)
	var foes: Array[Dictionary] = []
	var nearest_foe: Dictionary = {}
	var nearest_dist: float = INF
	var foe_core: Dictionary = {}
	var foe_core_dist: float = INF
	var own_core: Dictionary = {}
	var foe_towers: Array[Dictionary] = []
	var own_towers: Array[Dictionary] = []
	var my_creeps: Array[Dictionary] = []
	var allies: Array[Dictionary] = []
	var camps: Array[Dictionary] = []
	var boss: Dictionary = {}
	var spirit: Dictionary = {}
	var dead_foes: int = 0
	for e: Dictionary in state.entities:
		var kind: int = int(e.kind)
		if kind == ArenaConstants.KIND_STRAZH:
			boss = e
		if kind == ArenaConstants.KIND_RIVER_SPIRIT and bool(e.alive):
			spirit = e
			continue
		if kind == ArenaConstants.KIND_HERO and int(e.team) != my_team and int(e.team) != ArenaConstants.TEAM_NONE and not bool(e.alive):
			dead_foes += 1
		if not bool(e.alive):
			continue
		if kind == ArenaConstants.KIND_CAMP:
			camps.append(e)
			continue
		if int(e.team) == my_team:
			if kind == ArenaConstants.KIND_CORE:
				own_core = e
			elif kind == ArenaConstants.KIND_CREEP:
				my_creeps.append(e)
			elif kind == ArenaConstants.KIND_HERO:
				allies.append(e)
			elif kind == ArenaConstants.KIND_TOWER:
				own_towers.append(e)
			continue
		if int(e.team) == ArenaConstants.TEAM_NONE:
			continue
		var d: float = Vector2(e.pos).distance_to(my_pos)
		if kind == ArenaConstants.KIND_HERO:
			foes.append(e)
			if d < nearest_dist:
				nearest_dist = d
				nearest_foe = e
		elif kind == ArenaConstants.KIND_CORE or kind == ArenaConstants.KIND_TOWER:
			if kind == ArenaConstants.KIND_TOWER:
				foe_towers.append(e)
			if sim.is_protected_id(int(e.id)):
				continue
			var score: float = d
			if five:
				# Своя линия важнее: строение на чужой линии «дальше» на 12 м.
				score += float(cfg.get("off_lane_penalty", 12.0)) if signf(Vector2(e.pos).x) != signf(_lane_x(sim, self_id, cfg)) and kind == ArenaConstants.KIND_TOWER else 0.0
			if score < foe_core_dist:
				foe_core_dist = score
				foe_core = e
	var hp_frac: float = float(me.hp) / maxf(1.0, float(me.hp_max))
	var tower_range: float = float(cfg.get("tower_range", 7.0))
	# Цель боя: в 1 на 1 — ближайший герой; в 5 на 5 — самый «убиваемый» (ближе и слабее),
	# плюс враг у своей башни, если бот недалеко (защита строений).
	var foe: Dictionary = nearest_foe
	var foe_dist: float = nearest_dist
	if five:
		foe = _pick_focus(my_pos, foes, own_towers, cfg, float(hero_cfg.get("attack_range", 2.0)), tower_range)
		foe_dist = INF if foe.is_empty() else Vector2(foe.pos).distance_to(my_pos)
	# Расклад сил рядом: hp и уровни своих (вместе с ботом) против врагов в group_radius.
	var outnumbered: bool = false
	if five:
		var group_r: float = float(cfg.get("group_radius", 10.0))
		var ally_power: float = 0.0
		var foe_power: float = 0.0
		var foes_near: int = 0
		for a: Dictionary in allies:
			if Vector2(a.pos).distance_to(my_pos) <= group_r:
				ally_power += _power(a)
		for f: Dictionary in foes:
			if Vector2(f.pos).distance_to(my_pos) <= group_r:
				foe_power += _power(f)
				foes_near += 1
		outnumbered = foes_near >= 2 and foe_power > ally_power * float(cfg.get("outnumbered_ratio", 1.35))
	var retreat_at: float = float(cfg.get("retreat_hp_frac", 0.3))
	if outnumbered:
		retreat_at = maxf(retreat_at, float(cfg.get("outnumbered_retreat_hp_frac", 0.5)))
	var return_at: float = maxf(float(cfg.get("return_hp_frac", 0.6)), retreat_at) if five else retreat_at
	var retreating: bool = hp_frac < retreat_at or (bool(_retreating.get(self_id, false)) and hp_frac < return_at)
	_retreating[self_id] = retreating
	var support: int = _support_cast(sim, self_id, me, hero_cfg, cfg, allies, nearest_dist)
	var escort_rules: Dictionary = cfg.get("blessing_escort", {})
	var blessing: Dictionary = state.get("own_blessing", {})
	var active_wave := false
	if five and bool(escort_rules.get("enabled", false)) and not blessing.is_empty():
		for creep: Dictionary in my_creeps:
			if int(creep.get("blessing_serial", 0)) == int(blessing.serial):
				active_wave = true
				break
	var first_in := int(blessing.get("first_wave_in", -1))
	var early_rally := five and bool(escort_rules.get("enabled", false)) and bool(escort_rules.get("rally_enabled", false)) \
		and not active_wave and first_in > 0 and float(first_in) * ArenaConstants.TICK_DT <= float(escort_rules.rally_lead_sec)
	var guard: Dictionary = {}
	if active_wave or early_rally:
		# An empty decision is cached too; only team-visible rows enter the plan.
		if not _escort_guards.has(my_team):
			var guard_candidates: Array[int] = []
			for ally_id: int in bot_ids:
				var order: Dictionary = _signal_orders.get(ally_id, {})
				if int(order.get("kind", 0)) != SIGNAL_RETREAT or sim.get_tick() >= int(order.get("until", 0)):
					guard_candidates.append(ally_id)
			_escort_guards[my_team] = _escort_guard(blessing, escort_rules, cfg, guard_candidates, allies, foes, own_towers, own_core, tower_range)
		guard = _escort_guards[my_team]
	var is_guard := int(guard.get("id", -1)) == self_id
	var local_defense := (active_wave or early_rally) and _escort_defending(my_pos, foes, own_towers, own_core, cfg, escort_rules, tower_range)
	var defense_priority := not retreating and (is_guard or local_defense)
	if is_guard and not retreating and (my_pos.distance_to(Vector2(guard.pos)) > float(cfg.defend_dist)
			or foe.is_empty() or Vector2(foe.pos).distance_to(Vector2(guard.pos)) > tower_range + float(escort_rules.defend_radius_pad)):
		var home := (Vector2(guard.pos) - my_pos).normalized()
		if outnumbered and not nearest_foe.is_empty():
			home = home.lerp((my_pos - Vector2(nearest_foe.pos)).normalized(), float(escort_rules.guard_escape_blend)).normalized()
		if _side_orders.has(self_id):
			_cancel_side_order(self_id, sim.get_tick(), cfg.get("side_path", {}))
		last_branch[self_id] = "blessing_defend"
		return {"move": _avoid_lair(sim, my_pos, _respect_towers(my_pos, home, foe_towers, my_creeps, tower_range, cfg), cfg, boss),
			"cast": support, "aim": home, "attack": true}
	if five and _signal_orders.has(self_id):
		var directive: Dictionary = _signal_orders[self_id]
		if (not retreating and not defense_priority) or int(directive.kind) == SIGNAL_RETREAT:
			var command: Dictionary = _signal_input(sim, self_id, me, cfg, support, own_towers,
				own_core, foe_towers, my_creeps, boss, tower_range)
			if not command.is_empty():
				return command
	if five and not retreating and not outnumbered and not defense_priority:
		var objective: Dictionary = sim.river_spirit.cfg.get("bot", {})
		var goal: Vector2 = Vector2(spirit.pos) if not spirit.is_empty() else sim.river_spirit.next_position(sim.get_tick(), float(objective.get("approach_notice_sec", 0.0)))
		if goal.is_finite() and _join_river_objective(objective, self_id, hp_frac, my_pos, nearest_dist, goal, allies, bot_ids):
			var toward: Vector2 = goal - my_pos
			var reach: float = float(objective.get("rally_radius", 3.2))
			if not spirit.is_empty():
				reach = float(hero_cfg.get("attack_range", 2.0)) + sim.body_radius_of(int(spirit.id)) - float(cfg.get("approach_margin", 0.2))
			elif toward.length() <= reach:
				# Не стоять раньше срока: рядом с точкой обычный приоритет боя.
				reach = -1.0
			if reach >= 0.0:
				var go: Vector2 = toward.normalized() if toward.length() > reach else Vector2.ZERO
				go = _respect_towers(my_pos, go, foe_towers, my_creeps, tower_range, cfg)
				if _side_orders.has(self_id):
					_cancel_side_order(self_id, sim.get_tick(), cfg.get("side_path", {}))
				last_branch[self_id] = "river_spirit"
				return {"move": _avoid_lair(sim, my_pos, go, cfg, boss), "cast": support, "aim": toward.normalized(), "attack": true}
	if sim.recall_active_until(self_id) > 0:
		last_branch[self_id] = "recall_channel"
		return _idle()
	if five and not retreating and not outnumbered and not defense_priority and not active_wave \
			and not early_rally and not _side_orders.has(self_id) and not _signal_orders.has(self_id):
		var rules := sim.stone_rules()
		if not rules.is_empty() and nearest_dist >= float(rules.get("bot_safety_distance", INF)):
			var goal := sim.bot_heal_stone_goal(my_pos, hp_frac)
			if goal.is_finite() and not _under_tower(goal, foe_towers, tower_range):
				var tick := sim.get_tick()
				if tick >= int(_stone_visit_ready.get(self_id, 0)):
					var limit := maxi(1, roundi(float(rules.get("bot_max_visit_sec", 0.0)) / ArenaConstants.TICK_DT))
					var repeat := maxi(1, roundi(float(rules.get("bot_repeat_delay_sec", 0.0)) / ArenaConstants.TICK_DT))
					_stone_visit_until[self_id] = tick + limit
					_stone_visit_ready[self_id] = tick + limit + repeat
				if tick < int(_stone_visit_until.get(self_id, 0)):
					last_branch[self_id] = "heal_stone"
					return {"move": (goal - my_pos).normalized(), "cast": support, "aim": Vector2.ZERO}
	if five and not defense_priority and not (cfg.get("side_path", {}) as Dictionary).is_empty():
		var to_home: Vector2 = _move_toward(me, own_core, 0.0) if not own_core.is_empty() else Vector2.ZERO
		var path_move: Vector2 = _side_step(sim, self_id, me, cfg.side_path, nearest_foe, nearest_dist, to_home, retreating, outnumbered, hp_frac)
		if path_move.is_finite():
			var move: Vector2 = _respect_towers(my_pos, path_move, foe_towers, my_creeps, tower_range, cfg)
			if _side_advances(path_move, move):
				last_branch[self_id] = "side_path"
				# Do not dash across corners: follow the lane or keep a support cast.
				var out := {"move": move, "cast": support, "aim": move}
				if not nearest_foe.is_empty():
					out["attack"] = true
				return out
			# Tower steering is not progress toward the waypoint. Release this
			# order immediately and run ordinary combat/retreat logic.
			_cancel_side_order(self_id, sim.get_tick(), cfg.side_path)
	if retreating and not own_core.is_empty():
		if sim.bot_should_recall(self_id, nearest_dist):
			if _side_orders.has(self_id):
				_cancel_side_order(self_id, sim.get_tick(), cfg.get("side_path", {}))
			last_branch[self_id] = "recall_channel"
			var recall := _idle()
			recall["recall"] = true
			return recall
		var home: Vector2 = _move_toward(me, own_core, float(cfg.get("fountain_stop_dist", 2.5)))
		var away: Vector2 = home if nearest_foe.is_empty() else (my_pos - Vector2(nearest_foe.pos)).normalized().lerp(home, 0.5).normalized()
		var escape: int = support if support != ArenaConstants.SKILL_NONE else _escape_cast(sim, self_id, hero_cfg, cfg, nearest_dist)
		last_branch[self_id] = "retreat"
		return {"move": _avoid_lair(sim, my_pos, home, cfg, boss) if five else home, "cast": escape, "aim": away}

	if early_rally and not is_guard and not retreating and not outnumbered and not local_defense:
		var approaching := _escort_rally(sim, self_id, me, blessing, escort_rules, cfg, bot_ids, foes, foe_towers,
			my_creeps, boss, support, tower_range, nearest_dist)
		if not approaching.is_empty():
			if _side_orders.has(self_id):
				_cancel_side_order(self_id, sim.get_tick(), cfg.get("side_path", {}))
			_blessing_rally_ticks += 1
			last_branch[self_id] = "blessing_rally"
			return approaching

	if active_wave and not is_guard and not retreating and not outnumbered and not local_defense:
		var escort := _escort_wave(sim, self_id, me, blessing, escort_rules, cfg, hero_cfg, bot_ids,
			my_creeps, foe_towers, boss, support, tower_range)
		if not escort.is_empty():
			if _side_orders.has(self_id):
				_cancel_side_order(self_id, sim.get_tick(), cfg.get("side_path", {}))
			_blessing_escort_ticks += 1
			last_branch[self_id] = "blessing_escort"
			return escort

	# Цели карты (5 на 5): Страж всей командой при перевесе, лагеря — бойцы и убийцы в затишье.
	# Затишье: нет цели боя (в том числе защиты башни) и ни один враг не ближе objective_foe_dist.
	# Условие по nearest_dist — страховка: при engage_range > objective_foe_dist пустой фокус уже значит «врагов ближе engage_range нет».
	if five and not defense_priority and foe.is_empty() and nearest_dist > float(cfg.get("objective_foe_dist", 8.0)):
		var allies_alive: int = allies.size()
		var take_boss: bool = not boss.is_empty() and bool(boss.alive) and hp_frac >= float(cfg.get("objective_min_hp_frac", 0.45)) \
			and allies_alive >= int(cfg.get("strazh_min_allies", 3)) and allies_alive - (ArenaConstants.TEAM_SIZE_5V5 - dead_foes) >= int(cfg.get("strazh_min_lead", 1)) \
			and not _foes_near(Vector2(boss.pos), foes, float(cfg.get("strazh_foe_clear_dist", 10.0)))
		if take_boss:
			var to_boss: Vector2 = Vector2(boss.pos) - my_pos
			# Подходит в логово (будит Стража даже дальнобойным), но не дальше своей атаки.
			var boss_reach: float = minf(float(hero_cfg.get("attack_range", 2.0)) + sim.body_radius_of(int(boss.id)), sim.lair_radius()) - float(cfg.get("approach_margin", 0.2)) - 0.3
			var go: Vector2 = to_boss.normalized() if to_boss.length() > boss_reach else Vector2.ZERO
			last_branch[self_id] = "boss"
			go = _respect_towers(my_pos, go, foe_towers, my_creeps, tower_range, cfg)
			return {"move": go, "cast": support, "aim": to_boss.normalized()}
		var role: String = str(hero_cfg.get("role", ""))
		if (cfg.get("camp_roles", ["fighter", "assassin"]) as Array).has(role) and hp_frac >= float(cfg.get("camp_min_hp_frac", 0.55)):
			var camp: Dictionary = {}
			var camp_d: float = float(cfg.get("camp_detour_dist", 11.0))
			for c: Dictionary in camps:
				# Возвращающийся к логову зверь неуязвим — его не ждут.
				if int(c.get("level", 0)) == ArenaCampRules.State.RETURN:
					continue
				var cd: float = Vector2(c.pos).distance_to(my_pos)
				if cd < camp_d:
					camp_d = cd
					camp = c
			if not camp.is_empty():
				var to_camp: Vector2 = Vector2(camp.pos) - my_pos
				var camp_reach: float = float(hero_cfg.get("attack_range", 2.0)) + sim.body_radius_of(int(camp.id)) - float(cfg.get("approach_margin", 0.2))
				# Бить зверя можно только изнутри зоны лагеря (leash от центра) — туда и встаёт.
				var center: Vector2 = sim.camp_center_of(int(camp.id))
				var inside: bool = not center.is_finite() or center.distance_to(my_pos) <= sim.camp_leash_radius() - 0.8
				var go_c: Vector2 = to_camp.normalized() if to_camp.length() > camp_reach or not inside else Vector2.ZERO
				last_branch[self_id] = "camp"
				go_c = _respect_towers(my_pos, go_c, foe_towers, my_creeps, tower_range, cfg)
				return {"move": _avoid_lair(sim, my_pos, go_c, cfg, boss), "cast": support, "aim": to_camp.normalized()}

	if not foe.is_empty() and (foe_dist < float(cfg.get("engage_range", 13.0)) or five):
		var to_foe: Vector2 = Vector2(foe.pos) - my_pos
		# Не гонится за героем под его башню без своих крипов (кроме добивания).
		var foe_frac: float = float(foe.hp) / maxf(1.0, float(foe.hp_max))
		var caution: Dictionary = _signal_orders.get(self_id, {})
		var careful: bool = int(caution.get("kind", 0)) == SIGNAL_MISSING and int(caution.until) > sim.get_tick()
		var dive: bool = five and _under_tower(Vector2(foe.pos), foe_towers, tower_range) and not _creeps_at_tower(Vector2(foe.pos), foe_towers, my_creeps, tower_range) and (careful or foe_frac > float(cfg.get("dive_finish_hp_frac", 0.25)))
		if not dive:
			var preferred: float = (float(hero_cfg.get("attack_range", 7.0)) + sim.body_radius_of(int(foe.id))) * float(cfg.get("preferred_dist_frac", 0.8))
			var move: Vector2 = Vector2.ZERO
			if foe_dist > preferred and not careful:
				move = to_foe.normalized()
			elif foe_dist < preferred * float(cfg.get("too_close_frac", 0.6)):
				move = -to_foe.normalized()
			if outnumbered and hp_frac < float(cfg.get("outnumbered_kite_hp_frac", 0.85)):
				# Против перевеса — пятится к своим, отвечая умениями.
				move = (my_pos - Vector2(foe.pos)).normalized().lerp(_move_toward(me, own_core, 0.0), 0.5).normalized() if not own_core.is_empty() else -to_foe.normalized()
			if five:
				move = _respect_towers(my_pos, move, foe_towers, my_creeps, tower_range, cfg)
				move = _avoid_lair(sim, my_pos, move, cfg, boss)
			var cast: int = support if support != ArenaConstants.SKILL_NONE else _pick_cast(sim, self_id, cfg, hero_cfg, foe_dist, to_foe, false, hp_frac, foe_frac, sim.body_radius_of(int(foe.id)))
			var cast_target := foe
			if five and support == ArenaConstants.SKILL_NONE and cast != ArenaConstants.SKILL_NONE \
					and _is_hard_control_skill(sim.skill_view(self_id, cast - 1)) and sim.bot_should_avoid_control(int(foe.id)):
				var replacement := _fresh_control_target(sim, self_id, cfg, hero_cfg, cast,
					my_pos, hp_frac, foes, foe_towers, my_creeps, tower_range)
				if not replacement.is_empty():
					cast_target = replacement
			var cast_direction := Vector2(cast_target.pos) - my_pos
			var out: Dictionary = {"move": move, "cast": cast, "aim": cast_direction.normalized()}
			if five:
				# Автоатака по героям в приоритете, пока бот в бою (иначе бил ближайшего крипа).
				out["attack"] = true
				_aim_skill(out, sim, self_id, hero_cfg, my_team, my_pos, cast_target)
			last_branch[self_id] = "fight"
			return out

	if not foe_core.is_empty():
		var to_core: Vector2 = Vector2(foe_core.pos) - my_pos
		var core_reach: float = float(hero_cfg.get("attack_range", 7.0)) + sim.body_radius_of(int(foe_core.id)) - float(cfg.get("approach_margin", 0.2))
		var push: Vector2 = to_core.normalized() if to_core.length() > core_reach else Vector2.ZERO
		if five:
			push = _lane_step(sim, self_id, my_pos, Vector2(foe_core.pos), push, cfg)
			push = _respect_towers(my_pos, push, foe_towers, my_creeps, tower_range, cfg)
			push = _avoid_lair(sim, my_pos, push, cfg, boss)
		var cast2: int = support if support != ArenaConstants.SKILL_NONE else _pick_cast(sim, self_id, cfg, hero_cfg, to_core.length(), to_core, true, hp_frac, 1.0)
		last_branch[self_id] = "push"
		return {"move": push, "cast": cast2, "aim": to_core.normalized()}
	return _idle()



static func _escort_defending(pos: Vector2, foes: Array[Dictionary], towers: Array[Dictionary],
		core: Dictionary, cfg: Dictionary, rules: Dictionary, tower_range: float) -> bool:
	var defend_distance: float = float(cfg.defend_dist)
	var threat_radius: float = tower_range + float(rules.defend_radius_pad)
	for tower: Dictionary in towers:
		var at: Vector2 = tower.pos
		if pos.distance_to(at) <= defend_distance and _foes_near(at, foes, threat_radius):
			return true
	return not core.is_empty() and pos.distance_to(Vector2(core.pos)) <= defend_distance \
		and _foes_near(core.pos, foes, threat_radius)


## Reserve the closest available bot when visible enemies threaten the other row
## or the core. Selecting from the stable team rows keeps a single guard even
## when only two or three bots remain alive.
static func _escort_guard(blessing: Dictionary, rules: Dictionary, cfg: Dictionary, bot_ids: Array[int],
		allies: Array[Dictionary], foes: Array[Dictionary], towers: Array[Dictionary], core: Dictionary, tower_range: float) -> Dictionary:
	if foes.is_empty():
		return {}
	var threat: Dictionary = {}
	var radius := tower_range + float(rules.defend_radius_pad)
	if not core.is_empty() and _foes_near(core.pos, foes, radius):
		threat = core
	else:
		var lane := signf(float(blessing.lane_x))
		for t: Dictionary in towers:
			if signf(Vector2(t.pos).x) != lane and _foes_near(t.pos, foes, radius):
				if threat.is_empty() or Vector2(t.pos).length_squared() > Vector2(threat.pos).length_squared():
					threat = t
	if threat.is_empty():
		return {}
	var guard_id := -1
	var closest := INF
	var at: Vector2 = threat.pos
	for ally: Dictionary in allies:
		var id: int = int(ally.id)
		if not bot_ids.has(id) or float(ally.hp) / maxf(1.0, float(ally.hp_max)) < maxf(float(rules.min_hp_frac), float(cfg.return_hp_frac)):
			continue
		var distance := Vector2(ally.pos).distance_squared_to(at)
		if distance < closest or (distance == closest and id < guard_id):
			guard_id = id
			closest = distance
	return {"id": guard_id, "pos": at}


func _take_escort_seat(team: int, id: int, limit: int) -> int:
	# Admit only decisions which reached escort after higher priorities.
	# Server iterates its authoritative bot roster deterministically.
	var seats: Array = _escort_seats.get(team, [])
	var rank := seats.find(id)
	if rank < 0:
		if seats.size() >= clampi(limit, 0, 3):
			return -1
		rank = seats.size()
		seats.append(id)
		_escort_seats[team] = seats

	return rank


func _escort_rally(sim: ArenaSim, id: int, me: Dictionary, blessing: Dictionary, rules: Dictionary,
		cfg: Dictionary, bot_ids: Array[int], foes: Array[Dictionary], towers: Array[Dictionary],
		creeps: Array[Dictionary], boss: Dictionary, support: int, tower_range: float, nearest_dist: float) -> Dictionary:
	if not bot_ids.has(id) or float(me.hp) / maxf(1.0, float(me.hp_max)) < maxf(float(rules.min_hp_frac), float(cfg.return_hp_frac)):
		return {}
	var lane_x := float(blessing.lane_x)
	var has_tower := false
	for tower: Dictionary in towers:
		if signf(Vector2(tower.pos).x) == signf(lane_x) and not sim.is_protected_id(int(tower.id)):
			has_tower = true
			break
	if not has_tower:
		return {}
	var away := -1.0 if int(me.team) == ArenaConstants.TEAM_PLAYER else 1.0
	var at := Vector2(lane_x, away * float(rules.rally_home_offset))
	var pos: Vector2 = me.pos
	var to := at - pos
	var distance := to.length()
	var clearance := float(rules.rally_foe_clearance)
	if distance <= float(rules.arrival_radius) or distance > float(rules.join_distance) or nearest_dist <= clearance or _foes_near(at, foes, clearance):
		return {}
	var direction := to.normalized()
	var move := _avoid_lair(sim, pos, _respect_towers(pos, direction, towers, creeps, tower_range, cfg), cfg, boss)
	if move.dot(direction) <= 0.0 or _take_escort_seat(int(me.team), id, int(rules.escort_bots)) < 0:
		return {}
	return {"move": move, "cast": support, "aim": direction, "attack": true}


func _escort_wave(sim: ArenaSim, id: int, me: Dictionary, blessing: Dictionary, rules: Dictionary,
		cfg: Dictionary, hero_cfg: Dictionary, bot_ids: Array[int], creeps: Array[Dictionary],
		foe_towers: Array[Dictionary], boss: Dictionary, support: int, tower_range: float) -> Dictionary:
	if not bot_ids.has(id) or float(me.hp) / maxf(1.0, float(me.hp_max)) < maxf(float(rules.min_hp_frac), float(cfg.return_hp_frac)):
		return {}
	var lane_x := float(blessing.lane_x)
	var forward := 1.0 if int(me.team) == ArenaConstants.TEAM_PLAYER else -1.0
	var wave: Dictionary = {}
	var tower: Dictionary = {}
	for c: Dictionary in creeps:
		var at: Vector2 = c.pos
		if int(c.get("blessing_serial", 0)) != int(blessing.serial) or signf(at.x) != signf(lane_x):
			continue
		if wave.is_empty() or (int(c.level) == ArenaStrazhBlessing.BANNER and int(wave.level) != ArenaStrazhBlessing.BANNER) \
				or (int(c.level) == int(wave.level) and at.y * forward > Vector2(wave.pos).y * forward):
			wave = c
	for t: Dictionary in foe_towers:
		var at: Vector2 = t.pos
		if signf(at.x) != signf(lane_x) or sim.is_protected_id(int(t.id)):
			continue
		if tower.is_empty() or at.y * forward < Vector2(tower.pos).y * forward:
			tower = t
	if wave.is_empty() or tower.is_empty():
		return {}
	var pos: Vector2 = me.pos
	var anchor: Vector2 = wave.pos
	var distance := pos.distance_squared_to(anchor)
	var join_dist := float(rules.join_distance)
	if distance > join_dist * join_dist:
		return {}
	var rank := _take_escort_seat(int(me.team), id, int(rules.escort_bots))
	if rank < 0:
		return {}

	var tower_pos: Vector2 = tower.pos
	var attack_range := float(hero_cfg.get("attack_range", 2.0))
	var tower_radius := sim.body_radius_of(int(tower.id))
	var reach := attack_range + tower_radius
	var inset := float(rules.siege_reach_inset) + float(rules.arrival_radius)
	var siege_radius := tower_radius + maxf(attack_range * 0.5, attack_range - inset)
	var to_tower := tower_pos - pos
	var ahead := float(rules.banner_follow_ahead if int(wave.level) == ArenaStrazhBlessing.BANNER else rules.follow_ahead)
	var target := Vector2(anchor.x + float(rank - 1) * float(rules.slot_spacing), anchor.y + forward * ahead)
	var siege := anchor.distance_to(tower_pos) <= float(rules.tower_wave_distance)
	if siege:
		# Approach on the wave side; stay outside the structure's collision body.
		var approach := Vector2(float(rank - 1) * float(rules.slot_spacing), -forward * siege_radius).normalized()
		target = tower_pos + approach * siege_radius
	var cast := support
	if siege and support == ArenaConstants.SKILL_NONE:
		cast = _pick_cast(sim, id, cfg, hero_cfg, to_tower.length(), to_tower, true,
			float(me.hp) / maxf(1.0, float(me.hp_max)), 1.0)
	var outside_strike := siege and to_tower.length() > reach
	var move := (target - pos).normalized() if outside_strike or target.distance_to(pos) > float(rules.arrival_radius) else Vector2.ZERO
	move = _respect_towers(pos, move, foe_towers, creeps, tower_range, cfg)
	move = _avoid_lair(sim, pos, move, cfg, boss)
	return {"move": move, "cast": cast, "aim": to_tower.normalized(), "attack": true}


## A tower-safe adjustment may still advance toward the waypoint.
## Zero is a valid order while the bot is on the current waypoint.
static func _side_advances(path_move: Vector2, steered: Vector2) -> bool:
	return steered.is_equal_approx(path_move) or path_move.dot(steered) > 0.0


func _cancel_side_order(id: int, now: int, cfg: Dictionary) -> void:
	_side_orders.erase(id)
	_side_ready_at[id] = now + roundi(float(cfg.get("cooldown_sec", 0.0)) / ArenaConstants.TICK_DT)


## Only voluntary routes reserve slots. Lane traffic, pursuits and emergency
## retreats never get redirected or have a dash cancelled by this limit.
func _side_step(sim: ArenaSim, id: int, me: Dictionary, cfg: Dictionary,
		foe: Dictionary, foe_dist: float, home: Vector2, retreating: bool,
		outnumbered: bool, hp_frac: float) -> Vector2:
	var paths: Array[Dictionary] = sim.side_paths()
	if paths.is_empty():
		return Vector2.INF
	var now: int = sim.get_tick()
	var team: int = int(me.team)
	var pos: Vector2 = Vector2(me.pos)
	if not _side_last_foe.has(id) or foe_dist <= float(cfg.cover_clear_dist):
		_side_last_foe[id] = now
	if _side_orders.has(id):
		var order: Dictionary = _side_orders[id]
		var points: PackedVector2Array = order.points
		var next: int = int(order.next)
		var step: int = int(order.step)
		if now >= int(order.deadline) or (retreating and not bool(order.retreat)):
			_side_orders.erase(id)
		else:
			if pos.distance_to(points[next]) <= float(cfg.waypoint_dist):
				next += step
				if next >= 0 and next < points.size():
					order.next = next
				else:
					_side_orders.erase(id)
					_side_completed += 1
			if _side_orders.has(id):
				return (points[next] - pos).normalized()
		_side_ready_at[id] = now + roundi(float(cfg.cooldown_sec) / ArenaConstants.TICK_DT)
		return Vector2.INF
	if now < int(_side_ready_at.get(id, 0)):
		return Vector2.INF
	var danger: bool = false
	if retreating and not foe.is_empty() and foe_dist <= float(cfg.danger_dist):
		var to_foe: Vector2 = (Vector2(foe.pos) - pos).normalized()
		danger = outnumbered or home.dot(to_foe) > 0.0
	var ambush: bool = not retreating and not outnumbered and not foe.is_empty() and hp_frac >= float(cfg.ambush_hp_frac)
	var cover: bool = not retreating and now * ArenaConstants.TICK_DT >= float(cfg.first_cover_sec) and (
		now - int(_side_last_foe[id])) * ArenaConstants.TICK_DT >= float(cfg.cover_after_sec)
	if not danger and (not ambush and not cover or side_path_reservations(team) >= int(cfg.team_limit)):
		return Vector2.INF
	var best: PackedVector2Array
	var best_entry: int = -1
	var best_d: float = float(cfg.entry_dist)
	for path: Dictionary in paths:
		if (cover or danger) and int(path.team) != team:
			continue
		var points: PackedVector2Array = path.points
		var last: int = points.size() - 1
		for entry: int in [0, last]:
			var dest: int = last if entry == 0 else 0
			if danger and entry != 0:
				continue
			if not danger and not cover and Vector2(foe.pos).distance_to(points[dest]) > float(cfg.ambush_dist):
				continue
			if not danger and not cover and (Vector2(foe.pos) - pos).dot(points[dest] - pos) <= 0.0:
				continue
			var distance: float = pos.distance_to(points[entry])
			if distance < best_d:
				best_entry = entry
				best_d = distance
				best = points
	if best_entry < 0:
		return Vector2.INF
	_side_orders[id] = {"team": team, "points": best, "next": best_entry,
		"step": 1 if best_entry == 0 else -1, "deadline": now + roundi(float(cfg.timeout_sec) / ArenaConstants.TICK_DT),
		"retreat": retreating}
	return (best[best_entry] - pos).normalized()


## Детерминированная ротация ближайших здоровых ботов.
static func _join_river_objective(cfg: Dictionary, id: int, hp: float, pos: Vector2,
		foe_dist: float, goal: Vector2, allies: Array[Dictionary], bot_ids: Array[int]) -> bool:
	if cfg.is_empty() or not bot_ids.has(id) or hp < float(cfg.get("min_hp_frac", 0.47)) or foe_dist <= float(cfg.get("fight_radius", 4.1)):
		return false
	var distance: float = pos.distance_squared_to(goal)
	if distance > pow(float(cfg.get("join_radius", 28.0)), 2):
		return false
	var rank: int = 0
	for ally: Dictionary in allies:
		var ally_id: int = int(ally.id)
		if ally_id == id or not bot_ids.has(ally_id) or float(ally.hp) / maxf(1.0, float(ally.hp_max)) < float(cfg.get("min_hp_frac", 0.47)):
			continue
		var candidate: float = Vector2(ally.pos).distance_squared_to(goal)
		if candidate < distance or (is_equal_approx(candidate, distance) and ally_id < id):
			rank += 1
	return rank < int(cfg.get("join_limit", 2))


## «Сила» героя для расклада боя: доля hp с поправкой на уровень.
static func _power(e: Dictionary) -> float:
	return float(e.hp) / maxf(1.0, float(e.hp_max)) * (1.0 + 0.1 * float(maxi(0, int(e.get("level", 1)) - 1)))


static func _foes_near(p: Vector2, foes: Array[Dictionary], radius: float) -> bool:
	for f: Dictionary in foes:
		if Vector2(f.pos).distance_to(p) <= radius:
			return true
	return false


## Выбор цели в 5 на 5: счёт = дистанция + focus_hp_weight × доля hp − бонус, если враг уже в
## досягаемости атаки. Кандидаты — враги в engage_range и враги у своей башни в defend_dist.
## Порядок сущностей в виде команды детерминирован (по id), при равенстве — меньший id.
static func _pick_focus(my_pos: Vector2, foes: Array[Dictionary], own_towers: Array[Dictionary], cfg: Dictionary, attack_range: float, tower_range: float) -> Dictionary:
	var best: Dictionary = {}
	var best_score: float = INF
	var engage: float = float(cfg.get("engage_range", 13.0))
	var defend: float = float(cfg.get("defend_dist", 18.0))
	for f: Dictionary in foes:
		var fp: Vector2 = Vector2(f.pos)
		var d: float = fp.distance_to(my_pos)
		var ok: bool = d < engage
		if not ok and d < defend:
			for t: Dictionary in own_towers:
				if Vector2(t.pos).distance_to(fp) <= tower_range + 2.0 and Vector2(t.pos).distance_to(my_pos) <= defend:
					ok = true
					break
		if not ok:
			continue
		var score: float = d + float(cfg.get("focus_hp_weight", 6.0)) * float(f.hp) / maxf(1.0, float(f.hp_max))
		if d <= attack_range + 1.0:
			score -= float(cfg.get("focus_reach_bonus", 2.0))
		if score < best_score - 0.0001:
			best_score = score
			best = f
	return best


## Прицел умения по выбранной цели: снаряд и зона — с упреждением по замеченной скорости
## цели; зона и умение на цель — с флагом прицела (aimed), чтобы попасть именно в неё.
func _aim_skill(out: Dictionary, sim: ArenaSim, self_id: int, hero_cfg: Dictionary, team: int, my_pos: Vector2, foe: Dictionary) -> void:
	var cast: int = int(out.cast)
	var skills: Array = _skills(hero_cfg)
	if cast < 1 or cast > skills.size():
		return
	var skill: Dictionary = skills[cast - 1]
	var kind: String = str(skill.get("kind", ""))
	var fp: Vector2 = Vector2(foe.pos)
	var vel: Vector2 = foe_velocity(team, int(foe.id))
	match kind:
		"projectile":
			var t: float = fp.distance_to(my_pos) / maxf(1.0, float(skill.get("speed", 16.0)))
			var lead: Vector2 = fp + vel * minf(t, 1.0)
			if lead.distance_to(my_pos) > 0.01:
				out.aim = (lead - my_pos).normalized()
		"aoe":
			if float(skill.get("place_frac", 0.6)) > 0.0:
				# Ревью #46: зона бьёт после замаха windup_sec — упреждение учитывает его.
				var lead2: Vector2 = fp + vel * minf(1.0, 0.35 + float(skill.get("windup_sec", 0.0)))
				var span: float = maxf(0.1, float(skill.get("range", 10.0)))
				out.aim = (lead2 - my_pos).limit_length(span) / span
				out.aimed = true
		"target":
			out.aimed = true


## Скорость героя по двум последним видам команды (что команда видела), иначе ноль.
func foe_velocity(team: int, id: int) -> Vector2:
	var row: Array = _track.get(team * 256 + id, [])
	return Vector2(row[2]) if row.size() == 3 else Vector2.ZERO


func _update_track(team: int, state: Dictionary, tick: int) -> void:
	for e: Dictionary in state.entities:
		if int(e.kind) != ArenaConstants.KIND_HERO or not bool(e.alive):
			continue
		var key: int = team * 256 + int(e.id)
		var prev: Array = _track.get(key, [])
		var vel: Vector2 = Vector2.ZERO
		if prev.size() == 3 and tick - int(prev[0]) >= 1 and tick - int(prev[0]) <= 15:
			vel = (Vector2(e.pos) - Vector2(prev[1])) / (float(tick - int(prev[0])) * ArenaConstants.TICK_DT)
			if vel.length() > 12.0:
				vel = Vector2.ZERO # рывок или возрождение — не скорость бега
		_track[key] = [tick, Vector2(e.pos), vel]


## «Враг пропал» касается своей стороны карты; бот центральной линии (место 0)
## и метки у центральной оси касаются всех.
static func _missing_concerns(sim: ArenaSim, id: int, cfg: Dictionary, pos: Vector2) -> bool:
	var band: float = float((cfg.get("team_signals", {}) as Dictionary).get("missing_mid_band", 3.0))
	if absf(pos.x) <= band:
		return true
	for row: Dictionary in sim.lineup():
		if int(row.id) == id and is_zero_approx(float(row.get("slot", 0.0))):
			return true
	return signf(_lane_x(sim, id, cfg)) == signf(pos.x)


## Линия бота: отрицательное место в строю — левая (x = −5), положительное — правая, центр — по id.
static func _lane_x(sim: ArenaSim, self_id: int, cfg: Dictionary) -> float:
	var lane: float = float(cfg.get("lane_x", 5.0))
	for row: Dictionary in sim.lineup():
		if int(row.id) == self_id:
			var slot: float = float(row.get("slot", 0.0))
			if slot < 0.0:
				return -lane
			if slot > 0.0:
				return lane
			return lane if self_id % 2 == 0 else -lane
	return 0.0


## Пока до цели далеко, бот сначала выходит на свою линию, а не идёт напрямик через центр.
static func _lane_step(sim: ArenaSim, self_id: int, pos: Vector2, goal: Vector2, push: Vector2, cfg: Dictionary) -> Vector2:
	if push.is_zero_approx():
		return push
	var lane: float = _lane_x(sim, self_id, cfg)
	if absf(goal.y - pos.y) > float(cfg.get("lane_join_dist", 6.0)) and absf(pos.x - lane) > float(cfg.get("lane_width", 1.2)):
		var forward: float = signf(goal.y - pos.y)
		return (Vector2(lane, pos.y + forward * 2.0) - pos).normalized()
	return push


static func _under_tower(p: Vector2, towers: Array[Dictionary], reach: float) -> bool:
	for t: Dictionary in towers:
		if Vector2(t.pos).distance_to(p) <= reach + 0.5:
			return true
	return false


static func _creeps_at_tower(p: Vector2, towers: Array[Dictionary], creeps: Array[Dictionary], reach: float) -> bool:
	for t: Dictionary in towers:
		if Vector2(t.pos).distance_to(p) > reach + 0.5:
			continue
		for c: Dictionary in creeps:
			if Vector2(c.pos).distance_to(Vector2(t.pos)) <= reach:
				return true
	return false


## Не входит в радиус вражеской башни, если под ней нет своих крипов (крипы принимают огонь).
static func _respect_towers(pos: Vector2, move: Vector2, towers: Array[Dictionary], creeps: Array[Dictionary], reach: float, cfg: Dictionary) -> Vector2:
	for t: Dictionary in towers:
		var tp: Vector2 = Vector2(t.pos)
		var next: Vector2 = pos + move * 0.6
		if next.distance_to(tp) > reach + 0.6:
			continue
		var covered: bool = false
		for c: Dictionary in creeps:
			if Vector2(c.pos).distance_to(tp) <= reach:
				covered = true
				break
		if covered or float(t.hp) / maxf(1.0, float(t.hp_max)) < float(cfg.get("tower_low_hp_frac", 0.15)):
			continue
		var out: Vector2 = (pos - tp).normalized()
		return out if pos.distance_to(tp) < reach + 0.3 else Vector2.ZERO
	return move


## Обходит логово Стража, пока он жив и не в бою с командой: тангенциальный уклон.
## Ревью #35: Стража бот берёт из вида своей команды (тот же туман и кусты), а радиус
## логова — из map.json (strazh.lair_radius), запас — bot.json lair_margin.
static func _avoid_lair(sim: ArenaSim, pos: Vector2, move: Vector2, cfg: Dictionary, boss: Dictionary) -> Vector2:
	if boss.is_empty() or not bool(boss.alive) or move.is_zero_approx():
		return move
	var center: Vector2 = Vector2(boss.pos)
	var lair: float = sim.lair_radius() + float(cfg.get("lair_margin", 1.5))
	var off: Vector2 = pos - center
	var d: float = off.length()
	if d > lair + 1.0:
		return move
	var radial: Vector2 = off.normalized() if d > 0.01 else Vector2.RIGHT
	if move.dot(-radial) > 0.0:
		var tangent: Vector2 = Vector2(-radial.y, radial.x)
		if tangent.dot(move) < 0.0:
			tangent = -tangent
		return (tangent + radial * clampf((lair - d) / lair, 0.0, 1.0)).normalized()
	return move


static func _skills(hero_cfg: Dictionary) -> Array:
	return hero_cfg.get("skills", [])


static func _order(cfg: Dictionary, n: int) -> Array[int]:
	var out: Array[int] = []
	for v: Variant in cfg.get("skill_order", [3, 1, 2]):
		if int(v) >= 1 and int(v) <= n:
			out.append(int(v))
	for i: int in range(1, n + 1):
		if not out.has(i):
			out.append(i)
	return out


## Лечение и щиты: себе или союзнику с малым hp рядом.
static func _support_cast(sim: ArenaSim, self_id: int, me: Dictionary, hero_cfg: Dictionary, cfg: Dictionary, allies: Array[Dictionary], foe_dist: float) -> int:
	var skills: Array = _skills(hero_cfg)
	var low: float = float(cfg.get("support_hp_frac", 0.55))
	var my_frac: float = float(me.hp) / maxf(1.0, float(me.hp_max))
	for skill_no: int in _order(cfg, skills.size()):
		var idx: int = skill_no - 1
		if sim.get_skill_cd(self_id, idx) > 0.0:
			continue
		var skill: Dictionary = skills[idx]
		var kind: String = str(skill.get("kind", ""))
		if kind == "heal":
			var r: float = float(skill.get("radius", 0.0))
			if my_frac < low:
				return skill_no
			for a: Dictionary in allies:
				if Vector2(a.pos).distance_to(Vector2(me.pos)) <= r and float(a.hp) / maxf(1.0, float(a.hp_max)) < low:
					return skill_no
		elif kind == "shield":
			if str(skill.get("target", "self")) == "ally":
				for a: Dictionary in allies:
					if Vector2(a.pos).distance_to(Vector2(me.pos)) <= float(skill.get("range", 8.0)) and float(a.hp) / maxf(1.0, float(a.hp_max)) < low + 0.1 and sim.shield_of(int(a.id)) <= 0.0:
						return skill_no
			if my_frac < float(cfg.get("self_shield_hp_frac", 0.7)) and foe_dist < float(cfg.get("self_shield_foe_dist", 8.0)) and sim.shield_of(self_id) <= 0.0:
				return skill_no
	return ArenaConstants.SKILL_NONE


## При отступлении: рывок или ускорение (направление — aim, от врага к своему Ядру).
static func _escape_cast(sim: ArenaSim, self_id: int, hero_cfg: Dictionary, cfg: Dictionary, foe_dist: float) -> int:
	var skills: Array = _skills(hero_cfg)
	for skill_no: int in _order(cfg, skills.size()):
		var idx: int = skill_no - 1
		if sim.get_skill_cd(self_id, idx) > 0.0:
			continue
		var kind: String = str(skills[idx].get("kind", ""))
		if (kind == "haste" or kind == "dash") and foe_dist < float(cfg.get("escape_foe_dist", 9.0)):
			return skill_no
	return ArenaConstants.SKILL_NONE


static func _is_hard_control_skill(skill: Dictionary) -> bool:
	return float(skill.get("stun_sec", 0.0)) > 0.0 or float(skill.get("root_sec", 0.0)) > 0.0 \
		or String(skill.get("kind", "")) == "warcry"


static func _fresh_control_target(sim: ArenaSim, self_id: int, cfg: Dictionary, hero_cfg: Dictionary,
		skill_no: int, here: Vector2, hp_frac: float, visible_foes: Array[Dictionary],
		foe_towers: Array[Dictionary], my_creeps: Array[Dictionary], tower_range: float) -> Dictionary:
	var best: Dictionary = {}
	var distance := INF
	for target: Dictionary in visible_foes:
		var id := int(target.id)
		if sim.bot_should_avoid_control(id) or sim.is_protected_id(id):
			continue
		var aim := Vector2(target.pos) - here
		var dist := aim.length()
		if dist >= distance or (_under_tower(Vector2(target.pos), foe_towers, tower_range)
				and not _creeps_at_tower(Vector2(target.pos), foe_towers, my_creeps, tower_range)):
			continue
		var hp := float(target.hp) / maxf(1.0, float(target.hp_max))
		if _pick_cast(sim, self_id, cfg, hero_cfg, dist, aim, false, hp_frac, hp, sim.body_radius_of(id), skill_no) == skill_no:
			best = target
			distance = dist
	return best


static func _pick_cast(sim: ArenaSim, self_id: int, cfg: Dictionary, hero_cfg: Dictionary, dist: float, to_target: Vector2, core_push: bool, hp_frac: float = 1.0, foe_frac: float = 1.0, foe_radius: float = 0.0, only_skill: int = 0) -> int:
	var skills: Array = _skills(hero_cfg)
	for skill_no: int in _order(cfg, skills.size()):
		if only_skill > 0 and skill_no != only_skill:
			continue
		var idx: int = skill_no - 1
		if idx < 0 or idx >= skills.size():
			continue
		if sim.get_skill_cd(self_id, idx) > 0.0:
			continue
		var skill: Dictionary = skills[idx]
		var kind: String = str(skill.get("kind", ""))
		if core_push and kind != "projectile":
			continue
		match kind:
			"projectile", "target":
				if dist <= _effective_range(skill):
					return skill_no
			"aoe":
				if dist <= _effective_range(skill) and (to_target.length() >= 0.1 or float(skill.get("place_frac", 0.6)) <= 0.0):
					return skill_no
			"dash":
				# Рывок в бой — только если цель дальше своей атаки, но рывок до неё достаёт,
				# и сам бот не при смерти; рывок без урона (уход) — не для атаки.
				var reach: float = float(skill.get("range", 5.0)) + float(skill.get("radius", 1.5))
				if float(skill.get("damage", 0.0)) > 0.0 and hp_frac > float(cfg.get("dash_min_hp_frac", 0.5)) and dist > float(hero_cfg.get("attack_range", 2.0)) * float(cfg.get("dash_min_range_frac", 0.8)) and dist <= reach:
					return skill_no
			"warcry":
				# Клич: враг в радиусе провокации — от центра Ратибора до кромки врага (как _edge_dist в симуляции).
				if not core_push and dist - foe_radius <= float(skill.get("radius", 4.0)):
					return skill_no
			"haste":
				# Догнать убегающего раненого врага.
				if foe_frac < float(cfg.get("chase_foe_hp_frac", 0.4)) and dist > float(hero_cfg.get("attack_range", 2.0)) and dist < float(cfg.get("chase_max_dist", 10.0)):
					return skill_no
	return ArenaConstants.SKILL_NONE


static func _effective_range(skill: Dictionary) -> float:
	var kind: String = str(skill.get("kind", ""))
	match kind:
		"projectile":
			return float(skill.get("range", 10.0))
		"target":
			return float(skill.get("range", 9.0))
		"aoe":
			return float(skill.get("range", 10.0)) * float(skill.get("place_frac", 0.6)) + float(skill.get("radius", 3.0))
		"dash":
			return float(skill.get("range", 5.0)) + float(skill.get("radius", 1.5))
	return 0.0


static func _move_toward(me: Dictionary, target: Dictionary, stop_dist: float) -> Vector2:
	var diff: Vector2 = Vector2(target.pos) - Vector2(me.pos)
	if diff.length() <= stop_dist:
		return Vector2.ZERO
	return diff.normalized()
