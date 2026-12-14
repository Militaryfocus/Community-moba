class_name SpearProjectile
extends Node3D
## Летящее копьё (умение 1). Логика полёта — в main.gd, здесь только вид.

var direction: Vector3 = Vector3.FORWARD
var traveled: float = 0.0
var trail: CPUParticles3D


func _ready() -> void:
	var shaft: CylinderMesh = CylinderMesh.new()
	shaft.top_radius = 0.035
	shaft.bottom_radius = 0.035
	shaft.height = 1.8
	var shaft_node: MeshInstance3D = Fx.mesh_node(shaft, Fx.mat(Color(0.35, 0.22, 0.12)))
	shaft_node.rotation.x = deg_to_rad(90.0)
	add_child(shaft_node)
	var tip: CylinderMesh = CylinderMesh.new()
	tip.top_radius = 0.0
	tip.bottom_radius = 0.09
	tip.height = 0.38
	var tip_node: MeshInstance3D = Fx.mesh_node(tip, Fx.mat(Fx.AMBER, 4.0), Vector3(0, 0, -1.05))
	tip_node.rotation.x = deg_to_rad(-90.0)
	add_child(tip_node)
	var glow: OmniLight3D = OmniLight3D.new()
	glow.light_color = Fx.AMBER
	glow.light_energy = 1.5
	glow.omni_range = 2.5
	glow.position = Vector3(0, 0, -1.0)
	add_child(glow)
	trail = Fx.trail(Fx.AMBER, 0.08)
	trail.position = Vector3(0, 0, -0.9)
	add_child(trail)
