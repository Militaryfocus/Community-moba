class_name ArenaOffscreenHeroes
extends Control
## Only the heroes supplied by team-filtered snapshots can get an indicator.

const LOOK_RADIUS: float = 14.0 # UI radius in map metres, not vision or combat balance.
const EDGE_INSET: float = 25.0
const FRIEND: Color = Color(0.40, 0.73, 1.0)
const ENEMY: Color = Color(1.0, 0.43, 0.40)

var _client: ArenaGameClient
var _view: ArenaBattleView3D
var _project_2d: Transform2D
var _arrows: PackedVector2Array = []
var _teams: PackedByteArray = []
## Перерисовка 10 раз в секунду, как у мини-карты: _draw проходит по снимку (ревью #39).
const REDRAW_MS: int = 100
var redraw_count: int = 0
var _last_redraw_ms: int = -REDRAW_MS

func _ready() -> void:
	set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	mouse_filter = Control.MOUSE_FILTER_IGNORE

func setup(client: ArenaGameClient) -> void:
	_client = client

func set_view(view: ArenaBattleView3D, project_2d: Transform2D, active: bool) -> void:
	_view = view
	_project_2d = project_2d
	var was_visible: bool = visible
	visible = active
	var now: int = Time.get_ticks_msec()
	if visible and (not was_visible or now - _last_redraw_ms >= REDRAW_MS):
		_last_redraw_ms = now
		redraw_count += 1
		queue_redraw()

static func eligible(hero: Dictionary, other: Dictionary) -> bool:
	if int(other.get("id", 0)) == int(hero.get("id", 0)):
		return false
	if not bool(other.get("alive", false)) or int(other.get("kind", 0)) != ArenaConstants.KIND_HERO:
		return false
	var p: Vector2 = other.get("pos", Vector2.ZERO)
	return p.distance_squared_to(Vector2(hero.get("pos", Vector2.ZERO))) <= LOOK_RADIUS * LOOK_RADIUS

static func edge_point(rect: Rect2, heading: Vector2) -> Vector2:
	var half: Vector2 = rect.size * 0.5
	var travel_x: float = half.x / absf(heading.x) if absf(heading.x) > 0.001 else INF
	var travel_y: float = half.y / absf(heading.y) if absf(heading.y) > 0.001 else INF
	return rect.get_center() + heading * minf(travel_x, travel_y)

func _draw() -> void:
	if _client == null:
		return
	var mine: Dictionary = _client.predicted_hero()
	if mine.is_empty() or not bool(mine.get("alive", false)) or minf(size.x, size.y) < EDGE_INSET * 4.0:
		return
	var bounds: Rect2 = Rect2(get_global_transform_with_canvas().origin, size)
	var visible_world: Rect2 = get_viewport_rect()
	var inset: Rect2 = bounds.grow(-EDGE_INSET)
	var centre: Vector2 = inset.get_center()
	var origin: Vector2 = bounds.position
	var ally_team: int = int(mine.get("team", ArenaConstants.TEAM_PLAYER))
	_arrows.clear()
	_teams.clear()
	# Confirmed positions also avoid constructing a second render view just for the HUD.
	for other: Dictionary in _client.last_snapshot().get("entities", []):
		if int(other.get("kind", 0)) != ArenaConstants.KIND_HERO or not eligible(mine, other):
			continue
		var p: Vector2 = other.get("pos", Vector2.ZERO)
		var px: Vector2 = _view.project_hero(p, visible_world) if _view != null else _project_2d * p
		if visible_world.has_point(px):
			continue
		var heading: Vector2 = (px - centre).normalized()
		var friend: bool = int(other.get("team", -1)) == ally_team
		var lane: Rect2 = inset if friend else inset.grow(-15.0)
		var tip: Vector2 = edge_point(lane, heading) - origin
		var normal: Vector2 = heading.orthogonal()
		var axial: Vector2 = Vector2.RIGHT if absf(heading.y) * lane.size.x > absf(heading.x) * lane.size.y else Vector2.DOWN
		var at: Vector2 = tip
		var towards_centre: float = -1.0 if (tip + origin - centre).dot(axial) > 0.0 else 1.0
		for slot: int in range(10):
			at = (tip + origin + axial * towards_centre * float(slot) * 21.0).clamp(lane.position, lane.end) - origin
			if _slot_free(at, friend):
				break
		_arrows.append(at)
		_teams.append(int(friend))
		var shape := PackedVector2Array([at, at - heading * 16.0 + normal * 7.0,
			at - heading * 12.0, at - heading * 16.0 - normal * 7.0])
		draw_colored_polygon(shape, FRIEND if friend else ENEMY)
		shape.append(at)
		draw_polyline(shape, Color(0.05, 0.07, 0.10, 0.9), 2.0, true)

func _slot_free(at: Vector2, friend: bool) -> bool:
	for i: int in range(_arrows.size()):
		if _teams[i] == int(friend) and _arrows[i].distance_squared_to(at) < 19.0 * 19.0:
			return false
	return true
