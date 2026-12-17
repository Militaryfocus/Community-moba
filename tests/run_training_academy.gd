extends SceneTree

const Progress = preload("res://scripts/client/training_academy/progress.gd")
var failed := 0
var _left := false
var _settings_existed := false
var _saved_settings := PackedByteArray()

func _initialize() -> void:
	call_deferred("_run")

func check(which: bool, label: String) -> void:
	print(("PASS " if which else "FAIL ") + label)
	if not which:
		failed += 1

func frames(count: int) -> void:
	for i: int in count:
		await physics_frame
		await process_frame

func touch(index: int, point: Vector2, down: bool) -> void:
	var event := InputEventScreenTouch.new()
	event.index = index
	event.position = point
	event.pressed = down
	root.push_input(event, true)

func drag(index: int, point: Vector2) -> void:
	var event := InputEventScreenDrag.new()
	event.index = index
	event.position = point
	root.push_input(event, true)

func cue(seq: int, value: int) -> Dictionary:
	return {"seq": seq, "actor": ArenaPracticeSim.PLAYER, "cue": value}

func hit(seq: int, effect: int) -> Dictionary:
	return {"seq": seq, "target": ArenaPracticeSim.DUMMY, "effect": effect, "heal": false, "amount": 60.0}

func _confirmations() -> void:
	var p := Progress.new()
	var hero := {"pos": Vector2.ZERO, "alive": true, "target": ArenaPracticeSim.DUMMY}
	p.begin({"tick": 1}, hero)
	check(not p.observe({"tick": 2}, hero, true), "unchanged player position cannot pass")
	hero.pos = p.marker
	check(not p.observe({"tick": 2}, hero, true), "duplicate snapshot cannot pass")
	check(not p.observe({"tick": 3}, hero, false), "connection loss cannot pass")
	check(p.observe({"tick": 4}, hero, true), "confirmed movement passes")
	p.advance(Progress.Result.COMPLETE)
	p.begin({"tick": 4}, hero)
	check(not p.observe({"tick": 5, "combat_events": [hit(1, 0)]}, hero, true), "damage without attack cue cannot pass")
	check(not p.observe({"tick": 6, "sound_events": [cue(1, ArenaSoundWire.ATTACK)]}, hero, true), "attack cue without hit cannot pass")
	check(p.observe({"tick": 7, "combat_events": [hit(2, 0)]}, hero, true), "attack hit passes across adjacent snapshots")
	p.advance(Progress.Result.COMPLETE)
	p.begin({"tick": 7}, hero)
	var bolt := ArenaImpactStyle.effect_id("SKILL_BOLT_NAME")
	check(bolt > 0, "bolt is identifiable from confirmed hit effect")
	check(not p.observe({"tick": 8, "combat_events": [hit(3, bolt)]}, hero, true), "bolt hit without this attempt's cast cannot pass")
	check(not p.observe({"tick": 9, "sound_events": [cue(3, ArenaSoundWire.SKILL)]}, hero, true), "cast without impact does not pass")
	check(not p.observe({"tick": 10, "combat_events": [hit(4, ArenaImpactStyle.effect_id("SKILL_CHAIN_NAME"))]}, hero, true), "other skill cannot pass")
	check(p.observe({"tick": 11, "combat_events": [hit(5, bolt)]}, hero, true), "matching bolt hit passes across snapshots")
	check(not p.observe({"tick": 11, "combat_events": [hit(5, bolt)]}, hero, true), "duplicate hit snapshot cannot pass")

func _finish(code: int) -> void:
	if _settings_existed:
		var file := FileAccess.open(ArenaPlayerSettings.PATH, FileAccess.WRITE)
		if file != null:
			file.store_buffer(_saved_settings)
	else:
		DirAccess.remove_absolute(ArenaPlayerSettings.PATH)
	quit(code)

