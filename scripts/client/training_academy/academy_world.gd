extends "res://scripts/client/world.gd"

const Text = preload("res://data/translations/academy/academy_text.gd")
const Progress = preload("res://scripts/client/training_academy/progress.gd")
const RESULT_KEYS := ["move_result", "attack_result", "bolt_result"]

var _academy := Progress.new()
var _academy_label: Label
var _academy_repeat: Button
var _academy_skip: Button
var _academy_exit: Button
var _academy_marker: Control
var _academy_start := Vector2.ZERO
var _academy_dummy := Vector2.ZERO
var _academy_started := false
var _academy_ready := false
var _academy_reset_tick := -1
var _previous_config: Dictionary

func _ready() -> void:
	_previous_config = {
		"story": ArenaClientConfig.story_mode,
		"offline": ArenaClientConfig.offline_5v5,
		"training": ArenaClientConfig.training,
		"hero": ArenaClientConfig.player_hero,
	}
	ArenaClientConfig.consume_story_mode()
	ArenaClientConfig.offline_5v5 = true
	ArenaClientConfig.training = true
	ArenaClientConfig.player_hero = "iskra"
	super._ready()
	_auto_toggle.hide() # Use the saved preference; do not write it from the course.
	_build_academy_hud()

func _exit_tree() -> void:
	if _previous_config.is_empty():
		return
	ArenaClientConfig.story_mode = bool(_previous_config.story)
	ArenaClientConfig.offline_5v5 = bool(_previous_config.offline)
	ArenaClientConfig.training = bool(_previous_config.training)
	ArenaClientConfig.player_hero = str(_previous_config.hero)

# Replace the sandbox's free-play tools (change hero, practice shortcuts)
# only in this inherited scene. The normal Training entry is unchanged.
func _build_training_panel() -> void:
	pass

func _build_academy_hud() -> void:
	_academy_marker = Control.new()
	_academy_marker.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_academy_marker.draw.connect(_draw_academy_marker)
	_hud_root.add_child(_academy_marker)
	_academy_marker.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)

	var panel := PanelContainer.new()
	panel.name = "AcademyPanel"
	_hud_root.add_child(panel)
	panel.set_anchors_preset(Control.PRESET_CENTER_TOP)
	panel.offset_left = -258.0
	panel.offset_right = 258.0
	panel.offset_top = 82.0
	panel.mouse_filter = Control.MOUSE_FILTER_IGNORE
	var box := VBoxContainer.new()
	box.mouse_filter = Control.MOUSE_FILTER_IGNORE
	panel.add_child(box)
	_academy_label = Label.new()
	_academy_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	_academy_label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_academy_label.mouse_filter = Control.MOUSE_FILTER_IGNORE
	box.add_child(_academy_label)

	var buttons := HBoxContainer.new()
	buttons.alignment = BoxContainer.ALIGNMENT_CENTER
	buttons.mouse_filter = Control.MOUSE_FILTER_IGNORE
	box.add_child(buttons)
	_academy_repeat = _academy_button(buttons, "repeat", _repeat_academy_step)
	_academy_skip = _academy_button(buttons, "skip", _advance_academy.bind(Progress.Result.SKIPPED))
	_academy_exit = _academy_button(buttons, "exit", _return_to_lobby)
	_refresh_academy_hud()

func _academy_button(parent: Control, key: String, action: Callable) -> Button:
	var button := Button.new()
	button.name = key.capitalize()
	button.text = Text.get_text(key)
	button.custom_minimum_size = Vector2(106.0, 44.0)
	button.focus_mode = Control.FOCUS_NONE
	button.pressed.connect(action)
	parent.add_child(button)
	return button

func _process(delta: float) -> void:
	super._process(delta)
	if _leaving or not is_instance_valid(_client) or not _offline or not _training:
		return
	if not _academy_connected():
		if _academy_ready or _academy_label.text != Text.get_text("lost"):
			_academy_ready = false
			_refresh_academy_hud(true)
		_academy_marker.hide()
		return
	var snap := _client.last_snapshot()
	if snap.is_empty() or _client.entity_id() != ArenaPracticeSim.PLAYER:
		return
	var hero := _academy_entity(snap, ArenaPracticeSim.PLAYER)
	if hero.is_empty():
		return
	if not _academy_started:
		var dummy := _academy_entity(snap, ArenaPracticeSim.DUMMY)
		if dummy.is_empty():
			return
		if int(snap.tick) <= _academy_reset_tick:
			return
		if _academy_reset_tick < 0:
			_academy_start = Vector2(hero.pos)
			_academy_dummy = Vector2(dummy.pos)
		_academy_started = true
		_academy_ready = true
		_academy.begin(snap, hero)
		_refresh_academy_hud()
	if _academy.observe(snap, hero, true):
		_advance_academy(Progress.Result.COMPLETE)
	if _academy.step == Progress.Step.ATTACK:
		_refresh_academy_attack_hint()
	_academy_marker.queue_redraw()

