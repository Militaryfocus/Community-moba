class_name ArenaShopHud
extends Control

var _catalog: Dictionary[int, Dictionary] = {}
var _icons: Dictionary[int, Texture2D] = {}
var _buttons: Dictionary[int, Button] = {}
var _slots: Array[TextureRect] = []
var _wallet: Label
var _toggle: Button
var _browse: Button
var _shop_active := true
var _panel: PanelContainer
var _feedback: Label
var _catalog_scroll: ScrollContainer
var _loadout_scroll: ScrollContainer
var _loadouts: VBoxContainer
var _shown_loadouts: Dictionary = {}
var _shown_skill_picks: Dictionary = {}
var _hero_cfg: Callable
var _loadout_view := false
var _serial := 0
var _pending: Dictionary = {}
var _last_ack := 0
var _last_gold := -1
var _last_items: Array = []
var _last_available := false
var _initialized := false


func set_hero_lookup(lookup: Callable) -> void:
	_hero_cfg = lookup


func _ready() -> void:
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	var raw: Variant = JSON.parse_string(FileAccess.get_file_as_string("res://data/balance/items.json"))
	if not raw is Dictionary:
		return
	var bar := HBoxContainer.new()
	add_child(bar)
	bar.set_anchors_preset(Control.PRESET_CENTER_BOTTOM)
	bar.offset_left = -158
	bar.offset_right = 158
	bar.offset_top = -126
	bar.offset_bottom = -91
	bar.alignment = BoxContainer.ALIGNMENT_CENTER
	_wallet = Label.new()
	bar.add_child(_wallet)
	for i: int in 3:
		var frame := PanelContainer.new()
		bar.add_child(frame)
		var rect := TextureRect.new()
		rect.custom_minimum_size = Vector2(30, 30)
		rect.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
		rect.stretch_mode = TextureRect.STRETCH_KEEP_ASPECT_CENTERED
		frame.add_child(rect)
		_slots.append(rect)
	_toggle = Button.new()
	_toggle.text = tr("BATTLE_SHOP")
	bar.add_child(_toggle)
	_panel = PanelContainer.new()
	add_child(_panel)
	_panel.set_anchors_preset(Control.PRESET_CENTER)
	_panel.offset_left = -238
	_panel.offset_right = 238
	_panel.offset_top = -124
	_panel.offset_bottom = 124
	_toggle.pressed.connect(func() -> void: _panel.visible = not _panel.visible)
	var content := VBoxContainer.new()
	_panel.add_child(content)
	var actions := HBoxContainer.new()
	content.add_child(actions)
	_browse = Button.new()
	_browse.text = tr("BATTLE_SHOP")
	_browse.pressed.connect(_show_loadouts.bind(false))
	actions.add_child(_browse)
	var equipment := Button.new()
	equipment.text = tr("BATTLE_EQUIPMENT")
	equipment.pressed.connect(_show_loadouts.bind(true))
	actions.add_child(equipment)
	var close := Button.new()
	close.text = tr("BATTLE_SHOP_CLOSE")
	close.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	close.pressed.connect(_panel.hide)
	actions.add_child(close)
	_catalog_scroll = ScrollContainer.new()
	_catalog_scroll.size_flags_vertical = Control.SIZE_EXPAND_FILL
	content.add_child(_catalog_scroll)
	_loadout_scroll = ScrollContainer.new()
	_loadout_scroll.size_flags_vertical = Control.SIZE_EXPAND_FILL
	content.add_child(_loadout_scroll)
	_loadouts = VBoxContainer.new()
	_loadout_scroll.add_child(_loadouts)
	_loadout_scroll.hide()
	var grid := GridContainer.new()
	grid.columns = 3
	grid.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_catalog_scroll.add_child(grid)
	for definition: Dictionary in raw.get("items", []):
		var id := int(definition.id)
		_catalog[id] = definition
		var art := "res://assets/item_icons/%s.png" % String(definition.key)
		if not ResourceLoader.exists(art):
			art = "res://assets/art/items/%s.png" % String(definition.key)
		if ResourceLoader.exists(art):
			_icons[id] = load(art) as Texture2D
		var button := Button.new()
		button.custom_minimum_size = Vector2(136, 54)
		button.size_flags_horizontal = Control.SIZE_EXPAND_FILL
		button.icon = _icons.get(id)
		button.expand_icon = true
		button.add_theme_constant_override("icon_max_width", 26)
		button.add_theme_font_size_override("font_size", 13)
		button.text = "%s\n%s\n%s" % [_item_name(id), tr("BATTLE_SHOP_GOLD") % int(definition.price), _describe(definition)]
		button.tooltip_text = _describe(definition)
		button.pressed.connect(_order.bind(id))
		grid.add_child(button)
		_buttons[id] = button
	_feedback = Label.new()
	content.add_child(_feedback)
	_panel.hide()
	hide()


func pending_purchase() -> Dictionary:
	return _pending


