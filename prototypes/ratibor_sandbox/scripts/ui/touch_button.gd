class_name TouchButton
extends Control
## Круглая кнопка для мультитача (работает одновременно с джойстиком) с оверлеем перезарядки.

signal pressed
signal released

var label: String = ""
var sublabel: String = ""
var radius: float = 50.0
var color: Color = Color(0.25, 0.27, 0.32, 0.85)
var accent: Color = Fx.AMBER
var cooldown_ratio: float = 0.0
var cooldown_left: float = 0.0
var font_size: int = 18
var is_down: bool = false
var highlighted: bool = false:
	set(value):
		if value != highlighted:
			highlighted = value
			queue_redraw()
var _touch_index: int = -1


func setup(p_label: String, p_radius: float, p_center: Vector2, p_sublabel: String = "") -> void:
	label = p_label
	sublabel = p_sublabel
	radius = p_radius
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	size = Vector2(radius * 2.0, radius * 2.0)
	position = p_center - size * 0.5


func set_cooldown(ratio: float, left: float) -> void:
	if not is_equal_approx(ratio, cooldown_ratio) or not is_equal_approx(left, cooldown_left):
		cooldown_ratio = ratio
		cooldown_left = left
		queue_redraw()


func _input(event: InputEvent) -> void:
	if not is_visible_in_tree():
		return
	if event is InputEventScreenTouch:
		var t: InputEventScreenTouch = event as InputEventScreenTouch
		var center: Vector2 = get_global_rect().get_center()
		if t.pressed and _touch_index == -1 and t.position.distance_to(center) <= radius * 1.15:
			_touch_index = t.index
			is_down = true
			queue_redraw()
			pressed.emit()
			get_viewport().set_input_as_handled()
		elif not t.pressed and t.index == _touch_index:
			_release()


func _release() -> void:
	_touch_index = -1
	is_down = false
	queue_redraw()
	released.emit()


func _notification(what: int) -> void:
	if what == NOTIFICATION_WM_WINDOW_FOCUS_OUT and is_down:
		_release()


func _draw() -> void:
	var c: Vector2 = size * 0.5
	var bg: Color = color.lightened(0.25) if is_down else color
	draw_circle(c, radius, bg)
	if cooldown_ratio > 0.0:
		var pts: PackedVector2Array = PackedVector2Array([c])
		var segs: int = 40
		for i: int in segs + 1:
			var a: float = -PI / 2.0 + TAU * cooldown_ratio * float(i) / float(segs)
			pts.append(c + Vector2(cos(a), sin(a)) * radius)
		draw_colored_polygon(pts, Color(0, 0, 0, 0.6))
	var ring_color: Color = Color(0.5, 0.5, 0.5, 0.9) if cooldown_ratio > 0.0 else accent
	if highlighted:
		ring_color = Color(1.0, 0.9, 0.54)
		draw_arc(c, radius - 8.0, 0.0, TAU, 48, ring_color, 2.0, true)
	draw_arc(c, radius - 2.0, 0.0, TAU, 48, ring_color, 5.0 if highlighted else 3.0, true)
	var font: Font = get_theme_default_font()
	if cooldown_left > 0.0:
		var txt: String = str(ceili(cooldown_left))
		_draw_centered(font, txt, c + Vector2(0, 2), int(radius * 0.7), Color.WHITE)
	else:
		_draw_centered(font, label, c - Vector2(0, 4 if sublabel != "" else -2), font_size, Color.WHITE)
		if sublabel != "":
			_draw_centered(font, sublabel, c + Vector2(0, font_size), font_size - 5, Color(1, 1, 1, 0.75))


func _draw_centered(font: Font, text: String, center: Vector2, fsize: int, col: Color) -> void:
	var w: float = radius * 2.0
	var asc: float = font.get_ascent(fsize)
	var h: float = font.get_height(fsize)
	draw_string_outline(font, Vector2(center.x - w * 0.5, center.y - h * 0.5 + asc), text, HORIZONTAL_ALIGNMENT_CENTER, w, fsize, 4, Color(0, 0, 0, 0.7))
	draw_string(font, Vector2(center.x - w * 0.5, center.y - h * 0.5 + asc), text, HORIZONTAL_ALIGNMENT_CENTER, w, fsize, col)
