class_name ArenaHeroAvatar
extends Node3D
## Visual only. Play confirmed casts/attacks, not local button presses.
const IDLE: StringName = &"idle"
const RUN: StringName = &"run"
const HIT: StringName = &"hit"
const DEATH: StringName = &"death"

var _model_scene: PackedScene
var _model_id: String
var _actions: Array[StringName] = []
var _player: AnimationPlayer
var _moving: bool
var _alive: bool = true
var _action: StringName
var _last_pos: Vector3
var _has_pos: bool
var _last_cue: int = 0


func configure(model_id: String, scene: PackedScene, actions: Array[StringName]) -> void:
	_model_id = model_id
	_model_scene = scene
	_actions.assign(actions)


func _ready() -> void:
	if _model_scene == null:
		return
	var model := _model_scene.instantiate() as Node3D
	if model == null:
		push_warning("Hero model isn't a 3D scene: %s" % _model_id)
		return
	# The GLB looks along +Z; battle entities face local -Z.
	model.rotation.y = PI
	add_child(model)
	_player = model.find_child("AnimationPlayer", true, false) as AnimationPlayer
	if not has_clips(_player, _actions):
		push_warning("Hero %s animation rig is incomplete; using a static model." % _model_id)
		if _player != null:
			_player.stop()
		_player = null
		return
	for motion: StringName in [IDLE, RUN]:
		_player.get_animation(motion).loop_mode = Animation.LOOP_LINEAR
	_player.animation_finished.connect(_finished)
	_player.play(IDLE)


static func has_clips(player: AnimationPlayer, actions: Array[StringName]) -> bool:
	if player == null or actions.size() != ArenaConstants.SKILL_COUNT + 1:
		return false
	for clip: StringName in actions + [IDLE, RUN, HIT, DEATH]:
		if not player.has_animation(clip):
			return false
	return true


func last_cue() -> int:
	return _last_cue


func _finished(clip: StringName) -> void:
	if clip == _action and _alive:
		_action = &""
		_player.play(RUN if _moving else IDLE)


func animate(at: Vector3, alive_now: bool, delta: float, cue: int, seq: int, hit: bool) -> bool:
	if _player == null:
		return alive_now
	var was_observed: bool = _has_pos
	# Presentation-only speed dead zone: prevents jitter during interpolation corrections.
	var displacement: float = _last_pos.distance_to(at) if _has_pos else 0.0
	_moving = displacement > delta * 0.15 and displacement < 2.0
	_last_pos = at
	_has_pos = true
	if not alive_now:
		if _alive and was_observed:
			_action = DEATH
			_player.play(DEATH)
		_alive = false
		return was_observed and _player.is_playing() and _player.current_animation == DEATH
	if not _alive or not was_observed:
		_action = &""
		_player.play(IDLE)
	_alive = true
	if cue >= ArenaSoundWire.ATTACK and cue < ArenaSoundWire.DEATH and seq > _last_cue:
		_last_cue = seq
		_play(_actions[cue - ArenaSoundWire.ATTACK])
	elif hit and _action.is_empty():
		_play(HIT)
	elif _action.is_empty():
		var walk: StringName = RUN if _moving else IDLE
		if _player.current_animation != walk:
			_player.play(walk, 0.10)
	return true


func reset_visibility() -> void:
	# A hero hidden by brush does not reappear half-way through an old action.
	_has_pos = false
	_action = &""
	if _player != null:
		_player.pause()


func _play(clip: StringName) -> void:
	_action = clip
	_player.stop(true)
	_player.play(clip, 0.06)
