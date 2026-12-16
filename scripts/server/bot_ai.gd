class_name ArenaBotAI
extends RefCounted
## Бот героя (только на сервере). Видит то же, что его команда (get_state_for_team).
## 1 на 1 — как раньше: бой с героем в engage_range, иначе осада ближайшего строения.
## 5 на 5 (решение №19): у бота своя линия по месту в строю, он идёт с крипами, не лезет
## под вражескую башню без своих крипов, обходит логово Стража, отступает при малом hp
## (гистерезис retreat_hp_frac / return_hp_frac) и применяет умения по их виду.

## Состояние ботов одного матча (экземпляр у ArenaGameServer): кто отступает (гистерезис).
var _retreating: Dictionary = {}
var _side_orders: Dictionary[int, Dictionary] = {}
var _side_ready_at: Dictionary[int, int] = {}
var _side_last_foe: Dictionary[int, int] = {}
var _side_completed: int = 0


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
		if _view_sim != sim.get_instance_id():
			_track.clear() # новый матч: прежние замеры скоростей не нужны
			_side_orders.clear()
			_side_ready_at.clear()
			_side_last_foe.clear()
			_side_completed = 0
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
		_side_orders.erase(self_id)
		_side_last_foe.erase(self_id)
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
	if five and not retreating and not outnumbered:
		var objective: Dictionary = sim.river_spirit.cfg.get("bot", {})
		var goal: Vector2 = Vector2(spirit.pos) if not spirit.is_empty() else sim.river_spirit.next_position(sim.get_tick(), float(objective.get("approach_notice_sec", 0.0)))
		if goal.is_finite() and _join_river_objective(objective, self_id, hp_frac, my_pos, nearest_dist, goal, allies, bot_ids):
			var toward: Vector2 = goal - my_pos
			var reach: float = float(objective.rally_radius)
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
	if five and not (cfg.get("side_path", {}) as Dictionary).is_empty():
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
		var home: Vector2 = _move_toward(me, own_core, float(cfg.get("fountain_stop_dist", 2.5)))
		var away: Vector2 = home if nearest_foe.is_empty() else (my_pos - Vector2(nearest_foe.pos)).normalized().lerp(home, 0.5).normalized()
		var escape: int = support if support != ArenaConstants.SKILL_NONE else _escape_cast(sim, self_id, hero_cfg, cfg, nearest_dist)
		last_branch[self_id] = "retreat"
		return {"move": _avoid_lair(sim, my_pos, home, cfg, boss) if five else home, "cast": escape, "aim": away}

	# Цели карты (5 на 5): Страж всей командой при перевесе, лагеря — бойцы и убийцы в затишье.
	# Затишье: нет цели боя (в том числе защиты башни) и ни один враг не ближе objective_foe_dist.
	# Условие по nearest_dist — страховка: при engage_range > objective_foe_dist пустой фокус уже значит «врагов ближе engage_range нет».
	if five and foe.is_empty() and nearest_dist > float(cfg.get("objective_foe_dist", 8.0)):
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
		var dive: bool = five and _under_tower(Vector2(foe.pos), foe_towers, tower_range) and not _creeps_at_tower(Vector2(foe.pos), foe_towers, my_creeps, tower_range) and foe_frac > float(cfg.get("dive_finish_hp_frac", 0.25))
		if not dive:
			var preferred: float = (float(hero_cfg.get("attack_range", 7.0)) + sim.body_radius_of(int(foe.id))) * float(cfg.get("preferred_dist_frac", 0.8))
			var move: Vector2 = Vector2.ZERO
			if foe_dist > preferred:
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
			var out: Dictionary = {"move": move, "cast": cast, "aim": to_foe.normalized()}
			if five:
				# Автоатака по героям в приоритете, пока бот в бою (иначе бил ближайшего крипа).
				out["attack"] = true
				_aim_skill(out, sim, self_id, hero_cfg, my_team, my_pos, foe)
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
	if cfg.is_empty() or not bot_ids.has(id) or hp < float(cfg.min_hp_frac) or foe_dist <= float(cfg.fight_radius):
		return false
	var distance: float = pos.distance_squared_to(goal)
	if distance > pow(float(cfg.join_radius), 2):
		return false
	var rank: int = 0
	for ally: Dictionary in allies:
		var ally_id: int = int(ally.id)
		if ally_id == id or not bot_ids.has(ally_id) or float(ally.hp) / maxf(1.0, float(ally.hp_max)) < float(cfg.min_hp_frac):
			continue
		var candidate: float = Vector2(ally.pos).distance_squared_to(goal)
		if candidate < distance or (is_equal_approx(candidate, distance) and ally_id < id):
			rank += 1
	return rank < int(cfg.join_limit)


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


static func _pick_cast(sim: ArenaSim, self_id: int, cfg: Dictionary, hero_cfg: Dictionary, dist: float, to_target: Vector2, core_push: bool, hp_frac: float = 1.0, foe_frac: float = 1.0, foe_radius: float = 0.0) -> int:
	var skills: Array = _skills(hero_cfg)
	for skill_no: int in _order(cfg, skills.size()):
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
