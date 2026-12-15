class_name ArenaMinimap
extends Control
## Мини-карта боя: всё поле (34 x 64 м), башни, Ядра, Страж, герои и крипы в том виде,
## в каком их видит команда игрока (снимок клиента, туман и кусты учтены сервером).
## Верх мини-карты — сторона врага (+y симуляции), как «вверх» на экране в 3D-виде.

const SIZE_PX: Vector2 = Vector2(104.0, 196.0)
const COLOR_TEAM: Array[Color] = [Color(0.35, 0.65, 1.0), Color(1.0, 0.42, 0.38)]

var _client: ArenaGameClient = null
var _half: Vector2 = Vector2(17.0, 32.0)

func setup(client: ArenaGameClient) -> void:
	_client = client
	var m: Dictionary = client.map_cfg()
	_half = Vector2(float(m.get("half_width", 17.0)), float(m.get("half_length", 32.0)))

func _ready() -> void:
	custom_minimum_size = SIZE_PX
	size = SIZE_PX
	mouse_filter = Control.MOUSE_FILTER_IGNORE

## Перерисовка 10 раз в секунду: кадр мини-карты проходит по всем сущностям снимка.
const REDRAW_SEC: float = 0.1
var redraw_count: int = 0
var _since: float = REDRAW_SEC

func _process(delta: float) -> void:
	_since += delta
	if _since >= REDRAW_SEC:
		_since = 0.0
		redraw_count += 1
		queue_redraw()

## Точка карты симуляции → пиксель мини-карты (в локальных координатах контрола).
func to_px(p: Vector2) -> Vector2:
	var u: float = (p.x + _half.x) / (_half.x * 2.0)
	var v: float = 1.0 - (p.y + _half.y) / (_half.y * 2.0)
	return Vector2(u * SIZE_PX.x, v * SIZE_PX.y)

func _draw() -> void:
	draw_rect(Rect2(Vector2.ZERO, SIZE_PX), Color(0.05, 0.08, 0.1, 0.55))
	draw_rect(Rect2(Vector2.ZERO, SIZE_PX), Color(1, 1, 1, 0.45), false, 2.0)
	if _client == null:
		return
	var mine: int = _client.entity_id()
	for e: Dictionary in _client.frame_render_entities():
		var kind: int = int(e.get("kind", 0))
		var alive: bool = bool(e.get("alive", true))
		var team: int = int(e.get("team", -1))
		var c: Color = COLOR_TEAM[team] if team >= 0 and team < 2 else Color(0.85, 0.8, 0.6)
		var pos: Vector2 = to_px(Vector2(e.get("pos", Vector2.ZERO)))
		match kind:
			ArenaConstants.KIND_CORE:
				draw_rect(Rect2(pos - Vector2(6, 6), Vector2(12, 12)), c)
			ArenaConstants.KIND_TOWER:
				if alive:
					draw_rect(Rect2(pos - Vector2(4, 4), Vector2(8, 8)), c.lightened(0.2))
			ArenaConstants.KIND_STRAZH:
				if alive:
					draw_circle(pos, 6.0, Color(0.55, 0.85, 0.75))
			ArenaConstants.KIND_CAMP:
				if alive:
					draw_circle(pos, 3.0, Color(0.9, 0.8, 0.4))
			ArenaConstants.KIND_CREEP:
				if alive:
					draw_circle(pos, 1.6, c)
			ArenaConstants.KIND_HERO:
				if alive:
					draw_circle(pos, 5.0, c)
					if int(e.get("id", 0)) == mine:
						draw_arc(pos, 7.0, 0.0, TAU, 20, Color.WHITE, 2.0, true)
