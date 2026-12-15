extends SceneTree
## Треугольники карты: всего в сцене и в кадре боевой камеры (как в main.gd:
## 17 м, наклон 55°, fov 50, экран 2400×1080) для нескольких точек карты.
## Учитывает visibility_range у MultiMesh/мешей и отсечение по фрустуму.
## Запуск: godot --headless -s tools/count_tris.gd

const FOCUS: Array[Vector2] = [Vector2(0, -24), Vector2(0, -12), Vector2(0, 0), Vector2(-11, -16), Vector2(8, 6), Vector2(0, 16)]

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

var _cam_inv: Transform3D
const TAN_V: float = 0.46631 # tan(25°): fov 50 по вертикали
const ASPECT: float = 2400.0 / 1080.0

func _in_frustum(_planes: Array[Plane], box: AABB) -> bool:
	var c: Vector3 = _cam_inv * box.get_center()
	var r: float = box.size.length() * 0.5
	var depth: float = -c.z
	if depth + r < 0.05:
		return false
	var dv: float = maxf(depth, 0.0) * TAN_V
	return absf(c.y) <= dv + r * 1.15 and absf(c.x) <= dv * ASPECT + r * 1.15

func _range_ok(gi: GeometryInstance3D, box: AABB, cam_pos: Vector3) -> bool:
	var d: float = cam_pos.distance_to(box.get_center())
	if gi.visibility_range_end > 0.0 and d > gi.visibility_range_end:
		return false
	return d >= gi.visibility_range_begin

func _walk(node: Node, planes: Array[Plane], cam_pos: Vector3, out: Dictionary, all: bool) -> void:
	if node is Node3D and not (node as Node3D).visible:
		return
	if node is MeshInstance3D:
		var mi: MeshInstance3D = node
		if mi.mesh != null:
			var box: AABB = mi.global_transform * mi.get_aabb()
			if all or (_range_ok(mi, box, cam_pos) and _in_frustum(planes, box)):
				out["mesh"] = int(out.get("mesh", 0)) + _tris(mi.mesh)
				out["m:" + str(mi.name)] = int(out.get("m:" + str(mi.name), 0)) + _tris(mi.mesh)
	elif node is MultiMeshInstance3D:
		var mmi: MultiMeshInstance3D = node
		var mm: MultiMesh = mmi.multimesh
		if mm != null and mm.mesh != null:
			# GPU отсекает MultiMesh целиком по его AABB: видна партия — рисуются все экземпляры.
			var box_all: AABB = mmi.global_transform * (mm.custom_aabb if mm.custom_aabb.has_volume() else mm.get_aabb())
			if all or (_range_ok(mmi, box_all, cam_pos) and _in_frustum(planes, box_all)):
				var cnt: int = mm.visible_instance_count if mm.visible_instance_count >= 0 else mm.instance_count
				out["multimesh"] = int(out.get("multimesh", 0)) + _tris(mm.mesh) * cnt
				var key: String = "mm:" + str(mmi.name).rstrip("0123456789")
				out[key] = int(out.get(key, 0)) + _tris(mm.mesh) * cnt
				out["batches"] = int(out.get("batches", 0)) + 1
	for c: Node in node.get_children():
		_walk(c, planes, cam_pos, out, all)

func _initialize() -> void:
	var vp: SubViewport = SubViewport.new()
	vp.size = Vector2i(2400, 1080)
	vp.own_world_3d = true
	root.add_child(vp)
	var mw: Node3D = (load("res://scripts/view/map_world.gd") as GDScript).new()
	vp.add_child(mw)
	var cam: Camera3D = Camera3D.new()
	cam.fov = 50.0
	vp.add_child(cam)
	cam.make_current()
	await process_frame
	await process_frame
	var total: Dictionary = {}
	_walk(mw, [] as Array[Plane], Vector3.ZERO, total, true)
	print("TRIS SCENE mesh=%d multimesh=%d total=%d" % [int(total.get("mesh", 0)), int(total.get("multimesh", 0)), int(total.get("mesh", 0)) + int(total.get("multimesh", 0))])
	var worst: int = 0
	for f: Vector2 in FOCUS:
		var focus: Vector3 = Vector3(f.x, 0.0, -f.y)
		var pitch: float = deg_to_rad(55.0)
		cam.global_position = focus + Vector3(0, sin(pitch), cos(pitch)) * 17.0
		cam.look_at(focus + Vector3(0, 0.6, 0), Vector3.UP)
		var planes: Array[Plane] = []
		_cam_inv = cam.global_transform.affine_inverse()
		var out: Dictionary = {}
		_walk(mw, planes, cam.global_position, out, false)
		var t: int = int(out.get("mesh", 0)) + int(out.get("multimesh", 0))
		worst = maxi(worst, t)
		if OS.has_environment("TRIS_DETAIL"):
			for k: Variant in out.keys():
				if str(k).contains(":") and int(out[k]) > 1500:
					print("   ", k, " = ", out[k])
		print("TRIS VIEW (%.0f,%.0f) mesh=%d multimesh=%d batches=%d total=%d" % [f.x, f.y, int(out.get("mesh", 0)), int(out.get("multimesh", 0)), int(out.get("batches", 0)), t])
	print("TRIS VIEW WORST = %d" % worst)
	quit(0)
