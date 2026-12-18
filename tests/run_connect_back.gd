extends SceneTree

var _failed := 0

func _initialize() -> void:
	_run.call_deferred()

func _run() -> void:
	# Keep the introductory modal from intercepting the button in this fixture.
	var path := ArenaPlayerSettings.PATH
	var had_settings := FileAccess.file_exists(path)
	var original := FileAccess.get_file_as_bytes(path) if had_settings else PackedByteArray()
	var settings := ConfigFile.new()
	settings.load(ArenaPlayerSettings.PATH)
	settings.set_value("tutorial", "controls_seen", true)
	settings.save(ArenaPlayerSettings.PATH)
	var staged := String(ProjectSettings.get_setting("application/run/main_scene")) == "res://main.tscn"
	_check(change_scene_to_file("res://scenes/boot.tscn") == OK, "connection menu loads")
	await process_frame
	await process_frame
	var back := current_scene.find_child("BackToMainMenu", true, false) as Button
	_check((back != null) == staged, "back is offered only when a distinct main menu exists")
	if staged and back != null:
		for resolution: Vector2i in [Vector2i(1280, 720), Vector2i(2048, 903), Vector2i(1600, 720), Vector2i(720, 1280)]:
			root.size = resolution
			await process_frame
			await process_frame
			var scroll := current_scene.find_child("BootMenuScroll", true, false) as ScrollContainer
			_check(root.get_visible_rect().encloses(back.get_global_rect())
				and not scroll.get_global_rect().intersects(back.get_global_rect()),
				"back stays visible and outside the scroll area at %s" % resolution)
		back.pressed.emit()
		await process_frame
		await process_frame
		_check(current_scene != null and current_scene.scene_file_path == "res://main.tscn",
			"back returns to the actual launcher without quitting")
	if had_settings:
		var file := FileAccess.open(path, FileAccess.WRITE)
		if file != null:
			file.store_buffer(original)
	else:
		DirAccess.remove_absolute(path)
	print("CONNECT BACK: %s" % ("PASS" if _failed == 0 else "FAIL"))
	quit(0 if _failed == 0 else 1)

func _check(ok: bool, label: String) -> void:
	print(("PASS: " if ok else "FAIL: ") + label)
	if not ok:
		_failed += 1
