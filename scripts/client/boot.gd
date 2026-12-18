extends Control

## Стартовая сцена (run/main_scene в project.godot): поля подключения и кнопка
## «Подключиться». Параметры переносятся через ArenaClientConfig в сцену мира.
## UI собирается кодом: сцене достаточно корня со скриптом.

const SANDBOX_MENU := "res://main.tscn"

var _host_edit: LineEdit = null
var _port_edit: LineEdit = null
var _ticket_edit: LineEdit = null
var _status: Label = null

func _ready() -> void:
	ArenaPlayerSettings.apply_volume(float(ArenaPlayerSettings.load_settings()["volume"]))
	var bg := ColorRect.new()
	bg.color = Color(0.07, 0.08, 0.11)
	bg.set_anchors_preset(Control.PRESET_FULL_RECT)
	add_child(bg)

	var scroll := ScrollContainer.new()
	scroll.name = "BootMenuScroll"
	scroll.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	scroll.follow_focus = true
	add_child(scroll)
	# In the combined Android build Boot is a submenu, not the launch scene.
	if _has_main_menu():
		var back := Button.new()
		back.name = "BackToMainMenu"
		back.text = "HERO_SELECT_BACK"
		back.custom_minimum_size = Vector2(128.0, 48.0)
		back.set_anchors_and_offsets_preset(Control.PRESET_CENTER_TOP)
		back.offset_left = -64.0
		back.offset_right = 64.0
		back.offset_top = 8.0
		back.offset_bottom = 56.0
		back.pressed.connect(_return_to_main_menu)
		add_child(back)
		scroll.offset_top = 64.0

	var center := CenterContainer.new()
	center.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	center.size_flags_vertical = Control.SIZE_EXPAND_FILL
	scroll.add_child(center)

	var box := VBoxContainer.new()
	box.add_theme_constant_override("separation", 8)
	box.custom_minimum_size = Vector2(380.0, 0.0)
	center.add_child(box)

	var title := Label.new()
	title.text = "CONNECT_TITLE"
	title.add_theme_font_size_override("font_size", 30)
	title.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	box.add_child(title)

	var subtitle := Label.new()
	subtitle.text = "CONNECT_STAGE_ZERO"
	subtitle.add_theme_font_size_override("font_size", 14)
	subtitle.modulate = Color(1, 1, 1, 0.65)
	subtitle.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	subtitle.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	box.add_child(subtitle)

	# Офлайн 5 на 5 с ботами — главный режим без сервера (решение №19).
	var five_btn: Button = Button.new()
	five_btn.name = "Open5v5"
	five_btn.text = "MENU_5V5"
	five_btn.custom_minimum_size.y = 52.0
	five_btn.add_theme_font_size_override("font_size", 22)
	five_btn.pressed.connect(_on_5v5_pressed)
	box.add_child(five_btn)

	var training_row := HBoxContainer.new()
	box.add_child(training_row)

	var practice := Button.new()
	practice.name = "OpenTraining"
	practice.text = "MENU_TRAINING"
	practice.custom_minimum_size.y = 48.0
	practice.pressed.connect(_open_hero_select.bind(true))
	practice.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	training_row.add_child(practice)

	var academy := Button.new()
	academy.name = "OpenTrainingAcademy"
	academy.text = "ACADEMY_TITLE"
	academy.custom_minimum_size.y = 48.0
	academy.pressed.connect(_open_academy)
	academy.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	training_row.add_child(academy)

	box.add_child(_make_caption("CONNECT_HOST_LABEL"))
	_host_edit = _make_edit(ArenaClientConfig.host)
	box.add_child(_host_edit)

	box.add_child(_make_caption("CONNECT_PORT_LABEL"))
	_port_edit = _make_edit(str(ArenaClientConfig.port))
	box.add_child(_port_edit)

	box.add_child(_make_caption("CONNECT_TICKET_LABEL"))
	_ticket_edit = _make_edit(ArenaClientConfig.ticket)
	_ticket_edit.placeholder_text = "CONNECT_STAGE_TICKET_HINT"
	box.add_child(_ticket_edit)

	var connect_btn := Button.new()
	connect_btn.text = "CONNECT_BTN"
	connect_btn.custom_minimum_size = Vector2(0.0, 46.0)
	connect_btn.add_theme_font_size_override("font_size", 20)
	connect_btn.pressed.connect(_on_connect_pressed.bind(false))
	connect_btn.name = "OpenMatch"
	box.add_child(connect_btn)

	var story_btn: Button = Button.new()
	story_btn.name = "OpenStoryMatch"
	story_btn.text = "STORY_MATCH_FIRST"
	story_btn.custom_minimum_size.y = 46.0
	story_btn.add_theme_font_size_override("font_size", 20)
	story_btn.pressed.connect(_on_connect_pressed.bind(true))
	box.add_child(story_btn)

	var settings_btn := Button.new()
	settings_btn.name = "OpenSettings"
	settings_btn.text = "MENU_SETTINGS"
	settings_btn.custom_minimum_size.y = 46.0
	settings_btn.pressed.connect(_open_settings)
	box.add_child(settings_btn)

	_status = Label.new()
	_status.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	_status.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	box.add_child(_status)
	var settings := ConfigFile.new()
	settings.load(ArenaPlayerSettings.PATH)
	if not bool(settings.get_value("tutorial", "controls_seen", false)):
		var controls := AcceptDialog.new()
		controls.name = "FirstRunControls"
		controls.exclusive = false
		controls.title = tr("TUTORIAL_CONTROLS_TITLE")
		controls.dialog_text = tr("TUTORIAL_CONTROLS_BODY")
		controls.get_label().autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
		add_child(controls)
		controls.confirmed.connect(_mark_controls_seen)
		controls.canceled.connect(_mark_controls_seen)
		_show_controls.call_deferred(controls)

