extends SceneTree

var _failures: int = 0


func _initialize() -> void:
	call_deferred("_run")


func _check(condition: bool, label: String) -> void:
	if not condition:
		push_error(label)
		_failures += 1


func _run() -> void:
	var world := MapWorld.new()
	root.add_child(world)
	var layer: Node3D = world.get_node_or_null("FreeMapArt") as Node3D
	_check(layer != null, "Free map art missing")
	if layer != null:
		_check(layer.get_child_count() == 8, "Unexpected prop batch count")
		_check(int(layer.get("placements")) == 66, "Unexpected prop placement count")
		_check(layer.find_children("*", "CollisionObject3D", true, false).is_empty(),
			"Art must not add gameplay collisions")
		for item: Node in layer.get_children():
			var batch: MultiMeshInstance3D = item as MultiMeshInstance3D
			var mesh: ArrayMesh = batch.multimesh.mesh as ArrayMesh if batch != null and batch.multimesh != null else null
			_check(mesh != null and mesh.get_surface_count() > 0, "Prop batches must contain an imported render mesh")
			if mesh == null:
				continue
			_check(batch.cast_shadow == GeometryInstance3D.SHADOW_CASTING_SETTING_ON, "Decor keeps its shadows")
			for i: int in mesh.get_surface_count():
				var raw: Dictionary = RenderingServer.mesh_get_surface(mesh.get_rid(), i)
				var arrays: Array = mesh.surface_get_arrays(i)
				_check(not raw.is_empty() and arrays.size() == Mesh.ARRAY_MAX and arrays[Mesh.ARRAY_VERTEX].size() > 0,
					"RenderServer must expose the actual prop surface")
				_check((raw.get("lods", []) as Array).is_empty(), "Prop must not add LODs")
			if batch.name.begins_with("ruin_obelisk_rune"):
				for i: int in batch.multimesh.instance_count:
					var pos: Vector3 = batch.multimesh.get_instance_transform(i).origin
					_check(minf(pos.distance_to(MapWorld.w(MapWorld.STONE_HEAL)), pos.distance_to(MapWorld.w(MapWorld.STONE_SPEED))) >= 5.0,
						"Tall decor stays away from both rune stones")
		layer.call("_batch", "_test_missing_model", [Transform3D.IDENTITY])
		_check(layer.get_child_count() == 8 and int(layer.get("placements")) == 66, "Missing asset doesn't create or remove prop batches")
	var terrain := world.get_node("Art") as MeshInstance3D
	var overrides: int = 0
	for i: int in world.map_mesh.get_surface_count():
		var mat: ShaderMaterial = terrain.get_surface_override_material(i) as ShaderMaterial
		if mat == null or "/free_map_art/" not in mat.shader.resource_path:
			continue
		overrides += 1
		if world.map_mesh.surface_get_name(i) != "current":
			for channel: String in ["surface_color", "surface_normal", "surface_orm"]:
				var tex: Texture2D = mat.get_shader_parameter(channel) as Texture2D
				_check(tex != null and tex.get_width() == 1024 and tex.get_height() == 1024, "Expected full 1K " + channel)
	_check(overrides == 6, "Expected five materials and one river override")
	print("FREE_MAP_ART batches=", 0 if layer == null else layer.get_child_count(),
		" placements=", 0 if layer == null else layer.get("placements"), " overrides=", overrides,
		" failures=", _failures)
	world.free()
	quit(0 if _failures == 0 else 1)
