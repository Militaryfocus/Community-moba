extends SceneTree
## Проверяет поставляемую сцену, исходники модели и радиусы в реальном PhysicsServer3D.
const MAP: PackedScene = preload("res://maps/rubezh_v2.tscn")

var _failures: int = 0


func _initialize() -> void:
	_run.call_deferred()


func _run() -> void:
	var world: MapWorld = MAP.instantiate() as MapWorld
	root.add_child(world)
	await physics_frame
	await physics_frame
	var anchors: Node3D = world.get_node("Anchors") as Node3D
	var art: MeshInstance3D = world.get_node("Art") as MeshInstance3D
	_check(world.from_baked and not MapWorld.baked_is_stale(world.map_mesh), "baked packet loads and matches source")
	_check(art.mesh == world.map_mesh and world.batch_vertices / 3 <= 106000, "art budget within 106k triangles")
	_check(world.map_mesh.get_surface_count() == MapWorld.TEXTURES.size(), "eight opaque material batches")
	var used: Dictionary = {}
	for i: int in world.map_mesh.get_surface_count():
		var mat: StandardMaterial3D = world.map_mesh.surface_get_material(i) as StandardMaterial3D
		var arr: Array = world.map_mesh.surface_get_arrays(i)
		var tex: Texture2D = mat.albedo_texture if mat != null else null
		var uv: PackedVector2Array = arr[Mesh.ARRAY_TEX_UV]
		_check(tex != null and tex.get_width() == 256 and tex.get_height() == 256 and not used.has(tex), "distinct 256px texture: " + MapWorld.TEXTURES[i])
		used[tex] = true
		if MapWorld.TEXTURES[i] in MapWorld.PAINTED:
			_check(tex != null and tex.resource_path.ends_with(".webp"), "painted material: " + MapWorld.TEXTURES[i])
		_check(uv.size() == world.map_mesh.surface_get_array_len(i) and uv[0] != uv[2], "projected UVs: " + MapWorld.TEXTURES[i])
	var current: ShaderMaterial = art.get_surface_override_material(MapWorld.Finish.WATER) as ShaderMaterial
	var baked_water: StandardMaterial3D = world.map_mesh.surface_get_material(MapWorld.Finish.WATER) as StandardMaterial3D
	var baked_offset: Vector3 = baked_water.uv1_offset
	_check(current != null and current.get_shader_parameter("current_texture") == baked_water.albedo_texture,
		"water animates with the original baked texture")
	var previous: Vector3 = current.get_shader_parameter("river_phases") if current != null else Vector3.ZERO
	await create_timer(0.10).timeout
	var after: Vector3 = current.get_shader_parameter("river_phases") if current != null else Vector3.ZERO
	_check(current != null and not after.is_equal_approx(previous), "visible water shader phases advance in game")
	if current != null:
		_check_current_wraps(world.get_node("FreeMapArt"), current)
	_check(baked_water.uv1_offset.is_equal_approx(baked_offset), "water never mutates the baked material")
	_check(anchors.get_child_count() == 21, "21 named markers for objectives and spawns")
	const EXPECTED: Dictionary = {
		"BlueSpawn": Vector3(0, 0, 24), "RedSpawn": Vector3(0, 0, -24),
		"BlueCore": Vector3(0, 0, 27), "RedCore": Vector3(0, 0, -27),
		"BlueOuterWest": Vector3(-5, 0, 12.5), "BlueOuterEast": Vector3(5, 0, 12.5),
		"BlueInnerWest": Vector3(-5, 0, 20), "BlueInnerEast": Vector3(5, 0, 20),
		"RedOuterWest": Vector3(-5, 0, -12.5), "RedOuterEast": Vector3(5, 0, -12.5),
		"RedInnerWest": Vector3(-5, 0, -20), "RedInnerEast": Vector3(5, 0, -20),
		"Guardian": Vector3.ZERO, "HealingStone": Vector3(-13, 0, 0), "SpeedStone": Vector3(13, 0, 0),
		"WestCampNorth": Vector3(-13, 0, -3), "WestCampSouth": Vector3(-13, 0, 3),
		"EastCampNorth": Vector3(13, 0, -3), "EastCampSouth": Vector3(13, 0, 3),
		"BlueWave": Vector3(0, 0, 23), "RedWave": Vector3(0, 0, -23),
	}
	for name: String in EXPECTED:
		var marker: Marker3D = anchors.get_node_or_null(name) as Marker3D
		var point: Vector3 = EXPECTED[name]
		_check(marker != null and marker.position.is_equal_approx(point), "registered " + name)
		if name.contains("Camp") or name.ends_with("Wave") or name.ends_with("Spawn"):
			_check(not _hits(world, point + Vector3.UP, point + Vector3(0, -0.5, 0)), "no fake collider at " + name)
		else:
			var radius: float = 1.5
			if name.contains("Core"):
				radius = 1.2
			elif name == "Guardian":
				radius = 2.5
			elif name.ends_with("Stone"):
				radius = 1.0
			var start: Vector3 = point + Vector3(0, 1, 0)
			var direction: Vector3 = Vector3.RIGHT if point.x < 15 else Vector3.LEFT
			var hit: Dictionary = _ray(world, start + direction * (radius + 0.4), start + direction * 0.2)
			_check(hit.has("position") and is_equal_approx((hit.get("position", start) as Vector3).distance_to(start), radius), "radius OK: " + name)
	for v: Vector3 in [Vector3(18, 1, 4), Vector3(-18, 1, 4), Vector3(3.2, 1, 33), Vector3(3.2, 1, -33)]:
		_check(_hits(world, Vector3(0, 1, 0) + v.limit_length(15), v), "boundary blocks movement: " + str(v))
	_check(not _hits(world, Vector3(3.0, 1, -6.2), Vector3(3.0, 1, 6.2)), "east bypass remains open")
	_check(not _hits(world, Vector3(-3.0, 1, -6.2), Vector3(-3.0, 1, 6.2)), "west bypass remains open")
	_check(not _hits(world, Vector3(0, 1, 10), Vector3(0, 1, 21)), "open center line through both blue tower pairs")
	for name: String in ["creep_blue", "creep_red", "neutral_green", "neutral_cyan", "pine_edge", "pine_gold_edge"]:
		var model: PackedScene = load(MapWorld.MODELS + name + ".glb") as PackedScene
		_check(model != null, "standalone GLB exists: " + name)
	_check(world.guardian_art != null and world.guardian_art.position == Vector3.ZERO,
		"original sculpt placed at the guardian anchor")
	var tri_count: int = 0
	var mesh_count: int = 0
	var sculpt_radius: float = 0.0
	var shaded_slots: int = 0
	if world.guardian_art != null:
		for piece: Node in world.guardian_art.find_children("*", "MeshInstance3D", true, false):
			var instance: MeshInstance3D = piece as MeshInstance3D
			if instance.mesh is ArrayMesh:
				for surf: int in instance.mesh.get_surface_count():
					mesh_count += 1
					var arr: Array = instance.mesh.surface_get_arrays(surf)
					var v: PackedVector3Array = arr[Mesh.ARRAY_VERTEX]
					for pt: Vector3 in v:
						var p: Vector3 = instance.global_transform * pt
						sculpt_radius = maxf(sculpt_radius, Vector2(p.x, p.z).length())
					if instance.get_surface_override_material(surf) is ShaderMaterial:
						shaded_slots += 1
					var idx: PackedInt32Array = arr[Mesh.ARRAY_INDEX] if arr[Mesh.ARRAY_INDEX] != null else PackedInt32Array()
					tri_count += int((idx.size() if not idx.is_empty() else v.size()) / 3.0)
	_check(tri_count >= 10000 and tri_count <= 24000 and mesh_count <= 8,
		"realtime 3D sculpt geometry: %d triangles, %d surfaces" % [tri_count, mesh_count])
	_check(sculpt_radius <= 2.50 and sculpt_radius > 2.10, "sanctuary mesh fits guardian collision footprint")
	_check(shaded_slots == 2, "stone and face retain different painted 3D materials")
	print("RUBEZH SCULPT MAP OK" if _failures == 0 else "RUBEZH SCULPT MAP FAIL: %d" % _failures)
	world.queue_free()
	quit(0 if _failures == 0 else 1)