func _check_boot_layout() -> void:
	var locale := TranslationServer.get_locale()
	var scroll := current_scene.find_child("BootMenuScroll", true, false) as ScrollContainer
	var status := current_scene.get("_status") as Label
	var all_fit := scroll != null
	var all_translated := true
	current_scene.call("_fail", "CONNECT_TICKET_REQUIRED")
	for lang: String in ["ru", "en", "id", "tl", "zh_CN"]:
		TranslationServer.set_locale(lang)
		await frames(2)
		var bounds := (current_scene as Control).get_global_rect()
		for node_name: String in ["Open5v5", "OpenTraining", "OpenTrainingAcademy", "OpenMatch", "OpenStoryMatch", "OpenSettings"]:
			var button := current_scene.find_child(node_name, true, false) as Button
			all_fit = all_fit and button != null and bounds.encloses(button.get_global_rect())
		all_fit = all_fit and bounds.encloses(status.get_global_rect())
		all_translated = all_translated and tr("ACADEMY_TITLE") != "ACADEMY_TITLE"
	check(all_fit, "all menu buttons and status fit at 1280x720 in five locales")
	check(all_translated, "academy entry uses catalog translations in five locales")
	TranslationServer.set_locale(locale)
	if scroll == null:
		return
	var scale_mode := root.content_scale_mode
	root.content_scale_mode = Window.CONTENT_SCALE_MODE_DISABLED
	root.size = Vector2i(1280, 480)
	await frames(3)
	var bar := scroll.get_v_scroll_bar()
	var can_scroll := bar.visible and bar.max_value > bar.page
	scroll.scroll_vertical = ceili(bar.max_value)
	await frames(2)
	var settings := current_scene.find_child("OpenSettings", true, false) as Button
	check(can_scroll and scroll.get_global_rect().encloses(settings.get_global_rect()), "settings can be reached by scrolling on a shorter viewport")
	scroll.scroll_vertical = 0
	root.content_scale_mode = scale_mode


