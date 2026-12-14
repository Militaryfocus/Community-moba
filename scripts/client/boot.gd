extends Control

## Стартовая сцена (run/main_scene в project.godot): поля подключения и кнопка
## «Подключиться». Параметры переносятся через ArenaClientConfig в сцену мира.
## UI собирается кодом: сцене достаточно корня со скриптом.

var _host_edit: LineEdit = null
var _port_edit: LineEdit = null
var _ticket_edit: LineEdit = null
var _status: Label = null

func _ready() -> void:
	var bg := ColorRect.new()
	bg.color = Color(0.07, 0.08, 0.11)
	bg.set_anchors_preset(Control.PRESET_FULL_RECT)
	add_child(bg)

	var center := CenterContainer.new()
	center.set_anchors_preset(Control.PRESET_FULL_RECT)
	add_child(center)

	var box := VBoxContainer.new()
	box.add_theme_constant_override("separation", 10)
	box.custom_minimum_size = Vector2(380.0, 0.0)
	center.add_child(box)

	var title := Label.new()
	title.text = "Арена Рубежа"
	title.add_theme_font_size_override("font_size", 30)
	title.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	box.add_child(title)

	var subtitle := Label.new()
	subtitle.text = "прототип этапа 0 — авторитетный сервер, один герой против бота"
	subtitle.add_theme_font_size_override("font_size", 14)
	subtitle.modulate = Color(1, 1, 1, 0.65)
	subtitle.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	subtitle.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	box.add_child(subtitle)

	box.add_child(_make_caption("Адрес сервера"))
	_host_edit = _make_edit("127.0.0.1")
	box.add_child(_host_edit)

	box.add_child(_make_caption("Порт"))
	_port_edit = _make_edit(str(ArenaClientConfig.port))
	box.add_child(_port_edit)

	box.add_child(_make_caption("Билет (одноразовый, этап 0)"))
	_ticket_edit = _make_edit(ArenaClientConfig.ticket)
	box.add_child(_ticket_edit)

	var connect_btn := Button.new()
	connect_btn.text = "Подключиться"
	connect_btn.custom_minimum_size = Vector2(0.0, 46.0)
	connect_btn.add_theme_font_size_override("font_size", 20)
	connect_btn.pressed.connect(_on_connect_pressed)
	box.add_child(connect_btn)

	_status = Label.new()
	_status.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	_status.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	box.add_child(_status)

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

func _on_connect_pressed() -> void:
	var host: String = _host_edit.text.strip_edges()
	var port_text: String = _port_edit.text.strip_edges()
	var ticket: String = _ticket_edit.text.strip_edges()
	if host.is_empty():
		host = "127.0.0.1"
	if not port_text.is_valid_int():
		_fail("Порт должен быть числом 1024..65535")
		return
	ArenaClientConfig.host = host
	ArenaClientConfig.port = clampi(int(port_text), 1024, 65535)
	ArenaClientConfig.ticket = ticket if not ticket.is_empty() else "SMOKETICKET01"
	var err: int = get_tree().change_scene_to_file("res://scenes/client_world.tscn")
	if err != OK:
		_fail("Не удалось открыть сцену матча, код %d" % err)

func _fail(message: String) -> void:
	_status.text = message
	_status.modulate = Color(1.0, 0.5, 0.45)
