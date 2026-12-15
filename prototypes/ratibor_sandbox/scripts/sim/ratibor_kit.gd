class_name RatiborKit
extends RefCounted
## Набор умений Ратибора: перезарядки, счётчик ударов, пассивка. Цифры дизайна героя —
## в res://balance/sandbox.json (секция "ratibor"), загружаются при первом обращении к классу.

static var SPEAR_BASE: float
static var SPEAR_RATIO: float
static var DASH_BASE: float
static var DASH_RATIO: float

static var MAX_HP: float
static var ATTACK: float
static var MOVE_SPEED: float
static var BODY_RADIUS: float
static var ATTACK_RANGE: float
static var ATTACK_INTERVAL: float
static var ACQUIRE_RANGE: float
static var CONE_EVERY: int
static var CONE_HALF_ANGLE_DEG: float
static var CONE_RANGE: float
static var CONE_MULT: float

static var SPEAR_RANGE: float
static var SPEAR_SPEED: float
static var SPEAR_WIDTH: float
static var SPEAR_SLOW: float
static var SPEAR_SLOW_TIME: float

static var DASH_DISTANCE: float
static var DASH_TIME: float
static var DASH_STUN: float

static var ULT_RADIUS: float
static var ULT_DR: float
static var ULT_DR_TIME: float
static var ULT_TAUNT: float

static var PASSIVE_THRESHOLD: float
static var PASSIVE_SHIELD: float
static var PASSIVE_TIME: float
static var PASSIVE_CD: float

static var RESPAWN_TIME: float

const SKILL_SPEAR: int = 0
const SKILL_DASH: int = 1
const SKILL_ULT: int = 2
static var COOLDOWNS: Array[float] = []


static func _static_init() -> void:
	var c: Dictionary = SandboxBalance.section("ratibor")
	MAX_HP = SandboxBalance.num(c, "max_hp")
	ATTACK = SandboxBalance.num(c, "attack")
	MOVE_SPEED = SandboxBalance.num(c, "move_speed")
	BODY_RADIUS = SandboxBalance.num(c, "body_radius")
	ATTACK_RANGE = SandboxBalance.num(c, "attack_range")
	ACQUIRE_RANGE = SandboxBalance.num(c, "acquire_range")
	CONE_HALF_ANGLE_DEG = SandboxBalance.num(c, "cone_half_angle_deg")
	CONE_RANGE = SandboxBalance.num(c, "cone_range")
	CONE_MULT = SandboxBalance.num(c, "cone_mult")
	SPEAR_RANGE = SandboxBalance.num(c, "spear_range")
	SPEAR_SPEED = SandboxBalance.num(c, "spear_speed")
	SPEAR_WIDTH = SandboxBalance.num(c, "spear_width")
	SPEAR_SLOW = SandboxBalance.num(c, "spear_slow")
	SPEAR_SLOW_TIME = SandboxBalance.num(c, "spear_slow_time")
	DASH_DISTANCE = SandboxBalance.num(c, "dash_distance")
	DASH_TIME = SandboxBalance.num(c, "dash_time")
	DASH_STUN = SandboxBalance.num(c, "dash_stun")
	ULT_RADIUS = SandboxBalance.num(c, "ult_radius")
	ULT_DR = SandboxBalance.num(c, "ult_dr")
	ULT_DR_TIME = SandboxBalance.num(c, "ult_dr_time")
	ULT_TAUNT = SandboxBalance.num(c, "ult_taunt")
	PASSIVE_THRESHOLD = SandboxBalance.num(c, "passive_threshold")
	PASSIVE_SHIELD = SandboxBalance.num(c, "passive_shield")
	PASSIVE_TIME = SandboxBalance.num(c, "passive_time")
	PASSIVE_CD = SandboxBalance.num(c, "passive_cd")
	RESPAWN_TIME = SandboxBalance.num(c, "respawn_time")
	CONE_EVERY = int(SandboxBalance.num(c, "cone_every"))
	ATTACK_INTERVAL = 1.0 / maxf(0.001, SandboxBalance.num(c, "attacks_per_sec"))
	SPEAR_BASE = SandboxBalance.num(c, "spear_base")
	SPEAR_RATIO = SandboxBalance.num(c, "spear_ratio")
	DASH_BASE = SandboxBalance.num(c, "dash_base")
	DASH_RATIO = SandboxBalance.num(c, "dash_ratio")
	COOLDOWNS.clear()
	for v: Variant in c.get("cooldowns", []):
		COOLDOWNS.append(float(v))


var state: UnitState = UnitState.new(MAX_HP)
var cd_left: Array[float] = [0.0, 0.0, 0.0]
var attack_timer: float = 0.0
var hit_count: int = 0
var passive_cd: float = 0.0
var respawn_timer: float = 0.0
## true в том шаге, где герой возродился после смерти.
var respawned: bool = false


static func spear_damage() -> float:
	return SPEAR_BASE + SPEAR_RATIO * ATTACK


static func dash_damage() -> float:
	return DASH_BASE + DASH_RATIO * ATTACK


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
