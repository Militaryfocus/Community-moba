extends SceneTree
## Verifies the actual authoritative map, movement, concealment and tower gates.

const A: int = ArenaConstants.ENTITY_PLAYER_HERO
const B: int = ArenaConstants.ENTITY_BOT_HERO
var checks: int
var failures: int


func _initialize() -> void:
	_run.call_deferred()


func _check(ok: bool, label: String) -> void:
	checks += 1
	print(("PASS: " if ok else "FAIL: ") + label)
	if not ok:
		failures += 1


func _json(which: String) -> Dictionary:
	return JSON.parse_string(FileAccess.get_file_as_string("res://data/balance/%s.json" % which))


func _seen(sim: ArenaSim, team: int, id: int) -> bool:
	for row: Dictionary in sim.get_state_for_team(team).entities:
		if int(row.id) == id:
			return true
	return false


func _walk(sim: ArenaSim, path: PackedVector2Array, offset: float) -> bool:
	var start := path[0] + Vector2(offset, 0)
	sim.debug_place(A, start)
	for i: int in range(1, path.size()):
		var end := path[i] + Vector2(offset, 0)
		var arrived: bool = false
		for _tick: int in 120:
			var at: Vector2 = sim.get_entity_view(A).pos
			if at.distance_to(end) <= 0.18:
				arrived = true
				break
			sim.tick([{"id": A, "move": at.direction_to(end), "attack": false}])
		if not arrived:
			return false
	return true


