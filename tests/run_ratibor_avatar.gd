extends SceneTree

var failures: int
var checks: int

func _initialize() -> void:
	_run.call_deferred()

func _check(value: bool, label: String) -> void:
	checks += 1
	print(("PASS: " if value else "FAIL: ") + label)
	if not value:
		failures += 1

func _run() -> void:
	var model := ArenaRatiborAvatar.new()
	root.add_child(model)
	for clip: StringName in [&"idle", &"run", &"attack", &"spear_throw", &"shield_dash", &"warcry", &"hit", &"death"]:
		_check(model._player.has_animation(clip) and model._player.get_animation(clip).get_track_count() > 0, "imported bone motion %s" % clip)
	model.animate(Vector3.ZERO, true, 0.016, 0, 0, false)
	model.animate(Vector3(0, 0, 0.08), true, 0.016, 0, 0, false)
	_check(model._player.current_animation == &"run", "actual displacement starts running")
	model.animate(Vector3.ZERO, true, 0.016, 1, 21, false)
	_check(model._player.current_animation == &"attack", "confirmed basic attack")
	for cue: int in [2, 3, 4]:
		model.animate(Vector3.ZERO, true, 0.016, cue, 21 + cue, false)
		_check(model._player.current_animation == ArenaRatiborAvatar.ACTIONS[cue - 1], "confirmed skill %d" % (cue - 1))
	model._player.advance(0.5)
	var before: float = model._player.current_animation_position
	model.animate(Vector3.ZERO, true, 0.016, 4, 25, false)
	_check(before > 0.4 and is_equal_approx(model._player.current_animation_position, before), "repeated event does not restart motion")
	_check(model.animate(Vector3.ZERO, false, 0.016, 0, 0, false) and model._player.current_animation == &"death", "death interrupts and remains visible")
	model._player.advance(3.0)
	_check(not model.animate(Vector3.ZERO, false, 0.016, 0, 0, false), "fallen model hides after clip")
	model.animate(Vector3.ZERO, true, 0.016, 0, 0, false)
	_check(model._player.current_animation == &"idle", "respawn resets body to idle")
	model.animate(Vector3.ZERO, true, 0.016, 0, 0, true)
	_check(model._player.current_animation == &"hit", "damage cue triggers flinch")
	_check(not ArenaRatiborAvatar.clips_valid(null), "missing player is safe")
	var incomplete := AnimationPlayer.new()
	_check(not ArenaRatiborAvatar.clips_valid(incomplete), "missing clips are detected")
	incomplete.free()
	model.animate(Vector3.ZERO, true, 0.016, ArenaSoundWire.ATTACK + 3, 26, false)
	var view := ArenaBattleView3D.new()
	view._ratibor_avatars[1] = model
	view._collect_avatar_cues([
		{"actor": 1, "cue": ArenaSoundWire.ATTACK, "seq": 28},
		{"actor": 1, "cue": ArenaSoundWire.ATTACK + 3, "seq": 27},
		{"actor": 2, "cue": ArenaSoundWire.ATTACK, "seq": 29}])
	var newest: Vector2i = view._avatar_cues.get(1, Vector2i.ZERO)
	_check(newest == Vector2i(ArenaSoundWire.ATTACK, 28) and view._avatar_cues.size() == 1, "newest cue wins and other actors are ignored")
	model.animate(Vector3.ZERO, true, 0.016, newest.x, newest.y, false)
	_check(model._player.current_animation == &"attack", "newer attack replaces older skill")
	model.reset_visibility()
	_check(not model._player.is_playing(), "fog pauses animation")
	_check(not model.animate(Vector3.ZERO, false, 0.016, 0, 0, false), "death in fog never replays on reveal")
	model.animate(Vector3.ZERO, true, 0.016, 0, 0, false)
	_check(model._player.current_animation == &"idle" and model._player.is_playing(), "visible again restores idle")
	view.free()
	model.queue_free()
	await process_frame
	print("RATIBOR AVATAR %d/%d" % [checks - failures, checks])
	quit(0 if failures == 0 else 1)
