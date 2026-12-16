class_name MapLife
extends Node3D
## Presentation only: no bodies, hitboxes, buffs, combat or shared state.
const FreeMapArt = preload("res://scripts/view/free_map_art/layer.gd")
const CLOTH: Shader = preload("res://scripts/view/map_life/cloth.gdshader")
const FOAM: Shader = preload("res://scripts/view/map_life/foam.gdshader")
const RUNES: Shader = preload("res://scripts/view/map_life/rune.gdshader")
const MODELS: String = "res://assets/rubezh_v2/"
const FORT_X: float = 3.86
const FORT_Z: float = 24.81
const WATCH_M: float = 12.0

class Relic:
	var mesh: MeshInstance3D
	var material: ShaderMaterial
	var glow: float = 0.0
	var radius: float = 0.0

class Creature:
	var art: Node3D
	var home: Vector3
	var phase: float
	var combat_driven: bool = false

var observer: Node3D
var relics: Array[Relic] = []
var creatures: Array[Creature] = []
var _time: float = 0.0


func _ready() -> void:
	if get_parent().has_node("Art"):
		var details := FreeMapArt.new()
		details.name = "FreeMapArt"
		add_child(details)
		details.setup(get_parent() as Node3D)
	_make_pennants()
	_make_foam()
	_add_relic("GuardianPulse", Vector3.ZERO, 4.9, 6.2, Color("#f7b478"), 0.9)
	_add_relic("HealingPulse", Vector3(-13.0, 0, 0), 2.8, 4.65, Color("#8ddd80"), 2.7)
	_add_relic("SpeedPulse", Vector3(13.0, 0, 0), 2.8, 4.65, Color("#52dcca"), 4.1)
	for p: Vector2 in RubezhLayout.NEUTRAL_GREEN:
		_add_creature("neutral_green", p)
	for p: Vector2 in RubezhLayout.NEUTRAL_CYAN:
		_add_creature("neutral_cyan", p)


func _process(delta: float) -> void:
	advance(delta, to_local(observer.global_position) if is_instance_valid(observer) else Vector3.INF)


## Called from the frame loop; explicit input keeps headless tests independent of clock/GPU.
func advance(delta: float, viewer: Vector3) -> void:
	_time = fposmod(_time + maxf(delta, 0.0), TAU / 1.16)
	var observing: bool = viewer.is_finite()
	for r: Relic in relics:
		var q: Vector2 = Vector2(viewer.x - r.mesh.position.x, viewer.z - r.mesh.position.z)
		var d: float = q.length() if observing else INF
		var goal: float = 1.0 - smoothstep(r.radius * 0.68, r.radius, d)
		r.glow = move_toward(r.glow, goal, delta * (2.1 if goal > r.glow else 1.35))
		r.mesh.visible = r.glow > 0.006
		if r.mesh.visible:
			r.material.set_shader_parameter("power", r.glow)
	for c: Creature in creatures:
		if c.combat_driven:
			continue
		if observing and c.home.distance_squared_to(viewer) > WATCH_M * WATCH_M:
			continue
		var t: float = _time * 1.16 + c.phase
		c.art.position = c.home + Vector3(sin(t) * 0.23, maxf(0.0, sin(t * 2.0)) * 0.026, cos(t) * 0.19)
		var yaw: float = PI + sin(t) * 0.38
		if observing:
			var away: Vector3 = viewer - c.art.position
			away.y = 0.0
			if away.length_squared() < 3.25 * 3.25 and away.length_squared() > 0.04:
				# Imported creatures face local -Z.
				yaw = atan2(-away.x, -away.z)
		c.art.rotation.y = lerp_angle(c.art.rotation.y, yaw, 1.0 - exp(-delta * 5.0))


func _mesh_from(st: SurfaceTool, label: String, shader: Shader) -> MeshInstance3D:
	var visual: MeshInstance3D = MeshInstance3D.new()
	visual.name = label
	visual.mesh = st.commit()
	visual.material_override = _material(shader)
	visual.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	add_child(visual)
	return visual



## One batched contact layer. Keeps objects grounded even when real-time shadows are off.
## Points are in world X/Z; Vector2 radii describe a soft cast ellipse on the paving.
func set_contact_art(centers: PackedVector3Array, radii: PackedVector2Array) -> void:
	if centers.is_empty() or centers.size() != radii.size():
		return
	var st: SurfaceTool = SurfaceTool.new()
	st.begin(Mesh.PRIMITIVE_TRIANGLES)
	for k: int in centers.size():
		var p: Vector3 = centers[k]
		var r: Vector2 = radii[k]
		var off: Vector3 = Vector3(0.18 * r.x, p.y, 0.16 * r.y)
		for uv: Vector2 in [Vector2(0, 0), Vector2(1, 0), Vector2(1, 1),
				Vector2(0, 0), Vector2(1, 1), Vector2(0, 1)]:
			var v: Vector3 = Vector3((uv.x * 2.0 - 1.0) * r.x, 0.0, (uv.y * 2.0 - 1.0) * r.y)
			_vertex(st, Vector3(p.x, 0.0, p.z) + off + v, uv, Vector3.UP, Color(1, 1, 1, 0.32))
	var contact: MeshInstance3D = _mesh_from(st, "ContactArt", preload("res://scripts/view/map_life/contact.gdshader"))
	(contact.material_override as ShaderMaterial).render_priority = -4


