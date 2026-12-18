extends SceneTree

func _initialize() -> void:
	var sim := ArenaSim.new()
	var cfg := JSON.parse_string(FileAccess.get_file_as_string("res://data/balance/map.json")) as Dictionary
	var hero := JSON.parse_string(FileAccess.get_file_as_string("res://data/balance/hero_iskra.json")) as Dictionary
	sim.setup(cfg, hero, {}, 100)
	var cases: Array[Dictionary] = [
		{"name": "free movement", "pos": [8.8, -23.0], "step": [0.0, 0.125], "ticks": 30},
		{"name": "map clamp", "pos": [16.4, 31.4], "step": [0.2, 0.2], "ticks": 5},
		{"name": "frontal tower", "pos": [-5.0, -17.5], "step": [0.0, 0.13], "ticks": 80},
		{"name": "opposite tower", "pos": [5.0, 17.5], "step": [0.0, -0.13], "ticks": 80},
		{"name": "stone tangent", "pos": [-13.9, -4.0], "step": [0.035, 0.12], "ticks": 65},
		{"name": "guardian exact center", "pos": [0.0, -0.125], "step": [0.0, 0.125], "ticks": 6},
		{"name": "guardian no input", "pos": [0.0, 0.0], "step": [0.0, 0.0], "ticks": 3},
		{"name": "core obstacle", "pos": [0.0, 30.0], "step": [0.0, -0.16], "ticks": 32},
	]
	for c: Dictionary in cases:
		var p := Vector2(float(c.pos[0]), float(c.pos[1]))
		var step := Vector2(float(c.step[0]), float(c.step[1]))
		var path: Array = []
		for i: int in range(int(c.ticks)):
			p = sim._move_body(p, step, float(hero.body_radius))
			path.append([p.x, p.y])
		c["expected"] = path
	print("MAP_ORACLE ", JSON.stringify({"paths": cases, "bolt": _bolt_oracle(cfg, hero), "extras": _extras_oracle(cfg, hero), "match": _match_oracle(cfg)}))
	quit()

func _match_oracle(cfg: Dictionary) -> Dictionary:
	var ids: Array[int] = [130, 131, 1, 132, 133, 134, 135, 2, 136, 137]
	var roster := JSON.parse_string(FileAccess.get_file_as_string("res://data/balance/heroes.json")) as Dictionary
	var line: Array[Dictionary] = []
	for i: int in range(ids.size()):
		var hero_id := String(roster.order[i % roster.order.size()])
		var hero := JSON.parse_string(FileAccess.get_file_as_string("res://data/balance/hero_%s.json" % hero_id)) as Dictionary
		line.append({"id": ids[i], "team": 0 if i < 5 else 1, "slot": i % 5 - 2, "hero": hero, "hero_id": hero_id})
	cfg["lineup"] = line
	var sim := ArenaSim.new()
	sim.setup(cfg, {}, {}, 100)
	var frames: Array[Dictionary] = [{"inputs": [], "expected": _state(sim, ids)}]
	for t: int in range(60):
		var raw: Array[Dictionary] = []
		var encoded: Array = []
		for i: int in range(ids.size()):
			if (t + i) % 4 == 0:
				continue
			var x := float((t + i) % 5 - 2) * 0.3
			var z := (1.7 if t % 3 == 0 else 0.6) * (1.0 if i < 5 else -1.0)
			raw.append({"id": ids[i], "move": Vector2(x, z)})
			encoded.append([ids[i], x, z])
		sim.tick(raw)
		frames.append({"inputs": encoded, "expected": _state(sim, ids)})
	var players: Array = []
	for row: Dictionary in line:
		players.append([row.id, row.team, row.slot, row.hero_id])
	return {"roster": players, "frames": frames, "spawn_spacing": float(cfg.get("hero_spawn_spacing", 1.7))}

func _state(sim: ArenaSim, ids: Array[int]) -> Array:
	var result: Array = []
	for id: int in ids:
		var e := sim.get_entity_view(id)
		var p := Vector2(e.pos)
		result.append([id, int(e.team), float(e.hp), p.x, p.y, float(e.rot)])
	return result

func _bolt_oracle(map: Dictionary, hero: Dictionary) -> Dictionary:
	var sim := ArenaSim.new()
	sim.setup(map, hero, {}, 100)
	var origin := Vector2(0, -5)
	var enemy := Vector2(0, 3)
	sim.debug_place(1, origin)
	sim.debug_place(2, enemy)
	var frames: Array = []
	for i: int in range(25):
		sim.tick([
			{"id": 1, "attack": false, "cast": 1 if i == 0 else 0, "aim": Vector2(0, 1)},
			{"id": 2, "attack": false},
		])
		var pos: Array = []
		if not sim._projectiles.is_empty():
			var p := Vector2(sim._projectiles[0].pos)
			pos = [p.x, p.y]
		frames.append({"position": pos, "target_hp": float(sim.get_entity_view(2).hp)})
	return {"origin": [origin.x, origin.y], "target": [enemy.x, enemy.y], "frames": frames}

func _extras_oracle(map: Dictionary, hero: Dictionary) -> Dictionary:
	var result := {}
	for cast: int in [2, 3]:
		var sim := ArenaSim.new()
		sim.setup(map, hero, {}, 100)
		sim.debug_place(1, Vector2(0, -4))
		sim.debug_place(2, Vector2(0, 4))
		var values: Array = []
		for i: int in range(90):
			sim.tick([{"id": 1, "attack": false, "cast": cast if i == 0 else 0}, {"id": 2, "attack": false}])
			values.append(float(sim.get_entity_view(2).hp))
		result[str(cast)] = values
	return result
