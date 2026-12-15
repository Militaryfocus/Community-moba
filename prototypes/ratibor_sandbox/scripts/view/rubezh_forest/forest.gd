extends Node3D
## Instanced original geometry only. All positions are MAP (x, y), world Z = -MAP.y.
## Brush visuals never decide who is concealed; the caller must use authoritative map data.
const ROOT: String = "res://assets/rubezh_forest/"
const LEAF_SHADER: Shader = preload("res://scripts/view/rubezh_forest/leaf.gdshader")
const FOREST_STEP: float = 4.25
const CHUNK: float = 9.0
## LOD для телефона (ревью PR #34 п.5): ближняя детальная модель только до NEAR_LOD_M
## от камеры (по центру партии), дальше — та же порода в лёгкой «_far» модели.
## Деревья за краем карты исчезают после FAR_END_M. Боевая камера (17 м, 55°) так
## держит кадр около 100 тыс. треугольников вместе с картой (tools/count_tris.gd).
const NEAR_LOD_M: float = 16.0
const FAR_END_M: float = 46.0
const LOD_FADE_M: float = 2.0

var _mesh_cache: Dictionary[String, Mesh] = {}
var _known_missing: Dictionary[String, bool] = {}
var _brush_material: ShaderMaterial
var _canopy_material: ShaderMaterial
var _wood_material: StandardMaterial3D
var _trees: Node3D
var _brush: Node3D
var brush_placements: Array[Vector4] = []
var brush_transforms: Array[Transform3D] = []
var trees_drawn: int = 0
var tree_batch_count: int = 0
var _viewer: Node3D

func _ready() -> void:
	_canopy_material = ShaderMaterial.new()
	_canopy_material.shader = LEAF_SHADER
	_brush_material = ShaderMaterial.new()
	_brush_material.shader = LEAF_SHADER
	_brush_material.set_shader_parameter("brush", true)
	_brush_material.set_shader_parameter("amplitude", 0.038)
	_wood_material = StandardMaterial3D.new()
	_wood_material.vertex_color_use_as_albedo = true
	_wood_material.roughness = 0.97
	_trees = Node3D.new()
	_trees.name = "InstancedTrees"
	add_child(_trees)
	_brush = Node3D.new()
	_brush.name = "InstancedBrush"
	add_child(_brush)
	set_process(false)

func set_local_viewer(viewer: Node3D) -> void:
	_viewer = viewer
	set_process(is_instance_valid(_viewer))
	if not is_instance_valid(_viewer):
		_brush_material.set_shader_parameter("fade_local", false)

func _process(_delta: float) -> void:
	if not is_instance_valid(_viewer):
		set_local_viewer(null)
		return
	var position_3d: Vector3 = _viewer.global_position
	var map_at: Vector2 = Vector2(position_3d.x, -position_3d.z)
	var inside: bool = false
	for zone: Vector4 in brush_placements:
		var offset: Vector2 = (map_at - Vector2(zone.x, zone.y)) / Vector2(zone.z, zone.w)
		if offset.length_squared() <= 1.0:
			inside = true
			break
	_brush_material.set_shader_parameter("viewer", position_3d)
	_brush_material.set_shader_parameter("fade_local", inside)

func _mesh(asset: String) -> Mesh:
	if _mesh_cache.has(asset):
		return _mesh_cache[asset]
	if _known_missing.has(asset):
		return null
	var path: String = ROOT + asset + ".glb"
	if ResourceLoader.exists(path):
		var packed: PackedScene = load(path) as PackedScene
		if packed:
			var node: Node = packed.instantiate()
			var item: MeshInstance3D = node as MeshInstance3D
			if item == null:
				var found: Node = node.find_child(asset, true, false)
				if found is MeshInstance3D:
					item = found as MeshInstance3D
				else:
					var available: Array[Node] = node.find_children("*", "MeshInstance3D", true, false)
					if not available.is_empty():
						item = available[0] as MeshInstance3D
			if item != null:
				var found_mesh: Mesh = item.mesh
				node.free()
				if found_mesh:
					_mesh_cache[asset] = found_mesh
					return found_mesh
			else:
				node.free()
	_known_missing[asset] = true
	push_warning("Missing generated woodland mesh: %s" % path)
	return null

func _batch(parent: Node3D, asset: String, transforms: Array[Transform3D], material: Material, range_begin: float = 0.0, range_end: float = 0.0) -> bool:
	var asset_mesh: Mesh = _mesh(asset)
	if asset_mesh == null or transforms.is_empty():
		return false
	var multi: MultiMesh = MultiMesh.new()
	multi.transform_format = MultiMesh.TRANSFORM_3D
	multi.mesh = asset_mesh
	multi.instance_count = transforms.size()
	var bounds: AABB = (transforms[0] * asset_mesh.get_aabb()).grow(0.15)
	for i: int in transforms.size():
		multi.set_instance_transform(i, transforms[i])
		bounds = bounds.merge((transforms[i] * asset_mesh.get_aabb()).grow(0.15))
	multi.custom_aabb = bounds
	var node: MultiMeshInstance3D = MultiMeshInstance3D.new()
	node.name = asset
	node.multimesh = multi
	# Для tools/count_tris.gd: без GPU (headless) MultiMesh не отдаёт трансформы обратно.
	node.set_meta("transforms", transforms)
	node.material_override = material
	node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	node.visibility_range_begin = range_begin
	node.visibility_range_end = range_end
	if range_begin > 0.0:
		node.visibility_range_begin_margin = LOD_FADE_M
	if range_end > 0.0:
		node.visibility_range_end_margin = LOD_FADE_M
	parent.add_child(node, true)
	return true

