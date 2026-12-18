class_name ArenaSim
extends RefCounted

## Детерминированная боевая симуляция. Общая для сервера (авторитетный расчёт) и тестов.
## Требования AGENTS.md: фиксированный тик, свой генератор случайных чисел с сидом,
## никакой зависимости от времени кадра, узлов сцены и графики.
## Числа баланса приходят извне (data/balance/*.json), строки в симуляции не используются.

const TICK_DT: float = ArenaConstants.TICK_DT

var _rng: RandomNumberGenerator
var _cfg_map: Dictionary
var _cfg_hero: Dictionary
var _cfg_core: Dictionary
## 5 на 5 (решение №19): у каждого героя свой конфиг из data/balance/hero_<id>.json.
## Состав матча — map_cfg["lineup"] = [{id, team, slot, hero}]; без него — прежний 1 на 1.
var _hero_cfgs: Dictionary[int, Dictionary] = {}
var _lineup: Array[Dictionary] = []
## Сущности по id. Значения остаются Dictionary с фиксированным набором ключей (см. _make_hero / _make_core);
## переход на отдельный класс SimEntity отложен, чтобы не конфликтовать с серверным PR.
var _entities: Dictionary[int, Dictionary] = {}
## Отсортированные id сущностей: порядок обхода детерминирован, keys()+sort() в каждом поиске не нужны.
var _entity_ids: Array[int] = []
var _projectiles: Array[Dictionary] = []
var _zones: Array[Dictionary] = []
var _tick: int = 0
var _finished: bool = false
var _winner_team: int = ArenaConstants.TEAM_NONE
var _next_projectile_id: int = 1
## Игровые часы/респавн выдаёт сервер, а клиент не возрождает героя предсказанием.
## Снимок каждые 2 тика: событие уходит 4–5 раз, этого хватает против потерь
## ненадёжного канала и не грузит сеть слабых телефонов (было 45 тиков ≈ 22 повтора).
const READOUT_RETENTION_TICKS: int = 8
## Мелкое лечение (реген) копится до 1 HP или 1 с, а не летит «+0.7» каждый снимок.
const READOUT_MIN_HEAL: float = 1.0
const READOUT_HEAL_HOLD_TICKS: int = 30
const READOUT_CAPACITY: int = 48
var _impact_effect: int = 0
var _readout_events: Array[Dictionary] = []
var _readout_pending: Dictionary[int, Dictionary] = {}
var _readout_seq: int = 0
var _sound_seq: int = 0
var _sound_events: Array[Dictionary] = []
var _sound_streak: Dictionary[int, int] = {}
var _sound_first_blood: bool = false
var _bounty: Dictionary = {}
var _bounty_events: Array[Dictionary] = []
var _bounty_seq: int = 0
var ended_bounties: int = 0

var _assists: Dictionary[int, int] = {}
var _assist_hits: Dictionary[int, Dictionary] = {}
var _is_snapshot_prediction: bool = false
## Крипы (решение Богдана №9): конфиг приходит в map_cfg["creeps"]
## (сервер кладёт туда data/balance/creep.json). Пустой конфиг = крипов нет:
## старые карты и тесты работают как раньше.
var _creep_cfg: Dictionary = {}
## Башни (MAP.md, решение №10): конфиг в map_cfg["tower"] (сервер кладёт туда
## data/balance/tower.json). Пустой конфиг = башни только препятствия, как раньше.
var _tower_cfg: Dictionary = {}
## Страж (MAP.md): конфиг в map_cfg["strazh_boss"] (data/balance/strazh.json),
## место и радиус — map.json "strazh". Пустой конфиг = Страж только препятствие.
var _strazh_cfg: Dictionary = {}
var river_spirit := ArenaRiverSpirit.new()
## Side-camp tuning comes from map.json; no new entities on legacy maps.
var _camp_cfg: Dictionary = {}
## Прогрессия (data/balance/progression.json, кладёт сервер в map_cfg["progression"]):
## опыт, уровни, рост hp и урона, время возрождения от уровня. Пустой словарь — как раньше
## (уровень 1 у всех, возрождение respawn_sec из map.json).
var _prog: Dictionary = {}
## Сколько волн крипов пропущено из-за нехватки id в пуле (90 id): видно в tools/sim_stats.gd.
var missed_waves: int = 0
var _camp_members: Dictionary[int, Array] = {}
var _hero_haste_until: Dictionary[int, int] = {}
## Награда за Стража (MAP.md, ТЗ): до какого тика усилены миньоны (крипы) команды убившего.
var _buff_until: Dictionary[int, int] = {}
var blessing := ArenaStrazhBlessing.new()
## Последний тик, когда от команды пришёл ввод человека (окно, а не ровно тик убийства).
var _blessing_human_tick: Array[int] = [-1000000, -1000000]
var blessing_activations: int = 0
var blessing_tower_eligible_activations: int = 0
var _blessing_has_tower_at_grant: Dictionary[int, bool] = {}
var blessing_towers: int = 0
var _blessing_banners: Dictionary[int, int] = {}

## Сколько тиков после выстрела снимок показывает его цель (луч на клиенте).
const SHOT_SHOW_TICKS: int = 6
## Радиус тела Ядра из map.json (кешируется в setup: _body_radius зовётся на каждую пару целей).
var _core_radius: float = 1.2
## Статичные препятствия карты «Рубеж V2» (MAP.md): башни, Страж, камни, Ядра.
## Vector3(x, y, радиус); строятся из map.json в setup, порядок фиксирован —
## разрешение коллизий детерминировано. Декор (скалы, сосны, нейтралы) сюда
## не входит: коллизии игры только из общей симуляции.
var _obstacles: Array[Vector3] = []
## Brush volumes are decorative and never enter _obstacles.
var _side_paths: Array[Dictionary] = []
var _side_path_creep_lane_x: float = INF
var side_path_kills: int = 0
var stone_healed_hp := 0.0
var stone_speed_activations := 0
var _stone_rules: Dictionary = {}
var _heal_stone := Vector2.INF
var _speed_stone := Vector2.INF
var _speed_stone_inside: Dictionary[int, bool] = {}
var _speed_stone_ready: Dictionary[int, int] = {}
var _brush_zones: Array[ArenaBrush.Zone] = []
var _brush_reveal_ticks: int = 0
var _brush_reveal_until: Dictionary[int, int] = {}
var _hero_ids: Array[int] = []
## Башни и Ядра (видят в кусты в радиусе атаки), порядок _entity_ids.
var _structure_ids: Array[int] = []
## Пул id крипов: id занимает u8 в снимке, выдаётся по возрастанию в диапазоне
## CREEP_ID_FIRST..CREEP_ID_LAST, погибший крип возвращает id в пул.
var _creep_free_ids: Array[int] = []
var _creep_id_high: int = ArenaConstants.CREEP_ID_FIRST - 1

## Пространственная сетка для поиска целей (Bugbot PR #16: перебор всех
## сущностей на каждого крипа давал O(n²) за тик). Перестраивается раз в тик
## после спавна волны; ячейка GRID_CELL юнитов, ключ — cx * GRID_KEY + cy.
## В ячейке id по возрастанию. Позиции за тик сдвигаются не больше чем на
## шаг движения, поэтому запрос расширяется на GRID_PAD (макс. радиус тела +
## запас на шаг): точная дистанция и порядок (меньший id) считаются как раньше.
const GRID_CELL: float = 4.0
const GRID_KEY: int = 4096
const GRID_HALF: int = 2048 # GRID_KEY / 2 без целочисленного деления в выражении
const GRID_PAD: float = 3.0
## Значения — Array[int] (вложенные типизированные коллекции GDScript не поддерживает).
var _grid: Dictionary[int, Array] = {}
var economy := ArenaEconomy.new()
var upgrades := ArenaSkillUpgrades.new()
var _control_window_ticks := 0
var _control_min_duration := 0.0
var _control_factors: Array[float] = []
var _control_chain: Dictionary[int, Vector2i] = {} # next tier, expiry tick
var _bot_control_avoid := false
var _recall: Dictionary = {}
var _recall_until: Dictionary[int, int] = {}
var _recall_ready: Dictionary[int, int] = {}
var _recall_damage_at: Dictionary[int, int] = {}
## Окно, в котором смерть героя от крипа, Ядра или Стража засчитывается
## последнему ударившему вражескому герою (map.json kill_credit_sec).
const KILL_CREDIT_SEC_DEFAULT: float = 10.0

## id снаряда в снимке занимает u16 (ArenaProtocol), поэтому счётчик идёт по кругу 1..65535;
## занятые живыми снарядами id пропускаются.
const MAX_PROJECTILE_ID: int = 65535

func setup(map_cfg: Dictionary, hero_cfg: Dictionary, core_cfg: Dictionary, seed_value: int) -> void:
	_cfg_map = map_cfg
	_cfg_hero = hero_cfg
	_cfg_core = core_cfg
	economy.setup(map_cfg.get("economy", {}), map_cfg.get("items", {}))
	upgrades.setup(map_cfg.get("upgrades", {}), seed_value)
	_configure_control(map_cfg.get("control", {}))
	_recall = map_cfg.get("recall", {})
	_recall_until.clear()
	_recall_ready.clear()
	_recall_damage_at.clear()
	_hero_cfgs.clear()
	_lineup.clear()
	var raw_lineup: Variant = map_cfg.get("lineup", [])
	if raw_lineup is Array:
		for row: Variant in raw_lineup:
			if row is Dictionary and (row as Dictionary).has("id") and (row as Dictionary).get("hero") is Dictionary:
				_lineup.append(row)
				_hero_cfgs[int(row.id)] = row.hero
	_rng = RandomNumberGenerator.new()
	_rng.seed = seed_value
	_entities.clear()
	_entity_ids.clear()
	_projectiles.clear()
	_zones.clear()
	_tick = 0
	_finished = false
	_winner_team = ArenaConstants.TEAM_NONE
	_next_projectile_id = 1
	_readout_events.clear()
	_readout_pending.clear()
	_readout_seq = 0
	_sound_seq = 0
	_sound_events.clear()
	_sound_streak.clear()
	_bounty = map_cfg.get("bounty", {})
	_bounty_events.clear()
	_bounty_seq = 0
	ended_bounties = 0
	_sound_first_blood = false
	_assists.clear()
	_assist_hits.clear()
	_is_snapshot_prediction = false
	_creep_cfg = map_cfg.get("creeps", {})
	_tower_cfg = map_cfg.get("tower", {})
	_strazh_cfg = map_cfg.get("strazh_boss", {}).duplicate()
	blessing.configure(_strazh_cfg)
	_blessing_human_tick = [-1000000, -1000000]
	blessing_activations = 0
	blessing_tower_eligible_activations = 0
	_blessing_has_tower_at_grant.clear()
	blessing_towers = 0
	_blessing_banners.clear()
	river_spirit.setup(map_cfg.get("river_spirit", {}) if _lineup.size() == 2 * ArenaConstants.TEAM_SIZE_5V5 else {}, seed_value)
	# Ревью PR #34: перезарядка (цикл от начала замаха) не короче замаха + удара,
	# иначе следующий замах начнётся раньше, чем закончится удар.
	var min_cd: float = float(_strazh_cfg.get("attack_windup_sec", 0.8)) + float(_strazh_cfg.get("attack_impact_sec", 0.2))
	if not _strazh_cfg.is_empty() and float(_strazh_cfg.get("attack_cooldown", 1.5)) < min_cd:
		push_warning("strazh: attack_cooldown < windup + impact, поднят до %.2f" % min_cd)
		_strazh_cfg.attack_cooldown = min_cd
	var raw_camps: Variant = map_cfg.get("side_camps", {})
	_camp_cfg = _validated_camp_cfg(raw_camps)
	_prog = map_cfg.get("progression", {})
	missed_waves = 0
	_camp_members.clear()
	_hero_haste_until.clear()
	_buff_until.clear()
	_core_radius = float(map_cfg.get("core_radius", 1.2))
	_creep_free_ids.clear()
	_creep_id_high = ArenaConstants.CREEP_ID_FIRST - 1
	_grid.clear()
	_brush_zones = ArenaBrush.zones(map_cfg)
	_side_paths = ArenaSidePaths.paths(map_cfg)
	_side_path_creep_lane_x = float(map_cfg.get("side_path_creep_lane_x", INF))
	side_path_kills = 0
	_configure_stones()
	_brush_reveal_ticks = ceili(maxf(0.0, float(map_cfg.get("brush_reveal_sec", 1.5))) / TICK_DT)
	_brush_reveal_until.clear()
	_build_obstacles()
	_spawn_entities()
	_collect_hero_ids()
	for hero: int in _hero_ids:
		economy.open_wallet(hero)

## Ревьюер №7: числа лагерей проверяются один раз при загрузке, а не в тике.
## Неверный конфиг отключает лагеря целиком (пустой словарь) с предупреждением.
static func _validated_camp_cfg(raw: Variant) -> Dictionary:
	if not raw is Dictionary or (raw as Dictionary).is_empty():
		return {}
	# Отсутствующие ключи получают игровые значения по умолчанию (ArenaCampRules.DEFAULTS),
	# поэтому проверка и игра видят одни и те же числа.
	var c: Dictionary = ArenaCampRules.DEFAULTS.duplicate()
	c.merge(raw as Dictionary, true)
	var positive: Array[String] = ["hp", "damage", "bite_range", "respawn_sec", "body_radius", "leash_radius",
		"windup_sec", "chase_speed", "return_speed", "engage_radius", "haste_sec", "return_max_sec"]
	for k in positive:
		var v: Variant = c[k]
		if not (v is float or v is int) or float(v) <= 0.0:
			push_warning("side_camps.%s должен быть > 0, лагеря отключены" % k)
			return {}
	var half: float = float(c.attack_half_deg)
	var haste: float = float(c.haste_mult)
	var heal: float = float(c.heal_ratio)
	# engage <= leash: иначе зверь начинает бой за пределом своей зоны; haste_sec <= respawn_sec:
	# ускорение передаётся только в строке мёртвого зверя, при возрождении клиент его теряет.
	if float(c.recovery_sec) < 0.0 or float(c.engage_radius) > float(c.leash_radius) \
			or float(c.haste_sec) > float(c.respawn_sec):
		push_warning("side_camps: recovery/engage/haste вне границ, лагеря отключены")
		return {}
	if half <= 0.0 or half > 180.0 or haste < 1.0 or haste > 2.0 or heal < 0.0 or heal > 1.0:
		push_warning("side_camps: угол/скорость/лечение вне границ, лагеря отключены")
		return {}
	return c

## Конфиг героя по id сущности (свой у каждого героя в 5 на 5).
func hero_cfg_of(id: int) -> Dictionary:
	return _hero_cfgs.get(id, _cfg_hero)

## Радиус логова Стража из map.json (для обхода ботами).
func lair_radius() -> float:
	var sd: Variant = _cfg_map.get("strazh", {})
	return float((sd as Dictionary).get("lair_radius", 6.5)) if sd is Dictionary else 6.5

func hero_ids() -> Array[int]:
	return _hero_ids

func lineup() -> Array[Dictionary]:
	return _lineup

func _secs_ticks(secs: float) -> int:
	return maxi(1, int(round(secs / TICK_DT)))

## Множитель скорости от замедления и ускорения умений.
func status_speed_mult(e: Dictionary) -> float:
	var m: float = 1.0
	if int(e.get("slow_until", 0)) > _tick:
		m *= float(e.get("slow_mult", 1.0))
	if int(e.get("haste_until", 0)) > _tick:
		m *= float(e.get("haste_mult", 1.0))
	return m

## Провокатор, если герой сейчас спровоцирован (и провокатор жив), иначе пусто.
func taunter_of(e: Dictionary) -> Dictionary:
	if int(e.get("taunt_until", 0)) <= _tick:
		return {}
	var by: int = int(e.get("taunt_by", 0))
	if not _entities.has(by) or not bool(_entities[by].alive):
		return {}
	return _entities[by]

func is_rooted(e: Dictionary) -> bool:
	return int(e.get("root_until", 0)) > _tick

func _skill_shield(e: Dictionary) -> float:
	return float(e.get("shield", 0.0)) if int(e.get("shield_until", 0)) > _tick else 0.0

func _river_shield(e: Dictionary) -> float:
	return float(e.get("river_shield", 0.0)) if int(e.get("river_shield_until", 0)) > _tick else 0.0

func shield_of(id: int) -> float:
	if not _entities.has(id):
		return 0.0
	var e: Dictionary = _entities[id]
	return maxf(_skill_shield(e), _river_shield(e))

func _configure_control(rules: Dictionary) -> void:
	_control_chain.clear()
	_control_factors.clear()
	_control_window_ticks = 0
	_bot_control_avoid = false
	if not bool(rules.get("enabled", false)) or float(rules.get("window_sec", 0.0)) <= 0.0:
		return
	var prior := 1.0
	for raw_factor: Variant in rules.get("duration_factors", []):
		prior = clampf(float(raw_factor), 0.0, prior)
		_control_factors.append(prior)
	if _control_factors.is_empty():
		return
	_control_window_ticks = _secs_ticks(float(rules.window_sec))
	_control_min_duration = maxf(TICK_DT, float(rules.get("min_duration_sec", TICK_DT)))
	_bot_control_avoid = bool(rules.get("bot_avoid_reduced_control", false))


func _take_control_scale(id: int) -> float:
	if _control_window_ticks == 0 or _is_snapshot_prediction:
		return 1.0
	var old: Vector2i = _control_chain.get(id, Vector2i.ZERO)
	var tier := old.x if _tick < old.y else 0
	_control_chain[id] = Vector2i(mini(tier + 1, _control_factors.size() - 1), _tick + _control_window_ticks)
	return _control_factors[tier]


func _scale_control_duration(seconds: float, factor: float) -> float:
	if factor >= 1.0 or seconds <= 0.0:
		return seconds
	return minf(seconds, maxf(_control_min_duration, seconds * factor))


# Called only for a target already present in the bot team's filtered view.
func bot_should_avoid_control(id: int) -> bool:
	if not _bot_control_avoid:
		return false
	var record: Vector2i = _control_chain.get(id, Vector2i.ZERO)
	return _tick < record.y and _control_factors[record.x] < 1.0


func has_hard_control(e: Dictionary) -> bool:
	return bool(e.alive) and float(e.hp) > 0.0 and (float(e.stun) > 0.0 or is_rooted(e) or not taunter_of(e).is_empty())


## One hard-control application per impact, even for an effect with multiple statuses.

func _apply_cc(target: Dictionary, src: Dictionary) -> void:
	if int(target.kind) != ArenaConstants.KIND_HERO or not bool(target.alive) or float(target.hp) <= 0.0:
		return
	var stun: float = float(src.get("stun_sec", 0.0))
	var root: float = float(src.get("root_sec", 0.0))
	var taunt_by: int = int(src.get("taunt_by", 0))
	var taunt: float = float(src.get("taunt_sec", 0.0)) if taunt_by != 0 else 0.0
	var factor := _take_control_scale(int(target.id)) if stun > 0.0 or root > 0.0 or taunt > 0.0 else 1.0
	if stun > 0.0:
		target.stun = maxf(float(target.stun), _scale_control_duration(stun, factor))
	if root > 0.0:
		target.root_until = maxi(int(target.get("root_until", 0)), _tick + _secs_ticks(_scale_control_duration(root, factor)))
	var slow: float = float(src.get("slow_sec", 0.0))
	if slow > 0.0:
		# Ревью #35: слабое замедление не ослабляет действующее сильное — берётся
		# более сильный множитель и более поздний срок.
		var new_mult: float = clampf(float(src.get("slow_mult", 0.7)), 0.2, 1.0)
		var active: bool = int(target.get("slow_until", 0)) > _tick
		target.slow_mult = minf(float(target.get("slow_mult", 1.0)), new_mult) if active else new_mult
		target.slow_until = maxi(int(target.get("slow_until", 0)), _tick + _secs_ticks(slow))
	if taunt > 0.0:
		# Провокация (Ратибор): цель вынуждена идти к провокатору и бить только его.
		target.taunt_until = maxi(int(target.get("taunt_until", 0)), _tick + _secs_ticks(_scale_control_duration(taunt, factor)))
		target.taunt_by = taunt_by

## Союзный герой с наименьшей долей hp в радиусе (включая самого героя).
func _weakest_ally(e: Dictionary, reach: float) -> Dictionary:
	var best: Dictionary = e
	var best_frac: float = float(e.hp) / maxf(1.0, float(e.hp_max))
	for id: int in _hero_ids:
		var a: Dictionary = _entities[id]
		if int(a.team) != int(e.team) or not bool(a.alive) or float(a.hp) <= 0.0:
			continue
		if Vector2(a.pos).distance_to(Vector2(e.pos)) > reach:
			continue
		var frac: float = float(a.hp) / maxf(1.0, float(a.hp_max))
		if frac < best_frac - 0.0001:
			best = a
			best_frac = frac
	return best

func get_tick() -> int:
	return _tick

func is_finished() -> bool:
	return _finished

func get_winner_team() -> int:
	return _winner_team

func get_skill_cd(entity_id: int, skill_index: int) -> float:
	if not _entities.has(entity_id):
		return 0.0
	var cds: PackedFloat32Array = _entities[entity_id].get("skill_cd", PackedFloat32Array())
	if skill_index < 0 or skill_index >= cds.size():
		return 0.0
	return float(cds[skill_index])

