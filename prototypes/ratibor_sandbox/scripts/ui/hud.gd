class_name Hud
extends CanvasLayer
## Интерфейс: портрет с полосками HP и щита, FPS, «Сброс», джойстик, кнопки умений,
## полоски HP над юнитами, мини-карта и превью предметов.

signal reset_requested
signal shadows_toggled(enabled: bool)

var joystick: TouchJoystick
var attack_button: TouchButton
var skill_buttons: Array[TouchButton] = []
var world_bars: WorldBars
var minimap: Minimap
var items_panel: ItemsPanel

var _fps: Label
var _toast: Label
var _toast_tween: Tween
var _hero_bars: HeroBars
var _shadows_button: Button


class HeroBars:
	extends Control
	var hp: float = 1.0
	var max_hp: float = 1.0
	var shield: float = 0.0

	func _draw() -> void:
		var font: Font = get_theme_default_font()
		var w: float = size.x
		draw_rect(Rect2(0, 0, w, 22), Color(0, 0, 0, 0.6))
		draw_rect(Rect2(2, 2, (w - 4) * clampf(hp / max_hp, 0.0, 1.0), 18), Color(0.2, 0.8, 0.3))
		draw_string_outline(font, Vector2(6, 17), "%d / %d" % [roundi(hp), roundi(max_hp)], HORIZONTAL_ALIGNMENT_LEFT, -1, 15, 4, Color(0, 0, 0, 0.8))
		draw_string(font, Vector2(6, 17), "%d / %d" % [roundi(hp), roundi(max_hp)], HORIZONTAL_ALIGNMENT_LEFT, -1, 15, Color.WHITE)
		draw_rect(Rect2(0, 26, w, 12), Color(0, 0, 0, 0.6))
		if shield > 0.0:
			draw_rect(Rect2(2, 28, (w - 4) * clampf(shield / max_hp / RatiborKit.PASSIVE_SHIELD, 0.0, 1.0), 8), Color(0.45, 0.85, 1.0))


class WorldBars:
	extends Control
	## Записи: {"pos": Vector2, "ratio": float, "shield": float, "color": Color, "status": String}
	var entries: Array[Dictionary] = []

	func _draw() -> void:
		var font: Font = get_theme_default_font()
		for e: Dictionary in entries:
			var p: Vector2 = e["pos"]
			var w: float = 90.0
			var r: Rect2 = Rect2(p.x - w * 0.5, p.y, w, 10)
			draw_rect(r.grow(2), Color(0, 0, 0, 0.7))
			draw_rect(Rect2(r.position, Vector2(w * float(e["ratio"]), 10)), e["color"])
			var sh: float = float(e["shield"])
			if sh > 0.0:
				draw_rect(Rect2(r.position + Vector2(0, -5), Vector2(w * clampf(sh, 0.0, 1.0), 4)), Color(0.45, 0.85, 1.0))
			var status: String = e["status"]
			if status != "":
				draw_string_outline(font, Vector2(p.x - 80, p.y - 8), status, HORIZONTAL_ALIGNMENT_CENTER, 160, 15, 4, Color(0, 0, 0, 0.8))
				draw_string(font, Vector2(p.x - 80, p.y - 8), status, HORIZONTAL_ALIGNMENT_CENTER, 160, 15, Color(1, 0.9, 0.5))