func _run() -> void:
	var cfg: Dictionary = _json("map")
	cfg["tower"] = _json("tower")
	var hero: Dictionary = _json("hero_granit")
	var sim := ArenaSim.new()
	var routes: Array[Dictionary] = ArenaSidePaths.paths(cfg)
	_check(routes.size() == 4, "four actual routes")
	var brushes: Array[ArenaBrush.Zone] = ArenaBrush.zones(cfg)
	var lair: float = float(cfg.strazh.lair_radius)
	for route: Dictionary in routes:
		var points: PackedVector2Array = route.points
		var width: float = float(route.width)
		var radius: float = width * 0.5
		var limits: bool = width >= 2.5 and width <= 3.0
		for i: int in range(1, points.size()):
			var far: Vector2 = Geometry2D.get_closest_point_to_segment(Vector2.ZERO, points[i - 1], points[i])
			limits = limits and absf(points[i].x) + radius <= float(cfg.half_width) and far.length() >= lair + radius
			limits = limits and signf(points[i].y) == signf(points[0].y) and absf(points[i].y) > radius
		_check(limits, "%s width and clearance from the edge, river and lair" % route.id)
		var mirror: bool = false
		for other: Dictionary in routes:
			var op: PackedVector2Array = other.points
			if int(other.team) == int(route.team) or op.size() != points.size():
				continue
			var same: bool = is_equal_approx(width, float(other.width))
			for i: int in points.size():
				same = same and op[i].is_equal_approx(points[i] * Vector2(1, -1))
			mirror = mirror or same
		_check(mirror, "%s red/blue mirror" % route.id)
		var bushes: Array[Vector2] = []
		for zone: ArenaBrush.Zone in brushes:
			if ArenaSidePaths.path_at(routes, zone.pos) == str(route.id):
				bushes.append(zone.pos)
		_check(bushes.size() in [2, 3], "%s has two or three actual brush zones" % route.id)
		sim.setup(cfg, hero, _json("core"), 100)
		# Suppress damage between each path sample, never alter collision radii.
		var open_cfg: Dictionary = cfg.duplicate(true)
		open_cfg.tower["attack_damage"] = 0.0
		open_cfg.tower["damage"] = 0.0
		sim.setup(open_cfg, hero, _json("core"), 100)
		sim.debug_place(B, Vector2(0, -26))
		var body: float = float(hero.body_radius)
		_check(_walk(sim, points, -body) and _walk(sim, points, body), "%s supports two hero widths using ordinary movement" % route.id)
		sim.setup(cfg, hero, _json("core"), 100)
		if not bushes.is_empty():
			sim.debug_place(A, Vector2.ZERO)
			sim.debug_place(B, bushes[-1])
			_check(not _seen(sim, 0, B) and _seen(sim, 1, B), "%s brush filters opposing team's snapshot" % route.id)
			sim.debug_place(A, bushes[-1])
			_check(_seen(sim, 0, B), "%s ordinary shared-brush visibility" % route.id)
	var blue: Dictionary = routes[0]
	var bp: PackedVector2Array = blue.points
	sim.setup(cfg, hero, _json("core"), 100)
	sim.debug_place(B, bp[1])
	var c: int = sim.debug_spawn_creep(0, bp[0])
	var avoided: bool = c > 0
	for _tick: int in 70:
		sim.tick([])
		var view: Dictionary = sim.get_entity_view(c)
		if not view.is_empty():
			avoided = avoided and not sim._is_side_path_forest(view.pos)
	_check(avoided, "creeps ignore forest targets and do not enter the route from the lane")
	# At the shared lane mouth the visual corridor extends across the lane
	# boundary. A creep must keep advancing and a nearby visible enemy is
	# still a valid attack target if it is just inside the forest.
	var rim := Vector2(-7.65, -15.2)
	var deep := Vector2(-8.45, -15.2)
	sim.setup(cfg, hero, _json("core"), 101)
	var rim_creep: int = sim.debug_spawn_creep(0, rim)
	sim.debug_place(B, deep)
	var before_rim: float = float(sim.get_entity_view(B).hp)
	sim._tick_creep_combat(sim._entities[rim_creep])
	_check(float(sim.get_entity_view(B).hp) < before_rim and not sim._is_side_path_forest(sim.get_entity_view(rim_creep).pos),
		"creep attacks across the edge without entering the forest")
	var at: Vector2 = rim
	for _step: int in 10:
		at = sim._creep_lane_step(at, Vector2.LEFT, 0.1, 0.35, 0)
	_check(at.distance_to(rim) > 0.4 and not sim._is_side_path_forest(at),
		"blocked steps keep moving along the lane edge")
	at = deep
	for _step: int in 25:
		at = sim._creep_lane_step(at, Vector2.LEFT, 0.1, 0.35, 0)
	_check(not sim._is_side_path_forest(at), "an accidentally displaced creep exits the corridor")
	sim.setup(cfg, hero, _json("core"), 102)
	var lane_creep: int = sim.debug_spawn_creep(0, Vector2(-5.4, -15.2))
	var lane_foe: int = sim.debug_spawn_creep(1, Vector2(-5.4, -11.2))
	sim.debug_place(B, deep)
	var source: Dictionary = sim._entities[lane_creep]
	var chosen: Dictionary = sim._nearest_in(sim._entity_ids, source, ArenaConstants.KIND_MASK_ANY, 7.0, false, 1.0)
	_check(int(chosen.get("id", 0)) == lane_foe, "ineligible forest targets cannot suppress a farther lane enemy")
	var world: Node2D = load("res://scripts/client/world.gd").new()
	world._rebuild_trail_shapes(cfg)
	var once: Array = world._trail_shapes.duplicate()
	world._rebuild_trail_shapes(cfg)
	_check(not once.is_empty() and world._trail_shapes == once, "rebuilding the same scene does not duplicate its trails")
	world.free()
	var tower: int = ArenaConstants.TOWER_ID_FIRST + 2
	sim.debug_place(B, bp[1])
	var hp: float = float(sim.get_entity_view(tower).hp)
	sim.debug_damage(tower, 200, B)
	_check(is_equal_approx(float(sim.get_entity_view(tower).hp), hp), "using the route cannot bypass the outer tower gate")
	print("SIDE PATH %d/%d" % [checks - failures, checks])
	quit(0 if failures == 0 else 1)
