class_name ArenaSkillUpgrades
extends RefCounted
## Pure match-local decision state; owner and team scoping belong to the server snapshot.

enum Choice {NONE, POTENCY, TEMPO}

var enabled := false
var _rules: Dictionary = {}
var _tiers: Array[Dictionary] = []
var _pending: Dictionary[int, Dictionary] = {}
var _selected: Dictionary[int, Dictionary] = {}
var _offered: Dictionary[int, int] = {}
var _seed := 0


func setup(rules: Dictionary, match_seed: int) -> void:
	_rules = rules
	_seed = match_seed
	_pending.clear()
	_selected.clear()
	_offered.clear()
	_tiers.clear()
	var prior_level := 0
	var used_slots: Dictionary = {}
	for tier: Dictionary in rules.get("tiers", []):
		var level := int(tier.get("level", 0))
		var slot := int(tier.get("skill_slot", -1))
		if level > prior_level and slot >= 0 and slot < ArenaConstants.SKILL_COUNT and not used_slots.has(slot):
			_tiers.append({"level": level, "slot": slot})
			used_slots[slot] = true
			prior_level = level
	enabled = bool(rules.get("enabled", false)) and float(rules.get("choice_sec", 0.0)) > 0.0 and not _tiers.is_empty()


func advance(hero: int, level: int, tick: int, role: String) -> void:
	if not enabled:
		return
	if _pending.has(hero) and tick >= int(_pending[hero].until):
		_commit(hero, _default_choice(role))
	if _pending.has(hero):
		return
	var selected: Dictionary = _selected.get(hero, {})
	for tier: Dictionary in _tiers:
		var skill_slot := int(tier.slot)
		if level >= int(tier.level) and not selected.has(skill_slot):
			var ticks := maxi(1, roundi(float(_rules.choice_sec) * ArenaConstants.TICK_RATE))
			_pending[hero] = {"level": int(tier.level), "slot": skill_slot, "until": tick + ticks}
			_offered[skill_slot] = _offered.get(skill_slot, 0) + 1
			return


func offer(hero: int) -> Dictionary:
	return _pending.get(hero, {}).duplicate()


func choices(hero: int) -> Dictionary:
	return _selected.get(hero, {}).duplicate()


func choose(hero: int, level: int, choice: int, tick: int) -> bool:
	if not enabled or choice not in [Choice.POTENCY, Choice.TEMPO] or not _pending.has(hero):
		return false
	var row: Dictionary = _pending[hero]
	if level != int(row.level) or tick >= int(row.until):
		return false
	_commit(hero, choice)
	return true


func bot_choice(hero: int, role: String) -> int:
	if not _pending.has(hero):
		return Choice.NONE
	var rng := RandomNumberGenerator.new()
	# Seed a separate stream by match and offer. This does not consume combat randomness.
	rng.seed = hash([_seed, hero, int(_pending[hero].level)])
	return Choice.POTENCY if rng.randf() < float(_role_rules(role).get("bot_potency_chance", 0.0)) else Choice.TEMPO


func effective_skill(hero: int, slot: int, base: Dictionary) -> Dictionary:
	if not _selected.has(hero):
		return base
	var selected: Dictionary = _selected[hero]
	var choice: int = selected.get(slot, Choice.NONE)
	if choice == Choice.NONE:
		return base
	var skill := base.duplicate()
	if choice == Choice.TEMPO:
		skill.cooldown = float(skill.get("cooldown", 1.0)) * float(_rules.get("cooldown_multiplier", 1.0))
	elif choice == Choice.POTENCY:
		var scale := float(_rules.get("potency_multiplier", 1.0))
		match String(skill.get("kind", "")):
			"shield", "heal":
				skill.amount = float(skill.amount) * scale
			"haste", "warcry":
				skill.duration_sec = float(skill.duration_sec) * scale
			"dash":
				if float(skill.get("damage", 0.0)) > 0.0:
					skill.damage = float(skill.damage) * scale
				else:
					skill.range = float(skill.range) * scale
			_:
				if skill.has("damage"):
					skill.damage = float(skill.damage) * scale
	return skill


func restore_choices(replicated: Dictionary) -> void:
	_selected.clear()
	for id: int in replicated:
		_selected[id] = (replicated[id] as Dictionary).duplicate()


func _role_rules(role: String) -> Dictionary:
	var roles: Dictionary = _rules.get("roles", {})
	return roles.get(role, _rules.get("fallback_role", {}))


func _default_choice(role: String) -> int:
	return Choice.TEMPO if String(_role_rules(role).get("default", "")) == "tempo" else Choice.POTENCY


func _commit(hero: int, choice: int) -> void:
	var chosen: Dictionary = _selected.get(hero, {})
	chosen[int(_pending[hero].slot)] = choice
	_selected[hero] = chosen
	_pending.erase(hero)


func statistics() -> Array[Dictionary]:
	var out: Array[Dictionary] = []
	for tier: Dictionary in _tiers:
		var slot := int(tier.slot)
		var row := {"level": int(tier.level), "offered": _offered.get(slot, 0), "potency": 0, "tempo": 0}
		for id: int in _selected:
			match int(_selected[id].get(slot, Choice.NONE)):
				Choice.POTENCY: row.potency += 1
				Choice.TEMPO: row.tempo += 1
		out.append(row)
	return out


## Match-end diagnostics only: count open offers as offered, not chosen.
func statistics_for(hero: int) -> Array[Dictionary]:
	var out: Array[Dictionary] = []
	var picked: Dictionary = _selected.get(hero, {})
	var pending: Dictionary = _pending.get(hero, {})
	for tier: Dictionary in _tiers:
		var slot := int(tier.slot)
		var choice := int(picked.get(slot, Choice.NONE))
		var offered := choice != Choice.NONE or int(pending.get("slot", -1)) == slot
		if offered:
			out.append({"level": int(tier.level), "offered": 1,
				"potency": int(choice == Choice.POTENCY), "tempo": int(choice == Choice.TEMPO)})
	return out