## Срез состояния для снимка, бота и тестов. Возвращает копии, менять их бессмысленно.
func get_state(include_readout: bool = true) -> Dictionary:
	var entities: Array[Dictionary] = []
	for id: int in _entity_ids:
		var e: Dictionary = _entities[id]
		var camp: bool = int(e.kind) == ArenaConstants.KIND_CAMP
		var resting: bool = camp and not bool(e.alive)
		var aux: int = _camp_snapshot_level(e) if camp else (_strazh_snapshot_level(e) if int(e.kind) == ArenaConstants.KIND_STRAZH else int(e.level))
		var effect_time: float = float(e.stun)
		var shown: int = _shown_target(e)
		if int(e.kind) == ArenaConstants.KIND_RIVER_SPIRIT:
			# В общий снимок уходит лишь нейтральная точка и длительность мигания.
			shown = 0
			effect_time = maxf(0.0, float(int(e.get("blink_until", 0)) - _tick) * TICK_DT)
		if camp:
			# Dead neutral rows never carry the hero position. Haste remains predicted
			# from the existing record: holder id plus its remaining milliseconds.
			effect_time = _camp_charge_secs(e) if resting else 0.0
			shown = int(e.get("charge_owner", 0)) if effect_time > 0.0 else 0
		entities.append({
			"id": int(e.id),
			"team": int(e.team),
			"kind": int(e.kind),
			"alive": bool(e.alive),
			"pos": Vector2(e.pos),
			"rot": float(e.rot),
			"hp": maxf(0.0, float(e.hp)),
			"hp_max": float(e.hp_max),
			"level": aux,
			"kills": int(e.kills),
			"deaths": int(e.deaths),
			"stun": effect_time,
			"target": shown,
		})
		if int(e.kind) == ArenaConstants.KIND_HERO:
			var row: Dictionary = entities[entities.size() - 1]
			if include_readout:
				if bool(e.alive) and float(e.hp) > 0.0 and is_wanted(id):
					row["wanted"] = true
				row["assists"] = _assists.get(id, 0)
				row["respawn_t"] = maxi(0, int(e.get("respawn_tick", 0)) - _tick) if not bool(e.alive) else 0
			var skill_shield: float = _skill_shield(e)
			var river_shield: float = _river_shield(e)
			var skill_until: int = int(e.get("shield_until", 0))
			var river_until: int = int(e.get("river_shield_until", 0))
			var visible_until: int = river_until if river_shield > skill_shield else skill_until
			if is_equal_approx(skill_shield, river_shield):
				visible_until = maxi(skill_until, river_until)
			row["shield"] = maxf(skill_shield, river_shield)
			row["shield_t"] = maxi(0, visible_until - _tick)
			row["slow_t"] = maxi(0, int(e.get("slow_until", 0)) - _tick)
			row["slow_mult"] = float(e.get("slow_mult", 1.0))
			row["root_t"] = maxi(0, int(e.get("root_until", 0)) - _tick)
			row["haste_t"] = maxi(0, int(e.get("haste_until", 0)) - _tick)
			row["haste_mult"] = float(e.get("haste_mult", 1.0))
			row["taunt_t"] = maxi(0, int(e.get("taunt_until", 0)) - _tick)
			row["taunt_by"] = int(e.get("taunt_by", 0))
			row["dr_t"] = maxi(0, int(e.get("dr_until", 0)) - _tick)
			row["dr_mult"] = float(e.get("dr_mult", 1.0))
			row["attack_count"] = int(e.get("attack_count", 0))
			row["passive_t"] = maxi(0, int(e.get("passive_ready_tick", 0)) - _tick)
	var projectiles: Array[Dictionary] = []
	for p: Dictionary in _projectiles:
		projectiles.append({
			"id": int(p.id),
			"team": int(p.team),
			"pos": Vector2(p.pos),
			"rot": float(p.rot),
		})
	var state: Dictionary = {
		"tick": _tick,
		"finished": _finished,
		"winner_team": _winner_team,
		"entities": entities,
		"projectiles": projectiles,
	}
	if include_readout:
		var score: Array[int] = [0, 0]
		for id: int in _hero_ids:
			var hero: Dictionary = _entities[id]
			var side: int = int(hero.team)
			if side >= 0 and side < score.size():
				score[side] += int(hero.kills)
		var boss: Dictionary = _entities.get(ArenaConstants.STRAZH_ID, {})
		var boss_left: int = -1
		if not boss.is_empty():
			boss_left = 0 if bool(boss.alive) else maxi(0, int(boss.get("respawn_tick", 0)) - _tick)
		state["score"] = score
		state["guardian_t"] = boss_left
		state["blessing"] = _blessing_public()
		if not boss.is_empty() and int(boss.get("boss_phase", -1)) == ArenaConstants.STRAZH_WINDUP:
			state["guardian_windup_end"] = int(boss.boss_strike_tick)
		var telegraphs: Array[Dictionary] = []
		for zone: Dictionary in _zones:
			# Public ground hazard only: never send the caster ID or caster position.
			# owner_id is kept only server-side for per-team visibility and stripped below.
			telegraphs.append({"pos": zone.pos, "radius": zone.radius, "team": zone.team,
				"cast_tick": zone.cast_tick, "start_tick": zone.start_tick, "until_tick": zone.until_tick,
				"_owner": int(zone.owner_id)})
		state["telegraphs"] = telegraphs
		state["combat_events"] = _readout_events.duplicate(true)
		state["bounty_events"] = _bounty_events.filter(func(e: Dictionary) -> bool:
			return _tick - int(e.tick) <= ArenaSoundWire.RETAIN_TICKS)
		state["sound_events"] = _sound_events.filter(func(e: Dictionary) -> bool:
			return _tick - int(e.tick) <= ArenaSoundWire.RETAIN_TICKS)
	return state

## Network and bot views are per team. Never serialize a concealed hero's row.
## Scrub references to concealed targets even when their last shooter is visible.
func get_state_for_team(team: int, include_readout: bool = true) -> Dictionary:
	var state: Dictionary = get_state(include_readout)
	var visible: Array[Dictionary] = []
	for row: Dictionary in state.entities:
		var id: int = int(row.id)
		if _team_can_see(team, _entities[id]):
			var target: int = int(row.get("target", 0))
			if _entities.has(target) and not _team_can_see(team, _entities[target]):
				row.target = 0
			if not include_readout and int(row.team) == team and int(row.kind) == ArenaConstants.KIND_CREEP and int(row.level) >= ArenaStrazhBlessing.EMPOWERED:
				row["blessing_serial"] = int(_entities[id].get("blessing_serial", 0))
			visible.append(row)
	state.entities = visible
	if not include_readout:
		state["own_blessing"] = _own_blessing_view(team)
		return state
	# Ревью #46 (блокер): телеграфы и замах Стража режутся по видимости команды.
	# Свои круги — всегда. Вражеский круг — если команда видит кастующего, либо
	# после замаха (урон уже публичный), когда команда видит точку центра круга.
	# Так каст из куста не выдаёт ни позицию, ни направление скрытого героя.
	var shown: Array[Dictionary] = []
	for zone: Dictionary in state.get("telegraphs", []):
		if telegraph_visible(team, zone):
			var public: Dictionary = zone.duplicate()
			public.erase("_owner")
			shown.append(public)
	state["telegraphs"] = shown
	state["blessing"] = state.get("blessing", []).filter(func(row: Dictionary) -> bool:
		return not bool(row.selecting) or int(row.team) == team)
	if int(state.get("guardian_windup_end", 0)) > 0:
		var boss: Dictionary = _entities.get(ArenaConstants.STRAZH_ID, {})
		if boss.is_empty() or not _team_can_see(team, boss):
			state.erase("guardian_windup_end")
	var events: Array[Dictionary] = []
	for event: Dictionary in state.combat_events:
		var target_id: int = int(event.target)
		if team in [0, 1] and (int(event.audience) & (1 << team)) != 0 and _entities.has(target_id) and _team_can_see(team, _entities[target_id]):
			events.append(event)
	state.combat_events = events
	var heard: Array[Dictionary] = []
	for event: Dictionary in state.sound_events:
		var actor: int = int(event.actor)
		if actor == 0 or (team in [0, 1] and (int(event.audience) & (1 << team)) != 0 and _entities.has(actor) and _team_can_see(team, _entities[actor])):
			heard.append(event)
	state.sound_events = heard
	return state


func _record_sound(actor: Dictionary, cue: int, global_cue: bool = false) -> void:
	if _is_snapshot_prediction:
		return
	var audience: int = 0
	if not global_cue:
		for team: int in [0, 1]:
			if _team_can_see(team, actor):
				audience |= 1 << team
	_sound_seq += 1
	_sound_events.append({"seq": _sound_seq, "tick": _tick,
		"actor": 0 if global_cue else int(actor.id), "cue": cue, "audience": audience})
	# Codex #49: сначала выбросить просроченные (их всё равно не шлём), потом лимит.
	while not _sound_events.is_empty() and _tick - int(_sound_events[0].tick) > ArenaSoundWire.RETAIN_TICKS:
		_sound_events.pop_front()
	if _sound_events.size() > ArenaSoundWire.LIMIT:
		# Ревью #45: объявления (actor 0) не вытесняются спамом автоатак — убираем старейший звук героя.
		var drop: int = 0
		for i: int in _sound_events.size():
			if int(_sound_events[i].actor) != 0:
				drop = i
				break
		_sound_events.remove_at(drop)


func _record_hero_death_sound(victim: Dictionary, killer: int) -> void:
	if _is_snapshot_prediction:
		return
	_record_sound(victim, ArenaSoundWire.DEATH)
	_sound_streak.erase(int(victim.id))
	if killer == 0:
		return
	var streak: int = _sound_streak.get(killer, 0) + 1
	# A posthumous kill may credit XP/KDA but cannot start a surviving streak.
	if bool(_entities[killer].alive) and float(_entities[killer].hp) > 0.0:
		_sound_streak[killer] = streak
	else:
		streak = 0
	if not _sound_first_blood:
		_sound_first_blood = true
		_record_sound({}, ArenaSoundWire.FIRST, true)
	if streak >= ArenaSoundWire.MIN_STREAK:
		_record_sound({}, ArenaSoundWire.STREAK + mini(streak - ArenaSoundWire.MIN_STREAK, ArenaSoundWire.MAX_STREAK - ArenaSoundWire.MIN_STREAK), true)


## Aggregate same-target same-sign deltas per snapshot interval; keep a bounded
## rolling window because snapshots use an unreliable channel. No actor/position in payload.
func _record_readout(target: Dictionary, amount: float, is_heal: bool) -> void:
	if _is_snapshot_prediction or (amount <= 0.0001 and _impact_effect == 0):
		return
	var audience: int = 0
	for team: int in [0, 1]:
		if _team_can_see(team, target):
			audience |= 1 << team
	if audience == 0:
		return
	var target_id: int = int(target.id)
	var key: int = (target_id * 256 + _impact_effect) * 8 + (4 if is_heal else 0) + audience
	var row: Dictionary = _readout_pending.get(key, {})
	if row.is_empty():
		row = {"target": target_id, "heal": is_heal, "amount": 0.0, "audience": audience, "since": _tick, "effect": _impact_effect, "heavy": false}
	row.amount = float(row.amount) + amount
	if not is_heal and int(target.kind) == ArenaConstants.KIND_HERO:
		row.heavy = bool(row.heavy) or amount >= float(target.hp_max) * ArenaImpactStyle.heavy_fraction()
	_readout_pending[key] = row


func _impact_damage(target: Dictionary, amount: float, source: int, effect: int) -> void:
	_impact_effect = effect
	_apply_damage(target, amount, source)
	_impact_effect = 0


func _impact_marker(target: Dictionary, effect: int) -> void:
	_impact_effect = effect
	_record_readout(target, 0.0, false)
	_impact_effect = 0


## Числа и эффекты прошлой жизни не должны попасть в снимок новой сущности.
func _clear_entity_readout(id: int) -> void:
	for key: int in _readout_pending.keys():
		# Ключ = (target * 256 + effect) * 8 + флаги.
		if (key >> 11) == id:
			_readout_pending.erase(key)
	for j: int in range(_readout_events.size() - 1, -1, -1):
		if int(_readout_events[j].target) == id:
			_readout_events.remove_at(j)


func _flush_readout() -> void:
	if _is_snapshot_prediction or _tick % ArenaConstants.SNAPSHOT_EVERY_TICKS != 0:
		return
	for key: int in _readout_pending.keys():
		var row: Dictionary = _readout_pending[key]
		if bool(row.heal) and int(row.effect) == 0 and float(row.amount) < READOUT_MIN_HEAL and _tick - int(row.get("since", _tick)) < READOUT_HEAL_HOLD_TICKS:
			continue
		_readout_pending.erase(key)
		row.erase("since")
		_readout_seq += 1
		row.seq = _readout_seq
		row.tick = _tick
		_readout_events.append(row)
	while not _readout_events.is_empty() and (_readout_events.size() > READOUT_CAPACITY or _tick - int(_readout_events[0].tick) > READOUT_RETENTION_TICKS):
		_readout_events.pop_front()


func _heal_with_readout(target: Dictionary, amount: float) -> void:
	var before: float = float(target.hp)
	target.hp = minf(float(target.hp_max), before + amount)
	_record_readout(target, float(target.hp) - before, true)


func _award_assists(victim_id: int, killer: int) -> Array[int]:
	var helpers: Array[int] = []
	var ledger: Dictionary = _assist_hits.get(victim_id, {})
	_assist_hits.erase(victim_id)
	if killer == 0:
		return helpers
	var timeout: int = _secs_ticks(float(_cfg_map.get("assist_sec", 10.0)))
	for helper: int in ledger:
		if helper != killer and _tick - int(ledger[helper]) <= timeout:
			_assists[helper] = _assists.get(helper, 0) + 1
			helpers.append(helper)
	helpers.sort()
	return helpers


## ---------- Прогрессия: опыт и уровни ----------

func progression_enabled() -> bool:
	return not _prog.is_empty()

## Наибольший уровень: max_level, но не больше длины таблицы опыта.
func max_level() -> int:
	var table: Array = _prog.get("xp_to_level", [])
	return clampi(int(_prog.get("max_level", table.size())), 1, maxi(1, table.size()))

## Сколько опыта всего нужно, чтобы стать уровнем level (таблица накопительная, уровень 1 = 0).
func xp_for_level(level: int) -> float:
	var table: Array = _prog.get("xp_to_level", [])
	var i: int = level - 1
	if i <= 0:
		return 0.0
	if i >= table.size():
		return INF
	return float(table[i])

func hero_xp(id: int) -> float:
	return float(_entities[id].get("xp", 0.0)) if _entities.has(id) else 0.0

## Множитель урона, лечения и щитов героя от уровня (+damage_per_level_frac за уровень).
func hero_power_mult(e: Dictionary) -> float:
	if _prog.is_empty() or int(e.get("kind", 0)) != ArenaConstants.KIND_HERO:
		return 1.0
	return 1.0 + float(maxi(0, int(e.get("level", 1)) - 1)) * float(_prog.get("damage_per_level_frac", 0.0))

func _hero_hp_max_at(id: int, level: int) -> float:
	var base: float = float(hero_cfg_of(id).get("hp_max", 900.0))
	return base * (1.0 + float(maxi(0, level - 1)) * float(_prog.get("hp_per_level_frac", 0.0))) + economy.bonus(id, "hp")

## Опыт герою; при новом уровне растёт hp_max, и прибавка сразу добавляется к hp живого героя.
## Опыт и уровень считает только сервер: предсказание клиента берёт уровень из снимка.
func _gain_xp(hero: Dictionary, amount: float) -> void:
	if _prog.is_empty() or _is_snapshot_prediction or amount <= 0.0 or int(hero.kind) != ArenaConstants.KIND_HERO:
		return
	hero.xp = float(hero.get("xp", 0.0)) + amount
	var lvl: int = int(hero.level)
	var top: int = max_level()
	while lvl < top and float(hero.xp) >= xp_for_level(lvl + 1):
		lvl += 1
	if lvl == int(hero.level):
		return
	var old_max: float = float(hero.hp_max)
	hero.level = lvl
	hero.hp_max = _hero_hp_max_at(int(hero.id), lvl)
	if bool(hero.alive) and float(hero.hp) > 0.0:
		hero.hp = minf(float(hero.hp_max), float(hero.hp) + float(hero.hp_max) - old_max)
	hero.level_up_tick = _tick
	_advance_skill_offer(int(hero.id), lvl)

func _team_xp(team: int, amount: float) -> void:
	for id: int in _hero_ids:
		if int(_entities[id].team) == team:
			_gain_xp(_entities[id], amount)

## Опыт за крипа делят вражеские для него герои рядом (живые), с бонусом за группу.
func _creep_xp(creep: Dictionary) -> void:
	if _prog.is_empty() or _is_snapshot_prediction:
		return
	var reach: float = float(_prog.get("xp_share_radius", 9.0))
	var takers: Array[Dictionary] = []
	for id: int in _hero_ids:
		var h: Dictionary = _entities[id]
		if int(h.team) == int(creep.team) or not bool(h.alive) or float(h.hp) <= 0.0:
			continue
		if Vector2(h.pos).distance_to(Vector2(creep.pos)) <= reach:
			takers.append(h)
	if takers.is_empty():
		return
	var n: float = float(takers.size())
	var each: float = float(_prog.get("xp_creep", 40.0)) * float(creep.get("xp_mult", 1.0)) * (1.0 + float(_prog.get("xp_share_bonus", 0.2)) * (n - 1.0)) / n
	for h: Dictionary in takers:
		_gain_xp(h, each)

## Разыскивается: серия без смерти не меньше wanted_streak.
func is_wanted(id: int) -> bool:
	return not _bounty.is_empty() and _sound_streak.get(id, 0) >= int(_bounty.get("wanted_streak", 3))


func team_level_total(team: int) -> int:
	var total: int = 0
	for id: int in _hero_ids:
		var hero: Dictionary = _entities[id]
		if int(hero.team) == team:
			total += int(hero.level)
	return total


func _bounty_multiplier(victim_id: int, killer_team: int) -> float:
	if _bounty.is_empty():
		return 1.0
	var mult: float = 1.0
	if is_wanted(victim_id):
		mult = minf(float(_bounty.get("max_multiplier", 2.0)), 1.0 + float(_bounty.get("extra_per_kill", 0.25)) * float(_sound_streak.get(victim_id, 0) - int(_bounty.get("bonus_above_kills", 2))))
	if killer_team in [0, 1] and team_level_total(1 - killer_team) - team_level_total(killer_team) >= int(_bounty.get("comeback_level_gap", 2)):
		mult *= 1.0 + float(_bounty.get("comeback_bonus", 0.05))
	return mult


func _record_ended_bounty(victim_id: int) -> void:
	# Hero death is already public under arena-0.7.0. No killer ID or position here.
	ended_bounties += 1
	_bounty_seq += 1
	_bounty_events.append({"seq": _bounty_seq, "tick": _tick, "victim": victim_id})
	while not _bounty_events.is_empty() and _tick - int(_bounty_events[0].tick) > ArenaSoundWire.RETAIN_TICKS:
		_bounty_events.pop_front()
	if _bounty_events.size() > ArenaSoundWire.LIMIT:
		_bounty_events.pop_front()


## Награда за убийство героя: базовая + за уровень жертвы; за жертву выше уровнем — больше (догоняющая механика).
func kill_bounty_xp(victim: Dictionary, killer: Dictionary) -> float:
	var vl: int = int(victim.get("level", 1))
	var kl: int = int(killer.get("level", 1))
	var bounty: float = float(_prog.get("xp_hero_base", 120.0)) + float(_prog.get("xp_hero_per_level", 30.0)) * float(vl - 1)
	return bounty * (1.0 + float(_prog.get("xp_comeback_per_level", 0.15)) * float(maxi(0, vl - kl)))

## Время до возрождения героя: растёт с уровнем и минутой матча (поздние смерти дороже).
func respawn_ticks_for(e: Dictionary) -> int:
	var secs: float = float(_cfg_map.get("respawn_sec", 8.0))
	if not _prog.is_empty():
		secs = float(_prog.get("respawn_base_sec", 6.0)) \
			+ float(_prog.get("respawn_per_level_sec", 1.5)) * float(maxi(0, int(e.get("level", 1)) - 1)) \
			+ float(_prog.get("respawn_per_minute_sec", 0.0)) * float(_tick) * TICK_DT / 60.0
		secs = clampf(secs, 1.0, float(_prog.get("respawn_max_sec", 30.0)))
	return int(round(secs / TICK_DT))

## Поздние волны крипов крепче: с late_start_sec множитель hp и урона растёт до late_max_mult.
func creep_late_mult() -> float:
	var start: float = float(_creep_cfg.get("late_start_sec", 0.0))
	var per_min: float = float(_creep_cfg.get("late_per_min_frac", 0.0))
	var now: float = float(_tick) * TICK_DT
	if per_min <= 0.0 or now <= start:
		return 1.0
	return minf(float(_creep_cfg.get("late_max_mult", 1.0)), 1.0 + per_min * (now - start) / 60.0)


