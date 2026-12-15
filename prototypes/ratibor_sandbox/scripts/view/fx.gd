class_name Fx
extends RefCounted
## Простые визуальные эффекты из примитивов и CPU-частиц.

const AMBER: Color = Color(1.0, 0.7, 0.12)

# Кэш, чтобы не создавать меши, материалы и градиенты на каждый удар.
static var _sphere_cache: Dictionary = {}
static var _torus: TorusMesh = null
static var _fade: Gradient = null
static var _shrink: Curve = null


static func mat(color: Color, emission: float = 0.0, metallic: float = 0.0, roughness: float = 0.7) -> StandardMaterial3D:
	var m: StandardMaterial3D = StandardMaterial3D.new()
	m.albedo_color = color
	m.metallic = metallic
	m.roughness = roughness
	if emission > 0.0:
		m.emission_enabled = true
		m.emission = color
		m.emission_energy_multiplier = emission
	return m


static func unshaded(color: Color) -> StandardMaterial3D:
	var m: StandardMaterial3D = StandardMaterial3D.new()
	m.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	m.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	m.cull_mode = BaseMaterial3D.CULL_DISABLED
	m.albedo_color = color
	return m


static func mesh_node(mesh: Mesh, material: Material, pos: Vector3 = Vector3.ZERO) -> MeshInstance3D:
	var mi: MeshInstance3D = MeshInstance3D.new()
	mi.mesh = mesh
	mi.material_override = material
	mi.position = pos
	return mi


static func _visual_only(node: Node3D) -> void:
	node.physics_interpolation_mode = Node.PHYSICS_INTERPOLATION_MODE_OFF


## Всплывающая цифра урона.
static func damage_number(parent: Node, pos: Vector3, amount: float, color: Color, big: bool = false) -> void:
	var label: Label3D = Label3D.new()
	_visual_only(label)
	label.text = str(roundi(amount))
	label.font_size = 72 if big else 52
	label.outline_size = 14
	label.outline_modulate = Color(0, 0, 0, 0.85)
	label.modulate = color
	label.pixel_size = 0.01
	label.billboard = BaseMaterial3D.BILLBOARD_ENABLED
	label.no_depth_test = true
	label.render_priority = 10
	parent.add_child(label)
	label.global_position = pos + Vector3(randf_range(-0.35, 0.35), 0.0, randf_range(-0.2, 0.2))
	var tw: Tween = label.create_tween()
	tw.set_parallel(true)
	tw.tween_property(label, "global_position", label.global_position + Vector3(0, 1.3, 0), 0.85).set_ease(Tween.EASE_OUT).set_trans(Tween.TRANS_CUBIC)
	tw.tween_property(label, "modulate:a", 0.0, 0.85).set_delay(0.35)
	tw.chain().tween_callback(label.queue_free)


## Короткая надпись над юнитом.
static func float_text(parent: Node, pos: Vector3, text: String, color: Color) -> void:
	var label: Label3D = Label3D.new()
	_visual_only(label)
	label.text = text
	label.font_size = 40
	label.outline_size = 12
	label.modulate = color
	label.pixel_size = 0.01
	label.billboard = BaseMaterial3D.BILLBOARD_ENABLED
	label.no_depth_test = true
	parent.add_child(label)
	label.global_position = pos
	var tw: Tween = label.create_tween()
	tw.set_parallel(true)
	tw.tween_property(label, "global_position", pos + Vector3(0, 0.8, 0), 1.1)
	tw.tween_property(label, "modulate:a", 0.0, 1.1).set_delay(0.5)
	tw.chain().tween_callback(label.queue_free)


## Расходящееся кольцо по земле (ульта, удар конусом, оглушение).
static func ring(parent: Node, pos: Vector3, radius: float, color: Color, duration: float = 0.5) -> void:
	if _torus == null:
		_torus = TorusMesh.new()
		_torus.inner_radius = 0.86
		_torus.outer_radius = 1.0
		_torus.rings = 32
		_torus.ring_segments = 6
	var m: StandardMaterial3D = unshaded(color)
	var mi: MeshInstance3D = mesh_node(_torus, m)
	_visual_only(mi)
	mi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	parent.add_child(mi)
	mi.global_position = pos + Vector3(0, 0.14, 0)
	mi.scale = Vector3(0.3, 0.25, 0.3)
	var tw: Tween = mi.create_tween()
	tw.set_parallel(true)
	tw.tween_property(mi, "scale", Vector3(radius, 0.25, radius), duration).set_ease(Tween.EASE_OUT).set_trans(Tween.TRANS_QUAD)
	tw.tween_property(m, "albedo_color:a", 0.0, duration).set_delay(duration * 0.4)
	tw.chain().tween_callback(mi.queue_free)


