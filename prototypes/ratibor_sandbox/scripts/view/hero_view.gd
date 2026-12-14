class_name HeroView
extends CharacterBody3D
## Визуал и движение Ратибора: модель из примитивов, бег, рывок, анимации.

signal dash_hit(target: Node3D)

const STEEL: Color = Color(0.55, 0.58, 0.63)
const CLOAK: Color = Color(0.62, 0.08, 0.08)

var move_dir: Vector3 = Vector3.ZERO
var speed: float = RatiborKit.MOVE_SPEED
var facing: Vector3 = Vector3.FORWARD
var dash_target: Node3D = null
var dashing: bool = false

var _dash_dir: Vector3 = Vector3.ZERO
var _dash_left: float = 0.0
var _dash_hit_done: bool = false
var _model: Node3D
var _spear: Node3D
var _shield: Node3D
var _body_mat: StandardMaterial3D
var _aura: MeshInstance3D
var _aura_light: OmniLight3D
var _bubble: MeshInstance3D
var _dash_trail: CPUParticles3D


func _ready() -> void:
	motion_mode = CharacterBody3D.MOTION_MODE_FLOATING
	collision_layer = 4
	collision_mask = 1 | 2
	var shape: CollisionShape3D = CollisionShape3D.new()
	var capsule: CapsuleShape3D = CapsuleShape3D.new()
	capsule.radius = RatiborKit.BODY_RADIUS
	capsule.height = 1.8
	shape.shape = capsule
	shape.position.y = 0.9
	add_child(shape)
	_build_model()


func _build_model() -> void:
	_model = Node3D.new()
	add_child(_model)
	_body_mat = Fx.mat(STEEL, 0.0, 0.75, 0.35)
	var body: CapsuleMesh = CapsuleMesh.new()
	body.radius = 0.38
	body.height = 1.5
	_model.add_child(Fx.mesh_node(body, _body_mat, Vector3(0, 0.85, 0)))
	var helmet: SphereMesh = SphereMesh.new()
	helmet.radius = 0.26
	helmet.height = 0.5
	_model.add_child(Fx.mesh_node(helmet, _body_mat, Vector3(0, 1.72, 0)))
	var plume: CylinderMesh = CylinderMesh.new()
	plume.top_radius = 0.0
	plume.bottom_radius = 0.09
	plume.height = 0.3
	_model.add_child(Fx.mesh_node(plume, Fx.mat(CLOAK), Vector3(0, 2.05, 0)))
	var visor: BoxMesh = BoxMesh.new()
	visor.size = Vector3(0.34, 0.06, 0.06)
	_model.add_child(Fx.mesh_node(visor, Fx.mat(Fx.AMBER, 1.5), Vector3(0, 1.72, -0.24)))
	# Плащ за спиной (+Z — спина, герой смотрит в -Z).
	var cloak: BoxMesh = BoxMesh.new()
	cloak.size = Vector3(0.72, 1.15, 0.06)
	var cloak_node: MeshInstance3D = Fx.mesh_node(cloak, Fx.mat(CLOAK, 0.0, 0.0, 0.9), Vector3(0, 1.0, 0.36))
	cloak_node.rotation.x = deg_to_rad(-8.0)
	_model.add_child(cloak_node)
	# Круглый щит слева с янтарной руной.
	_shield = Node3D.new()
	_shield.physics_interpolation_mode = Node.PHYSICS_INTERPOLATION_MODE_OFF
	_shield.position = Vector3(-0.55, 0.95, -0.12)
	_model.add_child(_shield)
	var disc: CylinderMesh = CylinderMesh.new()
	disc.top_radius = 0.46
	disc.bottom_radius = 0.46
	disc.height = 0.08
	var disc_node: MeshInstance3D = Fx.mesh_node(disc, Fx.mat(Color(0.42, 0.33, 0.22), 0.0, 0.3, 0.6))
	disc_node.rotation.z = deg_to_rad(90.0)
	_shield.add_child(disc_node)
	var rim: TorusMesh = TorusMesh.new()
	rim.inner_radius = 0.42
	rim.outer_radius = 0.5
	var rim_node: MeshInstance3D = Fx.mesh_node(rim, Fx.mat(STEEL, 0.0, 0.8, 0.3))
	rim_node.rotation.z = deg_to_rad(90.0)
	_shield.add_child(rim_node)
	var rune: CylinderMesh = CylinderMesh.new()
	rune.top_radius = 0.16
	rune.bottom_radius = 0.16
	rune.height = 0.1
	var rune_node: MeshInstance3D = Fx.mesh_node(rune, Fx.mat(Fx.AMBER, 3.0), Vector3(-0.02, 0, 0))
	rune_node.rotation.z = deg_to_rad(90.0)
	_shield.add_child(rune_node)
	# Копьё справа: древко и светящийся янтарный наконечник.
	_spear = Node3D.new()
	_spear.physics_interpolation_mode = Node.PHYSICS_INTERPOLATION_MODE_OFF
	_spear.position = Vector3(0.52, 1.0, -0.1)
	_model.add_child(_spear)
	var shaft: CylinderMesh = CylinderMesh.new()
	shaft.top_radius = 0.03
	shaft.bottom_radius = 0.03
	shaft.height = 2.2
	var shaft_node: MeshInstance3D = Fx.mesh_node(shaft, Fx.mat(Color(0.35, 0.22, 0.12)))
	shaft_node.rotation.x = deg_to_rad(90.0)
	_spear.add_child(shaft_node)
	var tip: CylinderMesh = CylinderMesh.new()
	tip.top_radius = 0.0
	tip.bottom_radius = 0.08
	tip.height = 0.34
	var tip_node: MeshInstance3D = Fx.mesh_node(tip, Fx.mat(Fx.AMBER, 2.5, 0.6, 0.3), Vector3(0, 0, -1.25))
	tip_node.rotation.x = deg_to_rad(-90.0)
	_spear.add_child(tip_node)
	# Янтарная аура ульты.
	var aura_mesh: CylinderMesh = CylinderMesh.new()
	aura_mesh.top_radius = 1.1
	aura_mesh.bottom_radius = 1.1
	aura_mesh.height = 0.04
	_aura = Fx.mesh_node(aura_mesh, Fx.unshaded(Color(1.0, 0.68, 0.1, 0.35)), Vector3(0, 0.05, 0))
	_aura.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	_aura.visible = false
	add_child(_aura)
	_aura_light = OmniLight3D.new()
	_aura_light.light_color = Fx.AMBER
	_aura_light.light_energy = 2.5
	_aura_light.omni_range = 4.0
	_aura_light.position = Vector3(0, 1.2, 0)
	_aura_light.visible = false
	add_child(_aura_light)
	# Пузырь щита пассивки.
	var bubble_mesh: SphereMesh = SphereMesh.new()
	bubble_mesh.radius = 1.0
	bubble_mesh.height = 2.2
	_bubble = Fx.mesh_node(bubble_mesh, Fx.unshaded(Color(0.4, 0.85, 1.0, 0.22)), Vector3(0, 1.0, 0))
	_bubble.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	_bubble.visible = false
	add_child(_bubble)


