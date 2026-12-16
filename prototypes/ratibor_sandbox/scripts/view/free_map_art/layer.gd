extends Node3D
## Отдельный декоративный слой карты: координаты только для арта, не для навигации.

const ROOT: String = "res://assets/free_map_art/"
const DETAIL: Shader = preload("res://scripts/view/free_map_art/surface.gdshader")
const CURRENT: Shader = preload("res://scripts/view/free_map_art/current.gdshader")
const RIVER_WARP_RATE: float = 0.24
const RIVER_DRIFT_RATE: float = RIVER_WARP_RATE * 0.22
const RIVER_WAVE_RATE: float = RIVER_WARP_RATE * 5.2
const SURFACES: Dictionary = {
	"sandstone": ["pavers", 0.72, 0.38, 1.2],
	"loam": ["lane", 0.81, 0.38, 1.0],
	"meadow": ["forest", 0.77, 0.24, 1.0],
	"oak": ["wood", 0.71, 0.38, 1.0],
	"basalt": ["moss", 0.74, 0.40, 0.92],
}

var placements: int = 0
var river_material: ShaderMaterial
var _river_warp: float = 0.0
var _river_drift: float = 0.0
var _river_wave: float = 0.0
var _anchors: Dictionary[String, Array] = {}


func setup(world: Node3D) -> void:
	var terrain: MeshInstance3D = world.get_node_or_null("Art") as MeshInstance3D
	if terrain == null or terrain.mesh == null:
		return
	var mesh: ArrayMesh = terrain.mesh as ArrayMesh
	if mesh == null:
		return
	for surface: int in mesh.get_surface_count():
		var previous: StandardMaterial3D = mesh.surface_get_material(surface) as StandardMaterial3D
		if previous == null or previous.albedo_texture == null:
			continue
		var finish: String = mesh.surface_get_name(surface)
		if SURFACES.has(finish):
			var material: ShaderMaterial = _material(previous.albedo_texture, SURFACES[finish])
			if material != null:
				terrain.set_surface_override_material(surface, material)
		elif finish == "current":
			river_material = ShaderMaterial.new()
			river_material.shader = CURRENT
			river_material.set_shader_parameter("current_texture", previous.albedo_texture)
			river_material.set_shader_parameter("river_phases", Vector3.ZERO)
			terrain.set_surface_override_material(surface, river_material)
	_dress_map()
	for key: String in _anchors:
		_batch(key, _anchors[key])
	_anchors.clear()


func _process(delta: float) -> void:
	if river_material != null:
		# У компонент разные периоды. Общий сброс времени дал бы скачок.
		_river_warp = fposmod(_river_warp + RIVER_WARP_RATE * delta, TAU)
		_river_drift = fposmod(_river_drift + RIVER_DRIFT_RATE * delta, 1.0)
		_river_wave = fposmod(_river_wave + RIVER_WAVE_RATE * delta, TAU)
		river_material.set_shader_parameter("river_phases", Vector3(_river_warp, _river_drift, _river_wave))


func _material(old_color: Texture2D, row: Array) -> ShaderMaterial:
	var prefix: String = ROOT + String(row[0])
	var textures: Array[Texture2D] = []
	for suffix: String in ["_base.webp", "_normal.webp", "_orm.webp"]:
		var path: String = prefix + suffix
		var texture: Texture2D = load(path) as Texture2D if ResourceLoader.exists(path, "Texture2D") else null
		if texture == null:
			push_warning("FreeMapArt: отсутствует текстура %s; сохраняю исходный материал" % path)
			return null
		textures.append(texture)
	var mat := ShaderMaterial.new()
	mat.shader = DETAIL
	mat.set_shader_parameter("original_albedo", old_color)
	mat.set_shader_parameter("surface_color", textures[0])
	mat.set_shader_parameter("surface_normal", textures[1])
	mat.set_shader_parameter("surface_orm", textures[2])
	mat.set_shader_parameter("detail_strength", row[1])
	mat.set_shader_parameter("normal_strength", row[2])
	mat.set_shader_parameter("uv_multiplier", row[3])
	return mat