func _clear(parent: Node3D) -> void:
	for node: Node in parent.get_children():
		parent.remove_child(node)
		node.queue_free()

func _hash(p: Vector2, salt: float) -> float:
	return fposmod(sin(p.x * 12.9898 + p.y * 78.233 + salt * 17.4) * 43758.5453, 1.0)

func _species(h: float, z: float) -> String:
	if h > 0.78:
		return "amber"
	if h < (0.31 if z > 0.0 else 0.48):
		return "pine"
	return "oak"

func _record(groups: Dictionary, models: Dictionary[String, String], p: Vector2, model: String, scale: float) -> void:
	var chunk: Vector2i = Vector2i(floori(p.x / CHUNK), floori(p.y / CHUNK))
	var key: String = "%s_%d_%d" % [model, chunk.x, chunk.y]
	if not groups.has(key):
		groups[key] = [] as Array[Transform3D]
		models[key] = model
	var arr: Array[Transform3D] = groups[key]
	var basis: Basis = Basis(Vector3.UP, TAU * _hash(p, 1.3)).scaled(Vector3.ONE * scale)
	arr.append(Transform3D(basis, Vector3(p.x, 0.0, -p.y)))

func build_trees(points: PackedVector2Array, outskirts: bool = true) -> void:
	_clear(_trees)
	trees_drawn = 0
	tree_batch_count = 0
	var groups: Dictionary = {}
	var models: Dictionary[String, String] = {}
	for p: Vector2 in points:
		if _near_brush(p, 1.20):
			continue
		var h: float = _hash(p, 4.8)
		_record(groups, models, p, _species(h, p.y) + "_near", lerpf(0.79, 1.11, h))
		trees_drawn += 1
		if h > 0.56 and absf(p.x) > 10.0:
			var small: Vector2 = p + Vector2(-signf(p.x) * (1.14+h*0.49), (h-0.60)*4.9)
			if not _near_brush(small, 1.20):
				_record(groups, models, small, _species(_hash(small, 8.0), p.y) + "_far", lerpf(0.66, 0.87, h))
				trees_drawn += 1
	if outskirts:
		var x: float = -34.4
		while x <= 34.4:
			var y: float = -45.6
			while y <= 45.6:
				var p: Vector2 = Vector2(x, y)
				var h: float = _hash(p, 7.3)
				var k: float = _hash(p, 3.2)
				if (absf(x) >= 21.3 or absf(y) >= 33.25) and (absf(x) < 26.0 or absf(y) < 37.5 or h > 0.48):
					p += Vector2((h - 0.5) * 2.8, (k - 0.5) * 2.6)
					_record(groups, models, p, _species(k, p.y) + "_far", lerpf(0.84, 1.24, h))
					trees_drawn += 1
				y += FOREST_STEP
			x += FOREST_STEP
	for key: String in groups:
		var arr: Array[Transform3D] = groups[key]
		var model: String = models[key]
		var near: bool = model.ends_with("_near")
		var r_end: float = NEAR_LOD_M if near else FAR_END_M
		if _batch(_trees, model + "_wood", arr, _wood_material, 0.0, r_end):
			tree_batch_count += 1
		if _batch(_trees, model + "_leaf", arr, _canopy_material, 0.0, r_end):
			tree_batch_count += 1
		if near:
			var lod: String = model.trim_suffix("_near") + "_far"
			if _batch(_trees, lod + "_wood", arr, _wood_material, NEAR_LOD_M, FAR_END_M):
				tree_batch_count += 1
			if _batch(_trees, lod + "_leaf", arr, _canopy_material, NEAR_LOD_M, FAR_END_M):
				tree_batch_count += 1

func _near_brush(p: Vector2, extra_radius: float) -> bool:
	for zone: Vector4 in brush_placements:
		var offset: Vector2 = (p - Vector2(zone.x, zone.y)) / (Vector2(zone.z, zone.w) + Vector2.ONE * extra_radius)
		if offset.length_squared() < 1.0:
			return true
	return false

## map.json canonical rows: { "pos": [x,y], "radii": [rx,ry] }. Vector2 fields also accepted.
func set_brush_zones(zones: Array) -> void:
	_clear(_brush)
	brush_placements.clear()
	brush_transforms.clear()
	for row: Variant in zones:
		if not row is Dictionary:
			continue
		var p: Vector2 = _pair(row.get("pos"), Vector2.INF)
		var radii: Vector2 = _pair(row.get("radii"), Vector2.ZERO)
		if not p.is_finite() or not radii.is_finite() or minf(radii.x, radii.y) <= 0.0:
			continue
		brush_placements.append(Vector4(p.x,p.y,radii.x,radii.y))
		var basis: Basis = Basis.from_scale(Vector3(radii.x, 1.32, radii.y))
		# Do not rotate or jitter the footprint; it must match the concealment ellipse.
		brush_transforms.append(Transform3D(basis, Vector3(p.x, 0.012, -p.y)))
	_batch(_brush, "brush_wood", brush_transforms, _wood_material)
	_batch(_brush, "brush_leaf", brush_transforms, _brush_material)

func _pair(raw: Variant, fallback: Vector2) -> Vector2:
	if raw is Vector2:
		return raw
	if raw is Array and raw.size() == 2:
		if (raw[0] is int or raw[0] is float) and (raw[1] is int or raw[1] is float):
			return Vector2(float(raw[0]), float(raw[1]))
	return fallback