func _collect_hero_ids() -> void:
	_hero_ids.clear()
	_structure_ids.clear()
	for id: int in _entity_ids:
		var k: int = int(_entities[id].kind)
		if k == ArenaConstants.KIND_HERO:
			_hero_ids.append(id)
		elif k == ArenaConstants.KIND_TOWER or k == ArenaConstants.KIND_CORE:
			_structure_ids.append(id)


func _team_can_see(team: int, entity: Dictionary) -> bool:
	if int(entity.kind) != ArenaConstants.KIND_HERO or int(entity.team) == team:
		return true
	# Погибший герой не прячется в кусте: тело и смерть видны всем (Bugbot PR #34).
	if not bool(entity.alive) or float(entity.hp) <= 0.0:
		return true
	# On the client, the server has already culled the snapshot. No reveal timer to reconstruct.
	if _is_snapshot_prediction:
		return true
	var zone: int = ArenaBrush.index_at(_brush_zones, Vector2(entity.pos))
	if zone < 0 or int(_brush_reveal_until.get(int(entity.id), 0)) > _tick:
		return true
	for scout_id: int in _hero_ids:
		var scout: Dictionary = _entities[scout_id]
		if int(scout.team) == team and bool(scout.alive) and float(scout.hp) > 0.0:
			if ArenaBrush.index_at(_brush_zones, Vector2(scout.pos)) == zone:
				return true
	# Решение (DECISIONS №17, по умолчанию): живые башни и Ядра команды видят героя
	# в кусте в своём радиусе атаки (до кромки тела) — под башней в кусте не спрятаться.
	# Крипы в кусты не видят.
	for sid: int in _structure_ids:
		var st: Dictionary = _entities[sid]
		if int(st.team) != team or not bool(st.alive) or float(st.hp) <= 0.0:
			continue
		var cfg: Dictionary = _tower_cfg if int(st.kind) == ArenaConstants.KIND_TOWER else _cfg_core
		if _edge_dist(st, entity) <= float(cfg.get("attack_range", 7.0)):
			return true
	return false


## Видит ли команда точку карты (куст: свой живой герой в том же кусте или своя башня/Ядро рядом).
func team_can_see_point(team: int, pos: Vector2) -> bool:
	var probe: Dictionary = {"id": -1, "kind": ArenaConstants.KIND_HERO, "team": -1, "alive": true, "hp": 1.0, "pos": pos, "body_radius": 0.0}
	return _team_can_see(team, probe)


func telegraph_visible(team: int, zone: Dictionary) -> bool:
	if int(zone.team) == team:
		return true
	var owner: Dictionary = _entities.get(int(zone.get("_owner", 0)), {})
	if not owner.is_empty() and _team_can_see(team, owner):
		return true
	return _tick >= int(zone.start_tick) and team_can_see_point(team, Vector2(zone.pos))


func _reveal_brush_hero(hero: Dictionary) -> void:
	if not _is_snapshot_prediction and not _brush_zones.is_empty() and _brush_reveal_ticks > 0:
		_brush_reveal_until[int(hero.id)] = _tick + _brush_reveal_ticks

func hero_team(id: int) -> int:
	return int(_entities[id].team) if _entities.has(id) else ArenaConstants.TEAM_NONE

## Public minimap schedule: use the lair, not the last combat position.
func guardian_spawn_hint() -> Dictionary:
	var boss: Dictionary = _entities.get(ArenaConstants.STRAZH_ID, {})
	if boss.is_empty() or bool(boss.alive):
		return {}
	var lair: Array = (_cfg_map.get("strazh", {}) as Dictionary).get("pos", [])
	if lair.size() != 2:
		return {}
	return {"id": ArenaConstants.STRAZH_ID, "pos": Vector2(float(lair[0]), float(lair[1])),
		"ticks": maxi(0, int(boss.get("respawn_tick", 0)) - _tick)}

## Вид одной сущности для HUD и тестов (копия нужных полей, без служебных).
func get_entity_view(id: int) -> Dictionary:
	if not _entities.has(id):
		return {}
	var e: Dictionary = _entities[id]
	return {
		"id": int(e.id), "team": int(e.team), "kind": int(e.kind),
		"alive": bool(e.alive), "pos": Vector2(e.pos), "rot": float(e.rot),
		"hp": maxf(0.0, float(e.hp)), "hp_max": float(e.hp_max),
		"stun": float(e.stun), "camp_move_multiplier": camp_move_multiplier(id),
		"level": int(e.level),
	}

## Восстановление состояния из декодированного снимка сервера — клиентское
## предсказание (scripts/client/game_client.gd) и тесты. Поля, которых нет в
## снимке (перезарядки, respawn_tick, параметры снарядов), заполняются
## нейтральными значениями; снаряды замораживаются, возрождение ждёт снимка.
## Восстановленная симуляция детерминированно продолжает ход: движение и касты
## героя считаются тем же кодом, что на сервере.
func restore_from_snapshot(state: Dictionary, own_id: int = 0) -> void:
	_blessing_banners.clear()
	# Перезарядку автоатаки снимок не несёт (Bugbot PR #28): без неё при переигрывании
	# ввода башни и Ядра стреляли бы каждый тик и «убивали» своего героя. Берём её из
	# прежнего предсказания (с поправкой на откат тиков), а для новой сущности —
	# полную перезарядку: предсказание не стреляет чаще сервера.
	var prev_tick: int = _tick
	var prev_cd: Dictionary[int, float] = {}
	## id → kind*8+team прежней сущности: переиспользованный id крипа (другой крип) не наследует перезарядку.
	var prev_sig: Dictionary[int, int] = {}
	# Состояние после setup() (первый снимок) — не предсказание: его перезарядкам не верим.
	for pid: int in (_entity_ids if _is_snapshot_prediction else ([] as Array[int])):
		var pe: Dictionary = _entities[pid]
		prev_cd[pid] = float(pe.get("attack_cd", 0.0)) + float(maxi(0, prev_tick - int(state.get("tick", 0)))) * TICK_DT
		prev_sig[pid] = int(pe.kind) * 8 + int(pe.team) + 2
	_tick = int(state.get("tick", 0))
	_entities.clear()
	_entity_ids.clear()
	_projectiles.clear()
	_zones.clear()
	_is_snapshot_prediction = true
	var gear: Dictionary = state.get("equipment", {})
	# Clear departed and hidden rows, then restore only visible equipment before replay.
	upgrades.restore_choices(state.get("skill_upgrades", {}))
	economy.clear_equipment()
	for hero: int in gear:
		economy.apply_equipment(hero, gear[hero])
	_hero_haste_until.clear()
	_grid.clear()
	# Награду за Стража задаёт только снимок (байт level Стража); без Стража в снимке её нет.
	_buff_until.clear()
	# Итог матча объявляет только сервер (RESULT): если предсказание успело
	# «снести» Ядро раньше сервера, снимок снимает этот флаг, иначе tick()
	# больше не переигрывает ввод и герой замирает (Bugbot/Codex, PR #9).
	_finished = false
	_winner_team = ArenaConstants.TEAM_NONE
	for e_src: Dictionary in state.get("entities", []):
		var e: Dictionary = {
			"id": int(e_src.get("id", 0)),
			"team": int(e_src.get("team", 0)),
			"kind": int(e_src.get("kind", 0)),
			"alive": bool(e_src.get("alive", false)),
			"pos": Vector2(e_src.get("pos", Vector2.ZERO)),
			"rot": float(e_src.get("rot", 0.0)),
			"hp": float(e_src.get("hp", 0.0)),
			"hp_max": float(e_src.get("hp_max", 1.0)),
			"level": int(e_src.get("level", 1)),
			"kills": int(e_src.get("kills", 0)),
			"deaths": int(e_src.get("deaths", 0)),
			"stun": float(e_src.get("stun", 0.0)),
			"respawn_tick": 0, "attack_cd": 0.0, "dmg_dealt": 0.0, "shot_target": 0, "shot_tick": -1000, "aggro_id": 0, "engaged_tick": -100000, "last_hit_by": 0, "last_hero_hit_by": 0, "last_hero_hit_tick": 0,
			"skill_cd": PackedFloat32Array([0.0, 0.0, 0.0]),
		}
		var full_cd: float = _attack_cooldown_of(int(e.kind), int(e.id))
		var same: bool = prev_cd.has(int(e.id)) and int(prev_sig.get(int(e.id), -1)) == int(e.kind) * 8 + int(e.team) + 2
		if int(e.id) == own_id:
			var own_cds: PackedFloat32Array = state.get("own_skill_cds", PackedFloat32Array())
			if own_cds.size() == ArenaConstants.SKILL_COUNT:
				e.skill_cd = own_cds.duplicate()
		e.attack_cd = minf(full_cd, float(prev_cd[int(e.id)])) if same else full_cd
		if int(e.kind) == ArenaConstants.KIND_HERO:
			# Эффекты умений из снимка (arena-0.6.0): предсказание под контролем = сервер.
			var base: int = int(state.get("tick", 0))
			e.shield = float(e_src.get("shield", 0.0))
			e.shield_until = base + int(e_src.get("shield_t", 0))
			e.slow_until = base + int(e_src.get("slow_t", 0))
			e.slow_mult = float(e_src.get("slow_mult", 1.0))
			e.root_until = base + int(e_src.get("root_t", 0))
			e.haste_until = base + int(e_src.get("haste_t", 0))
			e.haste_mult = float(e_src.get("haste_mult", 1.0))
			e.taunt_until = base + int(e_src.get("taunt_t", 0))
			e.taunt_by = int(e_src.get("taunt_by", 0))
			e.dr_until = base + int(e_src.get("dr_t", 0))
			e.dr_mult = float(e_src.get("dr_mult", 1.0))
			e.attack_count = int(e_src.get("attack_count", 0))
			e.passive_ready_tick = base + int(e_src.get("passive_t", 0))
		if int(e.kind) == ArenaConstants.KIND_CREEP:
			# Множители dev12 живут только на сервере: на клиенте выводим их из тика и hp_max
			# (крип не крепче нынешнего позднего множителя), протокол не меняется.
			var base_hp: float = float(_creep_cfg.get("hp_max", 300.0))
			# Награда за Стража тоже сидит в hp_max (reward_creep_hp_mult): если отношение больше
			# нынешнего позднего множителя, делим на неё и зажимаем в [1, поздний множитель].
			var late_now: float = creep_late_mult()
			var ratio: float = maxf(1.0, float(e.hp_max) / maxf(1.0, base_hp))
			if _blessing_enabled() and int(e.level) >= ArenaStrazhBlessing.EMPOWERED:
				ratio /= _blessing_health_factor(int(e.level))
				if int(e.level) == ArenaStrazhBlessing.BANNER:
					_blessing_banners[int(e.id)] = int(e.team)
			elif ratio > late_now + 0.001:
				ratio /= maxf(1.0, float(_strazh_cfg.get("reward_creep_hp_mult", 1.0)))
			e.dmg_mult = clampf(ratio, 1.0, late_now)
		if int(e.kind) == ArenaConstants.KIND_STRAZH:
			e.power = maxf(1.0, float(e.hp_max) / maxf(1.0, float(_strazh_cfg.get("hp_max", 3000.0))))
			_restore_strazh_buff(int(e.level))
			e.boss_phase = (int(e.level) >> ArenaConstants.STRAZH_PHASE_SHIFT) & ArenaConstants.STRAZH_PHASE_MASK
		if int(e.kind) == ArenaConstants.KIND_CAMP:
			var holder_id: int = int(e_src.get("target", 0))
			var secs: float = float(e_src.get("stun", 0.0))
			if not bool(e.alive) and holder_id > 0 and secs > 0.0:
				var expire: int = _tick + ArenaCampRules.ticks(secs)
				_hero_haste_until[holder_id] = maxi(_hero_haste_until.get(holder_id, 0), expire)
				e.charge_owner = holder_id
				e.charge_until = expire
			e.stun = 0.0
			# Ревью №34: предсказание мерит зону боя от центра лагеря, как сервер.
			var site: Dictionary = _camp_site_of(int(e.id))
			if not site.is_empty():
				e.camp_id = int(site.camp_id)
				e.camp_center = site.center
				e.camp_home = site.home
				e.camp_reward = site.reward
			e.camp_phase = int(e.level) if bool(e.alive) else ArenaCampRules.State.GUARD
		_entities[int(e.id)] = e
		_entity_ids.append(int(e.id))
	_entity_ids.sort()
	_collect_hero_ids()
	# Пул id крипов пересобирается из снимка: заняты живые крипы,
	# свободны дырки диапазона до максимального выданного id.
	_creep_id_high = ArenaConstants.CREEP_ID_FIRST - 1
	for e_r: Dictionary in _entities.values():
		if int(e_r.kind) == ArenaConstants.KIND_CREEP:
			_creep_id_high = maxi(_creep_id_high, int(e_r.id))
	_creep_free_ids.clear()
	for candidate: int in range(ArenaConstants.CREEP_ID_FIRST, _creep_id_high + 1):
		if not _entities.has(candidate):
			_creep_free_ids.append(candidate)
	var max_proj_id: int = 0
	for p_src: Dictionary in state.get("projectiles", []):
		var pid: int = int(p_src.get("id", 0))
		max_proj_id = maxi(max_proj_id, pid)
		_projectiles.append({
			"id": pid, "team": int(p_src.get("team", 0)),
			"pos": Vector2(p_src.get("pos", Vector2.ZERO)), "rot": 0.0,
			"speed": 0.0, "life": 0.0, "damage": 0.0, "radius": 0.0, "owner_id": 0,
		})
	if max_proj_id >= MAX_PROJECTILE_ID:
		_next_projectile_id = 1
	else:
		_next_projectile_id = max_proj_id + 1

## Полная статистика для экрана итогов (только герои).
func get_result() -> Dictionary:
	var players: Array[Dictionary] = []
	for id: int in _hero_ids:
		var e: Dictionary = _entities[id]
		players.append({
			"id": id,
			"team": int(e.team),
			"hero": str(hero_cfg_of(id).get("id", "")),
			"kills": int(e.kills),
			"deaths": int(e.deaths),
			"assists": _assists.get(id, 0),
			"dmg_dealt": int(round(float(e.dmg_dealt))),
			"level": int(e.level),
		})
	return {
		"winner_team": _winner_team,
		"ticks": _tick,
		"duration_sec": int(round(float(_tick) * TICK_DT)),
		"players": players,
	}

# ---------- отладочные крючки: только для тестов и авторского сценария ----------

func debug_place(entity_id: int, pos: Vector2) -> void:
	if _entities.has(entity_id):
		_entities[entity_id].pos = _clamp_to_map(pos)
		_grid.clear() # телепорт вне тика: до перестройки — полный перебор

func debug_set_next_projectile_id(value: int) -> void:
	_next_projectile_id = clampi(value, 1, MAX_PROJECTILE_ID)

func debug_damage(entity_id: int, amount: float, attacker_id: int = 0) -> void:
	if _entities.has(entity_id):
		_apply_damage(_entities[entity_id], amount, attacker_id)

## Тестовый крючок: опыт герою (как от боя), с проверкой нового уровня.
func debug_give_xp(entity_id: int, amount: float) -> void:
	if _entities.has(entity_id):
		_gain_xp(_entities[entity_id], amount)

## Тестовый крючок: создать крипа команды в точке (id берётся из пула).
func debug_spawn_creep(team: int, pos: Vector2) -> int:
	_grid.clear()
	return _spawn_creep(team, _clamp_to_map(pos))

# ---------- основной тик ----------

## inputs: Array словарей {"id": int, "seq": int, "move": Vector2, "cast": int, "aim": Vector2}.
## Ввод, не прошедший проверку, молча отбрасывается — сервер авторитетен.
func tick(inputs: Array) -> void:
	if _finished:
		return
	_tick += 1
	if not _is_snapshot_prediction:
		economy.advance(_tick, ArenaConstants.TICK_RATE)
	# Волны крипов: спавн детерминирован номером тика, без RNG (решение №9).
	_tick_blessing(inputs)
	_tick_creep_waves()
	_spawn_river_spirit_if_due()
	_rebuild_grid()
	var by_id: Dictionary[int, Dictionary] = {}
	for raw: Dictionary in inputs:
		by_id[int(raw.get("id", 0))] = raw
	# 1. Перезарядки идут у всех сущностей (и у мёртвых, и у ядер) — в одном месте.
	for id: int in _entity_ids:
		_tick_cooldowns(_entities[id])
	# 2. Движение всех героев. Умения разбираются только после, чтобы проверка дальности
	#    не зависела от порядка id. Кто оглушён в начале тика, не действует весь тик.
	var casters: Array[int] = []
	for id: int in _entity_ids:
		var e: Dictionary = _entities[id]
		if int(e.kind) == ArenaConstants.KIND_CREEP:
			_tick_creep_combat(e)
			continue
		if int(e.kind) != ArenaConstants.KIND_HERO:
			continue
		var inp: Dictionary = by_id.get(id, {})
		_advance_skill_offer(id, int(e.level))
		_recall_input(id, e, inp)
		if _tick_hero_move(e, inp):
			casters.append(id)
		_tick_regen(e)
		_tick_stones(e)
	# 3. Умения. Одновременная смерть: герой, которого добило чужое умение раньше в этом же тике
	#    (hp <= 0, но смерть ещё не обработана), всё равно колдует — иначе исход зависел бы от порядка id.
	#    Список casters зафиксирован до первого каста: оглушение от умения соперника
	#    в этом же тике начнёт действовать со следующего, поэтому обмен ударами симметричен.
	for id: int in casters:
		var inp: Dictionary = by_id.get(id, {})
		_tick_hero_cast(_entities[id], inp)
	_tick_projectiles()
	_tick_zones()
	_tick_auto_attacks(by_id)
	_tick_side_camps()
	_tick_river_spirit()
	_tick_deaths_and_respawns()
	_recall_complete()
	_tick_xp_trickle()
	_flush_readout()
	_check_win()

## Опыт со временем всем героям раз в секунду (и мёртвым): отставший не застревает на 1 уровне.
func _tick_xp_trickle() -> void:
	if _prog.is_empty() or _is_snapshot_prediction or _tick % ArenaConstants.TICK_RATE != 0:
		return
	var amount: float = float(_prog.get("xp_trickle_per_sec", 0.0))
	for id: int in _hero_ids:
		_gain_xp(_entities[id], amount)

func _tick_cooldowns(e: Dictionary) -> void:
	e.attack_cd = maxf(0.0, float(e.attack_cd) - TICK_DT)
	var cds: PackedFloat32Array = e.skill_cd
	for i: int in range(cds.size()):
		cds[i] = maxf(0.0, float(cds[i]) - TICK_DT)
	e.skill_cd = cds

## Двигает героя. Возвращает true, если герой жив и не оглушён (то есть может колдовать в этом тике).
func _tick_hero_move(e: Dictionary, inp: Dictionary) -> bool:
	if not bool(e.alive):
		return false
	if float(e.stun) > 0.0:
		e.stun = maxf(0.0, float(e.stun) - TICK_DT)
		return false
	var mv: Vector2 = inp.get("move", Vector2.ZERO)
	var move_dir: Vector2 = Vector2(mv).limit_length(1.0)
	var taunter: Dictionary = taunter_of(e)
	if not taunter.is_empty():
		# Спровоцированный идёт к провокатору до дальности своей атаки и не колдует.
		var to_t: Vector2 = Vector2(taunter.pos) - Vector2(e.pos)
		var reach_t: float = float(hero_cfg_of(int(e.id)).get("attack_range", 2.0))
		move_dir = to_t.normalized() if _edge_dist(e, taunter) > reach_t else Vector2.ZERO
	if is_rooted(e):
		return true # обездвижен: стоит, но бьёт и колдует
	if move_dir.length_squared() > 0.000001:
		var speed: float = (float(hero_cfg_of(int(e.id)).get("move_speed", 5.0)) + economy.bonus(int(e.id), "move_speed")) * camp_move_multiplier(int(e.id)) * status_speed_mult(e)
		e.pos = _move_body(Vector2(e.pos), move_dir * speed * TICK_DT, _body_radius(e))
		e.rot = move_dir.angle()
	return true

func _tick_hero_cast(e: Dictionary, inp: Dictionary) -> void:
	if not taunter_of(e).is_empty():
		return
	var cast: int = int(inp.get("cast", ArenaConstants.SKILL_NONE))
	if cast >= 1 and cast <= ArenaConstants.SKILL_COUNT:
		_try_cast(e, cast - 1, Vector2(inp.get("aim", Vector2.ZERO)), bool(inp.get("aimed", false)))

## Доля дальности для зоны: прицел клиента учитывается, только если зона ставимая.
## place_frac 0 (землетрясение Гранита) — всегда на герое, флагу aimed не верим (ревью #43).
static func aoe_place_frac(skill: Dictionary, aim: Vector2, aimed: bool) -> float:
	var place_frac: float = float(skill.get("place_frac", 0.6))
	if aimed and place_frac > 0.0:
		return minf(aim.length(), 1.0)
	return place_frac

func _aimed_hero(e: Dictionary, reach: float, dir: Vector2) -> Dictionary:
	var best: Dictionary = {}
	# -INF: в зоне действия всегда есть цель — лучше всего совпавшая с прицелом, даже сбоку
	# или сзади; иначе направленное умение молча не срабатывало (ревью #43).
	var score: float = -INF
	for id: int in _hero_ids:
		var other: Dictionary = _entities[id]
		var offset: Vector2 = Vector2(other.pos) - Vector2(e.pos)
		if int(other.team) == int(e.team) or not bool(other.alive) or float(other.hp) <= 0.0:
			continue
		if offset.length_squared() > reach * reach or not _team_can_see(int(e.team), other) or is_protected(other):
			continue
		var alignment: float = dir.dot(offset.normalized())
		if alignment > score:
			score = alignment
			best = other
	return best

