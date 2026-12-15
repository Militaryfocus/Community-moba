class_name ArenaSettingsDialog
extends AcceptDialog

var _volume: HSlider
var _button_scale: HSlider
var _auto_attack: CheckButton
var _left_handed: CheckButton
var _status: Label
var _saved_volume: float = 1.0


func _ready() -> void:
	title = tr("MENU_SETTINGS")
	ok_button_text = tr("MENU_SAVE")
	dialog_hide_on_ok = false
	confirmed.connect(_save)
	# Закрыли без сохранения: громкость возвращается к сохранённой.
	canceled.connect(_revert_volume)
	close_requested.connect(_revert_volume)
	var settings: Dictionary = ArenaPlayerSettings.load_settings()
	_saved_volume = float(settings["volume"])
	var box := VBoxContainer.new()
	box.custom_minimum_size.x = 320.0
	box.add_theme_constant_override("separation", 14)
	add_child(box)
	_volume = _add_slider(box, "MENU_VOLUME", 0.0, 1.0, float(settings["volume"]))
	# Громкость слышна сразу при перетаскивании (ревью #42).
	_volume.value_changed.connect(func(value: float) -> void: ArenaPlayerSettings.apply_volume(value))
	_button_scale = _add_slider(box, "MENU_BUTTON_SIZE", ArenaPlayerSettings.MIN_BUTTON_SCALE,
			ArenaPlayerSettings.MAX_BUTTON_SCALE, float(settings["button_scale"]))
	_auto_attack = _add_toggle(box, "MENU_AUTO_ATTACK", bool(settings["auto_attack"]))
	_left_handed = _add_toggle(box, "MENU_LEFT_HANDED", bool(settings["left_handed"]))
	_status = Label.new()
	box.add_child(_status)


func _add_slider(parent: VBoxContainer, title_key: String, lower: float, upper: float, start: float) -> HSlider:
	var headings := HBoxContainer.new()
	parent.add_child(headings)
	var caption := Label.new()
	caption.text = tr(title_key)
	caption.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	headings.add_child(caption)
	var percentage := Label.new()
	percentage.text = tr("MENU_PERCENT") % roundi(start * 100.0)
	headings.add_child(percentage)
	var slider := HSlider.new()
	slider.name = title_key
	slider.min_value = lower
	slider.max_value = upper
	slider.step = 0.05
	slider.value = start
	slider.custom_minimum_size.y = 36.0
	slider.value_changed.connect(func(value: float) -> void:
		percentage.text = tr("MENU_PERCENT") % roundi(value * 100.0))
	parent.add_child(slider)
	return slider


func _add_toggle(parent: VBoxContainer, title_key: String, start: bool) -> CheckButton:
	var toggle := CheckButton.new()
	toggle.name = title_key
	toggle.text = tr(title_key)
	toggle.button_pressed = start
	toggle.custom_minimum_size.y = 42.0
	parent.add_child(toggle)
	return toggle


func _save() -> void:
	var err: Error = ArenaPlayerSettings.save_settings({
		"volume": _volume.value,
		"button_scale": _button_scale.value,
		"auto_attack": _auto_attack.button_pressed,
		"left_handed": _left_handed.button_pressed,
	})
	if err != OK:
		_status.text = tr("MENU_SAVE_FAILED")
		return
	ArenaPlayerSettings.apply_volume(_volume.value)
	_saved_volume = _volume.value
	hide()


func _revert_volume() -> void:
	ArenaPlayerSettings.apply_volume(_saved_volume)
	if _volume != null:
		_volume.set_value_no_signal(_saved_volume)
