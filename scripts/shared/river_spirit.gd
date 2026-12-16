class_name ArenaRiverSpirit
extends RefCounted
## Серверное расписание, счётчики и выбор берега без расходования RNG боя.

var cfg: Dictionary = {}
var sites: Array[Vector2] = []
var schedule: Array[int] = []
var next: int = 0
var first_site: int = 0
var contested: bool = false
var contested_count: int = 0
var kills: Array[int] = [0, 0]

func setup(config: Dictionary, seed_value: int) -> void:
	cfg = config
	sites.clear()
	schedule.clear()
	next = 0
	contested = false
	contested_count = 0
	kills = [0, 0]
	var raw: Variant = cfg.get("sites", [])
	if not raw is Array or (raw as Array).size() != 2:
		return
	for p: Variant in raw:
		if not p is Array or (p as Array).size() != 2:
			return
		sites.append(Vector2(float(p[0]), float(p[1])))
	var first: int = ticks(float(cfg.get("first_sec", 0)))
	var span: int = ticks(float(cfg.get("interval_sec", 0)))
	var last: int = ticks(float(cfg.get("last_sec", 0)))
	if first <= 0 or span <= 0 or last < first:
		return
	var when: int = first
	while when < last:
		schedule.append(when)
		when += span
	schedule.append(last)
	first_site = posmod(seed_value, sites.size())

func due(tick: int) -> bool:
	return next < schedule.size() and tick == schedule[next]

## Фиксированный календарь известен заранее, включая чередование берегов.
func next_position(tick: int, notice_sec: float) -> Vector2:
	if next >= schedule.size() or schedule[next] - tick > ticks(notice_sec):
		return Vector2.INF
	return sites[(first_site + next) % sites.size()]

func spawn_position() -> Vector2:
	var where: Vector2 = sites[(first_site + next) % sites.size()]
	next += 1
	contested = false
	return where

func note_contest(counts: Vector2i) -> void:
	var needed: int = int(cfg.get("contest_min_team", 2))
	if not contested and counts.x >= needed and counts.y >= needed:
		contested = true
		contested_count += 1

static func ticks(secs: float) -> int:
	return roundi(secs * ArenaConstants.TICK_RATE)