func _advance_skill_offer(hero: int, level: int) -> void:
	if not _is_snapshot_prediction and upgrades.enabled:
		upgrades.advance(hero, level, _tick, String(hero_cfg_of(hero).get("role", "")))


func choose_skill_upgrade(hero: int, level: int, choice: int, tick: int) -> bool:
	return not _is_snapshot_prediction and not _finished and _entities.has(hero) and upgrades.choose(hero, level, choice, tick)


func bot_skill_upgrade(hero: int, tick: int) -> void:
	if not upgrades.enabled:
		return
	var pending := upgrades.offer(hero)
	if not pending.is_empty() and tick >= int(pending.get("bot_ready", tick)):
		var selection := upgrades.bot_choice(hero, String(hero_cfg_of(hero).get("role", "")))
		choose_skill_upgrade(hero, int(pending.level), selection, tick)


func skill_view(hero: int, slot: int) -> Dictionary:
	var skills: Array = hero_cfg_of(hero).get("skills", [])
	if slot < 0 or slot >= skills.size():
		return {}
	return upgrades.effective_skill(hero, slot, skills[slot])


func shop_available(hero: int) -> bool:
	if not economy.enabled or _is_snapshot_prediction or _finished:
		return false
	var e: Dictionary = _entities.get(hero, {})
	return not e.is_empty() and int(e.kind) == ArenaConstants.KIND_HERO \
		and bool(e.alive) and float(e.hp) > 0.0 \
		and Vector2(e.pos).distance_to(_own_core_pos(int(e.team))) <= float(_cfg_map.get("fountain_radius", 4.0))


func buy_equipment(hero: int, item: int) -> bool:
	if not shop_available(hero) or not economy.purchase(hero, item):
		return false
	var e: Dictionary = _entities[hero]
	var old_max := float(e.hp_max)
	e.hp_max = _hero_hp_max_at(hero, int(e.level))
	# Keep missing HP fixed, exactly as with a level-up.
	e.hp = minf(float(e.hp_max), float(e.hp) + float(e.hp_max) - old_max)
	return true


func bot_shop(hero: int) -> void:
	if not shop_available(hero):
		return
	var item := economy.next_for_role(hero, String(hero_cfg_of(hero).get("role", "")))
	if item > 0:
		buy_equipment(hero, item)


func _economy_team_reward(team: int, rule: String) -> void:
	if not economy.enabled:
		return
	for hero: int in _hero_ids:
		if int(_entities[hero].team) == team:
			economy.reward(hero, rule)


func recall_enabled() -> bool:
	return not _is_snapshot_prediction and bool(_recall.get("enabled", false))


func recall_active_until(id: int) -> int:
	return _recall_until.get(id, 0)


func recall_state(id: int) -> Dictionary:
	return {
		"until": _recall_until.get(id, 0), "ready": _recall_ready.get(id, 0),
		"duration": maxi(1, _secs_ticks(float(_recall.get("channel_sec", 0.0)))),
	}


func bot_should_recall(id: int, nearest_foe: float) -> bool:
	if not recall_enabled() or nearest_foe <= float(_recall.bot_clearance):
		return false
	var e: Dictionary = _entities.get(id, {})
	return not e.is_empty() and _can_recall(id, e) \
		and Vector2(e.pos).distance_to(_own_core_pos(int(e.team))) > float(_recall.bot_min_fountain_distance)


func _can_recall(id: int, e: Dictionary) -> bool:
	return bool(e.alive) and float(e.hp) > 0.0 and float(e.stun) <= 0.0 and not is_rooted(e) \
		and taunter_of(e).is_empty() and _tick >= _recall_ready.get(id, 0) \
		and not _recall_until.has(id) and Vector2(e.pos).distance_to(_own_core_pos(int(e.team))) > float(_cfg_map.get("fountain_radius", 4.0))


func _recall_input(id: int, e: Dictionary, inp: Dictionary) -> void:
	if not recall_enabled():
		return
	var busy := not Vector2(inp.get("move", Vector2.ZERO)).is_zero_approx() \
		or int(inp.get("cast", ArenaConstants.SKILL_NONE)) != ArenaConstants.SKILL_NONE or bool(inp.get("attack", false))
	var disabled := not bool(e.alive) or float(e.hp) <= 0.0 or float(e.stun) > 0.0 \
		or is_rooted(e) or not taunter_of(e).is_empty()
	if busy or disabled:
		_recall_until.erase(id)
		return
	if bool(inp.get("recall", false)) and _can_recall(id, e):
		var length := maxi(1, _secs_ticks(float(_recall.channel_sec)))
		_recall_until[id] = _tick + length
		_recall_ready[id] = _tick + maxi(length, _secs_ticks(float(_recall.cooldown_sec)))


func _recall_complete() -> void:
	if not recall_enabled():
		return
	# Completion follows damage and death, including events on the deadline tick.
	for id: int in _recall_until.keys():
		var e: Dictionary = _entities[id]
		if not bool(e.alive) or float(e.hp) <= 0.0 or float(e.stun) > 0.0 or is_rooted(e) or not taunter_of(e).is_empty():
			_recall_until.erase(id)
		elif _tick >= _recall_until[id]:
			_recall_until.erase(id)
			e.pos = _hero_spawn_pos(int(e.team), float(e.get("spawn_slot", 0.0)))
			e.rot = _hero_spawn_rot(int(e.team))


func _tick_regen(e: Dictionary) -> void:
	if int(e.kind) != ArenaConstants.KIND_HERO or not bool(e.alive):
		return
	# Фонтан не воскрешает: при hp <= 0 герой уже считается погибшим и ждёт обработки смерти.
	if float(e.hp) <= 0.0 or float(e.hp) >= float(e.hp_max):
		return
	if Vector2(e.pos).distance_to(_own_core_pos(int(e.team))) <= float(_cfg_map.get("fountain_radius", 4.0)):
		var regen: float = float(_cfg_map.get("fountain_regen_hp", 10.0)) * TICK_DT
		# Реген фонтана в журнал боя не пишется: он забивал кольцо событий (ревью #40).
		e.hp = minf(float(e.hp_max), float(e.hp) + regen)
	elif recall_enabled():
		var delay := _secs_ticks(float(_recall.regen_delay_sec))
		if _tick - _recall_damage_at.get(int(e.id), 0) >= delay:
			var recovery := float(e.hp_max) * float(_recall.regen_hp_fraction_per_sec) * TICK_DT
			e.hp = minf(float(e.hp_max), float(e.hp) + recovery)

func _configure_stones() -> void:
	_stone_rules = _cfg_map.get("stone_effects", {})
	_heal_stone = Vector2.INF
	_speed_stone = Vector2.INF
	_speed_stone_inside.clear()
	_speed_stone_ready.clear()
	stone_healed_hp = 0.0
	stone_speed_activations = 0
	if not bool(_stone_rules.get("enabled", false)):
		return
	for site: Dictionary in _cfg_map.get("stones", []):
		var raw: Variant = site.get("pos", [])
		if not raw is Array or (raw as Array).size() != 2:
			continue
		var point := Vector2(float(raw[0]), float(raw[1]))
		match String(site.get("kind", "")):
			"heal": _heal_stone = point
			"speed": _speed_stone = point


func stone_rules() -> Dictionary:
	return _stone_rules if _heal_stone.is_finite() else {}


func bot_heal_stone_goal(pos: Vector2, hp_frac: float) -> Vector2:
	if not _heal_stone.is_finite() or hp_frac >= float(_stone_rules.get("bot_heal_below_hp_frac", 0.0)):
		return Vector2.INF
	var radius := float(_stone_rules.get("effect_radius", 0.0))
	var offset := pos - _heal_stone
	if offset.length() > radius + float(_stone_rules.get("bot_heal_seek_margin", 0.0)):
		return Vector2.INF
	if offset.length() <= radius:
		return pos
	return _heal_stone + offset.normalized() * maxf(0.0, radius - float(_stone_rules.get("bot_goal_inset", 0.0)))


func _tick_stones(e: Dictionary) -> void:
	if _is_snapshot_prediction or not bool(e.alive) or float(e.hp) <= 0.0:
		return
	if not _heal_stone.is_finite() and not _speed_stone.is_finite():
		return
	var radius := float(_stone_rules.get("effect_radius", 0.0))
	if radius <= 0.0:
		return
	var pos: Vector2 = e.pos
	if _heal_stone.is_finite() and pos.distance_squared_to(_heal_stone) <= radius * radius:
		var before := float(e.hp)
		_heal_with_readout(e, maxf(0.0, float(_stone_rules.get("heal_hp_per_sec", 0.0))) * TICK_DT)
		stone_healed_hp += float(e.hp) - before
	var id := int(e.id)
	var inside := _speed_stone.is_finite() and pos.distance_squared_to(_speed_stone) <= radius * radius
	var was_inside := bool(_speed_stone_inside.get(id, false))
	if not inside:
		if was_inside:
			_speed_stone_inside.erase(id)
		return
	if was_inside:
		return
	_speed_stone_inside[id] = true
	if _tick < int(_speed_stone_ready.get(id, 0)) or int(e.get("haste_until", 0)) > _tick or camp_move_multiplier(id) > 1.0:
		return
	var multiplier := maxf(1.0, float(_stone_rules.get("speed_multiplier", 1.0)))
	var duration := float(_stone_rules.get("speed_duration_sec", 0.0))
	if multiplier <= 1.0 or duration <= 0.0:
		return
	# Existing haste status is already replicated and predicted by the client.
	e.haste_mult = multiplier
	e.haste_until = _tick + _secs_ticks(duration)
	e.stone_haste = true
	_speed_stone_ready[id] = _tick + _secs_ticks(maxf(duration, float(_stone_rules.get("speed_cooldown_sec", 0.0))))
	stone_speed_activations += 1


func _try_cast(e: Dictionary, skill_index: int, aim: Vector2, aimed: bool = false) -> void:
	var cds: PackedFloat32Array = e.get("skill_cd", PackedFloat32Array())
	if skill_index < 0 or skill_index >= cds.size() or float(cds[skill_index]) > 0.0:
		return
	var skill := skill_view(int(e.id), skill_index)
	if skill.is_empty():
		return
	var impact: int = ArenaImpactStyle.effect_id(str(skill.get("name_key", "")))
	var dir: Vector2 = aim.limit_length(1.0)
	if dir.length_squared() < 0.000001:
		dir = Vector2.from_angle(float(e.rot))
	else:
		dir = dir.normalized()
	var kind: String = str(skill.get("kind", ""))
	if kind == "dash" and is_rooted(e):
		return # обездвиженный не делает рывок; перезарядка не тратится
	match kind:
		"projectile":
			var speed: float = maxf(1.0, float(skill.get("speed", 16.0)))
			var projectile_id: int = _alloc_projectile_id()
			if projectile_id == 0:
				return # все id заняты живыми снарядами: выстрел не происходит, перезарядка не тратится
			_projectiles.append({
				"id": projectile_id,
				"team": int(e.team),
				"owner_id": int(e.id),
				"impact": impact,
				"pos": Vector2(e.pos) + dir * float(skill.get("spawn_offset", 0.8)),
				"rot": dir.angle(),
				"speed": speed,
				"radius": float(skill.get("radius", 0.6)),
				"damage": float(skill.get("damage", 0.0)),
				"life": float(skill.get("range", 10.0)) / speed,
				"stun_sec": float(skill.get("stun_sec", 0.0)),
				"root_sec": float(skill.get("root_sec", 0.0)),
				"slow_sec": float(skill.get("slow_sec", 0.0)),
				"slow_mult": float(skill.get("slow_mult", 1.0)),
			})
		"target":
			var reach: float = float(skill.get("range", 9.0))
			var target: Dictionary = _aimed_hero(e, reach, dir) if aimed else _nearest_of(e, ArenaConstants.KIND_HERO, reach)
			if target.is_empty():
				return
			if float(target.hp) <= 0.0:
				return # цель уже добита в этом тике: умение не тратится
			_impact_damage(target, float(skill.get("damage", 0.0)), int(e.id), impact)
			_apply_cc(target, skill)
		"aoe":
			var place: Vector2 = _clamp_to_map(Vector2(e.pos) + dir * float(skill.get("range", 10.0)) * aoe_place_frac(skill, aim, aimed))
			var start_tick: int = _tick + maxi(0, int(round(float(skill.get("windup_sec", 0.0)) / TICK_DT)))
			_zones.append({
				"cast_tick": _tick,
				"start_tick": start_tick,
				"team": int(e.team),
				"owner_id": int(e.id),
				"impact": impact,
				"pos": place,
				"radius": float(skill.get("radius", 3.0)),
				"dps": float(skill.get("damage", 0.0)) / maxf(0.01, float(skill.get("dot_sec", 1.0))),
				"until_tick": start_tick + int(round(float(skill.get("dot_sec", 1.0)) / TICK_DT)),
				"stun_sec": float(skill.get("stun_sec", 0.0)),
				"root_sec": float(skill.get("root_sec", 0.0)),
				"slow_sec": float(skill.get("slow_sec", 0.0)),
				"slow_mult": float(skill.get("slow_mult", 1.0)),
				"hit": {},
			})
		"dash":
			# Рывок: проходит range шагами с обходом препятствий, бьёт врагов в radius у конца пути.
			var dist: float = float(skill.get("range", 5.0))
			var steps: int = maxi(1, int(ceil(dist / 0.5)))
			for _i: int in range(steps):
				e.pos = _move_body(Vector2(e.pos), dir * (dist / float(steps)), _body_radius(e))
			e.rot = dir.angle()
			# Ревью #35: рывок длиннее запаса сетки (GRID_PAD) — пересобрать сетку, чтобы
			# поиск целей в этом же тике видел героя на новом месте.
			_rebuild_grid()
			var hit_r: float = float(skill.get("radius", 1.6))
			var dmg: float = float(skill.get("damage", 0.0))
			for id: int in _entity_ids:
				var t: Dictionary = _entities[id]
				if int(t.team) == int(e.team) or int(t.team) == ArenaConstants.TEAM_NONE or not bool(t.alive) or float(t.hp) <= 0.0:
					continue
				if int(t.kind) != ArenaConstants.KIND_HERO and int(t.kind) != ArenaConstants.KIND_CREEP:
					continue
				if _edge_dist(e, t) > hit_r:
					continue
				if dmg > 0.0:
					_impact_damage(t, dmg, int(e.id), impact)
				else:
					_impact_marker(t, impact)
				_apply_cc(t, skill)
		"shield":
			var holder: Dictionary = _weakest_ally(e, float(skill.get("range", 8.0))) if str(skill.get("target", "self")) == "ally" else e
			_impact_marker(holder, impact)
			holder.shield = float(skill.get("amount", 200.0)) * hero_power_mult(e)
			holder.shield_until = _tick + _secs_ticks(float(skill.get("duration_sec", 4.0)))
		"heal":
			var heal_r: float = float(skill.get("radius", 0.0))
			for id: int in _hero_ids:
				var a: Dictionary = _entities[id]
				if int(a.team) != int(e.team) or not bool(a.alive) or float(a.hp) <= 0.0:
					continue
				if id != int(e.id) and Vector2(a.pos).distance_to(Vector2(e.pos)) > heal_r:
					continue
				_impact_effect = impact
				_heal_with_readout(a, float(skill.get("amount", 150.0)) * hero_power_mult(e))
				_impact_effect = 0
		"warcry":
			# Клич Рубежа: враги-герои в радиусе спровоцированы, сам получает снижение урона.
			var cry_r: float = float(skill.get("radius", 4.0))
			for id: int in _hero_ids:
				var t: Dictionary = _entities[id]
				if int(t.team) == int(e.team) or not bool(t.alive) or float(t.hp) <= 0.0:
					continue
				if not _team_can_see(int(e.team), t) or _edge_dist(e, t) > cry_r:
					continue
				_apply_cc(t, {"taunt_sec": float(skill.get("taunt_sec", 1.25)), "taunt_by": int(e.id)})
				_impact_marker(t, impact)
			_impact_marker(e, impact)
			e.dr_until = _tick + _secs_ticks(float(skill.get("duration_sec", 4.0)))
			e.dr_mult = clampf(1.0 - float(skill.get("damage_reduction", 0.35)), 0.0, 1.0)
		"haste":
			_impact_marker(e, impact)
			e.haste_until = _tick + _secs_ticks(float(skill.get("duration_sec", 3.0)))
			e.stone_haste = false
			e.haste_mult = clampf(float(skill.get("mult", 1.3)), 1.0, 2.0)
		_:
			return
	cds[skill_index] = float(skill.get("cooldown", 1.0)) * economy.cooldown_factor(int(e.id))
	e.skill_cd = cds
	# Ревью #45: сначала раскрыть героя (каст из куста раскрывает его по правилам), потом
	# записать звук. Аудитория — только команды, которые видят героя после раскрытия:
	# звук из куста не выдаёт того, кто остаётся скрытым.
	_reveal_brush_hero(e)
	_record_sound(e, ArenaSoundWire.SKILL + skill_index)

## Возвращает свободный id снаряда или 0, если заняты все 65535 (практически недостижимо).
func _alloc_projectile_id() -> int:
	for _attempt: int in range(MAX_PROJECTILE_ID):
		var candidate: int = _next_projectile_id
		_next_projectile_id = 1 if candidate >= MAX_PROJECTILE_ID else candidate + 1
		var taken: bool = false
		for p: Dictionary in _projectiles:
			if int(p.id) == candidate:
				taken = true
				break
		if not taken:
			return candidate
	push_error("ArenaSim: все id снарядов заняты, выстрел отменён")
	return 0

func _tick_projectiles() -> void:
	if _is_snapshot_prediction:
		return
	var keep: Array[Dictionary] = []
	for p: Dictionary in _projectiles:
		var step: Vector2 = Vector2.from_angle(float(p.rot)) * float(p.speed) * TICK_DT
		p.pos = Vector2(p.pos) + step
		p.life = float(p.life) - TICK_DT
		var hit_id: int = _projectile_hit_id(p)
		if hit_id != 0:
			_impact_damage(_entities[hit_id], float(p.damage), int(p.owner_id), int(p.get("impact", 0)))
			_apply_cc(_entities[hit_id], p)
			continue
		if float(p.life) > 0.0:
			keep.append(p)
	_projectiles = keep

func _projectile_hit_id(p: Dictionary) -> int:
	var best_id: int = 0
	var best_dist: float = 0.0
	for id: int in _entity_ids:
		var e: Dictionary = _entities[id]
		# Погибшая в этом тике сущность (hp <= 0) остаётся целью: снаряд гасится о неё, повторный урон
		# отсекает _apply_damage. Иначе снаряд пролетал бы сквозь умирающего героя в ядро позади.
		if int(e.team) == int(p.team) or not bool(e.alive):
			continue
		if int(e.kind) == ArenaConstants.KIND_CAMP and not _camp_can_be_hit(e, int(p.get("owner_id", 0))):
			continue
		# Закрытая воротами башня или Ядро снаряд не гасят: он летит дальше (Bugbot PR #28).
		if is_protected(e):
			continue
		var body_radius: float = _body_radius(e)
		var dist: float = Vector2(e.pos).distance_to(Vector2(p.pos))
		if dist > body_radius + float(p.radius):
			continue
		# Снаряд попадает в тело, чей центр ближе к снаряду, а не в меньший id: иначе
		# герой или Ядро (id 1..4) перехватывали шар у крипа (id от 10) при двойном
		# касании (Bugbot, PR #16). Знаковый зазор dist - radius не годится: при
		# глубоком касании он подыгрывает крупным телам (Bugbot, PR #23). При
		# равенстве (в пределах эпсилона) — меньший id.
		if best_id == 0 or dist < best_dist - 0.0001:
			best_id = id
			best_dist = dist
	return best_id

func _tick_zones() -> void:
	var keep: Array[Dictionary] = []
	for z: Dictionary in _zones:
		if _tick < int(z.start_tick):
			keep.append(z)
			continue
		for id: int in _entity_ids:
			var e: Dictionary = _entities[id]
			var effect_kind: int = int(e.kind)
			if int(e.team) == int(z.team) or not bool(e.alive):
				continue
			if effect_kind not in [ArenaConstants.KIND_HERO, ArenaConstants.KIND_RIVER_SPIRIT] and (effect_kind != ArenaConstants.KIND_CAMP or not _camp_can_be_hit(e, int(z.owner_id))):
				continue
			if Vector2(e.pos).distance_to(Vector2(z.pos)) <= float(z.radius):
				# Ревью #44: метка удара (effect) только на первом касании цели — тики DoT без отдачи.
				if not z.has("struck"):
					z["struck"] = {}
				var struck: Dictionary = z.struck
				var zone_effect: int = 0 if struck.has(id) else int(z.get("impact", 0))
				struck[id] = true
				_impact_damage(e, float(z.dps) * TICK_DT, int(z.owner_id), zone_effect)
				# Замедление держится, пока цель в зоне; оглушение и путы — один раз на цель.
				if float(z.get("slow_sec", 0.0)) > 0.0:
					_apply_cc(e, {"slow_sec": z.slow_sec, "slow_mult": z.slow_mult})
				var hit: Dictionary = z.get("hit", {})
				if not hit.has(id) and (float(z.get("stun_sec", 0.0)) > 0.0 or float(z.get("root_sec", 0.0)) > 0.0):
					hit[id] = true
					_apply_cc(e, {"stun_sec": z.get("stun_sec", 0.0), "root_sec": z.get("root_sec", 0.0)})
		# after windup, the original duration and damage per tick are unchanged.
		if int(z.until_tick) > _tick + 1:
			keep.append(z)
	_zones = keep

