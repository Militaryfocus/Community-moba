extends RefCounted

const HOSTILE := Color(1.0, 0.29, 0.15)
const FRIENDLY := Color(0.35, 0.82, 1.0)
const GUARDIAN := Color(1.0, 0.68, 0.18)

static func render_tick(client: ArenaGameClient, snapshot: Dictionary) -> float:
	# Bugbot #46: чужие сущности рисуются между прошлым и последним снимком, поэтому
	# часы телеграфов идут от прошлого снимка, а не опережают бой на интервал.
	return float(snapshot.get("tick", 0)) - (1.0 - client.interp_alpha()) * ArenaConstants.SNAPSHOT_EVERY_TICKS

static func progress(at: float, start: float, end: float) -> float:
	return clampf((at - start) / maxf(1.0, end - start), 0.0, 1.0)

static func guardian_progress(client: ArenaGameClient, snapshot: Dictionary) -> float:
	var end: int = int(snapshot.get("guardian_windup_end", 0))
	if end == 0:
		return 1.0 # Legacy snapshot: show full sector, never fake its phase.
	var boss: Dictionary = client.map_cfg().get("strazh_boss", {})
	var span: float = ceil(float(boss.get("attack_windup_sec", 0.8)) / ArenaConstants.TICK_DT)
	return progress(render_tick(client, snapshot), end - span, end)

static func circle_color(team: int, zone: Dictionary) -> Color:
	return FRIENDLY if int(zone.team) == team else HOSTILE

static func tower_marks(entities: Array[Dictionary], mine: int) -> Array[Dictionary]:
	var hero: Dictionary = {}
	for e: Dictionary in entities:
		if int(e.id) == mine and bool(e.alive):
			hero = e
			break
	var towers: Array[Dictionary] = []
	if not hero.is_empty():
		for e: Dictionary in entities:
			if int(e.kind) == ArenaConstants.KIND_TOWER and bool(e.alive) and int(e.target) == mine:
				towers.append(e)
	return towers
