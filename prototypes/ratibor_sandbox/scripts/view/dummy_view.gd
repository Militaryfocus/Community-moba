class_name DummyView
extends StaticBody3D
## Тренировочный манекен: соломенное чучело на столбе, вспышка при ударе, звёзды оглушения.

var _body_mat: StandardMaterial3D
var _base_color: Color = Color(0.78, 0.62, 0.32)
var _visual: Node3D
var _stars: Node3D
var _slow_ring: MeshInstance3D
var _shape: CollisionShape3D


func _ready() -> void:
	collision_layer = 2
	collision_mask = 0
	_shape = CollisionShape3D.new()
	var cyl: CylinderShape3D = CylinderShape3D.new()
	cyl.radius = DummySim.BODY_RADIUS
	cyl.height = 2.0
	_shape.shape = cyl
	_shape.position.y = 1.0
	add_child(_shape)
	_visual = Node3D.new()
	add_child(_visual)
	var wood: StandardMaterial3D = Fx.mat(Color(0.36, 0.24, 0.14))
	var base: CylinderMesh = CylinderMesh.new()
	base.top_radius = 0.45
	base.bottom_radius = 0.55
	base.height = 0.18
	_visual.add_child(Fx.mesh_node(base, wood, Vector3(0, 0.09, 0)))
	var post: CylinderMesh = CylinderMesh.new()
	post.top_radius = 0.08
	post.bottom_radius = 0.08
	post.height = 1.0
	_visual.add_child(Fx.mesh_node(post, wood, Vector3(0, 0.6, 0)))
	_body_mat = Fx.mat(_base_color, 0.0, 0.0, 0.95)
	var body: CapsuleMesh = CapsuleMesh.new()
	body.radius = 0.42
	body.height = 1.2
	_visual.add_child(Fx.mesh_node(body, _body_mat, Vector3(0, 1.45, 0)))
	var head: SphereMesh = SphereMesh.new()
	head.radius = 0.26
	head.height = 0.52
	_visual.add_child(Fx.mesh_node(head, _body_mat, Vector3(0, 2.25, 0)))
	var arm: BoxMesh = BoxMesh.new()
	arm.size = Vector3(1.6, 0.12, 0.12)
	_visual.add_child(Fx.mesh_node(arm, wood, Vector3(0, 1.7, 0)))
	var target: TorusMesh = TorusMesh.new()
	target.inner_radius = 0.12
	target.outer_radius = 0.2
	var target_node: MeshInstance3D = Fx.mesh_node(target, Fx.mat(Color(0.8, 0.1, 0.1), 0.6), Vector3(0, 1.5, -0.42))
	target_node.rotation.x = deg_to_rad(90.0)
	_visual.add_child(target_node)
	_stars = Node3D.new()
	_stars.physics_interpolation_mode = Node.PHYSICS_INTERPOLATION_MODE_OFF
	_stars.position = Vector3(0, 2.75, 0)
	_stars.visible = false
	add_child(_stars)
	var star_mesh: SphereMesh = SphereMesh.new()
	star_mesh.radius = 0.09
	star_mesh.height = 0.18
	var star_mat: StandardMaterial3D = Fx.mat(Color(1.0, 0.9, 0.2), 3.0)
	for i: int in 5:
		var a: float = TAU * float(i) / 5.0
		_stars.add_child(Fx.mesh_node(star_mesh, star_mat, Vector3(cos(a) * 0.45, 0, sin(a) * 0.45)))
	var slow_mesh: TorusMesh = TorusMesh.new()
	slow_mesh.inner_radius = 0.6
	slow_mesh.outer_radius = 0.72
	_slow_ring = Fx.mesh_node(slow_mesh, Fx.unshaded(Color(0.3, 0.7, 1.0, 0.7)), Vector3(0, 0.12, 0))
	_slow_ring.visible = false
	add_child(_slow_ring)


func _process(delta: float) -> void:
	if _stars.visible:
		_stars.rotation.y += delta * 5.0


func flash_hit() -> void:
	_body_mat.emission_enabled = true
	_body_mat.emission = Color(1, 1, 1)
	_body_mat.emission_energy_multiplier = 2.0
	var tw: Tween = create_tween()
	tw.tween_property(_body_mat, "emission_energy_multiplier", 0.0, 0.18)
	var shake: Tween = create_tween()
	shake.tween_property(_visual, "rotation:z", deg_to_rad(8.0), 0.05)
	shake.tween_property(_visual, "rotation:z", deg_to_rad(-5.0), 0.08)
	shake.tween_property(_visual, "rotation:z", 0.0, 0.08)


func set_status(stunned: bool, slowed: bool) -> void:
	_stars.visible = stunned
	_slow_ring.visible = slowed


func set_alive(alive: bool) -> void:
	visible = alive
	_shape.disabled = not alive
