extends SceneTree
## Tests scene wiring and animation state without needing a GPU.
const MAP: PackedScene = preload("res://maps/rubezh_v2.tscn")
var failed: int = 0

func _initialize() -> void:
	_run.call_deferred()

func _run() -> void:
	var world: MapWorld = MAP.instantiate() as MapWorld
	root.add_child(world)
	var life: MapLife = world.get_node("Life") as MapLife
	life.set_process(false)
	var art: MeshInstance3D = world.get_node("Art") as MeshInstance3D
	_check(art.get_surface_override_material(MapWorld.Finish.LEAVES) is ShaderMaterial, "leaf batch has runtime wind")
	var current: ShaderMaterial = art.get_surface_override_material(MapWorld.Finish.WATER) as ShaderMaterial
	_check(current != null and "/free_map_art/current.gdshader" in current.shader.resource_path, "animated river current is installed")
	_check((life.get_node("Pennants") as MeshInstance3D).material_override is ShaderMaterial, "4 cloth flags in animated batch")
	_check((life.get_node("RiverFoam") as MeshInstance3D).material_override is ShaderMaterial, "animated river foam batch")
	_check(life.relics.size() == 3, "guardian and two stones react independently")
	life.advance(0.5, Vector3(0, 0, 2.9))
	_check(life.relics[0].mesh.visible and life.relics[0].glow > 0.90, "approach lights guardian")
	_check(not life.relics[1].mesh.visible and not life.relics[2].mesh.visible, "distant relics remain dark")
	life.advance(1.0, Vector3(-13.0, 0, 1.5))
	_check(not life.relics[0].mesh.visible and life.relics[1].mesh.visible and not life.relics[2].mesh.visible,
		"west healing glyph lights, guardian fades")
	life.advance(1.0, Vector3(13.0, 0, 1.2))
	_check(not life.relics[1].mesh.visible and life.relics[2].mesh.visible, "east speed glyph lights independently")
	life.advance(1.0, Vector3.INF)
	_check(not life.relics[2].mesh.visible, "no observer leaves relics dark")
	_check(life.creatures.size() == 4, "four idle camp creatures")
	var creature: MapLife.Creature = life.creatures[0]
	var before: Vector3 = creature.art.position
	life.advance(0.49, creature.home + Vector3(0, 0, 0.8))
	_check(before.distance_to(creature.art.position) > 0.025 and creature.home.distance_to(creature.art.position) < 0.33,
		"camp movement is visible but tethered")
	var heading: Vector3 = -creature.art.transform.basis.z
	_check(heading.dot(Vector3.BACK) > 0.67, "nearby creature turns toward hero")
	before = creature.art.position
	life.advance(0.73, Vector3(0, 0, 29))
	_check(before.is_equal_approx(creature.art.position), "distant creature skips updates")
	_check(life.get_child_count() == 10 and not _has_collision(life), "original MapLife node budget, no physics")
	_check(world.get_node_or_null("FreeMapArt") is Node3D, "map dressing is separate from effects and critters")
	var contact: MeshInstance3D = life.get_node_or_null("ContactArt") as MeshInstance3D
	_check(contact != null and contact.mesh.get_surface_count() == 1
		and (contact.mesh as ArrayMesh).surface_get_array_len(0) == 78, "13 soft contact patches in one batch")
	var world_mesh: ArrayMesh = world.map_mesh
	world.queue_free()
	await process_frame
	var sandbox: Node = (load("res://main.tscn") as PackedScene).instantiate()
	root.add_child(sandbox)
	var connected: bool = false
	for node: Node in sandbox.get_children():
		if node is MapWorld:
			connected = is_instance_valid((node as MapWorld).life.observer)
	_check(connected, "sandbox binds its hero")
	var hud: Hud = sandbox.get("hud") as Hud
	var map_ui: Minimap = hud.minimap
	map_ui.size = Vector2(102, 192)
	_check(is_equal_approx(map_ui.to_local_px(MapWorld.STRAZH_POS).distance_to(Vector2(51, 96)), 0.0),
		"minimap guardian stays centered")
	_check(map_ui.to_local_px(MapWorld.STONE_HEAL).x < map_ui.to_local_px(MapWorld.STONE_SPEED).x
		and map_ui.to_local_px(Vector2(0, -27)).y > map_ui.to_local_px(Vector2(0, 27)).y,
		"minimap preserves both camps and team orientation")

	_check(not MapWorld.accepts_bake(ArrayMesh.new()) and MapWorld.accepts_bake(world_mesh), "older incompatible bakes are rejected")
	sandbox.queue_free()
	print("MAP LIFE OK" if failed == 0 else "MAP LIFE FAIL: %d" % failed)
	quit(0 if failed == 0 else 1)

func _has_collision(node: Node) -> bool:
	if node is CollisionObject3D:
		return true
	for child: Node in node.get_children():
		if _has_collision(child):
			return true
	return false

func _check(ok: bool, label: String) -> void:
	print(("PASS: " if ok else "FAIL: ") + label)
	if not ok:
		failed += 1
