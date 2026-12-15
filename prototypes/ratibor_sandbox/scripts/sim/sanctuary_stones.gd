class_name SanctuaryStones
extends RefCounted
## Provisional tuning for the local practice scene, not an online economy.
const EFFECT_RADIUS: float = 2.50
const HEAL_HP_SEC: float = 44.0
const QUICK_MULT: float = 1.20
const QUICK_SEC: float = 40.0

var speed_left: float = 0.0
var _speed_inside: bool = false


func reset() -> void:
	speed_left = 0.0
	_speed_inside = false


## Hero position and stone positions use the same world axes.
func tick(dt: float, hero: Vector3, heal: Vector3, speed: Vector3, state: UnitState) -> bool:
	if state.is_dead():
		reset()
		return false
	speed_left = maxf(0.0, speed_left - dt)
	if _distance_sq(hero, heal) <= EFFECT_RADIUS * EFFECT_RADIUS:
		state.hp = minf(state.max_hp, state.hp + HEAL_HP_SEC * dt)
	var inside: bool = _distance_sq(hero, speed) <= EFFECT_RADIUS * EFFECT_RADIUS
	var activated: bool = inside and not _speed_inside and speed_left <= 0.0
	if activated:
		speed_left = QUICK_SEC
	_speed_inside = inside
	return activated


func _distance_sq(a: Vector3, b: Vector3) -> float:
	return Vector2(a.x - b.x, a.z - b.z).length_squared()
