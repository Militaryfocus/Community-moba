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
	var layer: Node3D = world.get_node_or_null("Life/FreeMapArt") as Node3D
	_check(layer != null, "Free map art missing")
	if layer != null:
		_check(layer.get_child_count() == 8, "Unexpected prop batch count")
		_check(int(layer.get("placements")) == 66, "Unexpected prop placement count")
		_check(layer.find_children("*", "CollisionObject3D", true, false).is_empty(),
			"Art must not add gameplay collisions")
		for item: Node in layer.get_children():
			var batch: MultiMeshInstance3D = item as MultiMeshInstance3D
			_check(batch != null and batch.multimesh.mesh.get_surface_count() > 0,
				"Prop batches must contain an imported render mesh")
			if batch != null:
				var surfaces: Array = batch.multimesh.mesh.get("_surfaces")
				for surface: Dictionary in surfaces:
					_check((surface.get("lods", []) as Array).is_empty(), "Prop must not add LODs")
	var terrain := world.get_node("Art") as MeshInstance3D
	var overrides: int = 0
	for i: int in world.map_mesh.get_surface_count():
		var mat: ShaderMaterial = terrain.get_surface_override_material(i) as ShaderMaterial
		if mat == null or "/free_map_art/" not in mat.shader.resource_path:
			continue
		overrides += 1
		if world.map_mesh.surface_get_name(i) != "current":
			for channel: String in ["surface_color", "surface_normal", "surface_orm"]:
				_check(mat.get_shader_parameter(channel) is Texture2D, "Missing " + channel)
	_check(overrides == 6, "Expected five materials and one river override")
	print("FREE_MAP_ART batches=", 0 if layer == null else layer.get_child_count(),
		" placements=", 0 if layer == null else layer.get("placements"), " overrides=", overrides,
		" failures=", _failures)
	world.free()
	quit(0 if _failures == 0 else 1)
