class_name RatiborKit
extends RefCounted
## Набор умений Ратибора: цифры из дизайна героя, перезарядки, счётчик ударов, пассивка.

const MAX_HP: float = 2600.0
const ATTACK: float = 115.0
const MOVE_SPEED: float = 5.0
const BODY_RADIUS: float = 0.45
const ATTACK_RANGE: float = 1.8
const ATTACK_INTERVAL: float = 1.0 / 0.9
const ACQUIRE_RANGE: float = 7.0
const CONE_EVERY: int = 4
const CONE_HALF_ANGLE_DEG: float = 60.0
const CONE_RANGE: float = 2.0
const CONE_MULT: float = 1.2

const SPEAR_RANGE: float = 9.0
const SPEAR_SPEED: float = 20.0
const SPEAR_WIDTH: float = 0.8
const SPEAR_SLOW: float = 0.3
const SPEAR_SLOW_TIME: float = 1.5

const DASH_DISTANCE: float = 5.0
const DASH_TIME: float = 0.25
const DASH_STUN: float = 0.75

const ULT_RADIUS: float = 4.0
const ULT_DR: float = 0.35
const ULT_DR_TIME: float = 4.0
const ULT_TAUNT: float = 1.25

const PASSIVE_THRESHOLD: float = 0.4
const PASSIVE_SHIELD: float = 0.12
const PASSIVE_TIME: float = 4.0
const PASSIVE_CD: float = 30.0

const RESPAWN_TIME: float = 3.0

const SKILL_SPEAR: int = 0
const SKILL_DASH: int = 1
const SKILL_ULT: int = 2
const COOLDOWNS: Array[float] = [7.0, 11.0, 50.0]

var state: UnitState = UnitState.new(MAX_HP)
var cd_left: Array[float] = [0.0, 0.0, 0.0]
var attack_timer: float = 0.0
var hit_count: int = 0
var passive_cd: float = 0.0
var respawn_timer: float = 0.0
## true в том шаге, где герой возродился после смерти.
var respawned: bool = false


static func spear_damage() -> float:
	return 180.0 + 0.7 * ATTACK


static func dash_damage() -> float:
	return 140.0 + 0.5 * ATTACK


func reset() -> void:
	state.reset()
	cd_left = [0.0, 0.0, 0.0]
	attack_timer = 0.0
	hit_count = 0
	passive_cd = 0.0
	respawn_timer = 0.0


## Шаг симуляции. Возвращает true, если в этом шаге сработала пассивка.
## Отсчёт возрождения тоже здесь: после смерти через RESPAWN_TIME — reset() и respawned = true.
func tick(dt: float) -> bool:
	respawned = false
	state.tick(dt)
	for i: int in cd_left.size():
		cd_left[i] = maxf(0.0, cd_left[i] - dt)
	attack_timer = maxf(0.0, attack_timer - dt)
	passive_cd = maxf(0.0, passive_cd - dt)
	if state.is_dead():
		if respawn_timer <= 0.0:
			respawn_timer = RESPAWN_TIME
		respawn_timer -= dt
		if respawn_timer <= 0.0:
			reset()
			respawned = true
		return false
	if passive_cd <= 0.0 and state.hp < state.max_hp * PASSIVE_THRESHOLD:
		state.apply_shield(state.max_hp * PASSIVE_SHIELD, PASSIVE_TIME)
		passive_cd = PASSIVE_CD
		return true
	return false


func can_act() -> bool:
	return not state.is_dead() and not state.is_stunned()


func can_cast(skill: int) -> bool:
	return can_act() and cd_left[skill] <= 0.0


func start_cooldown(skill: int) -> void:
	cd_left[skill] = COOLDOWNS[skill]


func cooldown_ratio(skill: int) -> float:
	return cd_left[skill] / COOLDOWNS[skill]


## Пытается ударить. Возвращает 0, если удар ещё не готов, иначе множитель урона
## (1.2 для каждого 4-го удара конусом).
func try_basic_attack() -> float:
	if attack_timer > 0.0 or not can_act():
		return 0.0
	attack_timer = ATTACK_INTERVAL
	hit_count += 1
	return CONE_MULT if hit_count % CONE_EVERY == 0 else 1.0
