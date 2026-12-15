class_name ArenaJoystick
extends Control

## Виртуальный джойстик для мобильного управления (и мыши: в project.godot
## включён emulate_touch_from_mouse). Держит состояние value — вектор в
## диапазоне длины 0..1. Кнопки умений и джойстик не конфликтуют: зоны разные.

const BASE_RADIUS: float = 72.0
const KNOB_RADIUS: float = 30.0

var value: Vector2 = Vector2.ZERO
var left_handed: bool = false

var _touch_index: int = -1
var _base_center: Vector2 = Vector2.ZERO

## Зона захвата: левый нижний угол, ZONE_SIZE. Палец в любом месте зоны ставит основание
## джойстика под себя («плавающий» джойстик), в покое он нарисован у угла.
const ZONE_SIZE: Vector2 = Vector2(440.0, 400.0)
const IDLE_MARGIN: float = 36.0

func _ready() -> void:
	# Ошибка dev10: position после set_anchors_preset при уже известном размере родителя
	# уводил контрол выше экрана (y < 0), джойстика не было видно. Задаём смещения явно:
	# якоря у нижнего левого угла, прямоугольник = [0..ZONE_SIZE.x] x [-ZONE_SIZE.y..0].
	set_anchors_preset(Control.PRESET_BOTTOM_RIGHT if left_handed else Control.PRESET_BOTTOM_LEFT)
	offset_left = -ZONE_SIZE.x if left_handed else 0.0
	offset_right = 0.0 if left_handed else ZONE_SIZE.x
	offset_top = -ZONE_SIZE.y
	offset_bottom = 0.0
	grow_horizontal = Control.GROW_DIRECTION_BEGIN if left_handed else Control.GROW_DIRECTION_END
	grow_vertical = Control.GROW_DIRECTION_BEGIN
	mouse_filter = Control.MOUSE_FILTER_STOP
	queue_redraw()

## Центр основания в покое (в локальных координатах контрола).
func idle_center() -> Vector2:
	var margin: float = BASE_RADIUS + IDLE_MARGIN
	return Vector2(size.x - margin if left_handed else margin, size.y - margin)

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
	var center: Vector2 = idle_center() if _touch_index == -1 else _base_center
	# Основание
	draw_circle(center, BASE_RADIUS, Color(1.0, 1.0, 1.0, 0.10))
	draw_arc(center, BASE_RADIUS, 0.0, TAU, 48, Color(1.0, 1.0, 1.0, 0.35), 2.0, true)
	# Ручка: если палец не прижат — по центру, иначе по value
	var knob: Vector2 = center if _touch_index == -1 else center + value * BASE_RADIUS
	draw_circle(knob, KNOB_RADIUS, Color(0.55, 0.75, 1.0, 0.55))
	draw_arc(knob, KNOB_RADIUS, 0.0, TAU, 32, Color(0.7, 0.85, 1.0, 0.8), 2.0, true)
