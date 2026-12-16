class_name MapWorld
extends Node3D
## Карта по docs/MAP.md. Статика запекается в один меш с восемью поверхностями:
## камень, грунт, трава, кроны, дерево, вода, инкрустация и базальт.
## Коллизии только у того, что есть в MAP.md и в sim: башни, Ядра, Страж, камни, края карты.
## Скалы, сосны, колья и нейтралы — чистый декор без коллизий: сервер о них не знает, и
## коллизия только на клиенте дала бы рассинхрон. TODO: если декор должен мешать ходить, сначала
## внести его в docs/MAP.md и в общие данные карты (scripts/shared), тогда и клиент, и sim возьмут
## его оттуда.
##
## Координаты: в MAP.md Vector2(x, y), команда 0 снизу (y < 0). В этой сцене камера
## смотрит с юга, поэтому мир Z = −y: своя база внизу экрана, лечебный камень слева.
## Терраин уже использует координаты сцены: синий Острог на +Z, Багровый круг на −Z.
## Общая симуляция и протокол не участвуют в сборке визуального слоя.

const HALF_W: float = 17.0
const HALF_L: float = 32.0
const WALL_LAYER: int = 1
const MODELS: String = "res://assets/rubezh_v2/"
const BAKED: String = "res://assets/baked/rubezh_v2.res"
const META_HASH: String = "src_hash"
const SCULPT_PATH: String = "res://assets/rubezh_v2/guardian_sculpt.glb"
const META_LAYOUT: String = "art_layout"
const ART_LAYOUT: int = 9
const FreeMapArt = preload("res://scripts/view/free_map_art/layer.gd")
const TrailArt = preload("res://scripts/view/forest_trails.gd")
const ForestArt = preload("res://scripts/view/rubezh_forest/forest.gd")
const BRUSH_ART_PATH: String = "res://data/visual/brushes.json"
const WIND_SHADER: Shader = preload("res://scripts/view/map_life/wind.gdshader")
const SOURCE_MODELS: PackedStringArray = ["terrain", "core_blue", "core_red", "tower_blue", "tower_red", "healing_stone", "speed_stone", "neutral_green", "neutral_cyan", "rock"]

const CORES: Array[Dictionary] = [
	{"pos": Vector2(0, -27), "team": 0},
	{"pos": Vector2(0, 27), "team": 1},
]
## inner = пара у базы: щит, пока стоит внешняя пара (только показ, правила считает сервер).
const TOWERS: Array[Dictionary] = [
	{"pos": Vector2(-5, -12.5), "team": 0, "inner": false},
	{"pos": Vector2(5, -12.5), "team": 0, "inner": false},
	{"pos": Vector2(-5, -20), "team": 0, "inner": true},
	{"pos": Vector2(5, -20), "team": 0, "inner": true},
	{"pos": Vector2(-5, 12.5), "team": 1, "inner": false},
	{"pos": Vector2(5, 12.5), "team": 1, "inner": false},
	{"pos": Vector2(-5, 20), "team": 1, "inner": true},
	{"pos": Vector2(5, 20), "team": 1, "inner": true},
]
const STRAZH_POS: Vector2 = Vector2(0, 0)
const LAIR_RADIUS: float = 6.5
## Отношение r/g, выше которого треугольник сосны — кора (см. _finish).
const PINE_BARK_RG: float = 1.18
const STONE_HEAL: Vector2 = Vector2(-13, 0)
const STONE_SPEED: Vector2 = Vector2(13, 0)

var _cache: Dictionary = {}   # модель -> Array[{mesh, xf, color}]
enum Finish { STONE, SOIL, GRASS, LEAVES, WOOD, WATER, INLAY, BASALT }
const TEXTURES: PackedStringArray = ["sandstone", "loam", "meadow", "canopy", "oak", "current", "inlay", "basalt"]
const PAINTED: PackedStringArray = ["sandstone", "meadow", "canopy", "basalt"]
const TEXTURE_ROOT: String = "res://assets/rubezh_textures/"
const TEX_SCALE: PackedFloat32Array = [0.39, 0.41, 0.43, 0.63, 0.82, 0.25, 0.40, 0.59]

class Batch:
	var points: PackedVector3Array = PackedVector3Array()
	var normals: PackedVector3Array = PackedVector3Array()
	var colors: PackedColorArray = PackedColorArray()
	var uv: PackedVector2Array = PackedVector2Array()

