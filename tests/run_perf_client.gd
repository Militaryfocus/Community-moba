extends SceneTree

var _failures: int = 0


func _initialize() -> void:
	var samples: PackedInt64Array = [10_000, 20_000, 30_000, 2_000]
	var stats: Dictionary = ArenaPerfRecorder.stats(samples, 3)
	_check(is_equal_approx(float(stats.mean_fps), 50.0), "weighted mean of three frames")
	_check(is_equal_approx(float(stats.min_fps), 100.0 / 3.0), "min FPS is slowest frame")
	_check(is_equal_approx(float(stats.one_percent_low_fps), 100.0 / 3.0), "one-percent low uses slow tail")
	_check(ArenaPerfRecorder.stats(samples, 0).is_empty(), "fight not marked is missing data, not zero FPS")
	var client := ArenaGameClient.new()
	var row: Dictionary = {"id": 21, "team": 0, "kind": ArenaConstants.KIND_CREEP,
		"alive": true, "pos": Vector2(1.0, 0.0), "rot": 0.0, "hp": 42.0, "hp_max": 50.0}
	var hidden: Dictionary = row.duplicate()
	hidden.id = 22
	client.on_snapshot(ArenaProtocol.encode_snapshot({"tick": 1, "entities": [row, hidden]}))
	_check(client.frame_render_entities().size() == 2, "both visible rows cached")
	row.pos = Vector2(1.5, 0.0)
	client.on_snapshot(ArenaProtocol.encode_snapshot({"tick": 2, "entities": [row]}))
	var current: Array[Dictionary] = client.frame_render_entities()
	_check(current.size() == 1, "same-frame invalidation drops rows concealed by next snapshot")
	_check(Vector2(current[0].pos).distance_to(Vector2(1.0, 0.0)) < 0.10, "same body interpolates")
	row.pos = Vector2(3.0, 2.0)
	row.team = 1
	client.on_snapshot(ArenaProtocol.encode_snapshot({"tick": 3, "entities": [row]}))
	current = client.frame_render_entities()
	_check(Vector2(current[0].pos).is_equal_approx(Vector2(3.0, 2.0)), "reused enemy ID does not interpolate")
	_check(Vector2(client.last_snapshot().entities[0].pos).is_equal_approx(Vector2(3.0, 2.0)), "view leaves authoritative positions intact")
	var view := ArenaBattleView3D.new()
	var old: Node3D = view._make({"id": 71, "kind": ArenaConstants.KIND_CREEP, "team": 0})
	view._nodes[71] = old
	view._retire_creep(71)
	_check(not old.visible, "retired creep hidden")
	var other: Node3D = view._make({"id": 72, "kind": ArenaConstants.KIND_CREEP, "team": 1})
	var reused: Node3D = view._make({"id": 73, "kind": ArenaConstants.KIND_CREEP, "team": 0})
	_check(reused == old and other != old, "reuse only within the same team")
	_check(view._bars[73] == old.get_meta("arena_pool_bar") and not view._bars.has(71), "HP binding follows its new ID")
	# old/other созданы _make() без add_child: view.free() их не освобождает.
	old.free()
	other.free()
	view.free()
	print("perf_client: %s" % ("PASS (12 checks)" if _failures == 0 else "FAIL (%d)" % _failures))
	quit(_failures)


func _check(condition: bool, label: String) -> void:
	if not condition:
		_failures += 1
		push_error(label)