func _material(shader: Shader) -> ShaderMaterial:
	var mat: ShaderMaterial = ShaderMaterial.new()
	mat.shader = shader
	return mat


func _add_relic(label: String, at: Vector3, width: float, proximity: float,
		tint: Color, phase: float) -> void:
	var r: Relic = Relic.new()
	r.mesh = MeshInstance3D.new()
	r.mesh.name = label
	var plane: PlaneMesh = PlaneMesh.new()
	plane.size = Vector2(width, width)
	r.mesh.mesh = plane
	# Above the existing pavement decals and below the visible roots/stone models.
	r.mesh.position = at + Vector3(0.0, 0.069, 0.0)
	r.mesh.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	r.mesh.visible = false
	r.material = _material(RUNES)
	r.material.set_shader_parameter("tint", tint)
	r.material.set_shader_parameter("phase", phase)
	r.mesh.material_override = r.material
	r.radius = proximity
	add_child(r.mesh)
	relics.append(r)


func _add_creature(asset: String, point: Vector2) -> void:
	var scene: PackedScene = load(MODELS + asset + ".glb") as PackedScene
	if scene == null:
		return
	var c: Creature = Creature.new()
	c.art = scene.instantiate() as Node3D
	c.home = Vector3(point.x, 0, -point.y)
	c.phase = fposmod(point.x * 1.371 + point.y * 1.61, TAU)
	c.art.position = c.home
	c.art.rotation.y = PI
	add_child(c.art)
	creatures.append(c)


func _make_pennants() -> void:
	var st: SurfaceTool = SurfaceTool.new()
	st.begin(Mesh.PRIMITIVE_TRIANGLES)
	for team: int in [-1, 1]:
		var color: Color = Color("#477cad") if team == 1 else Color("#b54c46")
		for side: int in [-1, 1]:
			var anchor: Vector3 = Vector3(float(side) * FORT_X - 0.61, 2.16, float(team) * FORT_Z)
			for j: int in 8:
				for i: int in 8:
					var a: Vector2 = Vector2(i, j) / 8.0
					var b: Vector2 = a + Vector2(0.125, 0.0)
					var c: Vector2 = a + Vector2(0.125, 0.125)
					var d: Vector2 = a + Vector2(0.0, 0.125)
					for uv: Vector2 in [a, b, c, a, c, d]:
						var tip: float = 0.88 + 0.27 * (1.0 - absf(uv.x * 2.0 - 1.0))
						_vertex(st, anchor + Vector3(uv.x * 0.57, -uv.y * tip, 0.008), uv,
							Vector3.BACK, color)
	var banner: MeshInstance3D = _mesh_from(st, "Pennants", CLOTH)
	banner.extra_cull_margin = 0.28


func _river(z: float) -> float:
	# Same center curve as the generator's decorated river banks; outside the playable boundary.
	return 19.15 + 0.72 * sin(z * 0.145) + 0.36 * cos(z * 0.32)


func _make_foam() -> void:
	var st: SurfaceTool = SurfaceTool.new()
	st.begin(Mesh.PRIMITIVE_TRIANGLES)
	for side: int in [-1, 1]:
		for edge: int in [-1, 1]:
			for j: int in range(-39, 39):
				var z: float = float(j)
				var x: float = float(side) * (_river(z) + float(edge) * 1.15)
				var xn: float = float(side) * (_river(z + 1.0) + float(edge) * 1.15)
				var positions: PackedVector3Array = [Vector3(x - 0.14, -0.024, z),
					Vector3(x + 0.14, -0.024, z), Vector3(xn + 0.14, -0.024, z + 1.0),
					Vector3(xn - 0.14, -0.024, z + 1.0)]
				var uv: PackedVector2Array = [Vector2(z, 0), Vector2(z, 1), Vector2(z + 1.0, 1), Vector2(z + 1.0, 0)]
				for i: int in [0, 1, 2, 0, 2, 3]:
					_vertex(st, positions[i], uv[i], Vector3.UP, Color.WHITE)
	_mesh_from(st, "RiverFoam", FOAM)


func _vertex(st: SurfaceTool, pos: Vector3, uv: Vector2, normal: Vector3, color: Color) -> void:
	st.set_normal(normal)
	st.set_uv(uv)
	st.set_color(color)
	st.add_vertex(pos)
