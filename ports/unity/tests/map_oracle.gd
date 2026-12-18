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
	print("MAP_ORACLE ", JSON.stringify(cases))
	quit()