func _ready() -> void:
	var root: Control = Control.new()
	root.mouse_filter = Control.MOUSE_FILTER_IGNORE
	root.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	add_child(root)

	world_bars = WorldBars.new()
	world_bars.mouse_filter = Control.MOUSE_FILTER_IGNORE
	world_bars.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	root.add_child(world_bars)

	# Джойстик: левая нижняя часть экрана.
	joystick = TouchJoystick.new()
	joystick.anchor_left = 0.0
	joystick.anchor_right = 0.45
	joystick.anchor_top = 0.3
	joystick.anchor_bottom = 1.0
	root.add_child(joystick)

	# Кнопки справа внизу.
	var pad: Control = Control.new()
	pad.mouse_filter = Control.MOUSE_FILTER_IGNORE
	pad.set_anchors_and_offsets_preset(Control.PRESET_BOTTOM_RIGHT)
	pad.offset_left = -400
	pad.offset_top = -330
	pad.offset_right = 0
	pad.offset_bottom = 0
	root.add_child(pad)
	attack_button = TouchButton.new()
	attack_button.setup(tr("SB_ATTACK"), 78.0, Vector2(290, 225), "J")
	attack_button.font_size = 22
	attack_button.color = Color(0.45, 0.12, 0.1, 0.85)
	pad.add_child(attack_button)
	var specs: Array = [
		[tr("SB_SKILL_SPEAR"), Vector2(135, 262), "1"],
		[tr("SB_SKILL_DASH"), Vector2(162, 118), "2"],
		[tr("SB_SKILL_ULT"), Vector2(290, 62), tr("SB_ULT_SUB")],
	]
	for s: Array in specs:
		var b: TouchButton = TouchButton.new()
		b.setup(s[0], 50.0, s[1], s[2])
		b.font_size = 17
		pad.add_child(b)
		skill_buttons.append(b)
	skill_buttons[2].color = Color(0.45, 0.3, 0.05, 0.85)

	# Портрет и полоски героя.
	var panel: Panel = Panel.new()
	panel.mouse_filter = Control.MOUSE_FILTER_IGNORE
	panel.position = Vector2(12, 12)
	panel.size = Vector2(340, 104)
	var sb: StyleBoxFlat = StyleBoxFlat.new()
	sb.bg_color = Color(0.08, 0.09, 0.11, 0.75)
	sb.set_corner_radius_all(10)
	sb.border_color = Color(1, 0.7, 0.12, 0.8)
	sb.set_border_width_all(2)
	panel.add_theme_stylebox_override("panel", sb)
	root.add_child(panel)
	var portrait: TextureRect = TextureRect.new()
	portrait.texture = load("res://art/ratibor_portrait.jpg") as Texture2D
	portrait.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
	portrait.stretch_mode = TextureRect.STRETCH_KEEP_ASPECT_COVERED
	portrait.position = Vector2(8, 8)
	portrait.size = Vector2(88, 88)
	portrait.mouse_filter = Control.MOUSE_FILTER_IGNORE
	panel.add_child(portrait)
	var name_label: Label = Label.new()
	name_label.text = tr("SB_HERO_TITLE")
	name_label.position = Vector2(106, 8)
	name_label.add_theme_font_size_override("font_size", 17)
	name_label.add_theme_color_override("font_color", Color(1, 0.85, 0.5))
	panel.add_child(name_label)
	_hero_bars = HeroBars.new()
	_hero_bars.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_hero_bars.position = Vector2(106, 40)
	_hero_bars.size = Vector2(222, 40)
	panel.add_child(_hero_bars)
	var shield_hint: Label = Label.new()
	shield_hint.text = tr("SB_SHIELD")
	shield_hint.position = Vector2(106, 78)
	shield_hint.add_theme_font_size_override("font_size", 12)
	shield_hint.add_theme_color_override("font_color", Color(0.6, 0.85, 1.0, 0.8))
	panel.add_child(shield_hint)

	# FPS и «Сброс» справа вверху.
	_fps = Label.new()
	_fps.set_anchors_and_offsets_preset(Control.PRESET_TOP_RIGHT)
	_fps.offset_left = -130
	_fps.offset_right = -12
	_fps.offset_top = 10
	_fps.horizontal_alignment = HORIZONTAL_ALIGNMENT_RIGHT
	_fps.add_theme_font_size_override("font_size", 16)
	root.add_child(_fps)
	var reset: Button = Button.new()
	reset.text = tr("SB_RESET")
	reset.focus_mode = Control.FOCUS_NONE
	reset.add_theme_font_size_override("font_size", 20)
	reset.set_anchors_and_offsets_preset(Control.PRESET_TOP_RIGHT)
	reset.offset_left = -130
	reset.offset_right = -12
	reset.offset_top = 38
	reset.offset_bottom = 82
	reset.pressed.connect(func() -> void: reset_requested.emit())
	root.add_child(reset)
	_shadows_button = Button.new()
	_shadows_button.toggle_mode = true
	_shadows_button.focus_mode = Control.FOCUS_NONE
	_shadows_button.add_theme_font_size_override("font_size", 16)
	_shadows_button.set_anchors_and_offsets_preset(Control.PRESET_TOP_RIGHT)
	_shadows_button.offset_left = -130
	_shadows_button.offset_right = -12
	_shadows_button.offset_top = 88
	_shadows_button.offset_bottom = 124
	_shadows_button.toggled.connect(func(on: bool) -> void:
		_update_shadows_text()
		shadows_toggled.emit(on))
	root.add_child(_shadows_button)

	var items_button: Button = Button.new()
	items_button.text = "ITEMS_BUTTON"
	items_button.focus_mode = Control.FOCUS_NONE
	items_button.add_theme_font_size_override("font_size", 16)
	items_button.set_anchors_and_offsets_preset(Control.PRESET_TOP_RIGHT)
	items_button.offset_left = -130
	items_button.offset_right = -12
	items_button.offset_top = 130
	items_button.offset_bottom = 170
	items_button.pressed.connect(open_items)
	root.add_child(items_button)

	# Мини-карта слева от кнопок: 34 × 64 м в пропорции.
	minimap = Minimap.new()
	minimap.set_anchors_and_offsets_preset(Control.PRESET_TOP_RIGHT)
	minimap.offset_left = -258
	minimap.offset_right = -146
	minimap.offset_top = 14
	minimap.offset_bottom = 14 + 211
	root.add_child(minimap)

	_toast = Label.new()
	_toast.set_anchors_and_offsets_preset(Control.PRESET_CENTER_TOP)
	_toast.offset_left = -300
	_toast.offset_right = 300
	_toast.offset_top = 80
	_toast.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	_toast.add_theme_font_size_override("font_size", 26)
	_toast.add_theme_color_override("font_color", Color(1, 0.8, 0.3))
	_toast.add_theme_color_override("font_outline_color", Color(0, 0, 0))
	_toast.add_theme_constant_override("outline_size", 6)
	_toast.modulate.a = 0.0
	root.add_child(_toast)

	var hint: Label = Label.new()
	hint.text = tr("SB_PC_HINT")
	hint.set_anchors_and_offsets_preset(Control.PRESET_CENTER_BOTTOM)
	hint.offset_left = -260
	hint.offset_right = 260
	hint.offset_top = -30
	hint.offset_bottom = -8
	hint.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	hint.add_theme_font_size_override("font_size", 13)
	hint.modulate.a = 0.6
	root.add_child(hint)

	items_panel = ItemsPanel.new()
	items_panel.visible = false
	items_panel.closed.connect(func() -> void: _set_controls_enabled(true))
	root.add_child(items_panel)


