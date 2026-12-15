extends SceneTree
## CPU microbenchmark only: excludes snapshot ingestion, GPU and actual frame pacing.
## godot --headless --path . --script res://tools/benchmark_render_view.gd
func _initialize() -> void:
	var client := ArenaGameClient.new()
	var rows: Array[Dictionary] = []
	for id: int in range(10, 90):
		rows.append({"id": id, "team": id % 2, "kind": ArenaConstants.KIND_CREEP,
			"alive": true, "pos": Vector2(float(id)/10.0, 0), "rot": 0.0, "hp": 42.0, "hp_max": 50.0})
	for tick: int in range(2):
		client.on_snapshot(ArenaProtocol.encode_snapshot({"tick": tick+1, "entities": rows}))
	var count: int = 10000
	for trial: int in range(6):
		var old: bool = trial % 2 == 0
		var start: int = Time.get_ticks_usec()
		var sum: int = 0
		for i: int in range(count):
			if old:
				sum += client.render_entities().size()
			else:
				client._render_frame = -1
				sum += client.frame_render_entities().size()
		print("old=%s rows=%d usec_per_frame=%.2f" % [old, sum, float(Time.get_ticks_usec()-start)/count])
	quit()
