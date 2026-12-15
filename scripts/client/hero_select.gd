extends Control
## Выбор героя перед офлайн-матчем «5 на 5 с ботами» (решение №19).
## Остальных героев своей команды и всех врагов разбирают боты по ролям.

const ROLE_KEYS: Dictionary = {
	"tank": "ROLE_TANK", "fighter": "ROLE_FIGHTER", "marksman": "ROLE_MARKSMAN",
	"assassin": "ROLE_ASSASSIN", "support": "ROLE_SUPPORT", "mage": "ROLE_MAGE",
}

var _picked: String = ""
var _buttons: Dictionary = {}
var _info: Label = null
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
	box.custom_minimum_size = Vector2(560.0, 0.0)
	center.add_child(box)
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
	var heroes: Dictionary = ArenaHeroRoster.load_all()
	for id: String in ArenaHeroRoster.order():
		if not heroes.has(id):
			continue
		var cfg: Dictionary = heroes[id]
		var btn := Button.new()
		btn.name = "Hero_" + id
		btn.toggle_mode = true
		btn.custom_minimum_size = Vector2(176.0, 64.0)
		btn.text = "%s\n%s" % [tr(str(cfg.get("name_key", id))), tr(str(ROLE_KEYS.get(str(cfg.get("role", "")), "")))]
		btn.add_theme_color_override("font_color", Color.from_string(str(cfg.get("color", "#ffffff")), Color.WHITE))
		btn.add_theme_color_override("font_pressed_color", Color.WHITE)
		btn.pressed.connect(_pick.bind(id))
		grid.add_child(btn)
		_buttons[id] = btn
	_info = Label.new()
	_info.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_info.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	box.add_child(_info)
	var hint := Label.new()
	hint.text = "HERO_SELECT_HINT"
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
	_start.text = "HERO_SELECT_START"
	_start.custom_minimum_size = Vector2(0.0, 46.0)
	_start.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_start.add_theme_font_size_override("font_size", 20)
	_start.pressed.connect(start_match)
	row.add_child(_start)
	_pick(ArenaClientConfig.player_hero if heroes.has(ArenaClientConfig.player_hero) else ArenaHeroRoster.default_player())


func _pick(id: String) -> void:
	_picked = id
	for k: String in _buttons:
		(_buttons[k] as Button).set_pressed_no_signal(k == id)
	var cfg: Dictionary = ArenaHeroRoster.load_hero(id)
	var names: PackedStringArray = []
	for sk: Variant in cfg.get("skills", []):
		names.append(tr(str((sk as Dictionary).get("name_key", ""))))
	_info.text = "%s: %s" % [tr(str(cfg.get("name_key", id))), " · ".join(names)]


func picked() -> String:
	return _picked


func start_match() -> void:
	ArenaClientConfig.player_hero = _picked
	ArenaClientConfig.offline_5v5 = true
	var err: int = get_tree().change_scene_to_file("res://scenes/client_world.tscn")
	if err != OK:
		ArenaClientConfig.offline_5v5 = false
		_info.text = tr("CONNECT_SCENE_FAILED") % err


func _back() -> void:
	get_tree().change_scene_to_file("res://scenes/boot.tscn")
