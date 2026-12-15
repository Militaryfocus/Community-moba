class_name UnitState
extends RefCounted
## Боевое состояние юнита: HP, щит, снижение урона, замедление, оглушение.
## Чистая логика без узлов сцены.

var max_hp: float
var hp: float
var shield: float = 0.0
var shield_time: float = 0.0
var damage_reduction: float = 0.0
var dr_time: float = 0.0
var slow: float = 0.0
var slow_time: float = 0.0
var stun_time: float = 0.0
var taunt_time: float = 0.0


func _init(p_max_hp: float) -> void:
	max_hp = p_max_hp
	hp = p_max_hp


func reset() -> void:
	hp = max_hp
	shield = 0.0
	shield_time = 0.0
	damage_reduction = 0.0
	dr_time = 0.0
	slow = 0.0
	slow_time = 0.0
	stun_time = 0.0
	taunt_time = 0.0


func is_dead() -> bool:
	return hp <= 0.0


func is_stunned() -> bool:
	return stun_time > 0.0


func hp_ratio() -> float:
	return hp / max_hp


## Наносит урон с учётом снижения урона и щита. Возвращает урон после снижения,
## включая часть, поглощённую щитом (её и показывает всплывающая цифра).
func take_damage(amount: float) -> float:
	if is_dead():
		return 0.0
	var dmg: float = amount
	if dr_time > 0.0:
		dmg *= 1.0 - damage_reduction
	var absorbed: float = minf(shield, dmg)
	shield -= absorbed
	hp = maxf(0.0, hp - (dmg - absorbed))
	return dmg


func apply_shield(amount: float, duration: float) -> void:
	shield = maxf(shield, amount)
	shield_time = duration


func apply_damage_reduction(value: float, duration: float) -> void:
	damage_reduction = value
	dr_time = duration


func apply_slow(value: float, duration: float) -> void:
	slow = maxf(slow, value) if slow_time > 0.0 else value
	slow_time = maxf(slow_time, duration)


func apply_stun(duration: float) -> void:
	stun_time = maxf(stun_time, duration)


func apply_taunt(duration: float) -> void:
	taunt_time = maxf(taunt_time, duration)


func tick(dt: float) -> void:
	shield_time = maxf(0.0, shield_time - dt)
	if shield_time <= 0.0:
		shield = 0.0
	dr_time = maxf(0.0, dr_time - dt)
	slow_time = maxf(0.0, slow_time - dt)
	stun_time = maxf(0.0, stun_time - dt)
	taunt_time = maxf(0.0, taunt_time - dt)
