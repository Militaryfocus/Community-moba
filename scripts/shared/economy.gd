class_name ArenaEconomy
extends RefCounted
## Match-local wallets and equipment. Only ArenaSim advances server income or buys.

var enabled := false
var slot_count := 0
var _rules: Dictionary = {}
var _catalog: Dictionary[int, Dictionary] = {}
var _plans: Dictionary = {}
var _gold: Dictionary[int, int] = {}
var _gear: Dictionary[int, Array] = {}
var _bonuses: Dictionary[int, Dictionary] = {}
var _passive_milli_per_sec := 0
const MILLI := 1000


func setup(rules: Dictionary, items: Dictionary) -> void:
	_rules = rules
	_catalog.clear()
	_gold.clear()
	_gear.clear()
	_bonuses.clear()
	_plans = items.get("bot_plans", {})
	_passive_milli_per_sec = maxi(0, roundi(float(rules.get("passive_gold_per_sec", 0.0)) * MILLI))
	slot_count = clampi(int(rules.get("item_slots", 0)), 0, 3)
	for def: Dictionary in items.get("items", []):
		var id := int(def.get("id", 0))
		if id > 0 and id <= 255 and int(def.get("price", 0)) > 0:
			_catalog[id] = def
	enabled = bool(rules.get("enabled", false)) and slot_count > 0 and not _catalog.is_empty()


func open_wallet(hero: int) -> void:
	if enabled:
		_gold[hero] = maxi(0, int(_rules.get("starting_gold", 0))) * MILLI


func gold(hero: int) -> int:
	@warning_ignore("integer_division")
	return _gold.get(hero, 0) / MILLI


func slots(hero: int) -> Array:
	return _gear.get(hero, []).duplicate()


func bonus(hero: int, stat: String) -> float:
	if not _bonuses.has(hero):
		return 0.0
	return float(_bonuses[hero].get(stat, 0.0))


func advance(tick: int, tick_rate: int) -> void:
	if not enabled or _passive_milli_per_sec == 0:
		return
	@warning_ignore("integer_division")
	var amount: int = (tick * _passive_milli_per_sec) / tick_rate - ((tick - 1) * _passive_milli_per_sec) / tick_rate
	for hero: int in _gold:
		_gold[hero] += amount


func reward(hero: int, rule: String) -> void:
	if _gold.has(hero):
		_gold[hero] += maxi(0, int(_rules.get(rule, 0))) * MILLI


## Call only after ArenaSim checks living hero and his own fountain.
func purchase(hero: int, item: int) -> bool:
	if not _gold.has(hero) or not _catalog.has(item):
		return false
	var owned: Array = _gear.get(hero, [])
	var price := int(_catalog[item].price) * MILLI
	if owned.size() >= slot_count or _gold[hero] < price:
		return false
	if not bool(_rules.get("allow_duplicates", false)) and owned.has(item):
		return false
	_gold[hero] -= price
	owned.append(item)
	apply_equipment(hero, owned)
	return true


func next_for_role(hero: int, role: String) -> int:
	var plan: Array = _plans.get(role, [])
	var owned: Array = _gear.get(hero, [])
	if owned.size() >= slot_count or owned.size() >= plan.size():
		return 0
	return int(plan[owned.size()])


## Replica equipment drives the same stat modifiers for movement prediction.
func apply_equipment(hero: int, owned: Array) -> void:
	_gear[hero] = owned.duplicate()
	var totals: Dictionary = {}
	for item: int in owned:
		var def: Dictionary = _catalog.get(item, {})
		for stat: String in ["hp", "attack_damage", "move_speed", "cooldown_reduction"]:
			if def.has(stat):
				totals[stat] = float(totals.get(stat, 0.0)) + float(def[stat])
	_bonuses[hero] = totals


func clear_equipment() -> void:
	_gear.clear()
	_bonuses.clear()


func cooldown_factor(hero: int) -> float:
	return 1.0 - clampf(bonus(hero, "cooldown_reduction"), 0.0, 1.0)
