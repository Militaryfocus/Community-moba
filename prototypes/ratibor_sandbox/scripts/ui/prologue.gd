class_name RatiborPrologue
extends CanvasLayer
## Локальный пролог поверх песочницы. Бой, ввод и перемещение остаются в main.gd.

signal restart_requested
signal objective_changed(attack: bool, spear: bool)

enum Step { IDLE, WALK, ATTACK, SPEAR, RETURN, COMPLETE }

const BASIC_HIT: int = -1
const OTHER_HIT: int = -2
const MARKER_RADIUS: float = 1.0

var step: Step = Step.IDLE
var _road: Vector3
var _base: Vector3
var _marker: MeshInstance3D
var _dialogue: Label
var _goal: Label
var _start: Button
var _leave: Button


func setup(world: Node3D, road: Vector3, base: Vector3) -> void:
	layer = 2
	_road = road
	_base = base
	_marker = MeshInstance3D.new()
	var ring: TorusMesh = TorusMesh.new()
	ring.inner_radius = MARKER_RADIUS - 0.12
	ring.outer_radius = MARKER_RADIUS
	ring.rings = 24
	ring.ring_segments = 8
	_marker.mesh = ring
	var material: StandardMaterial3D = StandardMaterial3D.new()
	material.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	material.albedo_color = Color(1.0, 0.74, 0.29)
	_marker.material_override = material
	_marker.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	world.add_child(_marker)

	var panel: PanelContainer = PanelContainer.new()
	panel.mouse_filter = Control.MOUSE_FILTER_IGNORE
	add_child(panel)
	panel.set_anchors_and_offsets_preset(Control.PRESET_CENTER_TOP)
	panel.offset_left = -256.0
	panel.offset_right = 256.0
	panel.offset_top = 12.0
	panel.grow_horizontal = Control.GROW_DIRECTION_BOTH
	var style: StyleBoxFlat = StyleBoxFlat.new()
	style.bg_color = Color(0.055, 0.07, 0.10, 0.94)
	style.border_color = Color(0.8, 0.55, 0.25)
	style.set_border_width_all(1)
	style.set_corner_radius_all(10)
	style.content_margin_left = 14.0
	style.content_margin_right = 14.0
	style.content_margin_top = 9.0
	style.content_margin_bottom = 9.0
	panel.add_theme_stylebox_override("panel", style)

	var rows: VBoxContainer = VBoxContainer.new()
	rows.mouse_filter = Control.MOUSE_FILTER_IGNORE
	panel.add_child(rows)
	_dialogue = _label(rows, 19, Color.WHITE)
	_goal = _label(rows, 18, Color(1.0, 0.82, 0.48))

	var buttons: HBoxContainer = HBoxContainer.new()
	buttons.mouse_filter = Control.MOUSE_FILTER_IGNORE
	buttons.alignment = BoxContainer.ALIGNMENT_CENTER
	rows.add_child(buttons)
	_start = _button(buttons, "PROLOGUE_START")
	_start.pressed.connect(start)
	_leave = _button(buttons, "PROLOGUE_SKIP")
	_leave.pressed.connect(leave)
	_set_step(Step.IDLE)


func _label(parent: Control, font_size: int, color: Color) -> Label:
	var label: Label = Label.new()
	label.mouse_filter = Control.MOUSE_FILTER_IGNORE
	label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	label.add_theme_font_size_override("font_size", font_size)
	label.add_theme_color_override("font_color", color)
	parent.add_child(label)
	return label


func _button(parent: Control, key: String) -> Button:
	var button: Button = Button.new()
	button.text = key
	button.focus_mode = Control.FOCUS_NONE
	button.custom_minimum_size.y = 44.0
	button.add_theme_font_size_override("font_size", 18)
	parent.add_child(button)
	return button


func is_training() -> bool:
	return step >= Step.WALK and step <= Step.RETURN


func start() -> void:
	restart_requested.emit()
	_set_step(Step.WALK)


func leave() -> void:
	_set_step(Step.IDLE)


func set_items_open(open: bool) -> void:
	visible = not open
	_update_marker()


func check_position(pos: Vector3) -> void:
	# Вне шагов движения метки нет: выходим сразу, не считая расстояние.
	if step != Step.WALK and step != Step.RETURN:
		return
	var point: Vector3 = _road if step == Step.WALK else _base
	if Vector2(pos.x - point.x, pos.z - point.z).length_squared() > MARKER_RADIUS * MARKER_RADIUS:
		return
	if step == Step.WALK:
		_set_step(Step.ATTACK)
	elif step == Step.RETURN:
		_set_step(Step.COMPLETE)


func register_hit(skill: int) -> void:
	if step == Step.ATTACK and skill == BASIC_HIT:
		_set_step(Step.SPEAR)
	elif step == Step.SPEAR and skill == RatiborKit.SKILL_SPEAR:
		_set_step(Step.RETURN)


func _set_step(next: Step) -> void:
	step = next
	_start.visible = step == Step.IDLE or step == Step.COMPLETE
	_start.text = "PROLOGUE_REPLAY" if step == Step.COMPLETE else "PROLOGUE_START"
	_leave.visible = step != Step.IDLE
	_leave.text = "PROLOGUE_FREE" if step == Step.COMPLETE else "PROLOGUE_SKIP"
	_dialogue.visible = step != Step.IDLE
	_goal.visible = is_training()
	match step:
		Step.WALK:
			_dialogue.text = "PROLOGUE_TIKHON"
			_goal.text = "PROLOGUE_WALK"
		Step.ATTACK:
			_dialogue.text = "PROLOGUE_RATIBOR"
			_goal.text = "PROLOGUE_ATTACK"
		Step.SPEAR:
			_goal.text = "PROLOGUE_SPEAR"
		Step.RETURN:
			_dialogue.text = "PROLOGUE_ISKRA"
			_goal.text = "PROLOGUE_RETURN"
		Step.COMPLETE:
			_dialogue.text = "PROLOGUE_COMPLETE"
	_update_marker()
	objective_changed.emit(step == Step.ATTACK, step == Step.SPEAR)


func _update_marker() -> void:
	_marker.visible = visible and (step == Step.WALK or step == Step.RETURN)
	_marker.position = (_road if step == Step.WALK else _base) + Vector3.UP * 0.16
