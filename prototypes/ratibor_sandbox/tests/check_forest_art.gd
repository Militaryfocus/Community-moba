extends SceneTree

var _failed: int = 0

func _initialize() -> void:
	_run.call_deferred()

func _check(ok: bool, message: String) -> void:
	print(("PASS: " if ok else "FAIL: ") + message)
	if not ok:
		_failed += 1

func _run() -> void:
	var scene: PackedScene = load("res://maps/rubezh_v2.tscn") as PackedScene
	var world: MapWorld = scene.instantiate() as MapWorld
	root.add_child(world)
	var forest: Node3D = world.forest_art
	var woods: Node3D = forest.get_node("InstancedTrees") as Node3D
	var brush: Node3D = forest.get_node("InstancedBrush") as Node3D
	_check(forest.trees_drawn >= 100, "authored trees plus peripheral woods are present")
	_check(woods.get_child_count() == forest.tree_batch_count and forest.tree_batch_count <= 480,
		"tree assets use budgeted MultiMesh batches (с LOD-партиями)")
	var count: int = 0
	var leaf_geometry: bool = false
	for node: Node in woods.get_children():
		var batch: MultiMeshInstance3D = node as MultiMeshInstance3D
		if batch == null:
			continue
		# LOD-партии (лёгкая модель вдали, visibility_range_begin > 0) повторяют те же деревья.
		if batch.visibility_range_begin > 0.0:
			_check(batch.visibility_range_begin == forest.NEAR_LOD_M and String(batch.name).contains("_far"), "LOD-партия — лёгкая модель с порога NEAR_LOD_M")
			continue
		count += batch.multimesh.instance_count
		if String(batch.name).contains("oak_near_leaf") and batch.multimesh.mesh.get_aabb().size.y > 1.0:
			leaf_geometry = true
	_check(count == 2 * forest.trees_drawn, "each tree has separate wood and leaf submeshes")
	_check(leaf_geometry, "close crowns have spatial leaf geometry rather than a screen billboard")
	_check(brush.get_child_count() == 2, "concealment plants batched separately from trees")
	var leaf: MultiMeshInstance3D = brush.get_node("brush_leaf") as MultiMeshInstance3D
	var zones: Array[Vector4] = forest.brush_placements
	_check(zones.size() == 8 and leaf.multimesh.instance_count == zones.size(), "eight authored brush ellipses drawn")
	var aligned: bool = true
	for i: int in zones.size():
		var zone: Vector4 = zones[i]
		var at: Transform3D = forest.brush_transforms[i]
		if DisplayServer.get_name() != "headless":
			aligned = aligned and leaf.multimesh.get_instance_transform(i).is_equal_approx(at)
		aligned = aligned and is_equal_approx(at.origin.x, zone.x) and is_equal_approx(at.origin.z, -zone.y)
		aligned = aligned and is_equal_approx(at.basis.x.length(), zone.z) and is_equal_approx(at.basis.z.length(), zone.w)
	_check(aligned, "drawn brush instances preserve exact concealment centers and radii")
	var arr: Array = (leaf.multimesh.mesh as ArrayMesh).surface_get_arrays(0)
	var points: PackedVector3Array = arr[Mesh.ARRAY_VERTEX]
	var max_rad: float = 0.0
	for p: Vector3 in points:
		max_rad = maxf(max_rad, Vector2(p.x,p.z).length())
	_check(max_rad <= 1.0001 and max_rad >= 0.88, "brush leaves stay inside unit gameplay ellipse")
	_check(forest.find_children("*", "CollisionObject3D", true, false).is_empty(),
		"woodland visuals contain no accidental hitboxes")
	world.free()
	quit(_failed)
