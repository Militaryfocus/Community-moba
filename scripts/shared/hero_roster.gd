class_name ArenaHeroRoster
extends RefCounted
## Список героев (data/balance/heroes.json) и состав матча 5 на 5 (решение №19).
## Числа каждого героя — data/balance/hero_<id>.json; ключи строк — в data/translations/texts.csv.

const ROSTER_PATH: String = "res://data/balance/heroes.json"
## Места в строю: 0 — центр, отрицательные — левая линия (x = −5), положительные — правая.
const SLOTS: Array[float] = [0.0, -1.0, 1.0, -2.0, 2.0]


static func _json(path: String) -> Dictionary:
	var parsed: Variant = JSON.parse_string(FileAccess.get_file_as_string(path))
	return parsed if parsed is Dictionary else {}


static func roster() -> Dictionary:
	return _json(ROSTER_PATH)


static func order() -> Array[String]:
	var out: Array[String] = []
	for id: Variant in roster().get("order", []):
		out.append(str(id))
	return out


static func load_hero(hero_id: String) -> Dictionary:
	return _json("res://data/balance/hero_%s.json" % hero_id)


static func load_all() -> Dictionary:
	var out: Dictionary = {}
	for id: String in order():
		var cfg: Dictionary = load_hero(id)
		if not cfg.is_empty():
			out[id] = cfg
	return out


static func default_player() -> String:
	return str(roster().get("default_player", "iskra"))


## Собирает команду из 5: первым идёт first (если задан), дальше по ролям из team_roles,
## затем любые оставшиеся. Внутри команды герои не повторяются; порядок кандидатов — от seed.
static func _pick_team(heroes: Dictionary, first: String, rng: RandomNumberGenerator) -> Array[String]:
	var team: Array[String] = []
	var pool: Array[String] = []
	for id: String in order():
		if heroes.has(id) and id != first:
			pool.append(id)
	# Детерминированная перетасовка Фишера — Йетса от сида матча.
	for i: int in range(pool.size() - 1, 0, -1):
		var j: int = rng.randi_range(0, i)
		var tmp: String = pool[i]
		pool[i] = pool[j]
		pool[j] = tmp
	if not first.is_empty() and heroes.has(first):
		team.append(first)
	var roles_taken: Array[String] = []
	for id: String in team:
		roles_taken.append(str(heroes[id].get("role", "")))
	# По одному герою на роль, пока есть места. Ролей 6, мест 5: первая роль (танк)
	# всегда, остальные в порядке от сида — так в состав попадает и убийца (Мгла).
	var roles: Array = roster().get("team_roles", []).duplicate()
	for i: int in range(roles.size() - 1, 1, -1):
		var j: int = rng.randi_range(1, i)
		var tmp_r: Variant = roles[i]
		roles[i] = roles[j]
		roles[j] = tmp_r
	for role: Variant in roles:
		if team.size() >= ArenaConstants.TEAM_SIZE_5V5:
			break
		if roles_taken.has(str(role)):
			continue
		for id: String in pool:
			if not team.has(id) and str(heroes[id].get("role", "")) == str(role):
				team.append(id)
				roles_taken.append(str(role))
				break
	for id: String in pool:
		if team.size() >= ArenaConstants.TEAM_SIZE_5V5:
			break
		if not team.has(id):
			team.append(id)
	return team


## Состав 5 на 5: [{id, team, slot, hero_id, hero, bot}] — игрок (id 1) и 9 ботов.
static func lineup_5v5(player_hero: String, seed_value: int) -> Array[Dictionary]:
	var heroes: Dictionary = load_all()
	if not heroes.has(player_hero):
		player_hero = default_player()
	var rng := RandomNumberGenerator.new()
	rng.seed = seed_value
	var mine: Array[String] = _pick_team(heroes, player_hero, rng)
	var theirs: Array[String] = _pick_team(heroes, "", rng)
	var ids_a: Array[int] = [ArenaConstants.ENTITY_PLAYER_HERO]
	ids_a.append_array(ArenaConstants.ALLY_HERO_IDS)
	var ids_b: Array[int] = [ArenaConstants.ENTITY_BOT_HERO]
	ids_b.append_array(ArenaConstants.FOE_HERO_IDS)
	var out: Array[Dictionary] = []
	for i: int in range(mine.size()):
		out.append({"id": ids_a[i], "team": ArenaConstants.TEAM_PLAYER, "slot": SLOTS[i],
			"hero_id": mine[i], "hero": heroes[mine[i]], "bot": i != 0})
	for i: int in range(theirs.size()):
		out.append({"id": ids_b[i], "team": ArenaConstants.TEAM_BOT, "slot": SLOTS[i],
			"hero_id": theirs[i], "hero": heroes[theirs[i]], "bot": true})
	return out
