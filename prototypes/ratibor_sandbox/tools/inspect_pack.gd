extends SceneTree
## Проверка 3D-пакета: размеры каждой модели в метрах, число вершин и материалов.
func _init() -> void:
	var dir: String = "res://assets/rubezh/models/"
	for f: String in DirAccess.get_files_at(dir):
		if not f.ends_with(".glb"):
			continue
		var ps: PackedScene = load(dir + f) as PackedScene
		if ps == null:
			print("FAIL ", f)
			continue
		var n: Node = ps.instantiate()
		var box: AABB = AABB()
		var first: bool = true
		var verts: int = 0
		var mats: int = 0
		var stack: Array[Node] = [n]
		while not stack.is_empty():
			var c: Node = stack.pop_back()
			for ch: Node in c.get_children():
				stack.append(ch)
			if c is MeshInstance3D:
				var mi: MeshInstance3D = c as MeshInstance3D
				var b: AABB = mi.global_transform * mi.get_aabb() if mi.is_inside_tree() else mi.transform * mi.get_aabb()
				box = b if first else box.merge(b)
				first = false
				for s: int in mi.mesh.get_surface_count():
					verts += mi.mesh.surface_get_array_len(s)
					mats += 1
		print("%s: pos=%s size=%s verts=%d surfaces=%d root=%s children=%d" % [f, box.position, box.size, verts, mats, n.get_class(), n.get_child_count()])
		n.free()
	quit()
