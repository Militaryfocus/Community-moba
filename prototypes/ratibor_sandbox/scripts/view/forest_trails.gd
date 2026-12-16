extends Node3D
## Presentation only: one dirt ribbon per authoritative corridor, no physics nodes.
## Heights and sizes below are cosmetic and use the authored map terrain datum.
const TRAIL_ALBEDO: Texture2D = preload("res://assets/free_map_art/lane_base.webp")
const SOIL_HEIGHT: float = -0.024
const EARTH_REPEAT: float = 0.62
const TREE_CLEARANCE: float = 0.43
const EDGE_STONE_SPACING: float = 1.7
const EDGE_STONE_MIN: float = 0.12
const EDGE_STONE_MAX: float = 0.28


func build(trails: Array[Dictionary], _loam: Texture2D) -> void:
	var earth := StandardMaterial3D.new()
	earth.albedo_texture = TRAIL_ALBEDO
	earth.vertex_color_use_as_albedo = true
	earth.roughness = 0.98
	earth.cull_mode = BaseMaterial3D.CULL_DISABLED
	var sculpt := SurfaceTool.new()
	sculpt.begin(Mesh.PRIMITIVE_TRIANGLES)
	var stone_transforms: Array[Transform3D] = []
	var rng := RandomNumberGenerator.new()
	rng.seed = 48172
	for row: Dictionary in trails:
		var points: PackedVector2Array = row.points
		var radius: float = float(row.width) * 0.5
		for polygon: PackedVector2Array in Geometry2D.offset_polyline(points, radius,
				Geometry2D.JOIN_ROUND, Geometry2D.END_ROUND):
			for index: int in Geometry2D.triangulate_polygon(polygon):
				var point: Vector2 = polygon[index]
				sculpt.set_normal(Vector3.UP)
				sculpt.set_color(Color("#b7976d").lerp(Color("#96714d"), 0.5 + 0.5 * sin(point.x * 2.9 + point.y * 1.2)))
				sculpt.set_uv(point * EARTH_REPEAT)
				sculpt.add_vertex(Vector3(point.x, SOIL_HEIGHT, -point.y))
		for index: int in range(points.size() - 1):
			var a: Vector2 = points[index]
			var b: Vector2 = points[index + 1]
			var direction: Vector2 = a.direction_to(b)
			var steps: int = floori(a.distance_to(b) / EDGE_STONE_SPACING)
			for step: int in steps:
				for side: int in [-1, 1]:
					var anchor: Vector2 = a.lerp(b, (float(step) + rng.randf_range(0.25, 0.75)) / float(steps))
					anchor += direction.orthogonal() * side * (radius + rng.randf_range(0.04, 0.18))
					var scale: float = rng.randf_range(EDGE_STONE_MIN, EDGE_STONE_MAX)
					var stone_basis := Basis(Vector3.UP, rng.randf() * TAU).scaled_local(Vector3(scale, scale * 0.41, scale * rng.randf_range(0.65, 1.28)))
					stone_transforms.append(Transform3D(stone_basis, Vector3(anchor.x, SOIL_HEIGHT, -anchor.y)))
	var dirt := MeshInstance3D.new()
	dirt.name = "WornEarth"
	dirt.mesh = sculpt.commit()
	dirt.material_override = earth
	add_child(dirt)
	var rock := SphereMesh.new()
	rock.radius = 1.0
	rock.height = 2.0
	rock.radial_segments = 5
	rock.rings = 2
	var basalt := StandardMaterial3D.new()
	basalt.albedo_color = Color("#797262")
	basalt.roughness = 0.91
	var batch := MultiMesh.new()
	batch.transform_format = MultiMesh.TRANSFORM_3D
	batch.mesh = rock
	batch.instance_count = stone_transforms.size()
	for i: int in stone_transforms.size():
		batch.set_instance_transform(i, stone_transforms[i])
	var border := MultiMeshInstance3D.new()
	border.name = "LooseBorderStones"
	border.multimesh = batch
	border.material_override = basalt
	add_child(border)
