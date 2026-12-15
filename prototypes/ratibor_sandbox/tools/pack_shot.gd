extends SceneTree
## Снимок пакета: godot --path . -s tools/pack_shot.gd -- out.png cx cz height tilt_deg
func _init() -> void:
	var a: PackedStringArray = OS.get_cmdline_user_args()
	var root: Node3D = Node3D.new()
	root.add_child((load("res://assets/rubezh/maps/rubezh.tscn") as PackedScene).instantiate())
	var env: Environment = Environment.new()
	env.background_mode = Environment.BG_COLOR
	env.background_color = Color(0.05, 0.09, 0.06)
	env.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	env.ambient_light_color = Color(0.8, 0.85, 0.9)
	env.ambient_light_energy = 0.5
	var we: WorldEnvironment = WorldEnvironment.new()
	we.environment = env
	root.add_child(we)
	var sun: DirectionalLight3D = DirectionalLight3D.new()
	sun.rotation_degrees = Vector3(-55, -35, 0)
	root.add_child(sun)
	var cam: Camera3D = Camera3D.new()
	var c: Vector3 = Vector3(a[1].to_float(), 0, a[2].to_float())
	var h: float = a[3].to_float()
	var t: float = deg_to_rad(a[4].to_float())
	cam.fov = 50
	root.add_child(cam)
	get_root().add_child(root)
	cam.look_at_from_position(c + Vector3(0, sin(t), cos(t)) * h, c, Vector3.UP if t < 1.5 else Vector3.FORWARD)
	cam.current = true
	await create_timer(0.5).timeout
	await RenderingServer.frame_post_draw
	get_root().get_viewport().get_texture().get_image().save_png(a[0])
	quit()