var _batches: Array[Batch] = []
## Для проверки нагрузки (печатаются в selftest): вершины общего меша и время его получения.
var batch_vertices: int = 0
var load_ms: int = 0
var from_baked: bool = false
var map_mesh: ArrayMesh = null
var life: MapLife
var forest_art: ForestArt
var guardian_art: Node3D
var guardian_body: StaticBody3D
var _trail_brushes: Array = []
var _trails: Array[Dictionary] = []

# Only the network battle supplies these rows; standalone sandbox keeps its own art.
func set_forest_trails(rows: Array[Dictionary], brushes: Array) -> void:
	_trails = rows
	_trail_brushes = brushes


## Точка из координат MAP.md в мир сцены.
static func w(p: Vector2) -> Vector3:
	return Vector3(p.x, 0.0, -p.y)


## Обратно: мир сцены → координаты MAP.md.
static func m(v: Vector3) -> Vector2:
	return Vector2(v.x, -v.z)


func _ready() -> void:
	var t0: int = Time.get_ticks_msec()
	var mesh: ArrayMesh = null
	if ResourceLoader.exists(BAKED):
		mesh = load(BAKED) as ArrayMesh
		if not accepts_bake(mesh):
			push_warning("MapWorld: несовместимый запечённый меш, собираю заново")
			mesh = null
	if mesh != null:
		from_baked = true
	else:
		mesh = build_mesh()
	map_mesh = mesh
	var mi: MeshInstance3D = get_node_or_null("Art") as MeshInstance3D
	if mi == null:
		mi = MeshInstance3D.new()
		mi.name = "Art"
		add_child(mi)
	mi.mesh = mesh
	mi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	batch_vertices = vertex_count(mesh)
	var leaves_surface: int = _surface_named(mesh, TEXTURES[Finish.LEAVES])
	var leaves: StandardMaterial3D = mesh.surface_get_material(leaves_surface) as StandardMaterial3D if leaves_surface >= 0 else null
	if leaves != null and leaves.albedo_texture != null:
		var wind: ShaderMaterial = ShaderMaterial.new()
		wind.shader = WIND_SHADER
		wind.set_shader_parameter("canopy", leaves.albedo_texture)
		mi.set_surface_override_material(leaves_surface, wind)
		mi.extra_cull_margin = 0.20
	load_ms = Time.get_ticks_msec() - t0
	var details := FreeMapArt.new()
	details.name = "FreeMapArt"
	add_child(details)
	details.setup(self)
	var water_surface: int = _surface_named(mesh, TEXTURES[Finish.WATER])
	var water: StandardMaterial3D = mesh.surface_get_material(water_surface) as StandardMaterial3D if water_surface >= 0 else null
	if water != null and details.river_material == null:
		var moving: StandardMaterial3D = water.duplicate() as StandardMaterial3D
		mi.set_surface_override_material(water_surface, moving)
		var drift: Tween = create_tween().set_loops()
		drift.tween_property(moving, "uv1_offset", Vector3(0, 1, 0), 23.0).from(Vector3.ZERO)
	for c: Dictionary in CORES:
		# Радиус тела Ядра 1,2 — как в MAP.md и sim; модель шире, но коллизия совпадает с sim.
		_collider(c["pos"], 1.2)
		_add_dome(c["pos"], 2.7)
	for t: Dictionary in TOWERS:
		_collider(t["pos"], 1.5)
		if t["inner"]:
			_add_dome(t["pos"], 2.2)
	guardian_body = _collider(STRAZH_POS, 2.5)
	_collider(STONE_HEAL, 1.0)
	_collider(STONE_SPEED, 1.0)
	# Невидимые границы: реки и лес за ±17 м — декор, туда не пройти.
	_add_wall(Vector3(-HALF_W - 0.5, 0, 0), Vector3(1.0, 3.0, HALF_L * 2.0 + 2.0))
	_add_wall(Vector3(HALF_W + 0.5, 0, 0), Vector3(1.0, 3.0, HALF_L * 2.0 + 2.0))
	_add_wall(Vector3(0, 0, -HALF_L - 0.5), Vector3(HALF_W * 2.0 + 2.0, 3.0, 1.0))
	_add_wall(Vector3(0, 0, HALF_L + 0.5), Vector3(HALF_W * 2.0 + 2.0, 3.0, 1.0))
	life = MapLife.new()
	life.name = "Life"
	add_child(life)
	_add_guardian_sculpt()
	_add_contact_art()
	_add_woodland_art()





