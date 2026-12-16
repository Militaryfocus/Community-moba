class_name ArenaRatiborAvatar
extends Node3D
## Visual only. Play confirmed casts/attacks, not local button presses.
const MODEL: PackedScene = preload("res://assets/hero_models/ratibor/ratibor.glb")
const ACTIONS: Array[StringName] = [&"attack", &"spear_throw", &"shield_dash", &"warcry"]
const IDLE: StringName = &"idle"
const RUN: StringName = &"run"
const HIT: StringName = &"hit"
const DEATH: StringName = &"death"

var _player: AnimationPlayer
var _moving: bool
var _alive: bool = true
var _action: StringName
var _last_pos: Vector3
var _has_pos: bool
var _last_cue: int = 0


func _ready() -> void:
	var model: Node3D = MODEL.instantiate()
	# The GLB looks along +Z; battle entities face local -Z.
	model.rotation.y = PI
	add_child(model)
	_player = model.find_child("AnimationPlayer", true, false) as AnimationPlayer
	for motion: StringName in [IDLE, RUN]:
		_player.get_animation(motion).loop_mode = Animation.LOOP_LINEAR
	_player.animation_finished.connect(_finished)
	_player.play(IDLE)


func _finished(clip: StringName) -> void:
	if clip == _action and _alive:
		_action = &""
		_player.play(RUN if _moving else IDLE)


func animate(at: Vector3, alive_now: bool, delta: float, cue: int, seq: int, hit: bool) -> bool:
	# Presentation-only speed dead zone: prevents jitter during interpolation corrections.
	var displacement: float = _last_pos.distance_to(at) if _has_pos else 0.0
	_moving = displacement > delta * 0.15 and displacement < 2.0
	_last_pos = at
	_has_pos = true
	if not alive_now:
		if _alive:
			_action = DEATH
			_player.play(DEATH)
		_alive = false
		return _player.is_playing() and _player.current_animation == DEATH
	if not _alive:
		_action = &""
		_player.play(IDLE)
	_alive = true
	if cue >= ArenaSoundWire.ATTACK and cue < ArenaSoundWire.DEATH and seq > _last_cue:
		_last_cue = seq
		var candidate: StringName = ACTIONS[cue - ArenaSoundWire.ATTACK]
		# A basic attack does not erase the stronger skill motion just started.
		if candidate != ACTIONS[0] or _action in [&"", HIT, ACTIONS[0]]:
			_play(candidate)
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
	_alive = true
	_player.play(IDLE)


func _play(clip: StringName) -> void:
	_action = clip
	_player.stop(true)
	_player.play(clip, 0.06)
