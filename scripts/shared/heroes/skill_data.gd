class_name SkillData
extends Resource

## Данные одного умения или пассивки героя. Общие для клиента и сервера (scripts/shared).
## Числа баланса лежат в data/heroes/*.tres, тексты — по ключам перевода (name_key).
## Длительности хранятся в секундах; для детерминированной симуляции 30 Гц есть
## помощники *_ticks(), которые переводят секунды в целые тики.

enum Kind {
	PASSIVE,
	LINE_SKILLSHOT,
	DASH,
	AOE_SELF,
	BASIC_ENHANCE,
}

enum CcType {
	NONE,
	SLOW,
	STUN,
	TAUNT,
}

@export var id: String = ""
@export var name_key: String = ""
@export var kind: Kind = Kind.PASSIVE

@export_group("Геометрия")
## Дальность применения или длина рывка, м.
@export var range_m: float = 0.0
## Ширина линии (для LINE_SKILLSHOT), м.
@export var width_m: float = 0.0
## Радиус области или снаряда, м.
@export var radius_m: float = 0.0
## Скорость снаряда или рывка, м/с.
@export var speed_mps: float = 0.0

@export_group("Урон")
## Базовый урон на 1-м уровне умения.
@export var base_damage: float = 0.0
## Прирост базового урона за каждый следующий уровень умения.
@export var damage_per_level: float = 0.0
## Доля физической атаки в уроне (0.7 = 70%).
@export var ad_ratio: float = 0.0

@export_group("Перезарядка и уровни")
## Перезарядка на 1-м уровне умения, с.
@export var cooldown_s: float = 0.0
## Изменение перезарядки за каждый следующий уровень умения, с (обычно отрицательное).
@export var cooldown_per_level: float = 0.0
@export var max_level: int = 1
## Уровень героя, с которого умение доступно.
@export var unlock_level: int = 1

@export_group("Контроль")
@export var cc_type: CcType = CcType.NONE
@export var cc_duration_s: float = 0.0
## Сила контроля: доля замедления для SLOW (0.3 = 30%).
@export var cc_value: float = 0.0

## Дополнительные параметры конкретного умения (доли, пороги, флаги).
@export var extra: Dictionary = {}

const DEFAULT_TICK_HZ: int = 30


static func seconds_to_ticks(seconds: float, tick_hz: int = DEFAULT_TICK_HZ) -> int:
	if seconds <= 0.0 or tick_hz <= 0:
		return 0
	return int(round(seconds * float(tick_hz)))


## Уровень умения, ограниченный диапазоном 1..max_level.
func clamp_level(level: int) -> int:
	return clampi(level, 1, maxi(1, max_level))


func cooldown_at_level(level: int) -> float:
	return maxf(0.0, cooldown_s + cooldown_per_level * float(clamp_level(level) - 1))


func cooldown_ticks(level: int, tick_hz: int = DEFAULT_TICK_HZ) -> int:
	return seconds_to_ticks(cooldown_at_level(level), tick_hz)


func base_damage_at_level(level: int) -> float:
	return base_damage + damage_per_level * float(clamp_level(level) - 1)


## Полный урон: базовый урон уровня + ad_ratio * физическая атака.
func damage_at_level(level: int, attack_damage: float) -> float:
	return base_damage_at_level(level) + ad_ratio * attack_damage


func cc_duration_ticks(tick_hz: int = DEFAULT_TICK_HZ) -> int:
	return seconds_to_ticks(cc_duration_s, tick_hz)


func extra_float(key: String, default_value: float = 0.0) -> float:
	return float(extra.get(key, default_value))


func extra_ticks(key: String, tick_hz: int = DEFAULT_TICK_HZ) -> int:
	return seconds_to_ticks(extra_float(key, 0.0), tick_hz)
