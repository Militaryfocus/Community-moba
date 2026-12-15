extends SceneTree
## Считает треугольники, которые рисует карта: MeshInstance3D и MultiMesh (с учётом
## числа видимых экземпляров). Запуск: godot --headless -s tools/count_tris.gd

func _tris(mesh: Mesh) -> int:
	var n: int = 0
	if mesh == null:
		return 0
	for s: int in mesh.get_surface_count():
		var arr: Array = mesh.surface_get_arrays(s)
		var idx: Variant = arr[Mesh.ARRAY_INDEX]
		if idx is PackedInt32Array and (idx as PackedInt32Array).size() > 0:
			n += (idx as PackedInt32Array).size() / 3
		else:
			n += (arr[Mesh.ARRAY_VERTEX] as PackedVector3Array).size() / 3
	return n

func _walk(node: Node, out: Dictionary) -> void:
	if node is MeshInstance3D and (node as MeshInstance3D).is_visible_in_tree():
		var t: int = _tris((node as MeshInstance3D).mesh)
		out["mesh"] = int(out.get("mesh", 0)) + t
		out["by:" + str(node.name)] = int(out.get("by:" + str(node.name), 0)) + t
	elif node is MultiMeshInstance3D and (node as MultiMeshInstance3D).is_visible_in_tree():
		var mm: MultiMesh = (node as MultiMeshInstance3D).multimesh
		if mm != null:
			var cnt: int = mm.visible_instance_count if mm.visible_instance_count >= 0 else mm.instance_count
			out["multimesh"] = int(out.get("multimesh", 0)) + _tris(mm.mesh) * cnt
	for c: Node in node.get_children():
		_walk(c, out)

func _initialize() -> void:
	var mw: Node3D = (load("res://scripts/view/map_world.gd") as GDScript).new()
	root.add_child(mw)
	await process_frame
	await process_frame
	var out: Dictionary = {}
	_walk(mw, out)
	var keys: Array = out.keys()
	keys.sort()
	for k: Variant in keys:
		if not str(k).begins_with("by:") or int(out[k]) > 3000:
			print("TRIS %s = %d" % [k, out[k]])
	print("TRIS TOTAL = %d" % (int(out.get("mesh", 0)) + int(out.get("multimesh", 0))))
	quit(0)
