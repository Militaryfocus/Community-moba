extends Control
## Выбор героя перед офлайн-матчем «5 на 5 с ботами» (решение №19).
## Остальных героев своей команды и всех врагов разбирают боты по ролям.

const PORTRAIT_PATH: String = "res://assets/portraits/%s.svg"
const ROLE_KEYS: Dictionary = {
	"tank": "ROLE_TANK", "fighter": "ROLE_FIGHTER", "marksman": "ROLE_MARKSMAN",
	"assassin": "ROLE_ASSASSIN", "support": "ROLE_SUPPORT", "mage": "ROLE_MAGE",
}

var _picked: String = ""
var _buttons: Dictionary = {}
var _info: Label = null
var _details: VBoxContainer = null
var _heroes: Dictionary = {}
var _start: Button = null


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
	var scroll := ScrollContainer.new()
	scroll.name = "HeroMenuScroll"
	scroll.custom_minimum_size = Vector2(minf(800.0, size.x), minf(670.0, size.y))
	scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	resized.connect(func() -> void: scroll.custom_minimum_size = Vector2(minf(800.0, size.x), minf(670.0, size.y)))
	center.add_child(scroll)
	box.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	box.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	scroll.add_child(box)
	var title := Label.new()
	title.text = "HERO_SELECT_TITLE"
	title.add_theme_font_size_override("font_size", 28)
	title.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	box.add_child(title)
	var grid := GridContainer.new()
	grid.columns = 3
	grid.add_theme_constant_override("h_separation", 8)
	grid.add_theme_constant_override("v_separation", 8)
	box.add_child(grid)
	_heroes = ArenaHeroRoster.load_all()
	for id: String in ArenaHeroRoster.order():
		if not _heroes.has(id):
			continue
		var cfg: Dictionary = _heroes[id]
		var btn := Button.new()
		btn.name = "Hero_" + id
		btn.toggle_mode = true
		btn.custom_minimum_size.y = 76.0
		btn.size_flags_horizontal = Control.SIZE_EXPAND_FILL
		btn.clip_text = true
		btn.text_overrun_behavior = TextServer.OVERRUN_TRIM_ELLIPSIS
		btn.expand_icon = true
		btn.add_theme_constant_override("icon_max_width", 60)
		# Портреты — клиентский ассет: путь по id героя, а не в балансе, который читает сервер.
		var portrait: String = PORTRAIT_PATH % id
		if ResourceLoader.exists(portrait):
			btn.icon = load(portrait) as Texture2D
		btn.text = "%s\n%s" % [tr(str(cfg.get("name_key", id))), tr(str(ROLE_KEYS.get(str(cfg.get("role", "")), "")))]
		btn.add_theme_color_override("font_color", Color.from_string(str(cfg.get("color", "#ffffff")), Color.WHITE))
		btn.add_theme_color_override("font_pressed_color", Color.WHITE)
		btn.pressed.connect(_pick.bind(id))
		grid.add_child(btn)
		_buttons[id] = btn
	_details = VBoxContainer.new()
	_details.name = "SkillDetails"
	_details.add_theme_constant_override("separation", 6)
	box.add_child(_details)
	_info = Label.new()
	_info.hide()
	_info.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_info.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	box.add_child(_info)
	var hint := Label.new()
	hint.text = "TRAINING_SELECT_HINT" if ArenaClientConfig.training else "HERO_SELECT_HINT"
	hint.modulate = Color(1, 1, 1, 0.65)
	hint.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	hint.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	box.add_child(hint)
	var row := HBoxContainer.new()
	row.add_theme_constant_override("separation", 10)
	box.add_child(row)
	var back := Button.new()
	back.name = "Back"
	back.text = "HERO_SELECT_BACK"
	back.custom_minimum_size = Vector2(0.0, 46.0)
	back.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	back.pressed.connect(_back)
	row.add_child(back)
	_start = Button.new()
	_start.name = "Start"
	_start.text = "MENU_TRAINING" if ArenaClientConfig.training else "HERO_SELECT_START"
	_start.custom_minimum_size = Vector2(0.0, 46.0)
	_start.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_start.add_theme_font_size_override("font_size", 20)
	_start.pressed.connect(start_match)
	row.add_child(_start)
	_pick(ArenaClientConfig.player_hero if _heroes.has(ArenaClientConfig.player_hero) else ArenaHeroRoster.default_player())


func _pick(id: String) -> void:
	_picked = id
	for k: String in _buttons:
		(_buttons[k] as Button).set_pressed_no_signal(k == id)
	for detail: Node in _details.get_children():
		_details.remove_child(detail)
		detail.queue_free()
	var cfg: Dictionary = _heroes[id]
	for sk: Dictionary in cfg.get("skills", []):
		var panel := PanelContainer.new()
		_details.add_child(panel)
		var description := Label.new()
		description.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
		description.text = "%s\n%s" % [
			tr("SKILL_INFO") % [tr(str(sk.get("name_key", ""))), tr("HUD_COOLDOWN_SEC") % float(sk.get("cooldown", 0.0))],
			tr(str(sk.get("desc_key", ""))),
		]
		panel.add_child(description)


func picked() -> String:
	return _picked


func start_match() -> void:
	ArenaClientConfig.player_hero = _picked
	ArenaClientConfig.offline_5v5 = true
	var err: int = get_tree().change_scene_to_file("res://scenes/client_world.tscn")
	if err != OK:
		ArenaClientConfig.offline_5v5 = false
		_info.text = tr("CONNECT_SCENE_FAILED") % err
		_info.show()


func _back() -> void:
	ArenaClientConfig.training = false
	get_tree().change_scene_to_file("res://scenes/boot.tscn")