func _physics_process(delta: float) -> void:
	if dashing:
		_dash_step(delta)
	else:
		velocity = move_dir * speed
		move_and_slide()
	var look: Vector3 = _dash_dir if dashing else move_dir
	if look.length_squared() > 0.01:
		facing = look.normalized()
	_model.rotation.y = lerp_angle(_model.rotation.y, atan2(-facing.x, -facing.z), minf(1.0, delta * 16.0))


func face_toward(point: Vector3) -> void:
	var d: Vector3 = point - global_position
	d.y = 0.0
	if d.length_squared() > 0.0001:
		facing = d.normalized()


func start_dash(dir: Vector3) -> void:
	_dash_dir = dir.normalized()
	facing = _dash_dir
	_dash_left = RatiborKit.DASH_TIME
	_dash_hit_done = false
	dashing = true
	_dash_trail = Fx.trail(Color(0.75, 0.62, 0.45), 0.12)
	_dash_trail.position = Vector3(0, 0.25, 0)
	add_child(_dash_trail)
	Fx.burst(get_parent(), global_position + Vector3(0, 0.2, 0), Color(0.7, 0.6, 0.45), 20, 3.0, 0.1, -4.0)


func _dash_step(delta: float) -> void:
	velocity = _dash_dir * (RatiborKit.DASH_DISTANCE / RatiborKit.DASH_TIME)
	var step: float = minf(delta, _dash_left)
	velocity *= step / delta
	move_and_slide()
	_dash_left -= delta
	var stop: bool = _dash_left <= 0.0
	for i: int in get_slide_collision_count():
		var other: Object = get_slide_collision(i).get_collider()
		if other == dash_target:
			_register_dash_hit()
		stop = true
	if not _dash_hit_done and dash_target != null and dash_target.visible:
		var d: float = global_position.distance_to(dash_target.global_position)
		if d <= RatiborKit.BODY_RADIUS + DummySim.BODY_RADIUS + 0.35:
			_register_dash_hit()
			stop = true
	if stop:
		_end_dash()


func _register_dash_hit() -> void:
	if _dash_hit_done:
		return
	_dash_hit_done = true
	dash_hit.emit(dash_target)


func _end_dash() -> void:
	dashing = false
	velocity = Vector3.ZERO
	if _dash_trail != null:
		_dash_trail.emitting = false
		var t: CPUParticles3D = _dash_trail
		get_tree().create_timer(0.5).timeout.connect(t.queue_free)
		_dash_trail = null
	Fx.burst(get_parent(), global_position + Vector3(0, 0.15, 0), Color(0.7, 0.6, 0.45), 14, 2.5, 0.09, -4.0)


func cancel_dash() -> void:
	if dashing:
		_end_dash()


func play_attack(cone: bool) -> void:
	var tw: Tween = create_tween()
	if cone:
		tw.tween_property(_spear, "rotation:y", deg_to_rad(55.0), 0.08)
		tw.tween_property(_spear, "rotation:y", deg_to_rad(-55.0), 0.14)
		tw.tween_property(_spear, "rotation:y", 0.0, 0.12)
	else:
		tw.tween_property(_spear, "position:z", -0.75, 0.08).set_ease(Tween.EASE_OUT)
		tw.tween_property(_spear, "position:z", -0.1, 0.18)


func play_cast() -> void:
	var tw: Tween = create_tween()
	tw.tween_property(_spear, "position:y", 1.6, 0.08)
	tw.tween_property(_spear, "position:y", 1.0, 0.2)


func play_ult() -> void:
	var tw: Tween = create_tween()
	tw.tween_property(_shield, "position:y", 1.5, 0.1)
	tw.tween_property(_shield, "position:y", 0.95, 0.3)


func flash_hit() -> void:
	_body_mat.emission_enabled = true
	_body_mat.emission = Color(1.0, 0.25, 0.2)
	_body_mat.emission_energy_multiplier = 1.5
	var tw: Tween = create_tween()
	tw.tween_property(_body_mat, "emission_energy_multiplier", 0.0, 0.25)


func set_aura(on: bool) -> void:
	_aura.visible = on
	_aura_light.visible = on


func set_bubble(on: bool) -> void:
	_bubble.visible = on


func set_alive(alive: bool) -> void:
	_model.visible = alive


func interpolated_position() -> Vector3:
	return get_global_transform_interpolated().origin