func open_items() -> void:
	_set_controls_enabled(false)
	items_panel.visible = true


## Пока открыт список предметов, джойстик и кнопки не ловят касания.
func _set_controls_enabled(on: bool) -> void:
	var controls: Array[Control] = [joystick, attack_button]
	for b: TouchButton in skill_buttons:
		controls.append(b)
	for c: Control in controls:
		if not on:
			c.notification(NOTIFICATION_WM_WINDOW_FOCUS_OUT)
		c.set_process_input(on)


func set_hero(hp: float, max_hp: float, shield: float) -> void:
	if hp != _hero_bars.hp or shield != _hero_bars.shield:
		_hero_bars.hp = hp
		_hero_bars.max_hp = max_hp
		_hero_bars.shield = shield
		_hero_bars.queue_redraw()


func set_shadows(on: bool) -> void:
	_shadows_button.set_pressed_no_signal(on)
	_update_shadows_text()


func _update_shadows_text() -> void:
	_shadows_button.text = tr("SB_SHADOWS_ON") if _shadows_button.button_pressed else tr("SB_SHADOWS_OFF")


func set_fps(fps: float) -> void:
	_fps.text = "FPS: %d" % roundi(fps)


func toast(text: String) -> void:
	_toast.text = text
	if _toast_tween != null:
		_toast_tween.kill()
	_toast.modulate.a = 1.0
	_toast_tween = create_tween()
	_toast_tween.tween_interval(1.4)
	_toast_tween.tween_property(_toast, "modulate:a", 0.0, 0.6)