func _add_woodland_art() -> void:
	forest_art = ForestArt.new()
	forest_art.name = "ForestArt"
	add_child(forest_art)
	forest_art.set_brush_zones(brush_rows() if _trails.is_empty() else _trail_brushes)
	var pines := PackedVector2Array()
	for point: Vector2 in RubezhLayout.PINES:
		if not _near_trail(point, TrailArt.TREE_CLEARANCE):
			pines.append(point)
	forest_art.build_trees(pines, true, func(point: Vector2) -> bool: return _near_trail(point, TrailArt.TREE_CLEARANCE))
	if not _trails.is_empty():
		var trail_art := TrailArt.new()
		trail_art.name = "ForestTrails"
		add_child(trail_art)
		trail_art.build(_trails, load(texture_path("loam")) as Texture2D)


func _near_trail(point: Vector2, margin: float) -> bool:
	for trail: Dictionary in _trails:
		var points: PackedVector2Array = trail.points
		var radius_sq: float = pow(float(trail.width) * 0.5 + margin, 2.0)
		for index: int in range(points.size() - 1):
			if Geometry2D.get_closest_point_to_segment(point, points[index], points[index + 1]).distance_squared_to(point) < radius_sq:
				return true
	return false


static func brush_rows() -> Array:
	var rows: Variant = JSON.parse_string(FileAccess.get_file_as_string(BRUSH_ART_PATH))
	return rows as Array if rows is Array else []


## Do not flatten this model into the terrain: preserve the sculpt normals and its material slots.
func _add_guardian_sculpt() -> void:
	var model: PackedScene = load(SCULPT_PATH) as PackedScene
	if model == null:
		push_warning("MapWorld: 3D-скульптура Стража не найдена")
		model = load(MODELS + "guardian.glb") as PackedScene
	if model != null:
		guardian_art = model.instantiate() as Node3D
		guardian_art.name = "GuardianSculpt"
		guardian_art.position = w(STRAZH_POS)
		add_child(guardian_art)
		if model.resource_path == SCULPT_PATH:
			_shade_sculpt()



func _shade_sculpt() -> void:
	var shader: Shader = preload("res://scripts/view/map_life/sculpt_stone.gdshader")
	var basalt: ShaderMaterial = ShaderMaterial.new()
	basalt.shader = shader
	basalt.set_shader_parameter("stone", load(texture_path("basalt")) as Texture2D)
	var limestone: ShaderMaterial = ShaderMaterial.new()
	limestone.shader = shader
	limestone.set_shader_parameter("stone", load(texture_path("sandstone")) as Texture2D)
	limestone.set_shader_parameter("detail_strength", 0.52)
	var matched: int = 0
	for child: Node in guardian_art.find_children("*", "MeshInstance3D", true, false):
		var sculpt: MeshInstance3D = child as MeshInstance3D
		var sculpt_mesh: Mesh = sculpt.mesh
		if sculpt_mesh == null:
			continue
		for i: int in sculpt_mesh.get_surface_count():
			var base: Material = sculpt_mesh.surface_get_material(i)
			if base != null and base.resource_name in ["Sculpted body", "Carved limestone"]:
				sculpt.set_surface_override_material(i, limestone if base.resource_name == "Carved limestone" else basalt)
				matched += 1
	if matched == 0:
		# Ревью: Blender переименовал материалы — каменные шейдеры молча не легли бы.
		push_warning("MapWorld: у скульптуры Стража нет материалов «Sculpted body»/«Carved limestone»")



func _add_contact_art() -> void:
	var centers: PackedVector3Array = [Vector3(0, 0.055, 0),
		w(STONE_HEAL) + Vector3(0, 0.051, 0), w(STONE_SPEED) + Vector3(0, 0.051, 0)]
	var radii: PackedVector2Array = [Vector2(3.12, 2.88), Vector2(1.59, 1.43), Vector2(1.60, 1.45)]
	for c: Dictionary in CORES:
		centers.append(w(c["pos"]) + Vector3(0, 0.052, 0))
		radii.append(Vector2(2.42, 2.18))
	for t: Dictionary in TOWERS:
		centers.append(w(t["pos"]) + Vector3(0, 0.031, 0))
		radii.append(Vector2(2.08, 1.93))
	life.set_contact_art(centers, radii)