func refresh(snapshot: Dictionary, hero: int, active: bool) -> void:
	var own: Dictionary = snapshot.get("own_shop", {})
	var has_shop := not own.is_empty()
	visible = active and _toggle != null and (has_shop or snapshot.has("skill_upgrades"))
	if not visible:
		if _panel != null:
			_panel.hide()
		return
	if _shop_active != has_shop:
		_shop_active = has_shop
		_toggle.text = tr("BATTLE_SHOP" if has_shop else "BATTLE_EQUIPMENT")
		_browse.visible = has_shop
		_wallet.visible = has_shop
		_feedback.visible = has_shop
		for slot: TextureRect in _slots:
			(slot.get_parent() as Control).visible = has_shop
		_show_loadouts(not has_shop)
	var equipment: Dictionary = snapshot.get("equipment", {})
	var picks: Dictionary = snapshot.get("skill_upgrades", {})
	if _panel.visible and _loadout_view and (equipment != _shown_loadouts or picks != _shown_skill_picks):
		_refresh_loadouts(equipment, picks)
	if not has_shop:
		_pending = {}
		return
	var ack := int(own.ack)
	_serial = maxi(_serial, ack)
	var changed := ack != _last_ack
	_last_ack = ack
	if not _pending.is_empty() and ack >= int(_pending.serial):
		_feedback.text = tr("BATTLE_SHOP_BOUGHT") if bool(own.success) else tr("BATTLE_SHOP_REJECTED")
		_pending = {}
	var gold := int(own.gold)
	var items: Array = equipment.get(hero, [])
	var available := bool(own.available)
	if not _initialized or changed or gold != _last_gold or items != _last_items or available != _last_available:
		_initialized = true
		_last_gold = gold
		_last_items = items
		_last_available = available
		_wallet.text = tr("BATTLE_SHOP_GOLD") % gold
		for i: int in _slots.size():
			_slots[i].texture = _icons.get(int(items[i])) if i < items.size() else null
		_update_buttons()
		if not available:
			_feedback.text = tr("BATTLE_SHOP_AT_BASE")
		elif _feedback.text == tr("BATTLE_SHOP_AT_BASE"):
			_feedback.text = ""


func _order(id: int) -> void:
	if not _pending.is_empty() or not _last_available:
		return
	_serial += 1
	_pending = {"serial": _serial, "item": id}
	_feedback.text = _describe(_catalog[id])
	_update_buttons()


func _update_buttons() -> void:
	for id: int in _buttons:
		_buttons[id].disabled = not _last_available or not _pending.is_empty() or _last_items.size() >= _slots.size() \
			or _last_items.has(id) or _last_gold < int(_catalog[id].price)


func _item_name(id: int) -> String:
	return tr("SHOP_ITEM_" + String(_catalog[id].key).to_upper())


func _describe(definition: Dictionary) -> String:
	var stats: Array[String] = []
	for stat: String in ["hp", "attack_damage", "move_speed", "cooldown_reduction"]:
		if definition.has(stat):
			var value := float(definition[stat])
			stats.append(tr("SHOP_STAT_" + stat.to_upper()) % (value * 100.0 if stat == "cooldown_reduction" else value))
	return " · ".join(stats)


func _show_loadouts(on: bool) -> void:
	_loadout_view = on
	_catalog_scroll.visible = not on
	_loadout_scroll.visible = on


func _refresh_loadouts(gear: Dictionary, skill_picks: Dictionary) -> void:
	_shown_loadouts = gear
	_shown_skill_picks = skill_picks
	for child: Node in _loadouts.get_children():
		_loadouts.remove_child(child)
		child.queue_free()
	var displayed := gear.keys()
	for hero: int in skill_picks:
		if not displayed.has(hero):
			displayed.append(hero)
	for id: int in displayed:
		var row := HBoxContainer.new()
		_loadouts.add_child(row)
		var cfg: Dictionary = _hero_cfg.call(id) if _hero_cfg.is_valid() else {}
		var label := Label.new()
		label.custom_minimum_size.x = 135
		label.text = tr(String(cfg.get("name_key", "BATTLE_EQUIPMENT_HERO")))
		row.add_child(label)
		for item: int in gear.get(id, []):
			if not _catalog.has(item):
				continue
			var rect := TextureRect.new()
			rect.texture = _icons.get(item)
			rect.custom_minimum_size = Vector2(32, 32)
			rect.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
			rect.stretch_mode = TextureRect.STRETCH_KEEP_ASPECT_CENTERED
			rect.tooltip_text = _item_name(item) + " · " + _describe(_catalog[item])
			row.add_child(rect)
		var choices: Dictionary = skill_picks.get(id, {})
		if not choices.is_empty():
			var keys := choices.keys()
			keys.sort()
			var text: Array[String] = []
			for slot: int in keys:
				var key := "BATTLE_UPGRADE_POWER_SHORT" if int(choices[slot]) == ArenaSkillUpgrades.Choice.POTENCY else "BATTLE_UPGRADE_TEMPO_SHORT"
				text.append("%d: %s" % [slot + 1, tr(key)])
			var upgrades := Label.new()
			upgrades.text = " · ".join(text)
			row.add_child(upgrades)