func _tick_auto_attacks(by_id: Dictionary[int, Dictionary]) -> void:
	for id: int in _entity_ids:
		var e: Dictionary = _entities[id]
		# Сущность с hp <= 0 уже уничтожена в этом тике (смерть обработается в конце): не стреляет.
		if not bool(e.alive) or float(e.hp) <= 0.0:
			continue
		# Крипы бьют только своей атакой ближнего боя из creep.json
		# (_tick_creep_combat), а не параметрами Ядра (блокер 1 ревью PR #16).
		if int(e.kind) in [ArenaConstants.KIND_CREEP, ArenaConstants.KIND_CAMP, ArenaConstants.KIND_RIVER_SPIRIT]:
			continue
		# В предсказании клиента стреляют только герои: башни, Ядра и Страж — на сервере
		# (их перезарядку и состояние боя снимок не несёт — Bugbot PR #28/#29).
		if _is_snapshot_prediction and int(e.kind) != ArenaConstants.KIND_HERO:
			continue
		if int(e.kind) == ArenaConstants.KIND_STRAZH:
			_tick_strazh(e)
			continue
		var is_hero: bool = int(e.kind) == ArenaConstants.KIND_HERO
		var is_tower: bool = int(e.kind) == ArenaConstants.KIND_TOWER
		var cfg: Dictionary = hero_cfg_of(id) if is_hero else (_tower_cfg if is_tower else _cfg_core)
		if float(e.attack_cd) > 0.0:
			continue
		var hero_input: Dictionary = by_id.get(id, {})
		if is_hero and _recall_until.has(id):
			continue
		if is_hero and (float(e.stun) > 0.0 or (not bool(hero_input.get("attack", true)) and taunter_of(e).is_empty())):
			continue
		var reach: float = float(cfg.get("attack_range", 7.0))
		var target: Dictionary = {}
		if is_hero and hero_input.has("attack"):
			for kind: int in [ArenaConstants.KIND_HERO, ArenaConstants.KIND_CREEP, ArenaConstants.KIND_TOWER]:
				var priority: Dictionary = _nearest_of(e, kind, reach, true)
				if not priority.is_empty():
					target = priority
					break
		if target.is_empty() and not is_tower and int(e.kind) != ArenaConstants.KIND_CORE:
			target = _nearest_of(e, ArenaConstants.KIND_MASK_ANY, reach, true)
		if target.is_empty() and is_hero and _strazh_engaged():
			# Стража герой бьёт автоатакой только после пробуждения, если рядом нет врагов.
			target = _nearest_of(e, ArenaConstants.KIND_STRAZH, reach, true)
		if target.is_empty() and is_hero:
			target = _nearest_of(e, ArenaConstants.KIND_RIVER_SPIRIT, reach, true)
		if target.is_empty() and is_hero:
			target = _nearest_camp_target(e, reach)
		if is_hero:
			var forced: Dictionary = taunter_of(e)
			if not forced.is_empty():
				target = forced
		if int(e.kind) == ArenaConstants.KIND_CORE or is_tower:
			# Решение Богдана №13: Ядро и башни бьют крипа, потом героя, потом ближайшего.
			target = _pick_core_target(e, reach)
		if target.is_empty():
			continue
		# Дальность автоатаки — до кромки тела цели, как у крипов (ревью PR #22):
		# attack_range в балансе — зазор между краем атакующего и краем цели не
		# учитывается, считается от центра атакующего до края цели.
		if _edge_dist(e, target) <= reach:
			var damage: float = float(cfg.get("attack_damage", 0.0))
			if is_hero:
				damage += economy.bonus(id, "attack_damage")
			var enh: Dictionary = cfg.get("basic_enhance", {}) if is_hero else {}
			if not enh.is_empty():
				# Счётчик по модулю every: в снимке (u8) он всегда точный.
				e.attack_count = (int(e.get("attack_count", 0)) + 1) % maxi(1, int(enh.get("every", 4)))
			if not enh.is_empty() and int(e.attack_count) == 0:
				# «Размах копья»: каждый N-й удар — конус по всем врагам (герои, крипы) перед героем.
				_basic_sweep(e, target, enh, damage)
			else:
				_apply_damage(target, damage * _structure_shot_mult(e, target), id)
			e.attack_cd = float(cfg.get("attack_cooldown", 1.0))
			e.shot_target = int(target.id)
			e.shot_tick = _tick
			if is_hero:
				_reveal_brush_hero(e)
				_record_sound(e, ArenaSoundWire.ATTACK)

## Выстрел башни или Ядра по герою: урон растёт с уровнем цели (иначе к концу матча
## строения не страшны) и с каждым подряд выстрелом в того же героя (hero_ramp_per_hit,
## до hero_ramp_max). Смена цели или выстрел по крипу сбрасывают разгон.
func _structure_shot_mult(e: Dictionary, target: Dictionary) -> float:
	var kind: int = int(e.kind)
	if kind != ArenaConstants.KIND_TOWER and kind != ArenaConstants.KIND_CORE:
		return 1.0
	if int(target.kind) != ArenaConstants.KIND_HERO:
		e.ramp_target = 0
		e.ramp_hits = 0
		return 1.0
	if int(e.get("ramp_target", 0)) == int(target.id):
		e.ramp_hits = int(e.get("ramp_hits", 0)) + 1
	else:
		e.ramp_target = int(target.id)
		e.ramp_hits = 0
	var ramp: float = minf(float(_tower_cfg.get("hero_ramp_max", 1.0)), 1.0 + float(_tower_cfg.get("hero_ramp_per_hit", 0.0)) * float(e.ramp_hits))
	var lvl: float = 1.0 + float(_tower_cfg.get("hero_level_scale", 0.0)) * float(maxi(0, int(target.get("level", 1)) - 1))
	return ramp * lvl

## Есть ли рядом с точкой живой крип команды team (по сетке).
func _creeps_near(p: Vector2, team: int, radius: float) -> bool:
	for id: int in _query_ids(p, radius):
		if not _entities.has(id):
			continue
		var c: Dictionary = _entities[id]
		if int(c.kind) == ArenaConstants.KIND_CREEP and int(c.team) == team and bool(c.alive) and float(c.hp) > 0.0 and Vector2(c.pos).distance_to(p) <= radius:
			return true
	return false

## Волны крипов: спавн по расписанию в конфиге, обе стороны симметрично.
func _tick_creep_waves() -> void:
	if _creep_cfg.is_empty() or not bool(_creep_cfg.get("enabled", true)):
		return
	var first: int = int(round(float(_creep_cfg.get("first_wave_sec", 15.0)) / TICK_DT))
	var interval: int = int(round(float(_creep_cfg.get("wave_interval_sec", 30.0)) / TICK_DT))
	if interval <= 0 or _tick < first or (_tick - first) % interval != 0:
		return
	var per_wave: int = clampi(int(_creep_cfg.get("per_wave", 3)), 1, 8)
	var gap_x: float = float(_creep_cfg.get("wave_gap_x", 0.9))
	var offset: float = float(_creep_cfg.get("spawn_offset", 1.8))
	# Волна выходит только целиком для обеих сторон: если в пуле id нет места
	# на 2 * per_wave, волна пропускается (иначе одна сторона получила бы крипов,
	# а другая нет; ревью PR #16).
	# Линии (решение dev12): при "lanes" волна выходит на каждую линию (x = ±5) и идёт
	# к башням своей стороны; без ключа — одна волна к ближайшей башне, как раньше.
	var lanes: Array = _creep_cfg.get("lanes", [])
	var lane_list: Array[float] = []
	for v: Variant in lanes:
		lane_list.append(float(v))
	if lane_list.is_empty():
		lane_list.append(0.0)
	if _creep_ids_available() < 2 * per_wave * lane_list.size():
		missed_waves += 1
		return
	var lane_shift: float = float(_creep_cfg.get("lane_spawn_frac", 0.5))
	for team: int in [ArenaConstants.TEAM_PLAYER, ArenaConstants.TEAM_BOT]:
		var wave: Dictionary = blessing.consume_wave(team) if not _is_snapshot_prediction else {}
		var core_pos: Vector2 = Vector2(_entities[_own_core_id(team)].pos)
		var dir_y: float = 1.0 if team == ArenaConstants.TEAM_PLAYER else -1.0
		var blessed_ids: Array[int] = []
		for route: int in lane_list.size():
			var lane_x: float = lane_list[route]
			for i: int in range(per_wave):
				var x: float = float(i - (per_wave - 1) / 2.0) * gap_x + lane_x * lane_shift
				var pos: Vector2 = _clamp_to_map(core_pos + Vector2(x, dir_y * offset))
				var cid: int = _spawn_creep(team, pos)
				if cid != 0:
					_entities[cid].lane = signf(lane_x)
					if not wave.is_empty() and int(wave.route) == route:
						blessed_ids.append(cid)
		if not wave.is_empty():
			if blessed_ids.is_empty():
				# Ни один крип не вышел на выбранный ряд: заряд возвращается, волна не сгорает.
				blessing.refund_wave(team, int(wave.serial))
			for j: int in blessed_ids.size():
				# Знаменосец — последний реально вышедший крип финальной волны.
				_mark_blessed(_entities[blessed_ids[j]], bool(wave.banner) and j == blessed_ids.size() - 1, int(wave.serial))

## Сколько id крипов ещё можно выдать (свободные дырки + нетронутый хвост пула).
func _creep_ids_available() -> int:
	return _creep_free_ids.size() + (ArenaConstants.CREEP_ID_LAST - _creep_id_high)

## Перезарядка автоатаки по виду сущности (из конфигов баланса).
func _attack_cooldown_of(kind: int, id: int = 0) -> float:
	match kind:
		ArenaConstants.KIND_HERO:
			return float(hero_cfg_of(id).get("attack_cooldown", 1.0))
		ArenaConstants.KIND_TOWER:
			return float(_tower_cfg.get("attack_cooldown", 1.0))
		ArenaConstants.KIND_CREEP:
			return float(_creep_cfg.get("attack_cooldown", 1.0))
		ArenaConstants.KIND_STRAZH:
			return float(_strazh_cfg.get("attack_cooldown", 1.5))
	return float(_cfg_core.get("attack_cooldown", 1.0))

## Радиус тела сущности по id (для бота: дальности до кромки, решение №14).
func body_radius_of(id: int) -> float:
	return _body_radius(_entities[id]) if _entities.has(id) else 0.0

## Расстояние от центра атакующего до кромки тела цели (не меньше нуля).
func _edge_dist(from: Dictionary, target: Dictionary) -> float:
	return maxf(0.0, Vector2(from.pos).distance_to(Vector2(target.pos)) - _body_radius(target))

## Радиус тела сущности (касание снаряда, дальность ближнего боя до края цели).
## TODO: радиус по герою (hero json каждого героя), когда героев станет больше одного.
func _body_radius(e: Dictionary) -> float:
	match int(e.kind):
		ArenaConstants.KIND_HERO:
			return float(hero_cfg_of(int(e.id)).get("body_radius", 0.6))
		ArenaConstants.KIND_CREEP:
			return float(_creep_cfg.get("body_radius", 0.45))
		ArenaConstants.KIND_TOWER:
			return float(_tower_map_entry(int(e.id)).get("radius", ArenaConstants.OBSTACLE_RADIUS_TOWER))
		ArenaConstants.KIND_RIVER_SPIRIT:
			return float(river_spirit.cfg.get("body_radius", 0.58))
		ArenaConstants.KIND_CAMP:
			return float(_camp_cfg.get("body_radius", 0.48))
		ArenaConstants.KIND_STRAZH:
			var sd: Variant = _cfg_map.get("strazh", {})
			return float((sd as Dictionary).get("radius", ArenaConstants.OBSTACLE_RADIUS_STRAZH)) if sd is Dictionary else ArenaConstants.OBSTACLE_RADIUS_STRAZH
	return _core_radius # Ядро; у новых видов сущностей — свой case выше

## Запись башни из map.json по id сущности (пусто, если такой нет).
func _tower_map_entry(id: int) -> Dictionary:
	var towers: Array = _cfg_map.get("towers", [])
	var i: int = id - ArenaConstants.TOWER_ID_FIRST
	if i < 0 or i >= towers.size() or not (towers[i] is Dictionary):
		return {}
	return towers[i]

## Ворота (решение №10, MAP.md): внутренняя пара башен неуязвима, пока стоит
## хоть одна внешняя башня той же стороны; Ядро — пока стоит хоть одна
## внутренняя. Работает, только когда башни — сущности (есть map_cfg["tower"])
## и включено tower.json "gates".
func is_protected(target: Dictionary) -> bool:
	if _tower_cfg.is_empty() or not bool(_tower_cfg.get("gates", true)):
		return false
	var kind: int = int(target.kind)
	var need_inner: bool
	if kind == ArenaConstants.KIND_CORE:
		need_inner = true
	elif kind == ArenaConstants.KIND_TOWER:
		if not bool(_tower_map_entry(int(target.id)).get("inner", false)):
			return false
		need_inner = false
	else:
		return false
	var towers: Array = _cfg_map.get("towers", [])
	for i: int in range(towers.size()):
		var t: Dictionary = towers[i] if towers[i] is Dictionary else {}
		if int(t.get("team", -1)) != int(target.team) or bool(t.get("inner", false)) != need_inner:
			continue
		var tid: int = ArenaConstants.TOWER_ID_FIRST + i
		if _entities.has(tid) and bool(_entities[tid].alive) and float(_entities[tid].hp) > 0.0:
			return true
	return false



## ---------- Side camps ----------

func _spawn_side_camps() -> void:
	var sites: Variant = _camp_cfg.get("sites", [])
	if not sites is Array:
		return
	var camp_idx: int = -1
	for site: Variant in sites:
		camp_idx += 1
		if camp_idx > 1 or not site is Dictionary:
			continue
		var center: Vector2 = ArenaCampRules.point(site.get("center"))
		var slots: Variant = site.get("members", [])
		if not center.is_finite() or not slots is Array or slots.size() != 2:
			continue
		var homes: Array[Vector2] = []
		for pt: Variant in slots:
			var home: Vector2 = ArenaCampRules.point(pt)
			if home.is_finite() and _clamp_to_map(home).is_equal_approx(home) and home.distance_to(center) < float(_camp_cfg.get("leash_radius", 5.2)):
				homes.append(home)
		if homes.size() != 2 or homes[0].is_equal_approx(homes[1]):
			continue
		var reward: String = String(site.get("reward", ArenaCampRules.DEFAULT_REWARD))
		var ids: Array[int] = []
		for i: int in homes.size():
			var id: int = ArenaConstants.CAMP_ID_FIRST + camp_idx * 2 + i
			var m: Dictionary = _make_core(id, ArenaConstants.TEAM_NONE, homes[i], float(_camp_cfg.get("hp", 360.0)))
			m.kind = ArenaConstants.KIND_CAMP
			m.camp_id = camp_idx
			m.camp_center = center
			m.camp_home = homes[i]
			m.camp_reward = reward
			m.camp_phase = ArenaCampRules.State.GUARD
			m.camp_target = 0
			m.camp_impact = -1
			m.charge_owner = 0
			m.charge_until = 0
			m.respawn_tick = -1
			_entities[id] = m
			ids.append(id)
		_camp_members[camp_idx] = ids


func camp_move_multiplier(entity_id: int) -> float:
	return float(_camp_cfg.get("haste_mult", ArenaCampRules.DEFAULTS.haste_mult)) if _hero_haste_until.get(entity_id, 0) > _tick else 1.0


func _camp_charge_secs(row: Dictionary) -> float:
	return float(maxi(0, int(row.get("charge_until", 0)) - _tick)) * TICK_DT


## Центр, дом и награда зверя по его id из конфига (для восстановления из снимка).
func _camp_site_of(id: int) -> Dictionary:
	var idx: int = id - ArenaConstants.CAMP_ID_FIRST
	var sites: Variant = _camp_cfg.get("sites", [])
	if idx < 0 or not sites is Array or idx / 2 >= (sites as Array).size() or not sites[idx / 2] is Dictionary:
		return {}
	var site: Dictionary = sites[idx / 2]
	var members: Variant = site.get("members", [])
	if not members is Array or (members as Array).size() <= idx % 2:
		return {}
	return {"camp_id": idx / 2, "center": ArenaCampRules.point(site.get("center")),
		"home": ArenaCampRules.point(members[idx % 2]), "reward": String(site.get("reward", ArenaCampRules.DEFAULT_REWARD))}


func _camp_snapshot_level(m: Dictionary) -> int:
	if not bool(m.alive):
		var next: int = int(m.get("respawn_tick", -1))
		return clampi(int(ceil(float(next - _tick) * TICK_DT)), 0, 255) if next >= 0 else 0
	return int(m.get("camp_phase", int(m.level)))


func _clear_camp_haste(id: int) -> void:
	_hero_haste_until.erase(id)
	for c: int in range(ArenaConstants.CAMP_ID_FIRST, ArenaConstants.CAMP_ID_LAST + 1):
		if _entities.has(c) and int(_entities[c].get("charge_owner", 0)) == id:
			_entities[c].charge_owner = 0
			_entities[c].charge_until = 0


## Центр лагеря зверя (для ботов: бить зверя можно, только стоя в leash_radius от центра).
func camp_center_of(id: int) -> Vector2:
	var site: Dictionary = _camp_site_of(id)
	return Vector2(site.center) if not site.is_empty() else Vector2.INF

func camp_leash_radius() -> float:
	return float(_camp_cfg.get("leash_radius", 5.2))

func _camp_can_be_hit(m: Dictionary, attacker: int) -> bool:
	if not _entities.has(attacker) or int(m.get("camp_phase", int(m.level))) == ArenaCampRules.State.RETURN:
		return false
	var hero: Dictionary = _entities[attacker]
	if int(hero.kind) != ArenaConstants.KIND_HERO:
		return false
	var center: Vector2 = m.get("camp_center", Vector2(m.pos))
	return center.distance_to(Vector2(hero.pos)) <= float(_camp_cfg.get("leash_radius", 5.2))


func _nearest_camp_target(hero: Dictionary, reach: float) -> Dictionary:
	var best: Dictionary = {}
	var nearest: float = reach + 0.0001
	for id: int in range(ArenaConstants.CAMP_ID_FIRST, ArenaConstants.CAMP_ID_LAST + 1):
		if not _entities.has(id):
			continue
		var m: Dictionary = _entities[id]
		if not bool(m.alive) or float(m.hp) <= 0.0 or not _camp_can_be_hit(m, int(hero.id)):
			continue
		var d: float = _edge_dist(hero, m)
		if d < nearest:
			nearest = d
			best = m
	return best


func _tick_side_camps() -> void:
	if _is_snapshot_prediction:
		return
	for id: int in range(ArenaConstants.CAMP_ID_FIRST, ArenaConstants.CAMP_ID_LAST + 1):
		if _entities.has(id):
			var m: Dictionary = _entities[id]
			if bool(m.alive) and float(m.hp) > 0.0:
				_tick_camp_monster(m)


func _camp_hero(m: Dictionary) -> Dictionary:
	var center: Vector2 = m.camp_center
	var reach: float = float(_camp_cfg.get("leash_radius", 5.2))
	var current: int = int(m.get("camp_target", 0))
	if _entities.has(current):
		var e: Dictionary = _entities[current]
		# Зверь помнит того, кого уже преследует (в том числе ударившего из куста), пока
		# тот в зоне лагеря: иначе удар из невидимого куста сбрасывал бы цель и лечил
		# зверя до полного (ревью №34). Новых целей в кусте он по-прежнему не видит.
		if bool(e.alive) and float(e.hp) > 0.0 and center.distance_to(Vector2(e.pos)) <= reach:
			return e
	var best: Dictionary = {}
	var search: float = float(_camp_cfg.get("engage_radius", 3.1)) if int(m.camp_phase) == ArenaCampRules.State.GUARD else reach
	for id: int in _entity_ids:
		var e: Dictionary = _entities[id]
		if (int(e.kind) != ArenaConstants.KIND_HERO or not bool(e.alive) or float(e.hp) <= 0.0
				or not _team_can_see(ArenaConstants.TEAM_NONE, e)):
			continue
		var d: float = center.distance_to(Vector2(e.pos))
		if d < search:
			best = e
			search = d
	return best


