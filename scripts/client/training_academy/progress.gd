extends RefCounted

enum Step { MOVE, ATTACK, BOLT, SUMMARY }
enum Result { PENDING, COMPLETE, SKIPPED }
const RULES = preload("res://scenes/training_academy/lessons.tres")

var step := Step.MOVE
var results := [Result.PENDING, Result.PENDING, Result.PENDING]
var marker := Vector2.ZERO
var _tick := -1
var _sound_seq := 0
var _hit_seq := 0
var _bolt_until := -1
var _attack_until := -1
var _active := false

func begin(snap: Dictionary, hero: Dictionary) -> void:
	if snap.is_empty() or hero.is_empty():
		_active = false
		return
	_tick = int(snap.tick)
	remember_sequences(snap)
	_bolt_until = -1
	_attack_until = -1
	_active = true
	if step == Step.MOVE:
		marker = Vector2(hero.pos) + RULES.marker_offset

func remember_sequences(snap: Dictionary) -> void:
	for event: Dictionary in snap.get("sound_events", []):
		_sound_seq = maxi(_sound_seq, int(event.seq))
	for event: Dictionary in snap.get("combat_events", []):
		_hit_seq = maxi(_hit_seq, int(event.seq))

func advance(result: Result) -> void:
	if step == Step.SUMMARY:
		return
	results[step] = result
	step = (int(step) + 1) as Step
	_active = false

func observe(snap: Dictionary, hero: Dictionary, connected: bool) -> bool:
	var tick := int(snap.get("tick", -1))
	if not connected or not _active or step == Step.SUMMARY or tick <= _tick or hero.is_empty():
		return false
	_tick = tick
	for event: Dictionary in snap.get("sound_events", []):
		if int(event.seq) <= _sound_seq or int(event.actor) != ArenaPracticeSim.PLAYER:
			continue
		# Attack's shown target is part of the server snapshot and rules out
		# pairing it with unrelated, untagged damage. Give readout one extra
		# snapshot to flush independently of the attack cue.
		if int(event.cue) == ArenaSoundWire.ATTACK and int(hero.get("target", 0)) == ArenaPracticeSim.DUMMY:
			_attack_until = tick + ArenaConstants.SNAPSHOT_EVERY_TICKS
		elif int(event.cue) == ArenaSoundWire.SKILL:
			_bolt_until = tick + RULES.bolt_confirmation_ticks
	var hit := false
	var bolt_effect := ArenaImpactStyle.effect_id("SKILL_BOLT_NAME")
	for event: Dictionary in snap.get("combat_events", []):
		if int(event.seq) <= _hit_seq or int(event.target) != ArenaPracticeSim.DUMMY or bool(event.heal) or float(event.amount) <= 0.0:
			continue
		var effect := int(event.get("effect", -1))
		if step == Step.ATTACK and tick <= _attack_until and effect == 0:
			hit = true
		# This sandbox has exactly one Iskra, the dummy cannot deal damage,
		# and only her first skill has this impact ID. Its projectile flight
		# is shorter than its cooldown. No cooldown prediction or user tap
		# is accepted as evidence.
		elif step == Step.BOLT and tick <= _bolt_until and bolt_effect > 0 and effect == bolt_effect:
			hit = true
	remember_sequences(snap)
	if not bool(hero.get("alive", false)):
		return false
	return Vector2(hero.pos).distance_to(marker) <= RULES.marker_radius if step == Step.MOVE else hit
