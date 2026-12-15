class_name ArenaMatchStory
extends CanvasLayer
## Только представление сюжета. Исход приходит из реального RESULT, не из клиентского предсказания.

signal back_requested

const INTRO_SECONDS: float = 6.0

var _intro: Label
var _center: CenterContainer
var _title: Label
var _dialogue: Label
var _coda: Label
var _back: Button
var _welcome_seen: bool = false
var _resolved: bool = false


func _ready() -> void:
	layer = 2
	var root: Control = Control.new()
	root.mouse_filter = Control.MOUSE_FILTER_IGNORE
	add_child(root)
	root.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)

	_intro = _label("STORY_MATCH_INTRO", 21)
	root.add_child(_intro)
	_intro.set_anchors_and_offsets_preset(Control.PRESET_CENTER_TOP)
	_intro.offset_left = -282.0
	_intro.offset_right = 282.0
	_intro.offset_top = 48.0
	_intro.add_theme_color_override("font_shadow_color", Color.BLACK)
	_intro.add_theme_constant_override("shadow_offset_y", 2)
	_intro.hide()

	_center = CenterContainer.new()
	_center.mouse_filter = Control.MOUSE_FILTER_IGNORE
	root.add_child(_center)
	_center.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	_center.hide()

	var panel: PanelContainer = PanelContainer.new()
	panel.custom_minimum_size.x = 560.0
	panel.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_center.add_child(panel)
	var style: StyleBoxFlat = StyleBoxFlat.new()
	style.bg_color = Color(0.06, 0.075, 0.10, 0.96)
	style.border_color = Color(0.8, 0.55, 0.25)
	style.set_border_width_all(1)
	style.set_corner_radius_all(12)
	style.content_margin_left = 22.0
	style.content_margin_right = 22.0
	style.content_margin_top = 18.0
	style.content_margin_bottom = 18.0
	panel.add_theme_stylebox_override("panel", style)

	var rows: VBoxContainer = VBoxContainer.new()
	rows.mouse_filter = Control.MOUSE_FILTER_IGNORE
	rows.add_theme_constant_override("separation", 13)
	panel.add_child(rows)
	rows.add_child(_label("STORY_MATCH_CHAPTER", 17))
	_title = _label("", 30)
	rows.add_child(_title)
	_dialogue = _label("", 21)
	rows.add_child(_dialogue)
	_coda = _label("", 19)
	_coda.add_theme_color_override("font_color", Color(1.0, 0.82, 0.54))
	rows.add_child(_coda)
	_back = Button.new()
	_back.text = "STORY_MATCH_BACK"
	_back.custom_minimum_size.y = 48.0
	_back.pressed.connect(func() -> void: back_requested.emit())
	rows.add_child(_back)


func _label(key: String, font_size: int) -> Label:
	var label: Label = Label.new()
	label.text = key
	label.mouse_filter = Control.MOUSE_FILTER_IGNORE
	label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	label.add_theme_font_size_override("font_size", font_size)
	return label


func welcome() -> void:
	if _welcome_seen or _resolved:
		return
	_welcome_seen = true
	_intro.show()
	# Ревью «Пятого удара» п.8: колбэк проверяет валидность узла —
	# story-оверлей может быть освобождён раньше срабатывания таймера.
	get_tree().create_timer(INTRO_SECONDS).timeout.connect(func() -> void:
		if is_instance_valid(_intro):
			_intro.hide()
	)


## В протоколе нет причины завершения: даже победа может быть по времени.
## Все три варианта текста совместимы и с падением Ядра, и с таймаутом.
func present_result(winner: int) -> void:
	if _resolved:
		return
	match winner:
		ArenaConstants.TEAM_PLAYER:
			_title.text = "RESULT_WIN"
			_dialogue.text = "STORY_MATCH_WIN"
		ArenaConstants.TEAM_BOT:
			_title.text = "RESULT_LOSE"
			_dialogue.text = "STORY_MATCH_LOSE"
		ArenaConstants.TEAM_NONE:
			_title.text = "RESULT_DRAW"
			_dialogue.text = "STORY_MATCH_DRAW"
		_:
			return
	_resolved = true
	_intro.hide()
	_coda.text = "STORY_MATCH_CODA"
	_center.show()


## Keep the authored epilogue and its return button; place the actual result stats before the button.
func attach_scoreboard(list: VBoxContainer) -> void:
	var rows: Container = _back.get_parent() as Container
	var scroll := ScrollContainer.new()
	scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	scroll.custom_minimum_size.y = minf(118.0, maxf(34.0, float(list.get_child_count()) * 28.0))
	rows.add_child(scroll)
	rows.move_child(scroll, _back.get_index())
	list.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	scroll.add_child(list)


func connection_lost() -> void:
	_intro.hide()
	if not _resolved:
		_resolved = true
		_title.text = "STORY_MATCH_DISCONNECTED"
		_dialogue.text = "STORY_MATCH_NO_RESULT"
		_coda.text = ""
		_center.show()