func _tick_camp_monster(m: Dictionary) -> void:
	var phase: int = int(m.camp_phase)
	var home: Vector2 = m.camp_home
	var center: Vector2 = m.camp_center
	var pos: Vector2 = m.pos
	if phase == ArenaCampRules.State.RETURN:
		var back: Vector2 = home - pos
		var pace: float = float(_camp_cfg.get("return_speed", 4.3)) * TICK_DT
		var elapsed: int = _tick - int(m.get("return_tick", _tick))
		if back.length() <= maxf(pace, 0.15) or elapsed >= ArenaCampRules.ticks(float(_camp_cfg.get("return_max_sec", 4.0))):
			m.pos = home
			m.hp = float(m.hp_max)
			m.camp_phase = ArenaCampRules.State.GUARD
			m.camp_target = 0
			m.attack_cd = 0.0
		else:
			var dest: Vector2 = _move_body(pos, back.limit_length(pace), _body_radius(m))
			if dest.distance_squared_to(pos) < 0.000025:
				# At the central stone a radial return can stall; go around, with a fixed tie-break.
				var side: float = 1.0 if int(m.id) % 2 == 0 else -1.0
				dest = _move_body(pos, back.normalized().rotated(side * PI * 0.57) * pace, _body_radius(m))
			m.rot = (dest - pos).angle()
			m.pos = dest
		return
	var reach: float = float(_camp_cfg.get("bite_range", 1.55))
	if phase == ArenaCampRules.State.WINDUP:
		if _tick < int(m.camp_impact):
			return
		m.camp_phase = ArenaCampRules.State.CHASE
		m.attack_cd = float(_camp_cfg.get("recovery_sec", 0.95))
		var locked_id: int = int(m.camp_target)
		if _entities.has(locked_id):
			var victim: Dictionary = _entities[locked_id]
			if ArenaCampRules.telegraph_hits(pos, float(m.rot), Vector2(victim.pos), reach,
					deg_to_rad(float(_camp_cfg.get("attack_half_deg", 42.0))), _body_radius(victim)):
				_apply_damage(victim, float(_camp_cfg.get("damage", 42.0)), int(m.id))
		return
	var victim: Dictionary = _camp_hero(m)
	if victim.is_empty() or pos.distance_to(center) > float(_camp_cfg.get("leash_radius", 5.2)):
		if phase != ArenaCampRules.State.GUARD:
			m.camp_phase = ArenaCampRules.State.RETURN
			m.camp_target = 0
			m.return_tick = _tick
		return
	m.camp_phase = ArenaCampRules.State.CHASE
	m.camp_target = int(victim.id)
	var direction: Vector2 = Vector2(victim.pos) - pos
	if direction.length_squared() > 0.00001:
		m.rot = direction.angle()
	if _edge_dist(m, victim) <= reach:
		if float(m.attack_cd) <= 0.0:
			m.camp_phase = ArenaCampRules.State.WINDUP
			m.camp_impact = _tick + ArenaCampRules.ticks(float(_camp_cfg.get("windup_sec", 0.62)))
	else:
		pos = _move_body(pos, direction.limit_length(float(_camp_cfg.get("chase_speed", 2.5)) * TICK_DT), _body_radius(m))
		# Do not let a monster drift farther than the encounter boundary.
		m.pos = center + (pos - center).limit_length(float(_camp_cfg.get("leash_radius", 5.2)))


func _tick_camp_death(m: Dictionary) -> void:
	if bool(m.alive) and float(m.hp) <= 0.0:
		m.alive = false
		m.pos = m.camp_home
		m.respawn_tick = -1
		m.camp_phase = ArenaCampRules.State.GUARD
		m.camp_target = 0
		economy.reward(int(m.last_hit_by), "camp_last_hit_gold")
		var winner: int = _kill_credit_any(m)
		if winner > 0 and _entities.has(winner):
			var hero: Dictionary = _entities[winner]
			_gain_xp(hero, float(_prog.get("xp_camp", 0.0)))
			if bool(hero.alive) and float(hero.hp) > 0.0:
				if String(m.camp_reward) == "haste":
					if bool(hero.get("stone_haste", false)):
						hero.haste_until = 0
						hero.stone_haste = false
					var expire: int = _tick + ArenaCampRules.ticks(float(_camp_cfg.get("haste_sec", 13.0)))
					_hero_haste_until[winner] = maxi(_hero_haste_until.get(winner, 0), expire)
					m.charge_owner = winner
					m.charge_until = expire
				else:
					_heal_with_readout(hero, float(hero.hp_max) * float(_camp_cfg.get("heal_ratio", 0.105)))
		var both_dead: bool = true
		var ids: Array = _camp_members.get(int(m.camp_id), [])
		for id: int in ids:
			if bool(_entities[id].alive):
				both_dead = false
		if both_dead:
			var ready: int = _tick + ArenaCampRules.ticks(float(_camp_cfg.get("respawn_sec", 48.0)))
			for id: int in ids:
				_entities[id].respawn_tick = ready
	elif not bool(m.alive) and int(m.respawn_tick) >= 0 and _tick >= int(m.respawn_tick):
		m.alive = true
		m.pos = m.camp_home
		m.hp = float(m.hp_max)
		m.attack_cd = 0.0
		m.last_hit_by = 0
		m.last_hero_hit_by = 0
		m.charge_owner = 0
		m.charge_until = 0
		m.respawn_tick = -1

## ---------- Страж ----------

## Идёт ли бой со Стражем: герой был в логове или бил его за последние leash_sec.
func _spawn_river_spirit_if_due() -> void:
	if _is_snapshot_prediction or not river_spirit.due(_tick):
		return
	var id: int = ArenaConstants.RIVER_SPIRIT_ID
	# Один сетевой ID не переносит урон между появлениями.
	_clear_entity_readout(id)
	var spirit: Dictionary = _make_core(id, ArenaConstants.TEAM_NONE, river_spirit.spawn_position(), float(river_spirit.cfg["hp"]))
	spirit.kind = ArenaConstants.KIND_RIVER_SPIRIT
	# В обычном байте level нейтрала номер его появления, а не уровень героя.
	spirit.level = river_spirit.next & 0xFF
	spirit.blink_until = 0
	_entities[id] = spirit
	if not _entity_ids.has(id):
		_entity_ids.append(id)
		_entity_ids.sort()

func _tick_river_spirit() -> void:
	if _is_snapshot_prediction:
		return
	var spirit: Dictionary = _entities.get(ArenaConstants.RIVER_SPIRIT_ID, {})
	if spirit.is_empty() or not bool(spirit.alive):
		return
	var where: Vector2 = Vector2(spirit.pos)
	if not river_spirit.contested:
		var count := Vector2i.ZERO
		var radius_sq: float = pow(float(river_spirit.cfg["contest_radius"]), 2)
		for id: int in _hero_ids:
			var hero: Dictionary = _entities[id]
			if bool(hero.alive) and float(hero.hp) > 0.0 and where.distance_squared_to(Vector2(hero.pos)) <= radius_sq:
				count[int(hero.team)] += 1
		river_spirit.note_contest(count)
	if float(spirit.hp) <= 0.0:
		spirit.alive = false
		spirit.blink_until = 0
		var killer: Dictionary = _entities.get(int(spirit.last_hit_by), {})
		if killer.is_empty() or int(killer.kind) != ArenaConstants.KIND_HERO:
			return
		var team: int = int(killer.team)
		if team not in [ArenaConstants.TEAM_PLAYER, ArenaConstants.TEAM_BOT]:
			return
		river_spirit.kills[team] += 1
		_economy_team_reward(team, "river_spirit_team_gold")
		var reward_sq: float = pow(float(river_spirit.cfg["reward_radius"]), 2)
		for id: int in _hero_ids:
			var hero: Dictionary = _entities[id]
			if int(hero.team) != team or not bool(hero.alive) or float(hero.hp) <= 0.0:
				continue
			_gain_xp(hero, float(river_spirit.cfg["reward_xp"]))
			if where.distance_squared_to(Vector2(hero.pos)) <= reward_sq:
				hero.river_shield = float(river_spirit.cfg["shield"])
				hero.river_shield_until = _tick + _secs_ticks(float(river_spirit.cfg["shield_sec"]))
		return
	if float(spirit.attack_cd) > 0.0:
		return
	var target: Dictionary = _entities.get(int(spirit.get("aggro_id", 0)), {})
	if not target.is_empty() and bool(target.alive) and float(target.hp) > 0.0 and _edge_dist(spirit, target) <= float(river_spirit.cfg["attack_range"]):
		_apply_damage(target, float(river_spirit.cfg["damage"]), ArenaConstants.RIVER_SPIRIT_ID)
		spirit.attack_cd = float(river_spirit.cfg["cooldown_sec"])


func _strazh_engaged() -> bool:
	if not _entities.has(ArenaConstants.STRAZH_ID):
		return false
	var b: Dictionary = _entities[ArenaConstants.STRAZH_ID]
	if not bool(b.alive) or int(b.get("aggro_id", 0)) == 0:
		return false
	return _tick - int(b.get("engaged_tick", -100000)) <= int(round(float(_strazh_cfg.get("leash_sec", 6.0)) / TICK_DT))

## Ближайший живой герой обеих команд. Порядок id сохраняет детерминизм.
func _strazh_wake_target(b: Dictionary, radius: float) -> Dictionary:
	var best: Dictionary = {}
	var best_d: float = radius
	for id: int in _hero_ids:
		var hero: Dictionary = _entities[id]
		if int(hero.kind) != ArenaConstants.KIND_HERO or not bool(hero.alive) or float(hero.hp) <= 0.0:
			continue
		# Neutral awareness has no scout in a brush; only a revealed hero can wake it from there.
		if not _team_can_see(ArenaConstants.TEAM_NONE, hero):
			continue
		# До кромки тела героя (решение №14) — так же меряет и удар сектора.
		var d: float = Vector2(b.pos).distance_to(Vector2(hero.pos)) - _body_radius(hero)
		if d <= best_d and (best.is_empty() or d < best_d):
			best = hero
			best_d = d
	return best

## Сервер фиксирует направление в начале замаха. Зона не следует за героем.
## Единственный удар по текущим позициям; уклониться можно через край сектора.
func _tick_strazh(b: Dictionary) -> void:
	var reach: float = float(_strazh_cfg.get("attack_range", 9.0))
	var phase: int = int(b.get("boss_phase", ArenaConstants.STRAZH_SLEEP))
	if phase == ArenaConstants.STRAZH_WINDUP:
		if _tick < int(b.get("boss_strike_tick", 0)):
			return
		var center: Vector2 = Vector2(b.pos)
		var heading: Vector2 = Vector2.from_angle(float(b.rot))
		var angle: float = deg_to_rad(float(_strazh_cfg.get("attack_half_angle_deg", 38.0)))
		for id: int in _entity_ids:
			var hero: Dictionary = _entities[id]
			# Добитый раньше в этом тике (hp <= 0) не получает удар: иначе last_hit_by
			# перезапишется на Стража и сменится автор убийства (решение №15).
			if int(hero.kind) != ArenaConstants.KIND_HERO or not bool(hero.alive) or float(hero.hp) <= 0.0:
				continue
			var offset: Vector2 = Vector2(hero.pos) - center
			# Дальность — до кромки тела цели, как у всех атак (решение №14).
			if offset.length() - _body_radius(hero) <= reach and absf(heading.angle_to(offset)) <= angle:
				_apply_damage(hero, float(_strazh_cfg.get("attack_damage", 0.0)) * float(b.get("power", 1.0)), int(b.id))
		b.boss_phase = ArenaConstants.STRAZH_IMPACT
		b.boss_strike_tick = _tick + maxi(1, int(ceil(float(_strazh_cfg.get("attack_impact_sec", 0.20)) / TICK_DT)))
		return
	if phase == ArenaConstants.STRAZH_IMPACT and _tick < int(b.get("boss_strike_tick", 0)):
		return
	var lair: Dictionary = _cfg_map.get("strazh", {})
	var nearby: Dictionary = _strazh_wake_target(b, minf(reach, float(lair.get("lair_radius", 6.5))))
	if not nearby.is_empty():
		b.aggro_id = int(nearby.id)
		b.engaged_tick = _tick
	if not _strazh_engaged():
		b.boss_phase = ArenaConstants.STRAZH_SLEEP
		b.aggro_id = 0
		var regen: float = float(_strazh_cfg.get("regen_frac_per_sec", 0.0)) * float(b.hp_max) * TICK_DT
		b.hp = minf(float(b.hp_max), float(b.hp) + regen)
		return
	b.boss_phase = ArenaConstants.STRAZH_READY
	if float(b.attack_cd) > 0.0:
		return
	var target: Dictionary = _strazh_wake_target(b, reach)
	if target.is_empty():
		return
	var aim: Vector2 = Vector2(target.pos) - Vector2(b.pos)
	if not aim.is_zero_approx():
		b.rot = aim.angle()
	b.boss_phase = ArenaConstants.STRAZH_WINDUP
	b.boss_strike_tick = _tick + maxi(1, int(ceil(float(_strazh_cfg.get("attack_windup_sec", 0.80)) / TICK_DT)))
	# Перезарядка идёт с начала замаха: цикл «замах → удар → следующий замах» равен
	# attack_cooldown (1,5 с), а не cooldown + windup (ревью PR #34 п.1).
	b.attack_cd = float(_strazh_cfg.get("attack_cooldown", 1.5))

func _strazh_snapshot_level(b: Dictionary) -> int:
	var phase: int = int(b.get("boss_phase", ArenaConstants.STRAZH_SLEEP)) if bool(b.alive) else ArenaConstants.STRAZH_SLEEP
	return _strazh_buff_mask() | ((phase & ArenaConstants.STRAZH_PHASE_MASK) << ArenaConstants.STRAZH_PHASE_SHIFT)

func _blessing_enabled() -> bool:
	return _strazh_cfg.has("blessing_waves")


func blessing_lanes() -> Array:
	var lanes: Array = _creep_cfg.get("lanes", [])
	return lanes if not lanes.is_empty() else [0.0]


func _tower_blessing_route(tower: Dictionary, lanes: Array) -> int:
	var best: int = 0
	var distance: float = INF
	for i: int in lanes.size():
		var dx: float = absf(Vector2(tower.pos).x - float(lanes[i]))
		if dx < distance:
			best = i
			distance = dx
	return best


func _best_blessing_route(team: int, bot: bool) -> int:
	var lanes: Array = blessing_lanes()
	var best: int = 0
	var best_value: Vector3i = Vector3i(999, 999, 999)
	for route: int in lanes.size():
		var towers: int = 0
		var seen: int = 0
		for id: int in range(ArenaConstants.TOWER_ID_FIRST, ArenaConstants.TOWER_ID_LAST + 1):
			var tower: Dictionary = _entities.get(id, {})
			if not tower.is_empty() and int(tower.team) != team and bool(tower.alive) and float(tower.hp) > 0.0 and _tower_blessing_route(tower, lanes) == route:
				towers += 1
		if bot:
			for id: int in _hero_ids:
				var hero: Dictionary = _entities[id]
				if int(hero.team) != team and bool(hero.alive) and float(hero.hp) > 0.0 and _team_can_see(team, hero):
					if absf(Vector2(hero.pos).x - float(lanes[route])) <= float(_strazh_cfg.get("blessing_bot_lane_radius", 4.5)):
						seen += 1
		# Ряд без целых вражеских башен не даёт награде цели: сначала ряды с башнями.
		var value := Vector3i(1 if towers == 0 else 0, seen, -towers)
		if value < best_value:
			best = route
			best_value = value
	return best


## Diagnostic only: any living enemy tower on either row at the original grant,
## even if the player confirms the lane later. The eligibility flag never gates a reward.
func _has_live_enemy_tower(team: int) -> bool:
	for id: int in range(ArenaConstants.TOWER_ID_FIRST, ArenaConstants.TOWER_ID_LAST + 1):
		var tower: Dictionary = _entities.get(id, {})
		if not tower.is_empty() and int(tower.team) != team and bool(tower.alive) and float(tower.hp) > 0.0:
			return true
	return false


func _record_blessing_activation(team: int) -> void:
	blessing_activations += 1
	if _blessing_has_tower_at_grant.get(team, false):
		blessing_tower_eligible_activations += 1


func _tick_blessing(inputs: Array) -> void:
	if not _blessing_enabled() or _is_snapshot_prediction:
		return
	# Один и тот же записанный тик (в т.ч. без движений человека) должен
	# одинаково открыть окно выбора при повторном запуске симуляции.
	for inp: Dictionary in inputs:
		if not bool(inp.get("human_controlled", false)):
			continue
		var e: Dictionary = _entities.get(int(inp.get("id", 0)), {})
		if e.is_empty() or int(e.kind) != ArenaConstants.KIND_HERO:
			continue
		var team: int = int(e.team)
		if team not in [ArenaConstants.TEAM_PLAYER, ArenaConstants.TEAM_BOT]:
			continue
		_blessing_human_tick[team] = _tick
		var route: int = int(inp.get("blessing_route", -1))
		if route >= 0 and blessing.choose(team, _tick, route, blessing_lanes().size()):
			_record_blessing_activation(team)
	for team: int in [ArenaConstants.TEAM_PLAYER, ArenaConstants.TEAM_BOT]:
		if blessing.is_due(team, _tick):
			if blessing.advance(team, _tick, _best_blessing_route(team, false)):
				_record_blessing_activation(team)


## Team-scoped, readout-free view used by authoritative bots.
func _own_blessing_view(team: int) -> Dictionary:
	if not _blessing_enabled():
		return {}
	var row: Dictionary = blessing.status(team)
	if row.is_empty() or not bool(row.confirmed):
		return {}
	var lanes := blessing_lanes()
	var route := int(row.route)
	if route < 0 or route >= lanes.size():
		return {}
	var first_wave := int(row.left) == int(_strazh_cfg.get("blessing_waves", 3))
	var until_spawn := -1
	if first_wave and not _creep_cfg.is_empty() and bool(_creep_cfg.get("enabled", true)):
		var first := _secs_ticks(float(_creep_cfg.get("first_wave_sec", 15.0)))
		var interval := _secs_ticks(float(_creep_cfg.get("wave_interval_sec", 30.0)))
		if interval > 0:
			until_spawn = first - _tick if _tick < first else interval - ((_tick - first) % interval)
	return {"lane_x": float(lanes[route]), "serial": int(row.serial), "first_wave_in": until_spawn}


func _blessing_public() -> Array[Dictionary]:
	var rows: Array[Dictionary] = []
	if not _blessing_enabled():
		return rows
	var lanes: Array = blessing_lanes()
	var window: int = _secs_ticks(float(_strazh_cfg.get("blessing_tower_metric_sec", 90.0)))
	for team: int in [ArenaConstants.TEAM_PLAYER, ArenaConstants.TEAM_BOT]:
		var row: Dictionary = blessing.status(team)
		if row.is_empty() or (bool(row.confirmed) and _tick - int(row.activated_tick) > window and int(row.left) == 0):
			continue
		var route: int = int(row.route)
		rows.append({"team": team, "serial": int(row.serial), "selecting": bool(row.selecting),
			"route": route, "lane_x": float(lanes[route]), "left": int(row.left),
			"deadline": int(row.deadline), "activated_tick": int(row.activated_tick)})
	return rows


func _blessing_health_factor(kind: int) -> float:
	var normal: float = float(_strazh_cfg.get("blessing_creep_hp_mult", 2.0))
	return normal * float(_strazh_cfg.get("blessing_banner_hp_mult", 4.0)) if kind == ArenaStrazhBlessing.BANNER else normal


func _mark_blessed(e: Dictionary, banner: bool, serial: int = 0) -> void:
	e["blessing_serial"] = serial
	e.level = ArenaStrazhBlessing.BANNER if banner else ArenaStrazhBlessing.EMPOWERED
	e.hp_max = float(e.hp_max) * _blessing_health_factor(int(e.level))
	e.hp = e.hp_max
	if banner:
		_blessing_banners[int(e.id)] = int(e.team)


func _blessing_attack_speed(e: Dictionary) -> float:
	if _blessing_banners.is_empty():
		return 1.0
	var radius: float = float(_strazh_cfg.get("blessing_banner_radius", 6.0))
	for id: int in _blessing_banners:
		if id == int(e.id) or _blessing_banners[id] != int(e.team):
			continue
		var banner: Dictionary = _entities.get(id, {})
		if not banner.is_empty() and bool(banner.alive) and float(banner.hp) > 0.0 and Vector2(e.pos).distance_squared_to(Vector2(banner.pos)) <= radius * radius:
			return float(_strazh_cfg.get("blessing_banner_speed_mult", 1.3))
	return 1.0


func _track_blessing_tower(e: Dictionary) -> void:
	if not _blessing_enabled():
		return
	var row: Dictionary = blessing.status(1 - int(e.team))
	if row.is_empty() or not bool(row.confirmed):
		return
	if _tick - int(row.grant_tick) > _secs_ticks(float(_strazh_cfg.get("blessing_tower_metric_sec", 90.0))):
		return
	if int(row.route) == _tower_blessing_route(e, blessing_lanes()):
		blessing_towers += 1