func _dress_map() -> void:
	# Rotation symmetry along the existing map axis. No blocking collider or extra
	# hiding zones; the original forest alone shows the authoritative brush cover.
	for side: int in [-1, 1]:
		_at("ruin_arch_broken", Vector3(6.7 * side, 0.02, 4.1 * side), 0.52 + PI * side, 0.68)
		_at("ruin_column_broken", Vector3(-6.2 * side, 0.04, 4.9 * side), 0.42 * side, 0.78)
		_at("ruin_obelisk_rune", Vector3(14.55 * side, 0.03, 5.5 * side), 0.4 * side, 0.71)
		_at("ruin_wall_low", Vector3(4.05 * side, 0.02, 29.5 * side), 0.7 * side, 0.57)
		_at("ruin_wall_low", Vector3(-4.05 * side, 0.02, 29.5 * side), -0.7 * side, 0.57)
		for edge: int in [-1, 1]:
			_at("lantern_post", Vector3(3.55 * edge, 0.02, 23.8 * side), PI * side, 0.67)
			_at("grass_tufts", Vector3(12.8 * edge, 0.02, 22.8 * side), edge * 1.5, 0.54)
		for i: int in range(8):
			var z: float = float(i) * 7.6 - 26.6
			var x: float = (16.15 + 0.28 * sin(z * 0.8)) * side
			_at("fern", Vector3(x, -0.03, z), z + side * 0.9, 0.88)
			_at("rock_medium", Vector3(x + 0.50 * side, -0.06, z + 1.85), z * 0.6, 0.62)
			_at("grass_tufts", Vector3(x - 0.38 * side, -0.03, z + 0.88), z, 0.66)


func _at(key: String, at: Vector3, yaw: float, size: float) -> void:
	if not _anchors.has(key):
		_anchors[key] = []
	var basis := Basis(Vector3.UP, yaw).scaled(Vector3.ONE * size)
	_anchors[key].append(Transform3D(basis, at))


func _batch(key: String, transforms: Array) -> void:
	if transforms.is_empty():
		return
	var path: String = ROOT + key + ".glb"
	var scene: PackedScene = load(path) as PackedScene if ResourceLoader.exists(path, "PackedScene") else null
	if scene == null:
		push_warning("FreeMapArt: пропускаю отсутствующую модель %s" % path)
		return
	var instance: Node = scene.instantiate()
	var imported: Node3D = instance as Node3D
	if imported == null:
		push_warning("FreeMapArt: у модели %s нет трёхмерного корня" % path)
		if instance != null:
			instance.free()
		return
	var visuals: Array[Node] = imported.find_children("*", "MeshInstance3D", true, false)
	if imported is MeshInstance3D:
		visuals.push_front(imported)
	for item: Node in visuals:
		var model: MeshInstance3D = item as MeshInstance3D
		if not (model.mesh is ArrayMesh):
			push_warning("FreeMapArt: пропускаю узел без импортированного меша в %s" % path)
			continue
		var local: Transform3D = model.transform
		var ancestor: Node3D = model.get_parent() as Node3D
		while ancestor != null:
			local = ancestor.transform * local
			ancestor = ancestor.get_parent() as Node3D
		var batch := MultiMesh.new()
		batch.transform_format = MultiMesh.TRANSFORM_3D
		var dressed: ArrayMesh = model.mesh.duplicate() as ArrayMesh
		for surface: int in dressed.get_surface_count():
			var base: StandardMaterial3D = dressed.surface_get_material(surface) as StandardMaterial3D
			if base != null:
				var tint: StandardMaterial3D = base.duplicate() as StandardMaterial3D
				tint.albedo_color *= _asset_tint(key)
				tint.emission_energy_multiplier *= 0.63
				dressed.surface_set_material(surface, tint)
		batch.mesh = dressed
		batch.instance_count = transforms.size()
		var bounds: AABB = (transforms[0] * local) * model.mesh.get_aabb()
		for i: int in transforms.size():
			var placed: Transform3D = transforms[i] * local
			batch.set_instance_transform(i, placed)
			bounds = bounds.merge(placed * model.mesh.get_aabb())
		batch.custom_aabb = bounds.grow(0.1)
		var group := MultiMeshInstance3D.new()
		group.name = key
		group.multimesh = batch
		# Тени нового декора остаются включены, как и тени исходной сцены.
		group.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_ON
		add_child(group, true)
		placements += transforms.size()
	imported.free()

func _asset_tint(key: String) -> Color:
	if key == "fern" or key == "grass_tufts":
		return Color(0.65, 0.74, 0.48)
	if key == "lantern_post":
		return Color(0.75, 0.62, 0.42)
	# Neutralize the demo's cold, bright ruins against the warmer local stone.
	return Color(0.73, 0.69, 0.49)
