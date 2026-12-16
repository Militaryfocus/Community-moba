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
	cfg.side_path.first_cover_sec = 0.0
	cfg.side_path.cover_after_sec = 0.0
	var map: Dictionary = _json("map")
	map["lineup"] = ArenaHeroRoster.lineup_5v5("ratibor", 100)
	var sim := ArenaSim.new()
	sim.setup(map, _json("hero_ratibor"), _json("core"), 100)
	var paths: Array[Dictionary] = sim.side_paths()
	_check(paths.size() == 4, "fixture loaded four configured paths")
	if paths.size() != 4:
		quit(1)
		return
	var route: Dictionary = {}
	for path: Dictionary in paths:
		if int(path.team) == ArenaConstants.TEAM_PLAYER:
			route = path
			break
	var points: PackedVector2Array = route.points
	var ids: Array[int] = ArenaConstants.ALLY_HERO_IDS
	var brain := ArenaBotAI.new()
	for i: int in 3:
		sim.debug_place(ids[i], points[0])
		brain.decide(sim, ids[i], cfg, sim.hero_cfg_of(ids[i]))
	_check(brain.side_path_reservations(ArenaConstants.TEAM_PLAYER) == 2, "third ally cannot reserve a path slot")
	_check(str(brain.last_branch.get(ids[0], "")) == "side_path", "unseen foes trigger side-path cover")
	_check(brain.side_path_completed_count() == 0, "plans and entries do not count as traversals")
	var emergency: Dictionary = sim.get_entity_view(ids[2])
	var escape: Vector2 = brain._side_step(sim, ids[2], emergency, cfg.side_path,
		{"pos": points[0] + Vector2.UP}, 1.0, Vector2.UP, true, true, 0.1)
	_check(escape.is_finite() and brain.side_path_reservations(ArenaConstants.TEAM_PLAYER) == 2,
		"an emergency retreat does not consume or wait for voluntary slots")
	for at: Vector2 in points:
		sim.tick([])
		sim.debug_place(ids[0], at)
		brain.decide(sim, ids[0], cfg, sim.hero_cfg_of(ids[0]))
	_check(brain.side_path_completed_count() == 1, "reaching the opposite exit completes one traversal")
	_check(brain.side_path_reservations(ArenaConstants.TEAM_PLAYER) == 1, "the route releases its reservation on completion")
	sim.debug_damage(ids[1], 100000.0)
	brain.decide(sim, ids[1], cfg, sim.hero_cfg_of(ids[1]))
	_check(brain.side_path_reservations(ArenaConstants.TEAM_PLAYER) == 0, "death releases the reserved slot")
	_check(ArenaBotAI._side_advances(Vector2.RIGHT, Vector2(1, 1).normalized()),
		"tower-safe steering preserves an ambush if it still approaches its waypoint")
	_check(not ArenaBotAI._side_advances(Vector2.RIGHT, Vector2.ZERO) and not ArenaBotAI._side_advances(Vector2.RIGHT, Vector2.LEFT),
		"blocked or backwards tower steering releases the order")
	print("SIDE BOTS %d/%d" % [checks - failures, checks])
	quit(0 if failures == 0 else 1)