## Смерть и возрождение Стража; награда команде убившего героя.
func _tick_strazh_death(b: Dictionary) -> void:
	if bool(b.alive) and float(b.hp) <= 0.0:
		b.alive = false
		b.respawn_tick = _tick + int(round(float(_strazh_cfg.get("respawn_sec", 120.0)) / TICK_DT))
		var killer: int = _kill_credit_any(b)
		if killer != 0:
			# Награда по ТЗ/MAP.md: усиление миньонов команды на линии на reward_sec.
			var team: int = int(_entities[killer].team)
			if _blessing_enabled() and not _is_snapshot_prediction:
				# Человек в команде, если его ввод был в последние blessing_human_grace_sec:
				# потеря или джиттер пакета в тике убийства не отнимает выбор ряда.
				var grace: int = _secs_ticks(float(_strazh_cfg.get("blessing_human_grace_sec", 3.0)))
				var wait: bool = _tick - _blessing_human_tick[team] <= grace and blessing_lanes().size() > 1
				blessing.grant(team, _tick, _best_blessing_route(team, not wait), wait)
				_blessing_has_tower_at_grant[team] = _has_live_enemy_tower(team)
				if not wait:
					_record_blessing_activation(team)
			elif not _blessing_enabled():
				_buff_until[team] = _tick + int(round(float(_strazh_cfg.get("reward_sec", 90.0)) / TICK_DT))
			if not _is_snapshot_prediction:
				_team_xp(team, float(_prog.get("xp_strazh_team", 0.0)))
				_economy_team_reward(team, "strazh_team_gold")
	elif not _is_snapshot_prediction and not bool(b.alive) and _tick >= int(b.respawn_tick):
		b.alive = true
		# Страж крепнет с минутой матча (к концу герои сильнее за счёт уровней).
		var minutes: float = float(_tick) * TICK_DT / 60.0
		b.power = 1.0 + float(_strazh_cfg.get("power_per_minute_frac", 0.0)) * maxf(0.0, minutes - float(_strazh_cfg.get("spawn_sec", 300.0)) / 60.0)
		b.hp_max = float(_strazh_cfg.get("hp_max", 3000.0)) * float(b.power)
		b.hp = float(b.hp_max)
		b.attack_cd = 0.0
		b.aggro_id = 0
		b.engaged_tick = -100000
		b.boss_phase = ArenaConstants.STRAZH_SLEEP
		b.boss_strike_tick = 0
		b.last_hit_by = 0
		b.last_hero_hit_by = 0

## Убийца нейтрала: добивший герой или последний ударивший герой за kill_credit_sec.
func _kill_credit_any(e: Dictionary) -> int:
	var killer: int = int(e.last_hit_by)
	if _entities.has(killer) and int(_entities[killer].kind) == ArenaConstants.KIND_HERO:
		return killer
	var helper: int = int(e.get("last_hero_hit_by", 0))
	if helper == 0 or not _entities.has(helper):
		return 0
	var window: int = int(round(float(_cfg_map.get("kill_credit_sec", KILL_CREDIT_SEC_DEFAULT)) / TICK_DT))
	return helper if _tick - int(e.get("last_hero_hit_tick", 0)) <= window else 0

## Маска команд с наградой за Стража для снимка (бит 1 << team).
func _strazh_buff_mask() -> int:
	var mask: int = 0
	for team: int in [ArenaConstants.TEAM_PLAYER, ArenaConstants.TEAM_BOT]:
		if has_strazh_buff(team):
			mask |= 1 << team
	return mask

## Награда из снимка: точный тик конца сервер не шлёт, держим её на секунду вперёд —
## следующий снимок продлит или снимет её.
func _restore_strazh_buff(mask: int) -> void:
	for team: int in [ArenaConstants.TEAM_PLAYER, ArenaConstants.TEAM_BOT]:
		if mask & (1 << team):
			_buff_until[team] = maxi(int(_buff_until.get(team, 0)), _tick + ArenaConstants.TICK_RATE)
		else:
			_buff_until.erase(team)

## Для HUD и тестов: усилены ли сейчас миньоны команды (награда за Стража).
func has_strazh_buff(team: int) -> bool:
	return _tick < int(_buff_until.get(team, 0))

## Для бота: закрыта ли воротами сущность с этим id.
func is_protected_id(id: int) -> bool:
	return _entities.has(id) and is_protected(_entities[id])

## id цели, которую показывает снимок: последний выстрел за SHOT_SHOW_TICKS.
func _shown_target(e: Dictionary) -> int:
	if _tick - int(e.get("shot_tick", -1000)) >= SHOT_SHOW_TICKS:
		return 0
	var tid: int = int(e.get("shot_target", 0))
	return tid if tid > 0 and tid <= 255 else 0

## Создаёт крипа; возвращает id или 0, если пул id исчерпан (как у снарядов).
func _spawn_creep(team: int, pos: Vector2) -> int:
	var creep_id: int = 0
	if not _creep_free_ids.is_empty():
		creep_id = int(_creep_free_ids.pop_front())
	elif _creep_id_high < ArenaConstants.CREEP_ID_LAST:
		_creep_id_high += 1
		creep_id = _creep_id_high
	if creep_id == 0:
		return 0
	_entities[creep_id] = _make_creep(creep_id, team, pos)
	_entity_ids.append(creep_id)
	_entity_ids.sort()
	return creep_id

func _make_creep(id: int, team: int, pos: Vector2) -> Dictionary:
	var late: float = creep_late_mult()
	var hp_max: float = float(_creep_cfg.get("hp_max", 300.0)) * late
	# Крипы, вышедшие во время награды за Стража, крепче (reward_creep_hp_mult).
	if has_strazh_buff(team):
		hp_max *= float(_strazh_cfg.get("reward_creep_hp_mult", 1.0))
	return {
		"dmg_mult": late, "lane": 0.0,
		"id": id, "team": team, "kind": ArenaConstants.KIND_CREEP,
		"pos": pos, "rot": PI / 2.0 if team == ArenaConstants.TEAM_PLAYER else -PI / 2.0,
		"hp": hp_max, "hp_max": hp_max,
		"alive": true, "respawn_tick": 0,
		"attack_cd": 0.0, "stun": 0.0,
		"skill_cd": PackedFloat32Array(),
		"level": 1, "kills": 0, "deaths": 0, "dmg_dealt": 0.0, "last_hit_by": 0, "last_hero_hit_by": 0, "last_hero_hit_tick": 0,
		"shot_target": 0, "shot_tick": -1000, "aggro_id": 0, "engaged_tick": -100000,
	}

## Поведение крипа: ближайший враг в радиусе агрессии, иначе путь к вражескому
## Ядру; в бою — автоатака по кулдауну. Без RNG, детерминировано вместе с симом.
func _tick_creep_combat(e: Dictionary) -> void:
	if not bool(e.alive):
		return
	var aggro: float = float(_creep_cfg.get("aggro_range", 7.0))
	var reach: float = float(_creep_cfg.get("attack_range", 0.9))
	# Ближайший враг в радиусе агрессии (запрос по сетке, а не по всем сущностям).
	var target: Dictionary = _nearest_in(_query_ids(Vector2(e.pos), aggro), e, ArenaConstants.KIND_MASK_ANY, aggro, false, reach) if aggro > 0.0 else {}
	var approach: Vector2 = Vector2.ZERO
	if target.is_empty():
		target = _creep_goal(e)
		approach = Vector2(target.pos) - Vector2(e.pos)
	if not target.is_empty():
		# Дальность считается до края тела цели: крип встаёт у кромки Ядра,
		# а не лезет в его центр (ревью PR #16).
		var dist: float = _edge_dist(e, target)
		if dist <= reach:
			approach = Vector2.ZERO
			if float(e.attack_cd) <= 0.0:
				_apply_damage(target, float(_creep_cfg.get("attack_damage", 22.0)), int(e.id))
				e.attack_cd = float(_creep_cfg.get("attack_cooldown", 1.1)) / _blessing_attack_speed(e)
		else:
			approach = Vector2(target.pos) - Vector2(e.pos)
	if approach.length_squared() > 0.0025:
		var step_dir: Vector2 = approach.normalized()
		var speed: float = float(_creep_cfg.get("move_speed", 3.5))
		var pos: Vector2 = e.pos
		var next_pos: Vector2 = _creep_lane_step(pos, step_dir, speed * TICK_DT, _body_radius(e), int(e.team))
		if not next_pos.is_equal_approx(pos):
			e.pos = next_pos
			e.rot = pos.angle_to_point(next_pos)


## Steer along the lane edge instead of zeroing a blocked step. If a
## collision placed a creep inside, steer it back towards the lane first.
func _creep_lane_step(pos: Vector2, heading: Vector2, step: float, body: float, team: int) -> Vector2:
	var proposed: Vector2 = _move_body(pos, heading * step, body)
	if not _is_side_path_forest(proposed):
		return proposed
	var inward := Vector2(-signf(pos.x), 0)
	var forward := Vector2(0, signf(heading.y))
	if forward.is_zero_approx():
		forward.y = 1.0 if team == ArenaConstants.TEAM_PLAYER else -1.0
	var inside: bool = _is_side_path_forest(pos)
	for direction: Vector2 in [(forward + inward).normalized(), inward, forward]:
		var alternate: Vector2 = _move_body(pos, direction * step, body)
		if alternate.is_equal_approx(pos):
			continue
		if not _is_side_path_forest(alternate) or (inside and absf(alternate.x) < absf(pos.x)):
			return alternate
	return pos


func _is_side_path_forest(pos: Vector2) -> bool:
	return absf(pos.x) > _side_path_creep_lane_x and not ArenaSidePaths.path_at(_side_paths, pos).is_empty()


func side_paths() -> Array[Dictionary]:
	# Consumers treat cached route geometry as immutable; no per-tick copy needed.
	return _side_paths

## Куда идёт крип без цели рядом: к вражескому Ядру, а пока оно закрыто воротами —
## к ближайшей открытой вражеской башне (меньший id при равенстве), иначе крип
## встал бы у неуязвимого Ядра (Bugbot PR #28).
func _creep_goal(e: Dictionary) -> Dictionary:
	var core: Dictionary = _entities[_enemy_core_id(int(e.team))]
	if not is_protected(core):
		return core
	var best: Dictionary = {}
	var best_d: float = 0.0
	# Крип линии идёт к башням своей стороны; в предсказании клиента линия — по знаку x.
	var lane: float = float(e.get("lane", 0.0))
	if _is_snapshot_prediction and lane == 0.0 and absf(Vector2(e.pos).x) > 0.5:
		lane = signf(Vector2(e.pos).x)
	for pass_no: int in range(2):
		for tid: int in range(ArenaConstants.TOWER_ID_FIRST, ArenaConstants.TOWER_ID_LAST + 1):
			if not _entities.has(tid):
				continue
			var t: Dictionary = _entities[tid]
			if int(t.team) == int(e.team) or not bool(t.alive) or float(t.hp) <= 0.0 or is_protected(t):
				continue
			if pass_no == 0 and lane != 0.0 and signf(Vector2(t.pos).x) != lane:
				continue
			var d: float = Vector2(e.pos).distance_to(Vector2(t.pos))
			if best.is_empty() or d < best_d - 0.0001:
				best = t
				best_d = d
		if not best.is_empty():
			break
	return core if best.is_empty() else best

func _own_core_id(team: int) -> int:
	return ArenaConstants.ENTITY_CORE_TEAM0 if team == ArenaConstants.TEAM_PLAYER else ArenaConstants.ENTITY_CORE_TEAM1

func _enemy_core_id(team: int) -> int:
	return ArenaConstants.ENTITY_CORE_TEAM1 if team == ArenaConstants.TEAM_PLAYER else ArenaConstants.ENTITY_CORE_TEAM0

## Цель выстрела Ядра: крип, потом герой, потом ближайший. Кандидаты
## сортируются явно: дистанция, при равенстве меньший entity id (решение №13).
func _pick_core_target(core: Dictionary, reach: float) -> Dictionary:
	var candidates: Array[Dictionary] = []
	for id: int in _query_ids(Vector2(core.pos), reach):
		if not _entities.has(id):
			continue
		var e: Dictionary = _entities[id]
		if int(e.team) == int(core.team) or int(e.team) == ArenaConstants.TEAM_NONE or not bool(e.alive) or is_protected(e):
			continue
		if not _team_can_see(int(core.team), e):
			continue
		# Дальность и порядок — до кромки тела цели (как автоатака и крипы).
		var dist: float = _edge_dist(core, e)
		if dist > reach:
			continue
		candidates.append({"id": int(e.id), "kind": int(e.kind), "dist": dist})
	candidates.sort_custom(func(a: Dictionary, b: Dictionary) -> bool:
		if absf(float(a.dist) - float(b.dist)) > 0.0001:
			return float(a.dist) < float(b.dist)
		return int(a.id) < int(b.id))
	if candidates.is_empty():
		return {}
	for c: Dictionary in candidates:
		if int(c.kind) == ArenaConstants.KIND_CREEP:
			return _entities[int(c.id)]
	for c: Dictionary in candidates:
		if int(c.kind) == ArenaConstants.KIND_HERO:
			return _entities[int(c.id)]
	return _entities[int(candidates[0].id)]

func _tick_deaths_and_respawns() -> void:
	var removed_creeps: Array[int] = []
	for id: int in _entity_ids:
		var e: Dictionary = _entities[id]
		if int(e.kind) == ArenaConstants.KIND_CREEP:
			# Крип не возрождается: погибший крип удаляется и отдаёт id в пул.
			if bool(e.alive) and float(e.hp) <= 0.0:
				removed_creeps.append(id)
				_creep_xp(e)
				if not _is_snapshot_prediction:
					var finisher := int(e.last_hit_by)
					var source: Dictionary = _entities.get(finisher, {})
					if not source.is_empty() and int(source.team) != int(e.team):
						economy.reward(finisher, "creep_last_hit_gold")
			continue
		if int(e.kind) == ArenaConstants.KIND_STRAZH:
			_tick_strazh_death(e)
			continue
		if int(e.kind) == ArenaConstants.KIND_CAMP:
			if not _is_snapshot_prediction:
				_tick_camp_death(e)
			continue
		if int(e.kind) == ArenaConstants.KIND_TOWER:
			# Башня не возрождается; её основание остаётся препятствием (руины).
			if bool(e.alive) and float(e.hp) <= 0.0:
				e.alive = false
				if not _is_snapshot_prediction:
					_track_blessing_tower(e)
					_economy_team_reward(1 - int(e.team), "tower_team_gold")
					_team_xp(1 - int(e.team), float(_prog.get("xp_tower_team", 0.0)))
			continue
		if int(e.kind) != ArenaConstants.KIND_HERO:
			continue
		if bool(e.alive) and float(e.hp) <= 0.0:
			e.alive = false
			e.deaths = int(e.deaths) + 1
			_control_chain.erase(id)
			_speed_stone_inside.erase(id)
			_speed_stone_ready.erase(id)
			_clear_camp_haste(id)
			e.respawn_tick = _tick + respawn_ticks_for(e)
			# Смерть считается всегда (как в MOBA: от крипа, Ядра или Стража тоже).
			# Убийство засчитывается герою: добившему, а если добил крип, Ядро или
			# Страж — последнему вражескому герою, ударившему за kill_credit_sec
			# (Bugbot PR #16). Иначе убийства нет ни у кого.
			var killer: int = _kill_credit(e)
			if not _is_snapshot_prediction and killer > 0 and _is_side_path_forest(Vector2(e.pos)):
				side_path_kills += 1
			if killer != 0:
				_entities[killer].kills = int(_entities[killer].kills) + 1
			if not _is_snapshot_prediction:
				var helpers: Array[int] = _award_assists(id, killer)
				var reward_mult: float = 1.0
				if killer != 0:
					economy.reward(killer, "hero_kill_gold")
					reward_mult = _bounty_multiplier(id, int(_entities[killer].team))
					if is_wanted(id):
						_record_ended_bounty(id)
				_record_hero_death_sound(e, killer)
				if killer != 0 and not _prog.is_empty():
					var bounty: float = kill_bounty_xp(e, _entities[killer]) * reward_mult
					_gain_xp(_entities[killer], bounty)
					for helper: int in helpers:
						if _entities.has(helper):
							_gain_xp(_entities[helper], bounty * float(_prog.get("xp_assist_frac", 0.5)))
		elif not _is_snapshot_prediction and not bool(e.alive) and _tick >= int(e.respawn_tick):
			e.alive = true
			e.hp = float(e.hp_max)
			e.stun = 0.0
			e.attack_cd = 0.0
			e.last_hit_by = 0
			e.last_hero_hit_by = 0
			_brush_reveal_until.erase(id)
			e.pos = _hero_spawn_pos(int(e.team), float(e.get("spawn_slot", 0.0)))
			e.rot = _hero_spawn_rot(int(e.team))
			e.shield = 0.0
			e.river_shield = 0.0
			e.river_shield_until = 0
			e.slow_until = 0
			e.root_until = 0
			e.haste_until = 0
			e.stone_haste = false
			e.taunt_until = 0
			e.dr_until = 0
			e.attack_count = 0
	for creep_id: int in removed_creeps:
		_clear_entity_readout(creep_id)
		_blessing_banners.erase(creep_id)
		_creep_free_ids.append(creep_id)
		_creep_free_ids.sort()
		_entities.erase(creep_id)
		_entity_ids.erase(creep_id)

func _check_win() -> void:
	var core0: Dictionary = _entities[ArenaConstants.ENTITY_CORE_TEAM0]
	var core1: Dictionary = _entities[ArenaConstants.ENTITY_CORE_TEAM1]
	var fallen0: bool = float(core0.hp) <= 0.0
	var fallen1: bool = float(core1.hp) <= 0.0
	if fallen0 != fallen1:
		_finish(ArenaConstants.TEAM_BOT if fallen0 else ArenaConstants.TEAM_PLAYER)
		return
	if fallen0 and fallen1:
		_finish(ArenaConstants.TEAM_NONE)
		return
	var max_ticks: int = int(round(float(_cfg_map.get("max_match_sec", 900.0)) / TICK_DT))
	if _tick >= max_ticks:
		var frac0: float = float(core0.hp) / maxf(1.0, float(core0.hp_max))
		var frac1: float = float(core1.hp) / maxf(1.0, float(core1.hp_max))
		var winner: int = ArenaConstants.TEAM_NONE
		if frac0 > frac1 + 0.0001:
			winner = ArenaConstants.TEAM_PLAYER
		elif frac1 > frac0 + 0.0001:
			winner = ArenaConstants.TEAM_BOT
		_finish(winner)

func _finish(winner: int) -> void:
	blessing.finish()
	_blessing_banners.clear()
	for id: int in _entity_ids:
		var e: Dictionary = _entities[id]
		if int(e.kind) == ArenaConstants.KIND_CREEP and int(e.level) > 1:
			e.level = 1
	_finished = true
	_winner_team = winner
	for id: int in [ArenaConstants.ENTITY_CORE_TEAM0, ArenaConstants.ENTITY_CORE_TEAM1]:
		if float(_entities[id].hp) <= 0.0:
			_entities[id].alive = false

