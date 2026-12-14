class_name ArenaJoystick
extends Control

## Виртуальный джойстик для мобильного управления (и мыши: в project.godot
## включён emulate_touch_from_mouse). Держит состояние value — вектор в
## диапазоне длины 0..1. Кнопки умений и джойстик не конфликтуют: зоны разные.

const BASE_RADIUS: float = 72.0
const KNOB_RADIUS: float = 30.0

var value: Vector2 = Vector2.ZERO

var _touch_index: int = -1
var _base_center: Vector2 = Vector2.ZERO

func _ready() -> void:
	custom_minimum_size = Vector2(BASE_RADIUS * 2.4, BASE_RADIUS * 2.4)
	# Зона захвата — весь квадрат контрола в левом нижнем углу экрана.
	set_anchors_preset(Control.PRESET_BOTTOM_LEFT)
	position = Vector2(24.0, -24.0 - custom_minimum_size.y)
	mouse_filter = Control.MOUSE_FILTER_STOP
	queue_redraw()

func _gui_input(event: InputEvent) -> void:
	if event is InputEventScreenTouch:
		var t: InputEventScreenTouch = event
		if t.pressed and _touch_index == -1:
			_touch_index = t.index
			_base_center = t.position
			_update_value(t.position)
			queue_redraw()
			accept_event()
		elif not t.pressed and t.index == _touch_index:
			_touch_index = -1
			value = Vector2.ZERO
			queue_redraw()
			accept_event()
	elif event is InputEventScreenDrag and event.index == _touch_index:
		_update_value(event.position)
		queue_redraw()
		accept_event()

func _update_value(at: Vector2) -> void:
	var offset: Vector2 = at - _base_center
	value = offset.limit_length(BASE_RADIUS) / BASE_RADIUS

func _draw() -> void:
	var center: Vector2 = size / 2.0 if _touch_index == -1 else _base_center
	# Основание
	draw_circle(center, BASE_RADIUS, Color(1.0, 1.0, 1.0, 0.10))
	draw_arc(center, BASE_RADIUS, 0.0, TAU, 48, Color(1.0, 1.0, 1.0, 0.35), 2.0, true)
	# Ручка: если палец не прижат — по центру, иначе по value
	var knob: Vector2 = center if _touch_index == -1 else center + value * BASE_RADIUS
	draw_circle(knob, KNOB_RADIUS, Color(0.55, 0.75, 1.0, 0.55))
	draw_arc(knob, KNOB_RADIUS, 0.0, TAU, 32, Color(0.7, 0.85, 1.0, 0.8), 2.0, true)
