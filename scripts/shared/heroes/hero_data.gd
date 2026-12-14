class_name HeroData
extends Resource

## Данные героя: базовые характеристики, прирост за уровень и умения.
## Общие для клиента и сервера (scripts/shared). Файлы героев: data/heroes/<id>.tres.
## Характеристика на уровне L = базовая + прирост * (L - 1).

@export_group("Общее")
@export var id: String = ""
@export var name_key: String = ""
@export var title_key: String = ""
@export var role: String = ""
## Сложность освоения: 1 — низкая, 2 — средняя, 3 — высокая.
@export_range(1, 3) var difficulty: int = 1
@export var max_hero_level: int = 9
@export var uses_mana: bool = false
@export var concept_art_path: String = ""

@export_group("Характеристики, уровень 1")
@export var hp: float = 0.0
## Восстановление здоровья, ед./с.
@export var hp_regen: float = 0.0
@export var attack_damage: float = 0.0
## Скорость атаки, атак/с.
@export var attack_speed: float = 1.0
## Дальность атаки, м.
@export var attack_range_m: float = 0.0
@export var armor: float = 0.0
@export var magic_resist: float = 0.0
## Скорость передвижения, м/с.
@export var move_speed_mps: float = 0.0

@export_group("Прирост за уровень")
@export var hp_growth: float = 0.0
@export var hp_regen_growth: float = 0.0
@export var attack_damage_growth: float = 0.0
@export var armor_growth: float = 0.0
@export var magic_resist_growth: float = 0.0

@export_group("Умения")
## Порядок: пассивка, умение 1, умение 2, ульт, усиление обычной атаки (если есть).
@export var skills: Array[SkillData] = []

@export_group("Подсказки боту")
@export var bot_hints: Dictionary = {}

const DEFAULT_TICK_HZ: int = 30


func clamp_hero_level(level: int) -> int:
	return clampi(level, 1, maxi(1, max_hero_level))


func hp_at_level(level: int) -> float:
	return hp + hp_growth * float(clamp_hero_level(level) - 1)


func hp_regen_at_level(level: int) -> float:
	return hp_regen + hp_regen_growth * float(clamp_hero_level(level) - 1)


func attack_damage_at_level(level: int) -> float:
	return attack_damage + attack_damage_growth * float(clamp_hero_level(level) - 1)


func armor_at_level(level: int) -> float:
	return armor + armor_growth * float(clamp_hero_level(level) - 1)


func magic_resist_at_level(level: int) -> float:
	return magic_resist + magic_resist_growth * float(clamp_hero_level(level) - 1)


## Интервал между обычными атаками, с.
func attack_interval_s() -> float:
	if attack_speed <= 0.0:
		return 0.0
	return 1.0 / attack_speed


func attack_interval_ticks(tick_hz: int = DEFAULT_TICK_HZ) -> int:
	return SkillData.seconds_to_ticks(attack_interval_s(), tick_hz)


func get_skill(skill_id: String) -> SkillData:
	for s: SkillData in skills:
		if s != null and s.id == skill_id:
			return s
	return null
