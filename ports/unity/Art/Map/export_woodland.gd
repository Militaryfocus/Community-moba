extends SceneTree
## Read-only exporter; launch with snapshot_woodland.sh, not the live Godot project.
const Forest = preload("res://scripts/view/rubezh_forest/forest.gd")
const Trails = preload("res://scripts/view/forest_trails.gd")
const Layout = preload("res://scripts/view/rubezh_layout.gd")
const Routes = preload("res://arena_side_paths.gd")

func _initialize() -> void:
	call_deferred("_export")

func _near_trail(point: Vector2, trails: Array[Dictionary]) -> bool:
	for trail: Dictionary in trails:
		var points: PackedVector2Array = trail.points
		var radius_sq: float = pow(float(trail.width) * 0.5 + Trails.TREE_CLEARANCE, 2.0)
		for index: int in range(points.size() - 1):
			if Geometry2D.get_closest_point_to_segment(point, points[index], points[index + 1]).distance_squared_to(point) < radius_sq:
				return true
	return false

func _export() -> void:
	var args := OS.get_cmdline_user_args()
	if args.size() != 1:
		quit(1)
		return
	var cfg: Dictionary = JSON.parse_string(FileAccess.get_file_as_string("res://canonical_map.json"))
	var trails: Array[Dictionary] = Routes.paths(cfg)
	var forest := Forest.new()
	root.add_child(forest)
	forest.set_brush_zones(cfg.brushes)
	var pines := PackedVector2Array()
	for point: Vector2 in Layout.PINES:
		if not _near_trail(point, trails):
			pines.append(point)
	forest.build_trees(pines, true, func(point: Vector2) -> bool: return _near_trail(point, trails))
	var batches: Array[Dictionary] = []
	for branch: String in ["InstancedTrees", "InstancedBrush"]:
		for child: MultiMeshInstance3D in forest.get_node(branch).get_children():
			var asset := String(child.name).rstrip("0123456789")
			if not FileAccess.file_exists("res://assets/rubezh_forest/" + asset + ".glb"):
				push_error("Unexpected Godot woodland asset: " + asset)
				quit(1)
				return
			var transforms: Array = []
			for xf: Transform3D in child.get_meta("transforms"):
				var sz := xf.basis.get_scale()
				transforms.append([xf.origin.x, xf.origin.y, -xf.origin.z,
					180.0 - rad_to_deg(xf.basis.orthonormalized().get_euler().y), sz.x, sz.y, sz.z])
			batches.append({"asset": asset, "rows": transforms})
	var trail_art := Trails.new()
	root.add_child(trail_art)
	trail_art.build(trails, null)
	var dirt: MeshInstance3D = trail_art.get_node("WornEarth")
	var arrays := dirt.mesh.surface_get_arrays(0)
	var positions: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
	var colors: PackedColorArray = arrays[Mesh.ARRAY_COLOR]
	var uvs: PackedVector2Array = arrays[Mesh.ARRAY_TEX_UV]
	var vertices: Array = []
	for i: int in positions.size():
		var p := positions[i]
		var c := colors[i]
		vertices.append([p.x, p.y, -p.z, uvs[i].x, 1.0 - uvs[i].y, c.r, c.g, c.b])
	# Store flat numeric arrays in the generated snapshot through the shell wrapper.
	var out := FileAccess.open(args[0], FileAccess.WRITE)
	if out == null or batches.is_empty() or positions.is_empty() or forest.trees_drawn <= 0:
		push_error("Could not export the Godot woodland.")
		quit(1)
		return
	out.store_string(JSON.stringify({"treeCount": forest.trees_drawn, "brushCount": forest.brush_transforms.size(),
		"trailCount": trails.size(), "batches": batches, "trailVertices": vertices}, "", true, true))
	out.close()
	quit()
