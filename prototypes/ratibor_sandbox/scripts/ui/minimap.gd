class_name Minimap
extends Control
## Мини-карта 34 × 64 м: рисуется из координат игровой карты, без старого растрового арта.

var _brushes: Array = []
var hero_pos: Vector2 = Vector2.ZERO   # координаты MAP.md
var dummy_pos: Vector2 = Vector2.ZERO
var dummy_alive: bool = true

## Метки сдвигаются меньше чем на REDRAW_STEP м — не перерисовываем (экономия на слабых Android).
const REDRAW_STEP: float = 0.2


func set_markers(hero: Vector2, dummy: Vector2, alive: bool) -> void:
	if hero.distance_to(hero_pos) < REDRAW_STEP and dummy.distance_to(dummy_pos) < REDRAW_STEP and alive == dummy_alive:
		return
	hero_pos = hero
	dummy_pos = dummy
	dummy_alive = alive
	queue_redraw()


func _ready() -> void:
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	_brushes = MapWorld.brush_rows()


func to_local_px(p: Vector2) -> Vector2:
	return Vector2((p.x + MapWorld.HALF_W) / (MapWorld.HALF_W * 2.0) * size.x,
		(MapWorld.HALF_L - p.y) / (MapWorld.HALF_L * 2.0) * size.y)


func _draw() -> void:
	draw_rect(Rect2(Vector2(-3, -3), size + Vector2(6, 6)), Color(0.05, 0.05, 0.06, 0.85))
	draw_rect(Rect2(Vector2.ZERO, size), Color.html("#2e4a43"))
	for side: int in [-1, 1]:
		var edge: PackedVector2Array = []
		for i: int in 17:
			var y: float = lerpf(-MapWorld.HALF_L, MapWorld.HALF_L, float(i) / 16.0)
			edge.append(to_local_px(Vector2(float(side) * (15.8 + 0.30 * sin(y * 0.16)), y)))
		draw_polyline(edge, Color.html("#60968e"), 1.1, true)
	var lane_px: float = size.x * 7.7 / (2.0 * MapWorld.HALF_W)
	var lane: Rect2 = Rect2(Vector2((size.x - lane_px) * 0.5, 0), Vector2(lane_px, size.y))
	draw_rect(lane, Color.html("#b5a886"))
	var mid: Vector2 = to_local_px(MapWorld.STRAZH_POS)
	var radius_px: float = size.x * MapWorld.LAIR_RADIUS / (2.0 * MapWorld.HALF_W)
	draw_circle(mid, radius_px, Color.html("#baa989"))
	draw_circle(mid, radius_px * 0.72, Color.html("#607673"))
	draw_arc(mid, radius_px, 0.0, TAU, 28, Color.html("#d2b88a"), 1.0, true)
	for camp: Vector2 in [MapWorld.STONE_HEAL, MapWorld.STONE_SPEED]:
		draw_line(to_local_px(Vector2(signf(camp.x) * MapWorld.LAIR_RADIUS, 0.0)),
			to_local_px(camp), Color.html("#778572"), 1.4, true)
	for raw: Variant in _brushes:
		if not raw is Dictionary:
			continue
		var point: Array = raw.get("pos", [])
		if point.size() != 2:
			continue
		var p: Vector2 = to_local_px(Vector2(float(point[0]), float(point[1])))
		draw_circle(p, 3.2, Color("#223b29"))
		draw_circle(p, 2.3, Color("#82a365"))
	_dot(mid, Color.html("#d8e6d9"), 3.2)
	_dot(to_local_px(MapWorld.STONE_HEAL), Color.html("#9bf397"), 3.0)
	_dot(to_local_px(MapWorld.STONE_SPEED), Color.html("#75efed"), 3.0)
	for c: Dictionary in MapWorld.CORES:
		var base: Vector2 = to_local_px(c["pos"])
		var tint: Color = Color.html("#79bfff") if int(c["team"]) == 0 else Color.html("#ff796b")
		draw_circle(base, size.x * 5.0 / (2.0 * MapWorld.HALF_W), tint.darkened(0.55))
		_dot(base, tint, 4.5)
	for t: Dictionary in MapWorld.TOWERS:
		var c: Color = Color(0.3, 0.6, 1.0) if int(t["team"]) == 0 else Color(1.0, 0.3, 0.25)
		var q: Vector2 = to_local_px(t["pos"])
		var pts: PackedVector2Array = [q + Vector2(0,-3.3), q + Vector2(3.0,0),
			q + Vector2(0,3.3), q + Vector2(-3.0,0)]
		draw_colored_polygon(pts, c)
		pts.append(pts[0])
		draw_polyline(pts, Color.html("#25332f"), 1.0, true)
	if dummy_alive:
		draw_circle(to_local_px(dummy_pos), 3.0, Color(0.85, 0.8, 0.7))
	var h: Vector2 = to_local_px(hero_pos)
	draw_circle(h, 5.5, Color.WHITE)
	draw_circle(h, 4.0, Color(0.2, 0.85, 0.35))
	draw_rect(Rect2(Vector2(-3, -3), size + Vector2(6, 6)), Color(1, 0.7, 0.12, 0.8), false, 2.0)


func _dot(p: Vector2, c: Color, r: float) -> void:
	draw_circle(p, r + 1.25, Color.html("#172426"))
	draw_circle(p, r, c)