func _apply_damage(target: Dictionary, amount: float, attacker_id: int) -> void:
	# Цель с hp <= 0 уже погибла в этом тике: повторный урон не меняет ни hp, ни автора убийства.
	if _finished or not bool(target.alive) or float(target.hp) <= 0.0:
		return
	# Ворота (решение №10): закрытая башня или Ядро урон не получают. Отладочный
	# урон без автора (attacker_id 0) проходит — им тесты готовят сцену.
	if attacker_id != 0 and is_protected(target):
		return
	if int(target.kind) == ArenaConstants.KIND_CAMP and attacker_id != 0:
		if not _camp_can_be_hit(target, attacker_id):
			return
		if int(target.get("camp_phase", 0)) != ArenaCampRules.State.WINDUP:
			target.camp_target = attacker_id
			target.camp_phase = ArenaCampRules.State.CHASE
		if _is_snapshot_prediction:
			# Neither local rewards nor speculative neutral deaths are authoritative.
			return
	if int(target.kind) == ArenaConstants.KIND_RIVER_SPIRIT:
		var attacker: Dictionary = _entities.get(attacker_id, {})
		if _is_snapshot_prediction or amount <= 0.0 or attacker.is_empty() or int(attacker.kind) != ArenaConstants.KIND_HERO:
			return
		target.aggro_id = attacker_id
		target.blink_until = _tick + _secs_ticks(float(river_spirit.cfg["blink_sec"]))
	if attacker_id > 0 and _entities.has(attacker_id):
		var src: Dictionary = _entities[attacker_id]
		# Награда за Стража: крипы команды убившего бьют сильнее до _buff_until.
		if int(src.kind) == ArenaConstants.KIND_CREEP and has_strazh_buff(int(src.team)):
			amount *= float(_strazh_cfg.get("reward_creep_damage_mult", 1.0))
		if int(src.kind) == ArenaConstants.KIND_CREEP:
			amount *= float(src.get("dmg_mult", 1.0))
			if _blessing_enabled() and int(src.level) >= ArenaStrazhBlessing.EMPOWERED:
				amount *= float(_strazh_cfg.get("blessing_creep_damage_mult", 1.8))
				if int(target.kind) == ArenaConstants.KIND_TOWER:
					amount *= float(_strazh_cfg.get("blessing_tower_damage_mult", 4.0))
			# Крипы по строениям бьют слабее (creep_damage_mult): башня падает от натиска героев с волной, а не от одной волны.
			if int(target.kind) == ArenaConstants.KIND_TOWER:
				amount *= float(_tower_cfg.get("creep_damage_mult", 1.0))
			elif int(target.kind) == ArenaConstants.KIND_CORE:
				amount *= float(_cfg_core.get("creep_damage_mult", 1.0))
		elif int(src.kind) == ArenaConstants.KIND_HERO:
			# Уровень героя усиливает весь его урон: автоатаки, умения, снаряды и зоны.
			amount *= hero_power_mult(src)
			# Укрепление: башня или Ядро без вражеских (для них) крипов рядом получает
			# меньше урона от героя — без волны строение не сносится героями за минуту.
			var tk: int = int(target.kind)
			if (tk == ArenaConstants.KIND_TOWER or tk == ArenaConstants.KIND_CORE) and not _creeps_near(Vector2(target.pos), int(src.team), float(_tower_cfg.get("fortify_radius", 7.5))):
				amount *= float(_tower_cfg.get("hero_damage_mult_without_creeps", 1.0))
		if int(target.kind) == ArenaConstants.KIND_STRAZH:
			# Страж не убивается издалека бесплатно: урон засчитывается, только если
			# атакующий в радиусе ответного удара Стража (attack_range >= дальности героя).
			# Дальность до кромки тела атакующего (решение №14), как и у удара Стража.
			if Vector2(target.pos).distance_to(Vector2(src.pos)) - _body_radius(src) > float(_strazh_cfg.get("attack_range", 9.0)):
				return
			target.aggro_id = attacker_id
			target.engaged_tick = _tick
	# Ранняя защита башен (dev12): первые early_guard_sec башни получают early_guard_mult урона
	# от всех — первая башня не падает на первой минуте от общего натиска.
	if int(target.kind) == ArenaConstants.KIND_TOWER and attacker_id != 0 and float(_tick) * TICK_DT < float(_tower_cfg.get("early_guard_sec", 0.0)):
		amount *= float(_tower_cfg.get("early_guard_mult", 1.0))
	if int(target.kind) == ArenaConstants.KIND_HERO and int(target.get("dr_until", 0)) > _tick:
		amount *= float(target.get("dr_mult", 1.0))
	# Count damage actually applied, including shield absorption but excluding overkill.
	var shield_absorbed: float = 0.0
	# Активные щиты поглощают урон, пока не истекли.
	if int(target.kind) == ArenaConstants.KIND_HERO and amount > 0.0:
		var skill_shield: float = _skill_shield(target)
		var river_shield: float = _river_shield(target)
		# Щиты не складываются: урон расходует оба слоя одновременно.
		shield_absorbed = minf(amount, maxf(skill_shield, river_shield))
		if skill_shield > 0.0:
			target.shield = maxf(0.0, skill_shield - shield_absorbed)
		if river_shield > 0.0:
			target.river_shield = maxf(0.0, river_shield - shield_absorbed)
		amount -= shield_absorbed
	var applied: float = maxf(0.0, minf(amount, float(target.hp))) + shield_absorbed
	if applied > 0.0 and int(target.kind) == ArenaConstants.KIND_HERO and recall_enabled():
		var id := int(target.id)
		_recall_damage_at[id] = _tick
		_recall_until.erase(id)
	_record_readout(target, applied, false)
	target.hp = float(target.hp) - amount
	if int(target.kind) == ArenaConstants.KIND_HERO and not _is_snapshot_prediction:
		_check_low_hp_passive(target)
	if attacker_id > 0 and _entities.has(attacker_id):
		# Дробный урон копится как есть (поле даёт ~1.33 за тик), округляется только в get_result().
		_entities[attacker_id].dmg_dealt = float(_entities[attacker_id].dmg_dealt) + amount
	target.last_hit_by = attacker_id
	if attacker_id > 0 and _entities.has(attacker_id):
		var att: Dictionary = _entities[attacker_id]
		if int(att.kind) == ArenaConstants.KIND_HERO and int(att.team) != int(target.team):
			target.last_hero_hit_by = attacker_id
			target.last_hero_hit_tick = _tick
			if not _is_snapshot_prediction and int(target.kind) == ArenaConstants.KIND_HERO and applied > 0.0:
				var victim: int = int(target.id)
				var ledger: Dictionary = _assist_hits.get(victim, {})
				ledger[attacker_id] = _tick
				_assist_hits[victim] = ledger

func _basic_sweep(e: Dictionary, target: Dictionary, enh: Dictionary, base: float) -> void:
	var facing: Vector2 = (Vector2(target.pos) - Vector2(e.pos)).normalized()
	if facing.is_zero_approx():
		facing = Vector2.from_angle(float(e.rot))
	var half: float = deg_to_rad(float(enh.get("cone_deg", 120.0)) * 0.5)
	var reach: float = maxf(float(enh.get("range", 2.0)), _edge_dist(e, target))
	var dmg: float = base * float(enh.get("mult", 1.2))
	for id: int in _entity_ids:
		var t: Dictionary = _entities[id]
		if not bool(t.alive) or float(t.hp) <= 0.0:
			continue
		# Ревью #35: основная цель получает удар всегда (в т.ч. лагерь и Страж, TEAM_NONE);
		# конус задевает вражеских героев и крипов.
		var is_main: bool = int(t.id) == int(target.id)
		if not is_main and (int(t.team) == int(e.team) or int(t.team) == ArenaConstants.TEAM_NONE):
			continue
		if not is_main and int(t.kind) != ArenaConstants.KIND_HERO and int(t.kind) != ArenaConstants.KIND_CREEP:
			continue
		var off: Vector2 = Vector2(t.pos) - Vector2(e.pos)
		if int(t.id) != int(target.id) and (_edge_dist(e, t) > reach or absf(facing.angle_to(off)) > half):
			continue
		_apply_damage(t, dmg, int(e.id))

## Пассивка «Стойкость Рубежа»: при падении ниже порога hp — щит, внутренняя перезарядка.
func _check_low_hp_passive(t: Dictionary) -> void:
	var pas: Dictionary = hero_cfg_of(int(t.id)).get("passive", {})
	if pas.is_empty() or str(pas.get("kind", "")) != "low_hp_shield" or float(t.hp) <= 0.0:
		return
	if float(t.hp) >= float(t.hp_max) * float(pas.get("threshold", 0.4)) or int(t.get("passive_ready_tick", 0)) > _tick:
		return
	t.shield = maxf(_skill_shield(t), float(t.hp_max) * float(pas.get("shield_frac", 0.12)))
	t.shield_until = _tick + _secs_ticks(float(pas.get("duration_sec", 4.0)))
	t.passive_ready_tick = _tick + _secs_ticks(float(pas.get("icd_sec", 30.0)))

## Кому засчитать убийство героя e: id вражеского героя или 0.
func _kill_credit(e: Dictionary) -> int:
	var killer: int = int(e.last_hit_by)
	if _entities.has(killer) and int(_entities[killer].kind) == ArenaConstants.KIND_HERO and int(_entities[killer].team) != int(e.team):
		return killer
	var helper: int = int(e.get("last_hero_hit_by", 0))
	if helper == 0 or not _entities.has(helper):
		return 0
	var window: int = int(round(float(_cfg_map.get("kill_credit_sec", KILL_CREDIT_SEC_DEFAULT)) / TICK_DT))
	if _tick - int(e.get("last_hero_hit_tick", 0)) > window:
		return 0
	return helper

# ---------- поиск целей ----------

func _nearest_enemy(e: Dictionary) -> Dictionary:
	return _nearest_of(e, ArenaConstants.KIND_MASK_ANY, -1.0)

func _nearest_enemy_hero(e: Dictionary) -> Dictionary:
	return _nearest_of(e, ArenaConstants.KIND_HERO, -1.0)

## max_dist < 0 — без ограничения по расстоянию. to_edge — мерить до кромки
## тела цели (автоатака), иначе до центра.
func _nearest_of(e: Dictionary, kind_mask: int, max_dist: float, to_edge: bool = false) -> Dictionary:
	var ids: Array[int] = _entity_ids
	if max_dist > 0.0:
		ids = _query_ids(Vector2(e.pos), max_dist)
	return _nearest_in(ids, e, kind_mask, max_dist, to_edge)

## Полный перебор (без сетки) — эталон для теста сетки.
func _nearest_of_scan(e: Dictionary, kind_mask: int, max_dist: float, to_edge: bool = false) -> Dictionary:
	return _nearest_in(_entity_ids, e, kind_mask, max_dist, to_edge)

func _nearest_in(ids: Array[int], e: Dictionary, kind_mask: int, max_dist: float, to_edge: bool, forest_attack_reach: float = -1.0) -> Dictionary:
	var best: Dictionary = {}
	var best_dist: float = -1.0
	for id: int in ids:
		if not _entities.has(id):
			continue # крип удалён в конце тика, сетка перестроится в следующем
		var other: Dictionary = _entities[id]
		# Умирающие в этом тике (hp <= 0) остаются целями, чтобы автоатака не перескакивала на ядро
		# позади героя; урон по ним блокирует _apply_damage.
		if id == int(e.id) or int(other.team) == int(e.team) or not bool(other.alive):
			continue
		var ok_kind: bool = (kind_mask & int(other.kind)) != 0
		if not ok_kind or is_protected(other):
			continue
		# Neutral aggro remains a boss-specific rule; team-targeted attacks use team vision.
		if int(e.team) != ArenaConstants.TEAM_NONE and not _team_can_see(int(e.team), other):
			continue
		var dist: float = _edge_dist(e, other) if to_edge else Vector2(e.pos).distance_to(Vector2(other.pos))
		if max_dist > 0.0 and dist > max_dist:
			continue
		if forest_attack_reach >= 0.0 and _is_side_path_forest(Vector2(other.pos)) and _edge_dist(e, other) > forest_attack_reach:
			continue # Can attack across the edge, but never give chase into the corridor.
		# При равной дистанции — меньший entity id: результат не зависит от порядка
		# обхода (решение Богдана №13: кандидатов сортировать явно).
		if best.is_empty() or dist < best_dist - 0.0001 or (dist <= best_dist + 0.0001 and int(other.id) < int(best.id)):
			best_dist = dist
			best = other
	return best

func _grid_key(cx: int, cy: int) -> int:
	return (cx + GRID_HALF) * GRID_KEY + (cy + GRID_HALF)

func _rebuild_grid() -> void:
	_grid.clear()
	for id: int in _entity_ids:
		var e: Dictionary = _entities[id]
		if not bool(e.alive):
			continue
		var p: Vector2 = Vector2(e.pos)
		var key: int = _grid_key(int(floorf(p.x / GRID_CELL)), int(floorf(p.y / GRID_CELL)))
		if not _grid.has(key):
			_grid[key] = []
		_grid[key].append(id)

## id живых сущностей из ячеек, задевающих круг (center, radius + GRID_PAD).
## Порядок не важен: выбор цели везде разрешает равенство меньшим id явно.
## Сущность, появившаяся после перестройки сетки (debug_spawn_creep до тика),
## найдётся после следующей перестройки; до первой перестройки — полный перебор.
func _query_ids(center: Vector2, radius: float) -> Array[int]:
	if _grid.is_empty():
		return _entity_ids
	var r: float = radius + GRID_PAD
	var x0: int = int(floorf((center.x - r) / GRID_CELL))
	var x1: int = int(floorf((center.x + r) / GRID_CELL))
	var y0: int = int(floorf((center.y - r) / GRID_CELL))
	var y1: int = int(floorf((center.y + r) / GRID_CELL))
	var out: Array[int] = []
	for cx: int in range(x0, x1 + 1):
		for cy: int in range(y0, y1 + 1):
			var key: int = _grid_key(cx, cy)
			if _grid.has(key):
				out.append_array(_grid[key])
	return out

# ---------- геометрия и расстановка ----------

## Препятствия из map.json: башни, Страж, камни и тела Ядер (радиус core_radius).
## Запись без pos пропускается с предупреждением: молчаливая стена в (0, 0) стояла бы на Страже.
func _build_obstacles() -> void:
	_obstacles.clear()
	for t: Variant in _cfg_map.get("towers", []):
		_add_obstacle(t, ArenaConstants.OBSTACLE_RADIUS_TOWER, "tower")
	var strazh: Variant = _cfg_map.get("strazh", {})
	if strazh is Dictionary and not (strazh as Dictionary).is_empty():
		_add_obstacle(strazh, ArenaConstants.OBSTACLE_RADIUS_STRAZH, "strazh")
	for st: Variant in _cfg_map.get("stones", []):
		_add_obstacle(st, ArenaConstants.OBSTACLE_RADIUS_STONE, "stone")
	if _cfg_map.has("core_radius"):
		var core_z: float = float(_cfg_map.get("core_z", 27.0))
		var cr: float = float(_cfg_map.get("core_radius", 1.2))
		_obstacles.append(Vector3(0.0, -core_z, cr))
		_obstacles.append(Vector3(0.0, core_z, cr))

func _add_obstacle(src: Variant, default_radius: float, what: String) -> void:
	var d: Dictionary = src if src is Dictionary else {}
	var p: Variant = d.get("pos", null)
	if not (p is Array) or (p as Array).size() < 2:
		push_warning("map.json: у записи '%s' нет pos, препятствие пропущено" % what)
		return
	var pa: Array = p
	_obstacles.append(Vector3(float(pa[0]), float(pa[1]), float(d.get("radius", default_radius))))

## Препятствия карты (для тестов и отрисовки): копия, Vector3(x, y, радиус).
func get_obstacles() -> Array[Vector3]:
	return _obstacles.duplicate()

## Шаг тела радиуса body с учётом препятствий. Тело, зашедшее в круг, выносится
## на его кромку по нормали (касательная составляющая шага уже учтена в p, второй
## раз её не добавляем, поэтому скорость не превышает шаг). Лобовой упор (почти
## нет касательной составляющей) обходится детерминированно: боковой сдвиг
## t = (-n.y, n.x) даёт зеркальный обход для двух команд без RNG и без привязки к
## порядку обхода; его размер ограничен 0.2 шага. Проходов несколько: вынос из
## одного круга мог загнать тело в соседний.
func _move_body(pos: Vector2, step: Vector2, body: float) -> Vector2:
	var p: Vector2 = pos + step
	var step_len: float = step.length()
	for _pass: int in range(3):
		var moved: bool = false
		for o: Vector3 in _obstacles:
			var c: Vector2 = Vector2(o.x, o.y)
			var rr: float = o.z + body
			var d: Vector2 = p - c
			if d.length_squared() >= rr * rr:
				continue
			moved = true
			var n: Vector2 = d.normalized() if d.length_squared() > 0.000001 else -step.normalized()
			if n.length_squared() < 0.5:
				n = Vector2(0.0, -1.0)
			var t: Vector2 = Vector2(-n.y, n.x)
			var along: float = step.dot(t)
			var side: float = 0.0
			if absf(along) < 0.2 * step_len:
				side = (0.2 * step_len - absf(along)) * (1.0 if along >= 0.0 else -1.0)
			p = c + n * rr + t * side
			var d2: Vector2 = p - c
			if d2.length_squared() < rr * rr and d2.length_squared() > 0.000001:
				p = c + d2.normalized() * rr
		if not moved:
			break
	return _clamp_to_map(p)

func _clamp_to_map(pos: Vector2) -> Vector2:
	var margin: float = float(_cfg_map.get("move_margin", 0.5))
	var hx: float = maxf(0.0, float(_cfg_map.get("half_width", 4.0)) - margin)
	var hz: float = maxf(0.0, float(_cfg_map.get("half_length", 30.0)) - margin)
	return Vector2(clampf(pos.x, -hx, hx), clampf(pos.y, -hz, hz))

func _own_core_pos(team: int) -> Vector2:
	var core_id: int = ArenaConstants.ENTITY_CORE_TEAM0 if team == ArenaConstants.TEAM_PLAYER else ArenaConstants.ENTITY_CORE_TEAM1
	return Vector2(_entities[core_id].pos)

func _hero_spawn_pos(team: int, slot: float = 0.0) -> Vector2:
	var spawn_z: float = float(_cfg_map.get("hero_spawn_z", 24.0))
	return Vector2(slot * float(_cfg_map.get("hero_spawn_spacing", 1.7)), -spawn_z if team == ArenaConstants.TEAM_PLAYER else spawn_z)

func _hero_spawn_rot(team: int) -> float:
	# Игрок стоит на -Z и смотрит на врага (+Z, Vector2.from_angle(PI/2) = (0, 1)), бот стоит на +Z и смотрит на -Z.
	return PI / 2.0 if team == ArenaConstants.TEAM_PLAYER else -PI / 2.0

func _spawn_entities() -> void:
	if _lineup.is_empty():
		var hp_max: float = float(_cfg_hero.get("hp_max", 900.0))
		_entities[ArenaConstants.ENTITY_PLAYER_HERO] = _make_hero(
			ArenaConstants.ENTITY_PLAYER_HERO, ArenaConstants.TEAM_PLAYER, _hero_spawn_pos(ArenaConstants.TEAM_PLAYER), hp_max)
		_entities[ArenaConstants.ENTITY_BOT_HERO] = _make_hero(
			ArenaConstants.ENTITY_BOT_HERO, ArenaConstants.TEAM_BOT, _hero_spawn_pos(ArenaConstants.TEAM_BOT), hp_max)
	else:
		for row: Dictionary in _lineup:
			var hid: int = int(row.id)
			var team: int = int(row.get("team", ArenaConstants.TEAM_PLAYER))
			var slot: float = float(row.get("slot", 0.0))
			var hero: Dictionary = _make_hero(hid, team, _hero_spawn_pos(team, slot), float(hero_cfg_of(hid).get("hp_max", 900.0)))
			hero.spawn_slot = slot
			_entities[hid] = hero
	var core_hp: float = float(_cfg_core.get("hp_max", 2000.0))
	var core_z: float = float(_cfg_map.get("core_z", 27.0))
	_entities[ArenaConstants.ENTITY_CORE_TEAM0] = _make_core(
		ArenaConstants.ENTITY_CORE_TEAM0, ArenaConstants.TEAM_PLAYER, Vector2(0.0, -core_z), core_hp)
	_entities[ArenaConstants.ENTITY_CORE_TEAM1] = _make_core(
		ArenaConstants.ENTITY_CORE_TEAM1, ArenaConstants.TEAM_BOT, Vector2(0.0, core_z), core_hp)
	if not _tower_cfg.is_empty():
		var towers: Array = _cfg_map.get("towers", [])
		for i: int in range(mini(towers.size(), ArenaConstants.TOWER_ID_LAST - ArenaConstants.TOWER_ID_FIRST + 1)):
			var t: Dictionary = towers[i] if towers[i] is Dictionary else {}
			# Башня без команды не стреляет и не охраняет ворота: остаётся только препятствием.
			# id остаётся привязан к индексу в map.json, чтобы _tower_map_entry совпадал.
			if not t.has("team"):
				push_warning("map.json: башня #%d без team — пропущена" % i)
				continue
			var tp: Array = t.get("pos", [0.0, 0.0])
			var tid: int = ArenaConstants.TOWER_ID_FIRST + i
			var tower: Dictionary = _make_core(tid, int(t.get("team", 0)), Vector2(float(tp[0]), float(tp[1])), float(_tower_cfg.get("hp_max", 1200.0)))
			tower.kind = ArenaConstants.KIND_TOWER
			_entities[tid] = tower
	var lair: Variant = _cfg_map.get("strazh", {})
	if not _strazh_cfg.is_empty() and lair is Dictionary and not (lair as Dictionary).is_empty():
		var lp: Array = (lair as Dictionary).get("pos", [0.0, 0.0])
		var boss: Dictionary = _make_core(ArenaConstants.STRAZH_ID, ArenaConstants.TEAM_NONE, Vector2(float(lp[0]), float(lp[1])), float(_strazh_cfg.get("hp_max", 3000.0)))
		boss.kind = ArenaConstants.KIND_STRAZH
		# По ТЗ Страж просыпается после 5-й минуты (spawn_sec): до этого его нет и урон не проходит.
		var spawn_tick: int = int(round(float(_strazh_cfg.get("spawn_sec", 300.0)) / TICK_DT))
		if spawn_tick > 0:
			boss.alive = false
			boss.respawn_tick = spawn_tick
		_entities[ArenaConstants.STRAZH_ID] = boss
	_spawn_side_camps()
	_entity_ids.clear()
	for id: int in _entities.keys():
		_entity_ids.append(id)
	_entity_ids.sort()

func _make_hero(id: int, team: int, pos: Vector2, hp_max: float) -> Dictionary:
	return {
		"id": id, "team": team, "kind": ArenaConstants.KIND_HERO,
		"pos": pos, "rot": _hero_spawn_rot(team),
		"hp": hp_max, "hp_max": hp_max,
		"alive": true, "respawn_tick": 0,
		"attack_cd": 0.0, "stun": 0.0,
		"skill_cd": PackedFloat32Array([0.0, 0.0, 0.0]),
		"level": 1, "kills": 0, "deaths": 0, "dmg_dealt": 0.0, "last_hit_by": 0, "last_hero_hit_by": 0, "last_hero_hit_tick": 0,
		"shot_target": 0, "shot_tick": -1000, "aggro_id": 0, "engaged_tick": -100000,
	}

func _make_core(id: int, team: int, pos: Vector2, hp_max: float) -> Dictionary:
	return {
		"id": id, "team": team, "kind": ArenaConstants.KIND_CORE,
		"pos": pos, "rot": 0.0,
		"hp": hp_max, "hp_max": hp_max,
		"alive": true, "respawn_tick": 0,
		"attack_cd": 0.0, "stun": 0.0,
		"skill_cd": PackedFloat32Array(),
		"level": 1, "kills": 0, "deaths": 0, "dmg_dealt": 0.0, "last_hit_by": 0, "last_hero_hit_by": 0, "last_hero_hit_tick": 0,
		"shot_target": 0, "shot_tick": -1000, "aggro_id": 0, "engaged_tick": -100000,
	}