## Собирает общий меш из моделей пакета. Вызывается запекалкой и, если запечённого файла нет, игрой.
func build_mesh() -> ArrayMesh:
	_batches.clear()
	for i: int in TEXTURES.size():
		_batches.append(Batch.new())
	_place("terrain", Vector2.ZERO, 0.0)
	for c: Dictionary in CORES:
		var team: int = c["team"]
		_place("core_blue" if team == 0 else "core_red", c["pos"], 0.0)
	for t: Dictionary in TOWERS:
		var team: int = t["team"]
		_place("tower_blue" if team == 0 else "tower_red", t["pos"], 0.0)
	_place("healing_stone", STONE_HEAL, 0.0)
	_place("speed_stone", STONE_SPEED, 0.0)
	for p: Vector2 in RubezhLayout.ROCKS:
		_place("rock", p, _hash01(p, 3.7) * TAU)
	var mesh: ArrayMesh = ArrayMesh.new()
	for i: int in TEXTURES.size():
		var batch: Batch = _batches[i]
		if batch.points.is_empty():
			push_warning("MapWorld: пропущена пустая партия '%s'" % TEXTURES[i])
			continue
		var arrays: Array = []
		arrays.resize(Mesh.ARRAY_MAX)
		arrays[Mesh.ARRAY_VERTEX] = batch.points
		arrays[Mesh.ARRAY_NORMAL] = batch.normals
		arrays[Mesh.ARRAY_COLOR] = batch.colors
		arrays[Mesh.ARRAY_TEX_UV] = batch.uv
		mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
		var mat: StandardMaterial3D = StandardMaterial3D.new()
		mat.resource_name = TEXTURES[i]
		var tex: Texture2D = load(texture_path(TEXTURES[i])) as Texture2D
		if tex == null:
			push_warning("MapWorld: нет текстуры " + texture_path(TEXTURES[i]))
		mat.albedo_texture = tex
		mat.vertex_color_use_as_albedo = true
		mat.texture_filter = BaseMaterial3D.TEXTURE_FILTER_LINEAR_WITH_MIPMAPS
		mat.roughness = 0.54 if i == Finish.WATER else (0.65 if i == Finish.INLAY else 0.91)
		if i == Finish.INLAY:
			mat.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
		var surface: int = mesh.get_surface_count() - 1
		mesh.surface_set_material(surface, mat)
		mesh.surface_set_name(surface, TEXTURES[i])
	_batches.clear()
	mesh.set_meta(META_LAYOUT, ART_LAYOUT)
	return mesh



static func _surface_named(mesh: ArrayMesh, label: String) -> int:
	for i: int in mesh.get_surface_count():
		if mesh.surface_get_name(i) == label:
			return i
	return -1

static func texture_path(key: String) -> String:
	return TEXTURE_ROOT + key + (".webp" if key in PAINTED else ".png")


static func accepts_bake(mesh: ArrayMesh) -> bool:
	return mesh != null and mesh.get_surface_count() == TEXTURES.size() and int(mesh.get_meta(META_LAYOUT, 0)) == ART_LAYOUT


static func vertex_count(mesh: ArrayMesh) -> int:
	var count: int = 0
	for i: int in mesh.get_surface_count():
		count += mesh.surface_get_array_len(i)
	return count


## Finish is constant per triangle; model identity keeps foliage and relics distinct.
func _finish(model: String, p: Vector3, n: Vector3, c: Color) -> int:
	if c.v > 0.50 and c.s > 0.21:
		if (c.b > c.r * 1.36 and c.b > 0.45) or (c.g > c.r * 1.32 and c.g > 0.52) or (c.r > c.g * 2.45 and c.r > 0.68):
			return Finish.INLAY
	if model.begins_with("pine"):
		# Bugbot #32: кора tree()/treeline() в make_rubezh_v2.py (352b25…906647, 604136, 73503e)
		# имеет r/g ≥ 1.23, листва (зелёная и золотая палитры) — r/g ≤ 1.12. Порог между ними.
		return Finish.WOOD if p.y < 0.56 or c.r > c.g * PINE_BARK_RG else Finish.LEAVES
	if model != "terrain":
		if model in ["rock", "tower_red", "core_red"] and c.s < 0.52:
			return Finish.BASALT
		return Finish.STONE
	if absf(p.x) > 16.8 and absf(p.x) < 22.0 and p.y > -0.10 and p.y < -0.018 and c.b > c.r * 1.11 and c.g > c.r * 1.05:
		return Finish.WATER
	if p.y < -0.10:
		return Finish.GRASS
	if c.s < 0.42 and c.v < 0.33 and p.y > 0.19:
		return Finish.BASALT
	if c.g > c.r * 1.21 and c.g > c.b * 1.49:
		return Finish.LEAVES
	if c.r > c.g * 1.4 and c.b < c.g * 0.73 and p.y > 0.22:
		return Finish.WOOD
	if p.y < -0.044 and absf(p.x) < 4.4 and n.y > 0.8:
		return Finish.SOIL
	return Finish.STONE


