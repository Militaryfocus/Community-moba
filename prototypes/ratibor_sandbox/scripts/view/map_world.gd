class_name MapWorld
extends Node3D
## Карта по docs/MAP.md из 3D-пакета v0.3 (assets/rubezh): низкополигональные модели.
## Всё статичное склеено в ОДИН меш с цветами вершин, поэтому на слабом Android это один вызов
## отрисовки без теней. Простые коллизии у башен, Ядер, Стража, камней, скал, сосен и кольев.
##
## Координаты: в MAP.md Vector2(x, y), команда 0 снизу (y < 0). В этой сцене камера
## смотрит с юга, поэтому мир Z = −y: своя база внизу экрана, лечебный камень слева.
## В пакете z = y (синяя сторона на −z), поэтому модели ставим через w(). Общую симуляцию
## (scripts/shared) и протокол сцена не трогает.

const HALF_W: float = 17.0
const HALF_L: float = 32.0
const WALL_LAYER: int = 1
const MODELS: String = "res://assets/rubezh/models/"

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
const STONE_HEAL: Vector2 = Vector2(-13, 0)
const STONE_SPEED: Vector2 = Vector2(13, 0)

## Лес за рекой (декор): сетка с детерминированным разбросом, без случайных чисел.
const FOREST_STEP: float = 4.3

var _cache: Dictionary = {}   # модель -> Array[{mesh, xf}]
var _batch: SurfaceTool = SurfaceTool.new()
## Число вершин общего меша (для проверки нагрузки: в selftest печатается в лог).
var batch_vertices: int = 0


## Точка из координат MAP.md в мир сцены.
static func w(p: Vector2) -> Vector3:
	return Vector3(p.x, 0.0, -p.y)


## Обратно: мир сцены → координаты MAP.md.
static func m(v: Vector3) -> Vector2:
	return Vector2(v.x, -v.z)


func _ready() -> void:
	_batch.begin(Mesh.PRIMITIVE_TRIANGLES)
	_place("terrain", Vector2.ZERO, 0.0)
	for c: Dictionary in CORES:
		var team: int = c["team"]
		_place("core_blue" if team == 0 else "core_red", c["pos"], 0.0)
		# Радиус тела Ядра 1,2 — как в MAP.md и sim; модель шире, но коллизия совпадает с sim.
		_collider(c["pos"], 1.2)
		_add_dome(c["pos"], 2.7)
	for t: Dictionary in TOWERS:
		var team: int = t["team"]
		_place("tower_blue" if team == 0 else "tower_red", t["pos"], 0.0)
		_collider(t["pos"], 1.5)
		if t["inner"]:
			_add_dome(t["pos"], 2.2)
	_place("guardian", STRAZH_POS, 0.0, Color(0.55, 0.78, 0.42))
	_collider(STRAZH_POS, 2.5)
	_place("healing_stone", STONE_HEAL, 0.0)
	_collider(STONE_HEAL, 1.0)
	_place("speed_stone", STONE_SPEED, 0.0)
	_collider(STONE_SPEED, 1.0)
	# Нейтралы пока только декор: без коллизий, чтобы не мешать ходить и не ловить копьё.
	for p: Vector2 in RubezhLayout.NEUTRAL_GREEN:
		_place("neutral_green", p, PI)
	for p: Vector2 in RubezhLayout.NEUTRAL_CYAN:
		_place("neutral_cyan", p, PI)
	for p: Vector2 in RubezhLayout.ROCKS:
		_place("rock", p, p.x * 1.7)
		_collider(p, 0.8)
	for p: Vector2 in RubezhLayout.PALISADE:
		_place("palisade", p, 0.0)
		_collider(p, 0.2)
	for p: Vector2 in RubezhLayout.PINES:
		_place("pine", p, p.y * 2.3)
		_collider(p, 0.45)
	_build_outer_forest()
	_commit_batch()
	# Невидимые границы: реки и лес за ±17 м — декор, туда не пройти.
	_add_wall(Vector3(-HALF_W - 0.5, 0, 0), Vector3(1.0, 3.0, HALF_L * 2.0 + 2.0))
	_add_wall(Vector3(HALF_W + 0.5, 0, 0), Vector3(1.0, 3.0, HALF_L * 2.0 + 2.0))
	_add_wall(Vector3(0, 0, -HALF_L - 0.5), Vector3(HALF_W * 2.0 + 2.0, 3.0, 1.0))
	_add_wall(Vector3(0, 0, HALF_L + 0.5), Vector3(HALF_W * 2.0 + 2.0, 3.0, 1.0))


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
func _place(model: String, p: Vector2, yaw: float, tint: Color = Color.WHITE) -> void:
	var at: Transform3D = Transform3D(Basis(Vector3.UP, yaw), w(p))
	for part: Dictionary in _parts(model):
		var mesh: Mesh = part["mesh"]
		var xf: Transform3D = at * (part["xf"] as Transform3D)
		for s: int in mesh.get_surface_count():
			_append(mesh, s, xf, tint)


