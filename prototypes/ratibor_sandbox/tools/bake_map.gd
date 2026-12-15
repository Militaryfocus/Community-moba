extends SceneTree
## Запекает общий меш карты: godot --headless --path prototypes/ratibor_sandbox -s tools/bake_map.gd
## Проверка без записи (код 1, если устарел): ... -s tools/bake_map.gd -- --check
## Результат assets/baked/rubezh_v2.res коммитится и идёт в APK. Запускать после любой правки
## моделей, scripts/view/map_world.gd или scripts/view/rubezh_layout.gd.
func _init() -> void:
	if OS.get_cmdline_user_args().has("--check"):
		var old: ArrayMesh = load(MapWorld.BAKED) as ArrayMesh
		if old == null or MapWorld.baked_is_stale(old):
			print("BAKE CHECK: assets/baked/rubezh_v2.res устарел или не грузится, запеките заново")
			quit(1)
		else:
			print("BAKE CHECK: запечённый меш актуален")
			quit(0)
		return
	var world: MapWorld = MapWorld.new()
	var t0: int = Time.get_ticks_msec()
	var mesh: ArrayMesh = world.build_mesh()
	print("BAKE: собрано за %d мс, вершин %d" % [Time.get_ticks_msec() - t0, mesh.surface_get_array_len(0)])
	DirAccess.make_dir_recursive_absolute("res://assets/baked")
	mesh.set_meta(MapWorld.META_HASH, MapWorld.source_hash())
	var err: int = ResourceSaver.save(mesh, MapWorld.BAKED, ResourceSaver.FLAG_COMPRESS)
	print("BAKE: сохранено в ", MapWorld.BAKED, ", код ", err)
	world.free()
	quit(err)
