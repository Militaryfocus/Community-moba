class_name MapWorld
extends Node3D
## Карта по docs/MAP.md (утверждённый арт v1 от 2026-12-15): земля — нарисованная карта,
## объекты — вырезанные спрайты, простые коллизии у башен, Ядер, Стража и камней.
##
## Координаты: в MAP.md Vector2(x, y), команда 0 снизу (y < 0). В этой сцене камера
## смотрит с юга, поэтому мир Z = −y: своя база внизу экрана, лечебный камень слева.
## Общую симуляцию (scripts/shared) и протокол сцена не трогает.

const HALF_W: float = 17.0
const HALF_L: float = 32.0
## Земля с рамкой леса: 62 × 80 м, по 20 px на метр (tools/make_art.py).
const GROUND_SIZE: Vector2 = Vector2(62.0, 80.0)
const WALL_LAYER: int = 1
const ART: String = "res://assets/art/"
## Спрайт ставим чуть ближе к камере, чтобы он закрыл плоский рисунок объекта на земле.
const SPRITE_FORWARD: float = 0.7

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
const NEUTRALS: Array[Dictionary] = [
	{"pos": Vector2(-15.0, 2.4), "art": "wolf_moss", "flip": false},
	{"pos": Vector2(-11.2, -2.6), "art": "wolf_moss", "flip": true},
	{"pos": Vector2(15.0, 2.3), "art": "river_beast", "flip": true},
	{"pos": Vector2(11.4, -2.4), "art": "river_beast", "flip": false},
	{"pos": Vector2(15.4, -2.0), "art": "river_beast", "flip": true},
]


## Точка из координат MAP.md в мир сцены.
static func w(p: Vector2) -> Vector3:
	return Vector3(p.x, 0.0, -p.y)


## Обратно: мир сцены → координаты MAP.md.
static func m(v: Vector3) -> Vector2:
	return Vector2(v.x, -v.z)


func _ready() -> void:
	_build_ground()
	for c: Dictionary in CORES:
		var team: int = c["team"]
		# Радиус тела Ядра 1,2 — как в MAP.md и sim; спрайт шире, но коллизия совпадает с sim.
		_add_object(c["pos"], "core_blue" if team == 0 else "core_red", 4.6, 1.2)
		_add_dome(c["pos"], 3.0)
	for t: Dictionary in TOWERS:
		var team: int = t["team"]
		_add_object(t["pos"], "tower_blue" if team == 0 else "tower_red", 4.8, 1.5)
		if t["inner"]:
			_add_dome(t["pos"], 2.3)
	_add_object(STRAZH_POS, "strazh", 4.4, 2.5)
	_add_object(STONE_HEAL, "stone_heal", 2.6, 1.0)
	_add_object(STONE_SPEED, "stone_speed", 2.6, 1.0)
	for n: Dictionary in NEUTRALS:
		var art: String = n["art"]
		# Нейтралы пока только декор: без коллизий, чтобы не мешать ходить и не ловить копьё.
		var spr: Sprite3D = _add_object(n["pos"], art, 1.5 if art == "wolf_moss" else 1.15, 0.5, false)
		spr.flip_h = n["flip"]
	# Невидимые границы: реки и лес за ±17 м — декор, туда не пройти.
	_add_wall(Vector3(-HALF_W - 0.5, 0, 0), Vector3(1.0, 3.0, HALF_L * 2.0 + 2.0))
	_add_wall(Vector3(HALF_W + 0.5, 0, 0), Vector3(1.0, 3.0, HALF_L * 2.0 + 2.0))
	_add_wall(Vector3(0, 0, -HALF_L - 0.5), Vector3(HALF_W * 2.0 + 2.0, 3.0, 1.0))
	_add_wall(Vector3(0, 0, HALF_L + 0.5), Vector3(HALF_W * 2.0 + 2.0, 3.0, 1.0))


func _build_ground() -> void:
	var mat: StandardMaterial3D = StandardMaterial3D.new()
	mat.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	mat.albedo_texture = load(ART + "map/ground.jpg") as Texture2D
	mat.texture_filter = BaseMaterial3D.TEXTURE_FILTER_LINEAR_WITH_MIPMAPS_ANISOTROPIC
	var plane: PlaneMesh = PlaneMesh.new()
	plane.size = GROUND_SIZE
	var mi: MeshInstance3D = MeshInstance3D.new()
	mi.mesh = plane
	mi.material_override = mat
	mi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	add_child(mi)


## radius задаёт и коллизию, и сдвиг спрайта к камере; collide = false — только картинка.
func _add_object(p: Vector2, art: String, height: float, radius: float, collide: bool = true) -> Sprite3D:
	var tex: Texture2D = load(ART + "objects/" + art + ".png") as Texture2D
	var spr: Sprite3D = Sprite3D.new()
	spr.texture = tex
	spr.pixel_size = height / float(tex.get_height())
	spr.billboard = BaseMaterial3D.BILLBOARD_FIXED_Y
	spr.alpha_cut = SpriteBase3D.ALPHA_CUT_OPAQUE_PREPASS
	spr.texture_filter = BaseMaterial3D.TEXTURE_FILTER_LINEAR_WITH_MIPMAPS
	spr.shaded = false
	spr.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	spr.position = w(p) + Vector3(0, height * 0.5, SPRITE_FORWARD * minf(radius, 1.2))
	add_child(spr)
	if collide and radius > 0.0:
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
	return spr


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
	mat.rim_enabled = false
	var mi: MeshInstance3D = MeshInstance3D.new()
	mi.mesh = dome
	mi.material_override = mat
	mi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	mi.scale = Vector3(1.0, 1.7, 1.0)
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
