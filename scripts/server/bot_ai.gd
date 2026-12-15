class_name ArenaBotAI
extends RefCounted

## Простой бот-противник для этапа 0 (AGENTS.md: деревья поведения без ML).
## Решения принимает только по срезу состояния симуляции, поэтому он
## детерминирован вместе с ней: без RNG, без времени кадра, без узлов сцены.
## Параметры поведения — data/balance/bot.json, радиусы умений — hero_cfg.


## Возвращает ввод для симуляции: {"move": Vector2, "cast": int 0..3, "aim": Vector2}.
static func think(sim: ArenaSim, self_id: int, cfg: Dictionary, hero_cfg: Dictionary) -> Dictionary:
	var state: Dictionary = sim.get_state()
	# Ревью PR #8: команда и своя сущность находятся одним проходом до цикла;
	# раньше me_team_of(state, self_id) вызывался для каждой сущности — O(n²) на тик.
	var my_team: int = ArenaConstants.TEAM_NONE
	var me: Dictionary = {}
	for e: Dictionary in state.entities:
		if int(e.id) == self_id:
			my_team = int(e.team)
			me = e
			break
	var foe: Dictionary = {}
	var foe_core: Dictionary = {}
	var own_core: Dictionary = {}
	var foe_core_dist: float = INF
	for e: Dictionary in state.entities:
		if int(e.id) == self_id:
			continue
		if int(e.team) == my_team:
			if int(e.kind) == ArenaConstants.KIND_CORE:
				own_core = e
		elif int(e.team) != ArenaConstants.TEAM_NONE:
			if int(e.kind) == ArenaConstants.KIND_HERO and bool(e.alive):
				foe = e
			elif (int(e.kind) == ArenaConstants.KIND_CORE or int(e.kind) == ArenaConstants.KIND_TOWER) and bool(e.alive):
				# Давим ближайшее здание, которое можно бить: башня или Ядро
				# за открытыми воротами (решение №10), а не сразу Ядро.
				if sim.is_protected_id(int(e.id)):
					continue
				var d: float = Vector2(e.pos).distance_to(Vector2(me.pos)) if not me.is_empty() else 0.0
				if d < foe_core_dist:
					foe_core_dist = d
					foe_core = e
	if me.is_empty() or not bool(me.alive):
		return {"move": Vector2.ZERO, "cast": ArenaConstants.SKILL_NONE, "aim": Vector2.ZERO}

	# 1) низкое HP — отступление к своему фонтану.
	var hp_frac: float = float(me.hp) / maxf(1.0, float(me.hp_max))
	if hp_frac < float(cfg.get("retreat_hp_frac", 0.3)) and not own_core.is_empty():
		return {"move": _move_toward(me, own_core, float(cfg.get("fountain_stop_dist", 2.5))),
			"cast": ArenaConstants.SKILL_NONE, "aim": Vector2.ZERO}

	# 2) бой с героем противника — только в радиусе агрессии engage_range;
	# дальше бот не гонится, а давит ядро (иначе черепаху у фонтана не объехать).
	if not foe.is_empty():
		var to_foe: Vector2 = Vector2(foe.pos) - Vector2(me.pos)
		var dist: float = to_foe.length()
		if dist < float(cfg.get("engage_range", 13.0)):
			# attack_range меряется до кромки цели (решение №14): к дистанции до центра добавляем радиус цели.
			var preferred: float = (float(hero_cfg.get("attack_range", 7.0)) + sim.body_radius_of(int(foe.id))) * float(cfg.get("preferred_dist_frac", 0.8))
			var move: Vector2 = Vector2.ZERO
			if dist > preferred:
				move = to_foe.normalized()
			elif dist < preferred * float(cfg.get("too_close_frac", 0.6)):
				move = -to_foe.normalized()
			return {"move": move,
				"cast": _pick_cast(sim, self_id, cfg, hero_cfg, dist, to_foe, false),
				"aim": to_foe.normalized()}

	# 3) рядом никого — давим вражеское ядро (умения бьют и ядро, если это снаряд).
	if not foe_core.is_empty():
		var to_core: Vector2 = Vector2(foe_core.pos) - Vector2(me.pos)
		# Встаём так, чтобы кромка цели была на approach_margin ближе дальности автоатаки (решение №14).
		var core_reach: float = float(hero_cfg.get("attack_range", 7.0)) + sim.body_radius_of(int(foe_core.id)) - float(cfg.get("approach_margin", 0.2))
		var push: Vector2 = to_core.normalized() if to_core.length() > core_reach else Vector2.ZERO
		return {"move": push,
			"cast": _pick_cast(sim, self_id, cfg, hero_cfg, to_core.length(), to_core, true),
			"aim": to_core.normalized()}

	return {"move": Vector2.ZERO, "cast": ArenaConstants.SKILL_NONE, "aim": Vector2.ZERO}

## Выбор умения по приоритету skill_order: готовый кулдаун, цель в радиусе.
## При пушe ядра имеют смысл только снаряды: точечное и поле бьют героев.
static func _pick_cast(sim: ArenaSim, self_id: int, cfg: Dictionary, hero_cfg: Dictionary, dist: float, to_target: Vector2, core_push: bool) -> int:
	var skills: Array = hero_cfg.get("skills", [])
	for skill_no: int in cfg.get("skill_order", []):
		var idx: int = skill_no - 1
		if idx < 0 or idx >= skills.size():
			continue
		if sim.get_skill_cd(self_id, idx) > 0.0:
			continue
		var skill: Dictionary = skills[idx]
		if core_push and str(skill.get("kind", "")) != "projectile":
			continue
		if dist > _effective_range(skill):
			continue
		if to_target.length() < 0.1 and str(skill.get("kind", "")) == "aoe":
			continue
		return skill_no
	return ArenaConstants.SKILL_NONE

## Досягаемость умения с учётом типа: снаряд летит на range, поле ставится
## на place_frac * range от героя (hero json) и накрывает радиусом.
static func _effective_range(skill: Dictionary) -> float:
	var kind: String = str(skill.get("kind", ""))
	match kind:
		"projectile":
			return float(skill.get("range", 10.0))
		"target":
			return float(skill.get("range", 9.0))
		"aoe":
			return float(skill.get("range", 10.0)) * float(skill.get("place_frac", 0.6)) + float(skill.get("radius", 3.0))
	return 0.0

static func _move_toward(me: Dictionary, target: Dictionary, stop_dist: float) -> Vector2:
	var diff: Vector2 = Vector2(target.pos) - Vector2(me.pos)
	if diff.length() <= stop_dist:
		return Vector2.ZERO
	return diff.normalized()
