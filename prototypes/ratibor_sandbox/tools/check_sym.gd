extends SceneTree
## Проверка симметрии и коллизий карты (Рубеж V2): godot --headless --path prototypes/ratibor_sandbox -s tools/check_sym.gd
## Код 1, если что-то не так. Что проверяется:
## 1. Игровая раскладка (Ядра, башни, камни, лагеря нейтралов, скалы) зеркальна по оси Z.
## 2. Физические коллайдеры только у объектов из MAP.md (2 Ядра, 8 башен, Страж, 2 камня) и 4 стены
##    по краю карты; деревья, скалы, колья и нейтралы коллизий не имеют (сервер о них не знает).
## Меш терраина НЕ зеркален намеренно: дубовый Острог и каменный Багровый круг, разный лес. Он
## только рисуется, на движение и бой не влияет, поэтому на его вершины зеркальность не требуется.
var _fail: int = 0


func _init() -> void:
	_run.call_deferred()


func _run() -> void:
	var cores: Dictionary = {}
	for c: Dictionary in MapWorld.CORES:
		cores[_k(c["pos"])] = int(c["team"])
	for c: Dictionary in MapWorld.CORES:
		var p: Vector2 = c["pos"]
		_check(cores.get(_k(Vector2(p.x, -p.y)), -1) == 1 - int(c["team"]), "Ядро зеркально: " + str(p))
	var towers: Dictionary = {}
	for t: Dictionary in MapWorld.TOWERS:
		towers[_k(t["pos"])] = [int(t["team"]), bool(t["inner"])]
	_check(MapWorld.TOWERS.size() == 8, "8 башен")
	for t: Dictionary in MapWorld.TOWERS:
		var p: Vector2 = t["pos"]
		var m: Variant = towers.get(_k(Vector2(p.x, -p.y)), null)
		_check(m != null and m[0] == 1 - int(t["team"]) and m[1] == bool(t["inner"]), "Башня зеркальна: " + str(p))
		_check(signf(p.y) == (-1.0 if int(t["team"]) == 0 else 1.0), "Башня на своей стороне: " + str(p))
	_check(MapWorld.STONE_HEAL == Vector2(-MapWorld.STONE_SPEED.x, MapWorld.STONE_SPEED.y), "Камни зеркальны по X")
	_check(MapWorld.STRAZH_POS == Vector2.ZERO, "Страж в центре")
	_mirror_z("Скалы", RubezhLayout.ROCKS)
	_mirror_z("Лагерь зелёный", RubezhLayout.NEUTRAL_GREEN)
	_mirror_z("Лагерь голубой", RubezhLayout.NEUTRAL_CYAN)
	_mirror_x("Лагеря нейтралов", RubezhLayout.NEUTRAL_GREEN, RubezhLayout.NEUTRAL_CYAN)
	# Коллайдеры
	var world: MapWorld = MapWorld.new()
	root.add_child(world)
	await physics_frame
	var cyl: Dictionary = {}
	var walls: int = 0
	var other: int = 0
	for child: Node in world.get_children():
		if child is StaticBody3D:
			var shape: Shape3D = (child.get_child(0) as CollisionShape3D).shape
			if shape is CylinderShape3D:
				cyl[_k(MapWorld.m((child as StaticBody3D).position))] = (shape as CylinderShape3D).radius
			elif shape is BoxShape3D:
				walls += 1
			else:
				other += 1
	var expected: Dictionary = {}
	for c: Dictionary in MapWorld.CORES:
		expected[_k(c["pos"])] = 1.2
	for t: Dictionary in MapWorld.TOWERS:
		expected[_k(t["pos"])] = 1.5
	expected[_k(MapWorld.STRAZH_POS)] = 2.5
	expected[_k(MapWorld.STONE_HEAL)] = 1.0
	expected[_k(MapWorld.STONE_SPEED)] = 1.0
	_check(cyl.size() == expected.size() and other == 0, "Цилиндрических коллайдеров %d, ожидается %d (только объекты MAP.md)" % [cyl.size(), expected.size()])
	for k: String in expected:
		_check(cyl.has(k) and is_equal_approx(float(cyl[k]), float(expected[k])), "Коллайдер " + k + " r=" + str(expected[k]))
	_check(walls == 4, "4 стены по краю карты")
	print("SYM OK" if _fail == 0 else "SYM FAIL: %d" % _fail)
	world.queue_free()
	quit(1 if _fail > 0 else 0)


func _k(p: Vector2) -> String:
	return "%.2f,%.2f" % [p.x, p.y]


## Точки pts зеркальны сами себе по Z.
func _mirror_z(label: String, pts: PackedVector2Array) -> void:
	var s: Dictionary = {}
	for p: Vector2 in pts:
		s[_k(p)] = true
	for p: Vector2 in pts:
		_check(s.has(_k(Vector2(p.x, -p.y))), label + " зеркальны по Z: " + str(p))


## Точки a отражаются по X в точки b.
func _mirror_x(label: String, a: PackedVector2Array, b: PackedVector2Array) -> void:
	var s: Dictionary = {}
	for p: Vector2 in b:
		s[_k(p)] = true
	for p: Vector2 in a:
		_check(s.has(_k(Vector2(-p.x, p.y))), label + " зеркальны по X: " + str(p))


func _check(cond: bool, label: String) -> void:
	if not cond:
		print("FAIL: " + label)
		_fail += 1