func _academy_connected() -> bool:
	return is_instance_valid(_client) and not _client.is_lost() \
		and is_instance_valid(_net) and _net._peer() == _local_server_net \
		and is_instance_valid(_local_server) and is_instance_valid(_local_server.practice())

func _academy_entity(snapshot: Dictionary, entity_id: int) -> Dictionary:
	for entity: Dictionary in snapshot.get("entities", []):
		if int(entity.id) == entity_id:
			return entity
	return {}

func _repeat_academy_step() -> void:
	if not _academy_ready or not _academy_connected():
		return
	var sim := _local_server.practice()
	if _academy.step == Progress.Step.SUMMARY:
		_academy = Progress.new()
	if _academy.step == Progress.Step.MOVE:
		sim.debug_place(ArenaPracticeSim.PLAYER, _academy_start)
		sim.moving = false
		sim.debug_place(ArenaPracticeSim.DUMMY, _academy_dummy)
		# Wait for the teleported position to appear in an authoritative snapshot.
		_academy_reset_tick = int(_client.last_snapshot().tick)
		_academy_started = false
		_academy_ready = false
	else:
		_prepare_academy_step()
	_refresh_academy_hud()

func _advance_academy(result: Progress.Result) -> void:
	if not _academy_ready or not _academy_connected() or _academy.step == Progress.Step.SUMMARY:
		return
	_academy.advance(result)
	_prepare_academy_step()
	_refresh_academy_hud()

func _prepare_academy_step() -> void:
	if _academy.step == Progress.Step.SUMMARY:
		return
	var snap := _client.last_snapshot()
	var hero := _academy_entity(snap, ArenaPracticeSim.PLAYER)
	var sim := _local_server.practice()
	if _academy.step == Progress.Step.BOLT:
		sim.place_moving_dummy(Vector2(hero.pos), Progress.RULES.dummy_forward)
	else:
		sim.moving = false
		sim.debug_place(ArenaPracticeSim.DUMMY, _academy_dummy)
	_academy.begin(snap, hero)

func _refresh_academy_attack_hint() -> void:
	var hint: String = Text.get_text("auto" if _auto_toggle.button_pressed else "attack")
	if _academy_label.text != hint:
		_academy_label.text = hint

func _refresh_academy_hud(lost := false) -> void:
	var summary := _academy.step == Progress.Step.SUMMARY
	_academy_repeat.disabled = not _academy_ready
	_academy_skip.disabled = not _academy_ready
	_academy_skip.visible = not summary
	_academy_repeat.text = Text.get_text("again" if summary else "repeat")
	_academy_exit.text = Text.get_text("menu" if summary else "exit")
	_academy_marker.visible = _academy_ready and _academy.step == Progress.Step.MOVE
	if not _academy_ready:
		_academy_label.text = Text.get_text("lost" if lost else "loading")
	elif summary:
		var lines := PackedStringArray([Text.get_text("summary")])
		for i: int in RESULT_KEYS.size():
			var state := "done" if _academy.results[i] == Progress.Result.COMPLETE else "skipped"
			lines.append("%s: %s" % [Text.get_text(RESULT_KEYS[i]), Text.get_text(state)])
		_academy_label.text = "\n".join(lines)
	elif _academy.step == Progress.Step.ATTACK:
		_refresh_academy_attack_hint()
	else:
		_academy_label.text = Text.get_text("move" if _academy.step == Progress.Step.MOVE else "bolt")

func _draw_academy_marker() -> void:
	if not _academy_marker.visible:
		return
	var points := PackedVector2Array()
	var canvas_inverse := _academy_marker.get_global_transform_with_canvas().affine_inverse()
	for i: int in range(49):
		var pos := _academy.marker + Vector2.from_angle(TAU * float(i) / 48.0) * Progress.RULES.marker_radius
		points.append(canvas_inverse * _aim_pixel(pos))
	_academy_marker.draw_polyline(points, Color("#1c1510"), 7.0, true)
	_academy_marker.draw_polyline(points, Color("#ffd978"), 3.0, true)
