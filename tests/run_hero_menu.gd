extends SceneTree
## Запускать с временным XDG_DATA_HOME: тест сохраняет предпочтения и восстанавливает их после себя.

var _checks: int = 0
var _fails: int = 0


func _initialize() -> void:
	_run.call_deferred()


func _check(ok: bool, label: String) -> void:
	_checks += 1
	_fails += int(not ok)
	print(("PASS: " if ok else "FAIL: ") + label)


func _run() -> void:
	root.gui_embed_subwindows = true
	var path: String = ArenaPlayerSettings.PATH
	var had_settings: bool = FileAccess.file_exists(path)
	var original: PackedByteArray = FileAccess.get_file_as_bytes(path) if had_settings else PackedByteArray()
	_check(ArenaPlayerSettings.save_settings({"volume": 1.0, "button_scale": 1.0,
		"auto_attack": false, "left_handed": false}) == OK, "initialize preferences")
	change_scene_to_file("res://scenes/boot.tscn")
	await process_frame
	await process_frame
	var settings_btn: Button = current_scene.find_child("OpenSettings", true, false)
	settings_btn.pressed.emit()
	await process_frame
	var dlg: ArenaSettingsDialog
	for child: Node in current_scene.get_children():
		if child is ArenaSettingsDialog:
			dlg = child
	_check(dlg != null and dlg.visible, "settings opens from main menu")
	if dlg == null:
		_restore(path, had_settings, original)
		quit(1)
		return
	(dlg.find_child("MENU_VOLUME", true, false) as HSlider).value = 0.0
	(dlg.find_child("MENU_BUTTON_SIZE", true, false) as HSlider).value = 1.2
	(dlg.find_child("MENU_AUTO_ATTACK", true, false) as CheckButton).button_pressed = true
	(dlg.find_child("MENU_LEFT_HANDED", true, false) as CheckButton).button_pressed = true
	dlg.get_ok_button().pressed.emit()
	await process_frame
	var saved: Dictionary = ArenaPlayerSettings.load_settings()
	_check(saved["auto_attack"] == true and saved["left_handed"] == true and
		is_equal_approx(float(saved["button_scale"]), 1.2), "switches and button scale saved")
	_check(AudioServer.is_bus_mute(AudioServer.get_bus_index("Master")), "volume zero mutes Master bus")
	var five_btn: Button = current_scene.find_child("Open5v5", true, false)
	five_btn.pressed.emit()
	await process_frame
	await process_frame
	var heroes: Dictionary = ArenaHeroRoster.load_all()
	_check(heroes.size() == 9, "nine heroes available")
	for locale: String in ["ru", "en", "id", "tl", "zh_CN"]:
		TranslationServer.set_locale(locale)
		var translated: bool = true
		for cfg: Dictionary in heroes.values():
			for sk: Dictionary in cfg["skills"]:
				var key: String = str(sk["desc_key"])
				translated = translated and tr(key) != key
		_check(translated, "all 27 ability descriptions present in " + locale)
	for id: String in ArenaHeroRoster.order():
		var card: Button = current_scene.find_child("Hero_" + id, true, false)
		card.pressed.emit()
		var details: VBoxContainer = current_scene.find_child("SkillDetails", true, false)
		_check(card.icon != null and card.button_pressed and details.get_child_count() == 3,
			"portrait, selection and three skill descriptions: " + id)
	(current_scene.find_child("Hero_ratibor", true, false) as Button).pressed.emit()
	(current_scene.find_child("Start", true, false) as Button).pressed.emit()
	await process_frame
	await process_frame
	_check(ArenaClientConfig.player_hero == "ratibor", "match starts with selected Ratibor")
	var joy: ArenaJoystick = current_scene.get("_joystick")
	var buttons: Array = current_scene.get("_skill_buttons")
	_check(joy != null and joy.left_handed and joy.get_global_rect().get_center().x > root.get_visible_rect().size.x * 0.5,
		"left-handed stick is on the right")
	_check(buttons.size() == 3 and absf((buttons[0] as Button).custom_minimum_size.x - 134.4) < 0.01 and
		(buttons[0] as Button).get_global_rect().get_center().x < root.get_visible_rect().size.x * 0.5,
		"left-handed ability buttons are on the left at saved scale")
	# Ревью #42: кнопка атаки и зона отмены из #38 тоже учитывают масштаб и левшу,
	# не перекрывают кнопки умений и остаются на экране на телефонных размерах.
	var attack: Button = current_scene.get("_attack_button")
	var cancel: Label = current_scene.get("_cancel_aim")
	for screen: Vector2i in [Vector2i(1280, 720), Vector2i(2340, 1080), Vector2i(1600, 720), Vector2i(720, 1280), Vector2i(1080, 2340)]:
		root.size = screen
		await process_frame
		await process_frame
		var view: Rect2 = root.get_visible_rect()
		var a: Rect2 = attack.get_global_rect()
		var laid_out: bool = view.encloses(a) and a.get_center().x < view.size.x * 0.5 and absf(a.size.x - 134.4) < 0.01
		for b: Button in buttons:
			laid_out = laid_out and view.encloses(b.get_global_rect()) and not b.get_global_rect().intersects(a) \
				and not b.get_global_rect().intersects(cancel.get_global_rect())
		_check(laid_out, "left-handed attack and cancel zone clear of skills at %dx%d" % [screen.x, screen.y])
	_restore(path, had_settings, original)
	print("Result: %d checks, %d failed" % [_checks, _fails])
	quit(0 if _fails == 0 else 1)


func _restore(path: String, had_settings: bool, original: PackedByteArray) -> void:
	if had_settings:
		var file: FileAccess = FileAccess.open(path, FileAccess.WRITE)
		file.store_buffer(original)
	else:
		DirAccess.remove_absolute(path)