## Сектор-вспышка для удара конусом.
static func cone_flash(parent: Node, pos: Vector3, facing: Vector3, radius: float, half_angle_deg: float, color: Color) -> void:
	var verts: PackedVector3Array = PackedVector3Array()
	var steps: int = 16
	var base_angle: float = atan2(facing.x, facing.z)
	var half: float = deg_to_rad(half_angle_deg)
	for i: int in steps:
		var a0: float = base_angle - half + 2.0 * half * float(i) / float(steps)
		var a1: float = base_angle - half + 2.0 * half * float(i + 1) / float(steps)
		verts.append(Vector3.ZERO)
		verts.append(Vector3(sin(a0), 0, cos(a0)) * radius)
		verts.append(Vector3(sin(a1), 0, cos(a1)) * radius)
	var arrays: Array = []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = verts
	var am: ArrayMesh = ArrayMesh.new()
	am.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	var m: StandardMaterial3D = unshaded(Color(color, 0.55))
	var mi: MeshInstance3D = mesh_node(am, m)
	_visual_only(mi)
	mi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	parent.add_child(mi)
	mi.global_position = pos + Vector3(0, 0.14, 0)
	var tw: Tween = mi.create_tween()
	tw.tween_property(m, "albedo_color:a", 0.0, 0.35)
	tw.tween_callback(mi.queue_free)


static func _fade_gradient() -> Gradient:
	if _fade == null:
		_fade = Gradient.new()
		_fade.set_color(0, Color(1, 1, 1, 1))
		_fade.set_color(1, Color(1, 1, 1, 0))
	return _fade


static func _particles(color: Color, size: float) -> CPUParticles3D:
	var p: CPUParticles3D = CPUParticles3D.new()
	_visual_only(p)
	var key: String = "%s|%.3f" % [color.to_html(), size]
	if not _sphere_cache.has(key):
		var sphere: SphereMesh = SphereMesh.new()
		sphere.radius = size
		sphere.height = size * 2.0
		sphere.radial_segments = 6
		sphere.rings = 3
		var m: StandardMaterial3D = unshaded(color)
		m.vertex_color_use_as_albedo = true
		sphere.material = m
		_sphere_cache[key] = sphere
	p.mesh = _sphere_cache[key] as SphereMesh
	p.color_ramp = _fade_gradient()
	return p


## Разовый всплеск частиц (искры удара, пыль).
static func burst(parent: Node, pos: Vector3, color: Color, amount: int = 18, speed: float = 4.0, size: float = 0.06, gravity: float = -9.0) -> void:
	var p: CPUParticles3D = _particles(color, size)
	p.one_shot = true
	p.amount = amount
	p.lifetime = 0.55
	p.explosiveness = 0.95
	p.direction = Vector3.UP
	p.spread = 70.0
	p.initial_velocity_min = speed * 0.5
	p.initial_velocity_max = speed
	p.gravity = Vector3(0, gravity, 0)
	p.scale_amount_min = 0.6
	p.scale_amount_max = 1.2
	parent.add_child(p)
	p.global_position = pos
	p.emitting = true
	parent.get_tree().create_timer(1.0).timeout.connect(p.queue_free)


## Шлейф за летящим объектом (копьё, рывок). Возвращает узел, его надо удалить вручную.
static func trail(color: Color, size: float = 0.07) -> CPUParticles3D:
	var p: CPUParticles3D = _particles(color, size)
	p.amount = 48
	p.lifetime = 0.35
	p.local_coords = false
	p.direction = Vector3.UP
	p.spread = 180.0
	p.initial_velocity_min = 0.1
	p.initial_velocity_max = 0.5
	p.gravity = Vector3.ZERO
	if _shrink == null:
		_shrink = Curve.new()
		_shrink.add_point(Vector2(0, 1))
		_shrink.add_point(Vector2(1, 0.1))
	p.scale_amount_curve = _shrink
	p.emitting = true
	return p
