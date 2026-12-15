class_name Minimap
extends Control
## Мини-карта в углу: картинка карты (только играбельная часть 34 × 64 м) и метки.

var hero_pos: Vector2 = Vector2.ZERO   # координаты MAP.md
var dummy_pos: Vector2 = Vector2.ZERO
var dummy_alive: bool = true
var _tex: Texture2D


func _ready() -> void:
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	_tex = load("res://assets/art/map/minimap.png") as Texture2D


func to_local_px(p: Vector2) -> Vector2:
	return Vector2((p.x + MapWorld.HALF_W) / (MapWorld.HALF_W * 2.0) * size.x,
		(MapWorld.HALF_L - p.y) / (MapWorld.HALF_L * 2.0) * size.y)


func _draw() -> void:
	draw_rect(Rect2(Vector2(-3, -3), size + Vector2(6, 6)), Color(0.05, 0.05, 0.06, 0.85))
	draw_texture_rect(_tex, Rect2(Vector2.ZERO, size), false, Color(1, 1, 1, 0.92))
	for t: Dictionary in MapWorld.TOWERS:
		var c: Color = Color(0.3, 0.6, 1.0) if int(t["team"]) == 0 else Color(1.0, 0.3, 0.25)
		var q: Vector2 = to_local_px(t["pos"])
		draw_rect(Rect2(q - Vector2(3, 3), Vector2(6, 6)), Color.BLACK)
		draw_rect(Rect2(q - Vector2(2, 2), Vector2(4, 4)), c)
	if dummy_alive:
		draw_circle(to_local_px(dummy_pos), 3.0, Color(0.85, 0.8, 0.7))
	var h: Vector2 = to_local_px(hero_pos)
	draw_circle(h, 5.5, Color.WHITE)
	draw_circle(h, 4.0, Color(0.2, 0.85, 0.35))
	draw_rect(Rect2(Vector2(-3, -3), size + Vector2(6, 6)), Color(1, 0.7, 0.12, 0.8), false, 2.0)