func _run() -> void:
	_confirmations()
	_left = "--left-handed" in OS.get_cmdline_user_args()
	_settings_existed = FileAccess.file_exists(ArenaPlayerSettings.PATH)
	_saved_settings = FileAccess.get_file_as_bytes(ArenaPlayerSettings.PATH) if _settings_existed else PackedByteArray()
	ArenaPlayerSettings.save_settings({"left_handed": _left, "auto_attack": false})
	root.size = Vector2i(1280, 720)
	change_scene_to_file("res://scenes/boot.tscn")
	await frames(3)
	await _check_boot_layout()
	root.size = Vector2i(1680, 720)
	await frames(3)
	check(current_scene.find_child("Open5v5", true, false) != null and current_scene.find_child("OpenTraining", true, false) != null, "normal modes still available")
	var entry := current_scene.find_child("OpenTrainingAcademy", true, false) as Button
	check(entry != null, "boot has separate academy entry")
	if entry == null:
		_finish(1)
		return
	ArenaClientConfig.player_hero = "ratibor"
	entry.pressed.emit()
	await frames(14)
	var world := current_scene
	var server := root.get_node_or_null("LocalServer") as ArenaGameServer
	check(server != null and server.practice() != null and server.lineup().size() == 2, "academy starts isolated local practice")
	if server == null:
		_finish(1)
		return
	var sim := server.practice()
	var p := world.get("_academy") as Progress
	var panel := world.find_child("AcademyPanel", true, false) as Control
	var joystick := world.get("_joystick") as ArenaJoystick
	var attack := world.get("_attack_button") as Button
	var skills: Array = world.get("_skill_buttons")
	check(joystick.left_handed == _left, "academy respects left-handed setting")
	check(not panel.get_global_rect().intersects(joystick.get_global_rect()) and not panel.get_global_rect().intersects(attack.get_global_rect()), "lesson panel clear of touch controls")
	check(sim.hero_cfg_of(ArenaPracticeSim.PLAYER).id == "iskra" and not sim.moving, "fixed Iskra and stationary dummy")
	var start := joystick.get_global_rect().get_center()
	touch(1, start, true)
	drag(1, start + Vector2.RIGHT * 82.0)
	await frames(16)
	touch(1, start + Vector2.RIGHT * 82.0, false)
	check(p.step == Progress.Step.ATTACK, "joystick touch moves into marker and advances")
	var at := attack.get_global_rect().get_center()
	touch(2, at, true)
	await frames(8)
	touch(2, at, false)
	check(p.step == Progress.Step.BOLT and sim.moving, "attack touch hits actual dummy and enables moving target")
	var skill := skills[0] as Button
	at = skill.get_global_rect().get_center()
	touch(3, at, true)
	drag(3, at + Vector2.UP * 130.0)
	await frames(2)
	var cancel := world.get("_cancel_aim") as Control
	check(cancel.visible and not panel.get_global_rect().intersects(cancel.get_global_rect()), "targeting cancel stays visible outside the lesson panel")
	touch(3, cancel.get_global_rect().get_center(), false)
	await frames(8)
	check(p.step == Progress.Step.BOLT and sim.get_skill_cd(ArenaPracticeSim.PLAYER, 0) <= 0.0, "canceling real aim does not cast or pass")
	touch(4, at, true)
	var wrong_way := Vector2.DOWN if world.get("_view3d") != null else Vector2.UP
	drag(4, at + wrong_way * 130.0)
	touch(4, at + wrong_way * 130.0, false)
	await frames(30)
	check(p.step == Progress.Step.BOLT and sim.get_skill_cd(ArenaPracticeSim.PLAYER, 0) > 0.0, "real bolt cast that misses does not pass")
	await frames(105)
	var hero_pos: Vector2 = sim.get_entity_view(ArenaPracticeSim.PLAYER).pos
	var dummy_pos: Vector2 = sim.get_entity_view(ArenaPracticeSim.DUMMY).pos
	# Aim ahead of the patrol for the projectile's short flight.
	var delta := dummy_pos - hero_pos
	var aim := delta.normalized() * 130.0
	if world.get("_view3d") != null:
		aim.y = -aim.y
	touch(5, at, true)
	drag(5, at + aim)
	touch(5, at + aim, false)
	await frames(18)
	check(p.step == Progress.Step.SUMMARY and p.results == [Progress.Result.COMPLETE, Progress.Result.COMPLETE, Progress.Result.COMPLETE], "aimed bolt hits moving target and all three are complete")
	if p.step != Progress.Step.SUMMARY:
		(panel.find_child("Skip", true, false) as Button).pressed.emit()
	(panel.find_child("Repeat", true, false) as Button).pressed.emit()
	await frames(10)
	p = world.get("_academy") as Progress
	check(p.step == Progress.Step.MOVE and p.results == [0, 0, 0] and not sim.moving, "Play again resets progress and restores stationary dummy")
	(panel.find_child("Skip", true, false) as Button).pressed.emit()
	check(p.step == Progress.Step.ATTACK and p.results[0] == Progress.Result.SKIPPED, "skip is not a successful attempt")
	(panel.find_child("Exit", true, false) as Button).pressed.emit()
	await frames(6)
	check(not is_instance_valid(world) and root.get_node_or_null("LocalServer") == null and root.get_node_or_null("NetLocalServer") == null and current_scene.find_child("OpenTrainingAcademy", true, false) != null, "exit frees course, handlers and local transport")
	check(ArenaClientConfig.player_hero == "ratibor" and not ArenaClientConfig.offline_5v5 and not ArenaClientConfig.training, "normal game configuration survives academy roundtrip")
	(current_scene.find_child("OpenTrainingAcademy", true, false) as Button).pressed.emit()
	await frames(9)
	world = current_scene
	p = world.get("_academy") as Progress
	check(p.step == Progress.Step.MOVE and p.results == [0, 0, 0], "re-entry starts without old progress")
	(world.get("_net") as ArenaNet).close_local()
	await frames(6)
	check((world.get("_academy_skip") as Button).disabled and p.step == Progress.Step.MOVE, "lost local connection disables progression")
	(world.get("_academy_exit") as Button).pressed.emit()
	await frames(4)
	_finish(0 if failed == 0 else 1)