func _has_main_menu() -> bool:
	return String(ProjectSettings.get_setting("application/run/main_scene", "")) == SANDBOX_MENU \
		and ResourceLoader.exists(SANDBOX_MENU)

func _return_to_main_menu() -> void:
	if not _has_main_menu():
		return
	var err := get_tree().change_scene_to_file(SANDBOX_MENU)
	if err != OK:
		_fail(tr("CONNECT_SCENE_FAILED") % err)

func _show_controls(controls: AcceptDialog) -> void:
	if is_inside_tree() and is_instance_valid(controls) and controls.is_inside_tree():
		controls.popup_centered(Vector2i(430, 225))

func _mark_controls_seen() -> void:
	var settings := ConfigFile.new()
	settings.load(ArenaPlayerSettings.PATH)
	settings.set_value("tutorial", "controls_seen", true)
	settings.save(ArenaPlayerSettings.PATH)

func _make_caption(text: String) -> Label:
	var caption := Label.new()
	caption.text = text
	caption.add_theme_font_size_override("font_size", 13)
	return caption

func _make_edit(value: String) -> LineEdit:
	var edit := LineEdit.new()
	edit.text = value
	edit.custom_minimum_size = Vector2(0.0, 40.0)
	return edit

func _on_connect_pressed(story_mode: bool) -> void:
	var host: String = _host_edit.text.strip_edges()
	var port_text: String = _port_edit.text.strip_edges()
	var ticket: String = _ticket_edit.text.strip_edges()
	if host.is_empty():
		host = "127.0.0.1"
	if not port_text.is_valid_int() or int(port_text) < 1024 or int(port_text) > 65535:
		_fail("CONNECT_PORT_INVALID")
		return
	if ticket.is_empty():
		_fail("CONNECT_TICKET_REQUIRED")
		return
	ArenaClientConfig.story_mode = story_mode
	ArenaClientConfig.host = host
	ArenaClientConfig.port = int(port_text)
	# Этап 0: билет вводится вручную. Релиз получает одноразовый билет из MOBLG (docs/TZ.md, §7–8).
	ArenaClientConfig.ticket = ticket
	var err: int = get_tree().change_scene_to_file("res://scenes/client_world.tscn")
	if err != OK:
		ArenaClientConfig.consume_story_mode()
		ArenaClientConfig.consume_ticket()
		_fail(tr("CONNECT_SCENE_FAILED") % err)

func _on_5v5_pressed() -> void:
	_open_hero_select(false)

func _open_academy() -> void:
	var err := get_tree().change_scene_to_file("res://scenes/training_academy/academy.tscn")
	if err != OK:
		_fail(tr("CONNECT_SCENE_FAILED") % err)

func _open_hero_select(training: bool) -> void:
	ArenaClientConfig.training = training
	var err: int = get_tree().change_scene_to_file("res://scenes/hero_select.tscn")
	if err != OK:
		ArenaClientConfig.training = false
		_fail(tr("CONNECT_SCENE_FAILED") % err)

func _fail(message: String) -> void:
	_status.text = message
	_status.modulate = Color(1.0, 0.5, 0.45)


func _open_settings() -> void:
	var dialog := ArenaSettingsDialog.new()
	add_child(dialog)
	dialog.visibility_changed.connect(func() -> void:
		if not dialog.visible:
			dialog.queue_free())
	dialog.popup_centered()
