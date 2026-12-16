extends SceneTree

var failures: int
var checks: int

func _initialize() -> void:
	_run.call_deferred()

func _check(ok: bool, label: String) -> void:
	checks += 1
	print(("PASS: " if ok else "FAIL: ") + label)
	if not ok:
		failures += 1

func _json(key: String) -> Dictionary:
	return JSON.parse_string(FileAccess.get_file_as_string("res://data/balance/" + key + ".json"))

func _run() -> void:
	var cfg: Dictionary = _json("bot")
	var ids: Array[int] = ArenaConstants.ALLY_HERO_IDS.duplicate()
	ids.append(ArenaConstants.ENTITY_BOT_HERO)
	var successes: int = 0
	for seed: int in range(100, 110):
		var map: Dictionary = _json("map")
		map["lineup"] = ArenaHeroRoster.lineup_5v5("ratibor", seed)
		map["strazh_boss"] = _json("strazh")
		map.strazh_boss.spawn_sec = ArenaConstants.TICK_DT
		var sim := ArenaSim.new()
		sim.setup(map, _json("hero_ratibor"), _json("core"), seed)
		var brain := ArenaBotAI.new()
		var marker := Vector2.ZERO
		for i: int in ArenaConstants.ALLY_HERO_IDS.size():
			sim.debug_place(ids[i], Vector2(-4.0 if i % 2 == 0 else 4.0, -8.0 - i * 2.0))
		sim.debug_place(ArenaConstants.ENTITY_PLAYER_HERO, Vector2(0, -5))
		sim.tick([])
		_check(bool(sim.get_entity_view(ArenaConstants.STRAZH_ID).alive), "Guardian live in controlled fixture; seed %d" % seed)
		_check(brain.accept_team_signal(sim, ids, cfg, ArenaConstants.TEAM_PLAYER, ArenaBotAI.SIGNAL_ATTACK, marker) == 2, "assigns two actual allies; seed %d" % seed)
		_check(brain._signal_orders.has(ids[0]) and brain._signal_orders.has(ids[1]), "nearest two, excluding player and enemy; seed %d" % seed)
		var arrived: bool = false
		for tick: int in roundi(10.0 / ArenaConstants.TICK_DT):
			var inputs: Array = []
			for id: int in ids.slice(0, 4):
				var bi: Dictionary = brain.decide(sim, id, cfg, sim.hero_cfg_of(id))
				bi.id = id
				inputs.append(bi)
			sim.tick(inputs)
			if brain.team_signal_arrivals() == 2:
				arrived = true
				break
		if arrived:
			successes += 1
	_check(successes >= 8, "%d/10 controlled 5v5 starts: two bots arrive within 10 seconds" % successes)
	_rules_test(cfg, ids)
	print("TEAM SIGNAL BOTS %d/%d" % [checks - failures, checks])
	quit(0 if failures == 0 else 1)

func _rules_test(cfg: Dictionary, ids: Array[int]) -> void:
	var map: Dictionary = _json("map")
	map["lineup"] = ArenaHeroRoster.lineup_5v5("ratibor", 100)
	map["strazh_boss"] = _json("strazh")
	map.strazh_boss.spawn_sec = 10.0
	var sim := ArenaSim.new()
	sim.setup(map, _json("hero_ratibor"), _json("core"), 100)
	var brain := ArenaBotAI.new()
	var a: int = ids[0]
	var b: int = ids[1]
	var c: int = ids[2]
	var marker := Vector2(4, -10)
	sim.debug_place(a, marker)
	sim.debug_place(b, marker + Vector2(0, -3))
	sim.debug_place(c, Vector2(4, -30))
	sim.debug_damage(a, float(sim.get_entity_view(a).hp_max) * 0.61)
	brain.accept_team_signal(sim, ids, cfg, ArenaConstants.TEAM_PLAYER, ArenaBotAI.SIGNAL_ATTACK, marker)
	_check(not brain._signal_orders.has(a), "attack excludes a bot below 40% HP")
	brain.accept_team_signal(sim, ids, cfg, ArenaConstants.TEAM_PLAYER, ArenaBotAI.SIGNAL_RETREAT, marker)
	_check(int(brain._signal_orders[a].kind) == ArenaBotAI.SIGNAL_RETREAT and int(brain._signal_orders[b].kind) == ArenaBotAI.SIGNAL_RETREAT and (not brain._signal_orders.has(c) or int(brain._signal_orders[c].kind) != ArenaBotAI.SIGNAL_RETREAT), "retreat overrides older nearby orders but not distant bots")
	sim.debug_place(b, marker)
	_check(brain.accept_team_signal(sim, ids, cfg, ArenaConstants.TEAM_PLAYER, ArenaBotAI.SIGNAL_HELP, marker) == 2, "help holds bots only in the ping location")
	_check(int(brain._signal_orders[b].until) - sim.get_tick() == roundi(8.0 / ArenaConstants.TICK_DT), "help holds for eight seconds")
	brain.accept_team_signal(sim, ids, cfg, ArenaConstants.TEAM_PLAYER, ArenaBotAI.SIGNAL_MISSING, marker)
	var cautions: int = 0
	for id: int in ids:
		if int(brain._signal_orders.get(id, {}).get("kind", 0)) == ArenaBotAI.SIGNAL_MISSING:
			cautions += 1
			_check(int(brain._signal_orders[id].until) - sim.get_tick() == roundi(15.0 / ArenaConstants.TICK_DT), "missing caution lasts fifteen seconds")
	_check(cautions > 0 and cautions < 4, "only relevant lane receives caution")
	var mid_id: int = 0
	for row: Dictionary in sim.lineup():
		if int(row.team) == ArenaConstants.TEAM_PLAYER and is_zero_approx(float(row.get("slot", 0.0))):
			mid_id = int(row.id)
	_check(mid_id > 0 and ArenaBotAI._missing_concerns(sim, mid_id, cfg, Vector2(12, 0)) and ArenaBotAI._missing_concerns(sim, mid_id, cfg, Vector2(-12, 0)), "centre lane bot reacts to missing marks on both sides")
	var ping: Array[Dictionary] = brain.team_signal_pings(sim, ids, cfg)
	_check(not ping.is_empty() and int(ping[0].kind) == ArenaBotAI.SIGNAL_ATTACK and Vector2(ping[0].pos) == Vector2.ZERO, "public pre-spawn guardian announcement")
	_check(brain.team_signal_pings(sim, ids, cfg).is_empty(), "automatic poll and warning deduplicate")
	var enemy_id: int = ArenaConstants.ENTITY_BOT_HERO
	var previous := Vector2(10, 18)
	var hidden := Vector2(6.5, 7.2)
	sim.debug_place(enemy_id, previous)
	for frame: int in 10:
		sim.tick([])
		brain.team_signal_pings(sim, ids, cfg)
	_check(brain._signal_seen.has(Vector2i(ArenaConstants.TEAM_PLAYER, enemy_id)), "team vision records a previously visible enemy")
	sim.debug_place(enemy_id, hidden)
	var missing: Dictionary = {}
	for frame: int in roundi(7.0 / ArenaConstants.TICK_DT):
		sim.tick([])
		for auto: Dictionary in brain.team_signal_pings(sim, ids, cfg):
			if int(auto.team) == ArenaConstants.TEAM_PLAYER and int(auto.kind) == ArenaBotAI.SIGNAL_MISSING and Vector2(auto.pos).distance_to(previous) < 0.1:
				missing = auto
				break
		if not missing.is_empty():
			break
	_check(not missing.is_empty(), "automatic missing warning uses the last visible spot, never the hidden hero")
