class_name TouchJoystick
extends Control
## Плавающий джойстик: появляется там, где коснулся палец, в своей зоне экрана.
## Следит только за своим касанием, поэтому не мешает кнопкам справа.

var radius: float = 85.0
var output: Vector2 = Vector2.ZERO
var _touch_index: int = -1
var _base: Vector2 = Vector2.ZERO
var _knob: Vector2 = Vector2.ZERO


func _ready() -> void:
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	resized.connect(_reset_base)
	_reset_base()


func _reset_base() -> void:
	_base = Vector2(radius + 70.0, size.y - radius - 60.0)
	_knob = _base
	queue_redraw()


func _input(event: InputEvent) -> void:
	if event is InputEventScreenTouch:
		var t: InputEventScreenTouch = event as InputEventScreenTouch
		if t.pressed and _touch_index == -1 and get_global_rect().has_point(t.position):
			_touch_index = t.index
			_base = t.position - global_position
			_knob = _base
			output = Vector2.ZERO
			queue_redraw()
			get_viewport().set_input_as_handled()
		elif not t.pressed and t.index == _touch_index:
			_touch_index = -1
			output = Vector2.ZERO
			_reset_base()
	elif event is InputEventScreenDrag:
		var d: InputEventScreenDrag = event as InputEventScreenDrag
		if d.index == _touch_index:
			var offset: Vector2 = (d.position - global_position) - _base
			if offset.length() > radius:
				offset = offset.normalized() * radius
			_knob = _base + offset
			output = offset / radius
			if output.length() < 0.15:
				output = Vector2.ZERO
			queue_redraw()
			get_viewport().set_input_as_handled()


func _notification(what: int) -> void:
	if what == NOTIFICATION_WM_WINDOW_FOCUS_OUT:
		_touch_index = -1
		output = Vector2.ZERO
		_reset_base()


func _draw() -> void:
	var active: bool = _touch_index != -1
	draw_circle(_base, radius, Color(1, 1, 1, 0.12 if active else 0.07))
	draw_arc(_base, radius, 0.0, TAU, 48, Color(1, 1, 1, 0.45 if active else 0.25), 3.0, true)
	draw_circle(_knob, radius * 0.42, Color(1, 0.78, 0.3, 0.85 if active else 0.45))
