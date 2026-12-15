class_name DummySim
extends RefCounted
## Тренировочный манекен: слабая атака по герою рядом и возрождение. Числа — в
## res://balance/sandbox.json (секция "dummy").

static var MAX_HP: float
static var BODY_RADIUS: float
static var ATTACK_DAMAGE: float
static var ATTACK_INTERVAL: float
static var ATTACK_RANGE: float
static var RESPAWN_TIME: float


static func _static_init() -> void:
	var c: Dictionary = SandboxBalance.section("dummy")
	MAX_HP = SandboxBalance.num(c, "max_hp")
	BODY_RADIUS = SandboxBalance.num(c, "body_radius")
	ATTACK_DAMAGE = SandboxBalance.num(c, "attack_damage")
	ATTACK_INTERVAL = SandboxBalance.num(c, "attack_interval")
	ATTACK_RANGE = SandboxBalance.num(c, "attack_range")
	RESPAWN_TIME = SandboxBalance.num(c, "respawn_time")


var state: UnitState = UnitState.new(MAX_HP)
var attack_timer: float = ATTACK_INTERVAL
var respawn_timer: float = 0.0


func reset() -> void:
	state.reset()
	attack_timer = ATTACK_INTERVAL
	respawn_timer = 0.0


## Урон по манекену. Возвращает итоговый урон; при смерти запускает таймер возрождения.
func damage(amount: float) -> float:
	var was_alive: bool = not state.is_dead()
	var dealt: float = state.take_damage(amount)
	if was_alive and state.is_dead():
		respawn_timer = RESPAWN_TIME
	return dealt


## Шаг симуляции. edge_distance — расстояние до героя между краями тел.
## Возвращает урон, который манекен нанёс герою в этом шаге (0 — не бил).
func tick(dt: float, edge_distance: float, hero_alive: bool) -> float:
	state.tick(dt)
	if state.is_dead():
		respawn_timer -= dt
		if respawn_timer <= 0.0:
			reset()
		return 0.0
	if state.is_stunned():
		return 0.0
	attack_timer = maxf(0.0, attack_timer - dt)
	if hero_alive and edge_distance <= ATTACK_RANGE and attack_timer <= 0.0:
		attack_timer = ATTACK_INTERVAL
		return ATTACK_DAMAGE
	return 0.0
