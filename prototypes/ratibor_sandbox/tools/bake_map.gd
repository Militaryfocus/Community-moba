extends SceneTree
## Запекает общий меш карты: godot --headless --path prototypes/ratibor_sandbox -s tools/bake_map.gd
## Результат assets/baked/map_mesh.res коммитится и идёт в APK. Запускать после любой правки
## моделей, scripts/view/map_world.gd или scripts/view/rubezh_layout.gd.
func _init() -> void:
	var world: MapWorld = MapWorld.new()
	var t0: int = Time.get_ticks_msec()
	var mesh: ArrayMesh = world.build_mesh()
	print("BAKE: собрано за %d мс, вершин %d" % [Time.get_ticks_msec() - t0, mesh.surface_get_array_len(0)])
	DirAccess.make_dir_recursive_absolute("res://assets/baked")
	var err: int = ResourceSaver.save(mesh, MapWorld.BAKED, ResourceSaver.FLAG_COMPRESS)
	print("BAKE: сохранено в ", MapWorld.BAKED, ", код ", err)
	world.free()
	quit(err)
