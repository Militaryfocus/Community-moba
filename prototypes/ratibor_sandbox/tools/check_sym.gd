extends SceneTree
## Проверка: ПОЗИЦИИ вершин terrain.glb (с округлением до 2 см) симметричны относительно z = 0, так что
## отражение по Z не нужно. Треугольники и цвета не сверяются: это не полная проверка меша.
## godot --headless --path prototypes/ratibor_sandbox -s tools/check_sym.gd ; код 1, если нет.
func _init() -> void:
	var world: MapWorld = MapWorld.new()
	var have: Dictionary = {}
	var mirrored: Dictionary = {}
	for part: Dictionary in world._parts("terrain"):
		var mesh: Mesh = part["mesh"]
		var xf: Transform3D = part["xf"]
		for s: int in mesh.get_surface_count():
			var v: PackedVector3Array = mesh.surface_get_arrays(s)[Mesh.ARRAY_VERTEX]
			for p0: Vector3 in v:
				var p: Vector3 = xf * p0
				have["%d,%d,%d" % [roundi(p.x * 50), roundi(p.y * 50), roundi(p.z * 50)]] = true
				mirrored["%d,%d,%d" % [roundi(p.x * 50), roundi(p.y * 50), roundi(-p.z * 50)]] = true
	var diff: int = 0
	for k: String in have:
		if not mirrored.has(k):
			diff += 1
	print("SYM вершин %d, без пары после отражения по Z: %d" % [have.size(), diff])
	world.free()
	quit(1 if diff > 0 else 0)