func _uv(p: Vector3, n: Vector3, finish: int) -> Vector2:
	var s: float = TEX_SCALE[finish]
	if finish == Finish.WOOD and absf(n.y) < 0.8:
		return Vector2((p.x + p.z) * s, p.y * s * 0.22)
	if absf(n.y) > 0.63:
		return Vector2(p.x, p.z) * s
	if absf(n.x) > absf(n.z):
		return Vector2(p.z, -p.y) * s
	return Vector2(p.x, -p.y) * s


## Хеш всего, из чего собирается меш: код карты, раскладка и модели пакета. Запекалка кладёт его
## в метаданные меша, selftest сверяет. Пустая строка — исходников нет (в APK скрипты скомпилированы).
static func source_hash() -> String:
	var files: PackedStringArray = PackedStringArray(["res://scripts/view/map_world.gd", "res://scripts/view/rubezh_layout.gd"])
	for m: String in SOURCE_MODELS:
		files.append(MODELS + m + ".glb")
	for texture: String in TEXTURES:
		files.append(texture_path(texture))
	var acc: String = ""
	for f: String in files:
		var h: String = FileAccess.get_sha256(f)
		if h == "":
			return ""
		acc += h
	return acc.sha256_text()


## Меш из запечённого файла устарел? Для selftest и bake_map.gd --check.
static func baked_is_stale(mesh: ArrayMesh) -> bool:
	if not accepts_bake(mesh):
		return true
	var h: String = source_hash()
	if h == "":
		return false
	return str(mesh.get_meta(META_HASH, "")) != h


## Детерминированное «случайное» число 0…1 по точке (без RNG).
static func _hash01(p: Vector2, salt: float) -> float:
	return fposmod(sin(p.x * 12.9898 + p.y * 78.233 + salt) * 43758.5453, 1.0)


## Куски модели (меш + положение внутри GLB), собираются один раз на модель.
func _parts(model: String) -> Array:
	if _cache.has(model):
		return _cache[model]
	var parts: Array = []
	var root: Node = (load(MODELS + model + ".glb") as PackedScene).instantiate()
	_collect(root, Transform3D.IDENTITY, parts)
	root.free()
	_cache[model] = parts
	return parts


func _collect(n: Node, xf: Transform3D, out: Array) -> void:
	for ch: Node in n.get_children():
		var cxf: Transform3D = xf
		if ch is Node3D:
			cxf = xf * (ch as Node3D).transform
		if ch is MeshInstance3D and (ch as MeshInstance3D).mesh != null:
			out.append({"mesh": (ch as MeshInstance3D).mesh, "xf": cxf})
		_collect(ch, cxf, out)


## Ставит модель в общий меш. p — координаты MAP.md, yaw — поворот вокруг вертикали,
## tint умножается на цвета вершин (нужен Стражу: в пакете он серый, как плита логова).
func _place(model: String, p: Vector2, yaw: float, tint: Color = Color.WHITE, scale_3d: float = 1.0) -> void:
	var basis: Basis = Basis(Vector3.UP, yaw).scaled(Vector3.ONE * scale_3d)
	var at: Transform3D = Transform3D(basis, w(p))
	for part: Dictionary in _parts(model):
		var mesh: Mesh = part["mesh"]
		var xf: Transform3D = at * (part["xf"] as Transform3D)
		for s: int in mesh.get_surface_count():
			_append(mesh, s, xf, tint, model)