func _check_current_wraps(layer: Node, current: ShaderMaterial) -> void:
	layer.set_process(false)
	var before := Vector3(TAU - 0.003, 0.999, TAU - 0.009)
	layer.set("_river_warp", before.x)
	layer.set("_river_drift", before.y)
	layer.set("_river_wave", before.z)
	var delta: float = 0.1
	layer.call("_process", delta)
	var got: Vector3 = current.get_shader_parameter("river_phases")
	var unwrapped: Vector3 = before + Vector3(0.24, 0.24 * 0.22, 0.24 * 5.2) * delta
	var want: Vector3 = unwrapped - Vector3(TAU, 1.0, TAU)
	_check(got.distance_to(want) < 0.000002, "all river phases wrap at their own periods and keep their original speeds")
	_check(is_equal_approx(sin(got.x), sin(unwrapped.x)) and is_equal_approx(cos(got.x), cos(unwrapped.x))
		and is_equal_approx(sin(got.z), sin(unwrapped.z)) and is_equal_approx(unwrapped.y - got.y, 1.0),
		"wrapping preserves sine/cosine and shifts repeat UVs by just one tile")
	layer.call("_process", 31536000.0)
	var long_run: Vector3 = current.get_shader_parameter("river_phases")
	_check(long_run.x >= 0.0 and long_run.x <= TAU and long_run.y >= 0.0 and long_run.y <= 1.0
		and long_run.z >= 0.0 and long_run.z <= TAU, "river uniforms remain bounded after long uptime")
	layer.set_process(true)


func _ray(world: MapWorld, from: Vector3, to: Vector3) -> Dictionary:
	var query: PhysicsRayQueryParameters3D = PhysicsRayQueryParameters3D.create(from, to, MapWorld.WALL_LAYER)
	return world.get_world_3d().direct_space_state.intersect_ray(query)


func _hits(world: MapWorld, from: Vector3, to: Vector3) -> bool:
	return not _ray(world, from, to).is_empty()


func _check(condition: bool, label: String) -> void:
	print(("PASS: " if condition else "FAIL: ") + label)
	if not condition:
		_failures += 1
