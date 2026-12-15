extends SceneTree
## Экспорт всей визуальной карты в GLB (без физики и временных щитов).
func _initialize() -> void:
	_export.call_deferred()

func _export() -> void:
	var out: PackedStringArray = OS.get_cmdline_user_args()
	if out.size() != 1:
		print("Usage: godot --headless -s tools/export_rubezh_v2.gd -- /absolute/path/Arena.glb")
		quit(2)
		return
	var mesh: ArrayMesh = load(MapWorld.BAKED) as ArrayMesh
	if mesh == null or MapWorld.baked_is_stale(mesh):
		quit(1)
		return
	var art: MeshInstance3D = MeshInstance3D.new()
	art.mesh = mesh
	art.name = "RubezhV4"
	root.add_child(art)
	var doc: GLTFDocument = GLTFDocument.new()
	var state: GLTFState = GLTFState.new()
	var err: Error = doc.append_from_scene(art, state)
	if err == OK:
		err = doc.write_to_filesystem(state, out[0])
	print("GLB export: ", err)
	art.queue_free()
	quit(err)
