extends SceneTree

var _mesh_nodes: int = 0
var _surfaces: int = 0
var _triangles: int = 0


func _initialize() -> void:
	var scene: PackedScene = load("res://asset.glb") as PackedScene
	if scene == null:
		push_error("GLB did not import as a PackedScene")
		quit(1)
		return
	var asset: Node = scene.instantiate()
	var ok: bool = _inspect(asset)
	asset.free()
	if not ok or _triangles <= 0 or _mesh_nodes <= 0:
		push_error("Expected imported triangles and no generated LOD surfaces")
		quit(1)
		return
	print("ART_GODOT " + JSON.stringify({
		"mesh_nodes": _mesh_nodes, "surfaces": _surfaces, "instance_triangles": _triangles
	}))
	quit(0)


func _inspect(node: Node) -> bool:
	var instance: MeshInstance3D = node as MeshInstance3D
	if instance != null and instance.mesh != null:
		var mesh: Mesh = instance.mesh
		_mesh_nodes += 1
		# Godot 4.8 serializes the actual per-surface LOD data on ArrayMesh.
		# There is no public GDScript surface_get_lods getter in this version.
		var stored: Variant = mesh.get("_surfaces")
		if not stored is Array or (stored as Array).size() != mesh.get_surface_count():
			return false
		for surface: int in mesh.get_surface_count():
			if mesh.surface_get_primitive_type(surface) != Mesh.PRIMITIVE_TRIANGLES:
				return false
			var data: Dictionary = (stored as Array)[surface]
			if not (data.get("lods", []) as Array).is_empty():
				return false
			var indices: int = int(mesh.surface_get_array_index_len(surface))
			var count: int = indices if indices > 0 else int(mesh.surface_get_array_len(surface))
			if count <= 0 or count % 3 != 0:
				return false
			_surfaces += 1
			_triangles += floori(float(count) / 3.0)
	for child: Node in node.get_children():
		if not _inspect(child):
			return false
	return true