## Добавляет поверхность в общий меш с плоскими нормалями (low-poly) и цветом вершин × tint.
func _append(mesh: Mesh, surface: int, xf: Transform3D, tint: Color) -> void:
	var arr: Array = mesh.surface_get_arrays(surface)
	var verts: PackedVector3Array = arr[Mesh.ARRAY_VERTEX]
	var colors: PackedColorArray = PackedColorArray()
	if arr[Mesh.ARRAY_COLOR] != null:
		colors = arr[Mesh.ARRAY_COLOR]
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
		for k: Array in [[ia, pa], [ib, pb], [ic, pc]]:
			var i: int = k[0]
			var c: Color = colors[i] if i < colors.size() else Color.WHITE
			_batch.set_color(Color(c.r * tint.r, c.g * tint.g, c.b * tint.b, 1.0))
			_batch.set_normal(n)
			_batch.add_vertex(k[1])


## Лес за рекой и за краями карты: чтобы камера не видела пустоты.
func _build_outer_forest() -> void:
	var x: float = -34.4
	var i: int = 0
	while x <= 34.4:
		var z: float = -45.6
		var j: int = 0
		while z <= 45.6:
			var inside: bool = absf(x) < 21.0 and absf(z) < 33.0
			if not inside:
				var hx: float = fposmod(sin(float(i) * 12.9898 + float(j) * 78.233) * 43758.5453, 1.0)
				var hz: float = fposmod(sin(float(i) * 39.346 + float(j) * 11.135) * 24634.6345, 1.0)
				var p: Vector2 = Vector2(x + (hx - 0.5) * 2.4, -z + (hz - 0.5) * 2.4)
				_place("pine" if hx > 0.2 else "rock", p, hz * TAU)
			z += FOREST_STEP
			j += 1
		x += FOREST_STEP
		i += 1


func _commit_batch() -> void:
	var mat: StandardMaterial3D = StandardMaterial3D.new()
	mat.vertex_color_use_as_albedo = true
	mat.roughness = 1.0
	mat.metallic = 0.0
	_batch.set_material(mat)
	_add_skirt(mat)
	var mi: MeshInstance3D = MeshInstance3D.new()
	mi.mesh = _batch.commit()
	batch_vertices = mi.mesh.surface_get_array_len(0)
	mi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	add_child(mi)


## Плоскость цвета травы под всем остальным (тем же цветом вершин, что у травы терраина):
## терраин пакета заканчивается на ±20 × ±32, а камера видит дальше.
## Уровень −0,2 ниже реки (−0,18), чтобы не закрыть воду.
func _add_skirt(mat: Material) -> void:
	var st: SurfaceTool = SurfaceTool.new()
	st.begin(Mesh.PRIMITIVE_TRIANGLES)
	var c: Color = Color(0.2588, 0.3686, 0.2275)
	var hx: float = 55.0
	var hz: float = 65.0
	var corners: Array[Vector3] = [Vector3(-hx, -0.2, -hz), Vector3(hx, -0.2, -hz), Vector3(hx, -0.2, hz), Vector3(-hx, -0.2, hz)]
	for i: int in [0, 1, 2, 0, 2, 3]:
		st.set_normal(Vector3.UP)
		st.set_color(c)
		st.add_vertex(corners[i])
	st.set_material(mat)
	var mi: MeshInstance3D = MeshInstance3D.new()
	mi.mesh = st.commit()
	mi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	add_child(mi)


func _collider(p: Vector2, radius: float) -> void:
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
	mat.albedo_color = Color(1.0, 0.82, 0.35, 0.13)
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