## Добавляет поверхность в общий меш с плоскими нормалями (low-poly) и цветом вершин × tint.
## Если у поверхности нет цветов вершин, берём albedo_color материала, иначе белый и предупреждение.
func _append(mesh: Mesh, surface: int, xf: Transform3D, tint: Color, model: String) -> void:
	var arr: Array = mesh.surface_get_arrays(surface)
	var verts: PackedVector3Array = arr[Mesh.ARRAY_VERTEX]
	var colors: PackedColorArray = PackedColorArray()
	var fallback: Color = Color.WHITE
	if arr[Mesh.ARRAY_COLOR] != null:
		colors = arr[Mesh.ARRAY_COLOR]
	else:
		var m: Material = mesh.surface_get_material(surface)
		if m is BaseMaterial3D:
			fallback = (m as BaseMaterial3D).albedo_color.srgb_to_linear()
		else:
			push_warning("MapWorld: у поверхности нет ни цветов вершин, ни материала, будет белой")
	var order: PackedInt32Array = PackedInt32Array()
	if arr[Mesh.ARRAY_INDEX] != null:
		order = arr[Mesh.ARRAY_INDEX]
	else:
		for i: int in verts.size():
			order.append(i)
	for t: int in order.size() / 3:
		var ia: int = order[t * 3]
		var ib: int = order[t * 3 + 1]
		var ic: int = order[t * 3 + 2]
		var pa: Vector3 = xf * verts[ia]
		var pb: Vector3 = xf * verts[ib]
		var pc: Vector3 = xf * verts[ic]
		# Лицевая сторона у Godot — по часовой стрелке.
		var n: Vector3 = (pc - pa).cross(pb - pa).normalized()
		var first: Color = colors[ia] if ia < colors.size() else fallback
		var finish: int = _finish(model, (pa + pb + pc) / 3.0, n, first)
		var batch: Batch = _batches[finish]
		batch.points.append(pa)
		batch.points.append(pb)
		batch.points.append(pc)
		for k: int in 3:
			var i: int = order[t * 3 + k]
			var c: Color = colors[i] if i < colors.size() else fallback
			var p: Vector3 = pa if k == 0 else (pb if k == 1 else pc)
			# Hand-tinted lighting stays visible even on phones with shadows disabled.
			var damp: float = 1.0
			if finish != Finish.WATER and finish != Finish.INLAY:
				damp = 0.86 + clampf(p.y * 0.18 + n.y * 0.16, 0.0, 0.19)
			batch.normals.append(n)
			batch.colors.append(Color(c.r * tint.r * damp, c.g * tint.g * damp, c.b * tint.b * damp, 1.0))
			batch.uv.append(_uv(p, n, finish))


func _collider(p: Vector2, radius: float) -> StaticBody3D:
	var body: StaticBody3D = StaticBody3D.new()
	body.collision_layer = WALL_LAYER
	body.collision_mask = 0
	body.position = w(p)
	var shape: CollisionShape3D = CollisionShape3D.new()
	var cs: CylinderShape3D = CylinderShape3D.new()
	cs.radius = radius
	cs.height = 4.0
	shape.shape = cs
	shape.position.y = 2.0
	body.add_child(shape)
	add_child(body)
	return body

## Полупрозрачный золотой купол: башня неуязвима, пока стоит пара перед ней (правило из MAP.md).
## TODO: в матче видимость купола брать из серверного состояния башен (неуязвимость считает
## только сервер, MAP.md п. 5). Сейчас купола статичные — только превью, клиент ничего не решает.
func _add_dome(p: Vector2, radius: float) -> void:
	var dome: SphereMesh = SphereMesh.new()
	dome.radius = radius
	dome.height = radius
	dome.is_hemisphere = true
	dome.radial_segments = 24
	dome.rings = 8
	var mat: StandardMaterial3D = StandardMaterial3D.new()
	mat.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	mat.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	mat.cull_mode = BaseMaterial3D.CULL_DISABLED
	mat.albedo_color = Color(1.0, 0.83, 0.48, 0.078)
	var mi: MeshInstance3D = MeshInstance3D.new()
	mi.mesh = dome
	mi.material_override = mat
	mi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	mi.scale = Vector3(1.0, 1.9, 1.0)
	mi.position = w(p) + Vector3(0, 0.02, 0)
	add_child(mi)


func _add_wall(pos: Vector3, size: Vector3) -> void:
	var body: StaticBody3D = StaticBody3D.new()
	body.collision_layer = WALL_LAYER
	body.collision_mask = 0
	body.position = pos + Vector3(0, size.y * 0.5, 0)
	var shape: CollisionShape3D = CollisionShape3D.new()
	var bs: BoxShape3D = BoxShape3D.new()
	bs.size = size
	shape.shape = bs
	body.add_child(shape)
	add_child(body)
