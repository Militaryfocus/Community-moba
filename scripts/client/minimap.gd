class_name ArenaMinimap
extends Control
## Мини-карта боя: всё поле (34 x 64 м), башни, Ядра, Страж, герои и крипы в том виде,
## в каком их видит команда игрока (снимок клиента, туман и кусты учтены сервером).
## Верх мини-карты — сторона врага (+y симуляции), как «вверх» на экране в 3D-виде.

signal focus_requested(sim_position: Vector2)
signal blessing_requested(sim_position: Vector2)
signal signal_point_requested(sim_position: Vector2)

var _signal_placement: bool = false
var _signal_gesture: bool = false
var _signal_start: Vector2
var _signal_dragged: bool = false

func set_signal_placement(active: bool) -> void:
	_signal_placement = active

func _finish_signal_gesture(local: Vector2) -> void:
	if _signal_placement and not _signal_dragged and local.distance_to(_signal_start) <= TAP_SLOP_PX and Rect2(Vector2.ZERO, SIZE_PX).has_point(local):
		signal_point_requested.emit(to_sim(local))


const TAP_SLOP_PX: float = 12.0
const SIZE_PX: Vector2 = Vector2(104.0, 196.0)
const COLOR_TEAM: Array[Color] = [Color(0.35, 0.65, 1.0), Color(1.0, 0.42, 0.38)]

var _client: ArenaGameClient = null
var _half: Vector2 = Vector2(17.0, 32.0)
var _trail_lines: Array[PackedVector2Array] = []
var _stone_markers: Array[Dictionary] = []
var _brush_markers: Array[PackedVector2Array] = []
var _pointer: int = -1
var _pick_serial: int = -1
var _pick_origin: Vector2
var _pick_dragged: bool = false
var _focused: bool = false
var _focus_sim: Vector2 = Vector2.ZERO
## Палец, который всё ещё на мини-карте после возврата камеры джойстиком: его движения
## больше не отцепляют камеру, пока он не поднят (ревью #39, Bugbot).
var _released: bool = false

## Текущий жест мини-карты больше не управляет камерой (до следующего касания).
func release_gesture() -> void:
	_released = _pointer >= 0

func setup(client: ArenaGameClient) -> void:
	_client = client
	var m: Dictionary = client.map_cfg()
	_half = Vector2(float(m.get("half_width", 17.0)), float(m.get("half_length", 32.0)))

	_trail_lines.clear()
	for trail: Dictionary in ArenaSidePaths.paths(m):
		var line := PackedVector2Array()
		for point: Vector2 in trail.points:
			line.append(to_px(point))
		_trail_lines.append(line)
	_stone_markers.clear()
	if bool((m.get("stone_effects", {}) as Dictionary).get("enabled", false)):
		for stone: Dictionary in m.get("stones", []):
			var pos: Array = stone.get("pos", [])
			if pos.size() == 2:
				_stone_markers.append({"pos": to_px(Vector2(float(pos[0]), float(pos[1]))), "kind": String(stone.get("kind", ""))})
	_brush_markers.clear()
	for brush: ArenaBrush.Zone in ArenaBrush.zones(m):
		var outline := PackedVector2Array()
		var center := to_px(brush.pos)
		var radius := brush.radii * SIZE_PX / (_half * 2.0)
		for point: int in 13:
			outline.append(center + Vector2.from_angle(TAU * float(point) / 12.0) * radius)
		_brush_markers.append(outline)
	queue_redraw()

func _ready() -> void:
	custom_minimum_size = SIZE_PX
	size = SIZE_PX
	mouse_filter = Control.MOUSE_FILTER_STOP
	focus_mode = Control.FOCUS_NONE

func to_sim(local: Vector2) -> Vector2:
	var uv: Vector2 = (local / SIZE_PX).clamp(Vector2.ZERO, Vector2.ONE)
	return Vector2(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0) * _half

func _gui_input(event: InputEvent) -> void:
	if event is InputEventScreenTouch:
		var touch: InputEventScreenTouch = event
		if touch.pressed and _pointer == -1:
			_pointer = touch.index
			_released = false
			_pick_serial = _client.blessing_pick_serial() if _client != null else -1
			_pick_origin = touch.position
			_pick_dragged = false
			_signal_gesture = _signal_placement and _pick_serial < 0
			_signal_start = touch.position
			_signal_dragged = false
			if _pick_serial < 0 and not _signal_gesture:
				focus_requested.emit(to_sim(touch.position))
		accept_event()
	elif event is InputEventMouseButton and event.button_index == MOUSE_BUTTON_LEFT and event.device != InputEvent.DEVICE_ID_EMULATION and _signal_placement:
		if event.pressed:
			_signal_start = event.position
			_signal_dragged = false
		elif not _signal_dragged:
			_finish_signal_gesture(event.position)
		accept_event()
	elif event is InputEventMouseMotion and _signal_placement and event.button_mask & MOUSE_BUTTON_MASK_LEFT:
		_signal_dragged = _signal_dragged or event.position.distance_to(_signal_start) > TAP_SLOP_PX

# The captured touch can leave the minimap without being handed off to the joystick.
func _input(event: InputEvent) -> void:
	if _pointer < 0:
		return
	if event is InputEventScreenDrag:
		var drag: InputEventScreenDrag = event
		if drag.index == _pointer:
			var local: Vector2 = get_global_transform_with_canvas().affine_inverse() * drag.position
			if _pick_serial >= 0:
				_pick_dragged = _pick_dragged or local.distance_squared_to(_pick_origin) > TAP_SLOP_PX * TAP_SLOP_PX
			elif _signal_gesture:
				_signal_dragged = _signal_dragged or local.distance_to(_signal_start) > TAP_SLOP_PX
			elif not _released:
				focus_requested.emit(to_sim(local))
			get_viewport().set_input_as_handled()
	elif event is InputEventScreenTouch:
		var touch: InputEventScreenTouch = event
		if not touch.pressed and touch.index == _pointer:
			_pointer = -1
			if not touch.canceled and not _released:
				var local: Vector2 = get_global_transform_with_canvas().affine_inverse() * touch.position
				if _pick_serial >= 0:
					if not _pick_dragged and local.distance_squared_to(_pick_origin) <= TAP_SLOP_PX * TAP_SLOP_PX \
							and Rect2(Vector2.ZERO, SIZE_PX).has_point(local) and _client != null and _client.blessing_pick_serial() == _pick_serial:
						blessing_requested.emit(to_sim(local))
				elif _signal_gesture:
					_finish_signal_gesture(local)
				else:
					focus_requested.emit(to_sim(local))
			_pick_serial = -1
			_signal_gesture = false
			_released = false
			get_viewport().set_input_as_handled()

func set_camera_focus(detached: bool, sim_position: Vector2) -> void:
	_focused = detached
	_focus_sim = sim_position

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
	# Terrain is public; entity dots still use the server-filtered view below.
	for outline: PackedVector2Array in _brush_markers:
		draw_colored_polygon(outline, Color(0.13, 0.25, 0.18, 0.75))
		draw_polyline(outline, Color(0.52, 0.75, 0.52, 0.65), 1.0, true)
	for stone: Dictionary in _stone_markers:
		var point: Vector2 = stone.pos
		if String(stone.kind) == "heal":
			var green := Color("#a3f4b7")
			draw_line(point - Vector2(3.0, 0.0), point + Vector2(3.0, 0.0), green, 1.4, true)
			draw_line(point - Vector2(0.0, 3.0), point + Vector2(0.0, 3.0), green, 1.4, true)
		elif String(stone.kind) == "speed":
			var cyan := Color("#81e2f5")
			draw_line(point + Vector2(-2.5, 2.0), point + Vector2(0.0, -2.0), cyan, 1.4, true)
			draw_line(point + Vector2(0.0, -2.0), point + Vector2(2.5, 2.0), cyan, 1.4, true)
	for line: PackedVector2Array in _trail_lines:
		draw_polyline(line, Color("#b09a72"), 1.3, true)
	for row: Dictionary in _client.last_snapshot().get("blessing", []):
		if bool(row.selecting):
			if _client.blessing_pick_serial() != int(row.serial):
				continue
			var creep_cfg: Dictionary = _client.map_cfg().get("creeps", {})
			for lane: Variant in creep_cfg.get("lanes", []):
				var side_dot: Vector2 = to_px(Vector2(float(lane), 0.0))
				draw_arc(side_dot, 6.0, 0.0, TAU, 18, Color("#ffe28f"), 2.0, true)
		elif int(row.left) > 0:
			var at: Vector2 = to_px(Vector2(float(row.lane_x), 0.0))
			var c: Color = COLOR_TEAM[int(row.team)]
			draw_circle(at, 5.0, c)
			draw_arc(at, 6.5, 0.0, TAU, 18, Color("#ffe28f"), 2.0, true)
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
			ArenaConstants.KIND_RIVER_SPIRIT:
				if alive:
					var active: bool = float(e.get("stun", 0.0)) > 0.0
					var pulse: bool = active and int(_client.last_snapshot().get("tick", 0)) % ArenaConstants.TICK_RATE < ArenaConstants.TICK_RATE / 2
					var tint: Color = Color("#fff1ab") if pulse else Color("#81f9ff")
					var diamond := PackedVector2Array([pos + Vector2(0, -5), pos + Vector2(5, 0), pos + Vector2(0, 5), pos + Vector2(-5, 0)])
					draw_colored_polygon(diamond, tint)
			ArenaConstants.KIND_CAMP:
				if alive:
					draw_circle(pos, 3.0, Color(0.9, 0.8, 0.4))
			ArenaConstants.KIND_CREEP:
				if alive:
					var rank: int = int(e.get("level", 1))
					if rank >= ArenaStrazhBlessing.EMPOWERED:
						draw_circle(pos, 3.2 if rank == ArenaStrazhBlessing.BANNER else 2.6, Color("#ffe28f"))
					draw_circle(pos, 1.6, c)
			ArenaConstants.KIND_HERO:
				if alive:
					draw_circle(pos, 5.0, c)
					if int(e.get("id", 0)) == mine:
						draw_arc(pos, 7.0, 0.0, TAU, 20, Color.WHITE, 2.0, true)

	if _focused:
		var center: Vector2 = to_px(_focus_sim).clamp(Vector2(7.0, 7.0), SIZE_PX - Vector2(7.0, 7.0))
		draw_rect(Rect2(center - Vector2(7.0, 7.0), Vector2(14.0, 14.0)), Color(0.1, 0.13, 0.16, 0.9), false, 4.0)
		draw_rect(Rect2(center - Vector2(7.0, 7.0), Vector2(14.0, 14.0)), Color(1.0, 0.93, 0.71), false, 2.0)

	for row: Dictionary in _client.last_snapshot().get("team_signals", []):
		var kind: int = int(row.kind)
		if kind < 1 or kind > ArenaTeamSignalHud.COLORS.size():
			continue
		var point: Vector2 = to_px(Vector2(row.pos)).clamp(Vector2(6, 6), SIZE_PX - Vector2(6, 6))
		draw_circle(point, 6.0, Color("#162133"))
		draw_arc(point, 5.0, 0, TAU, 16, ArenaTeamSignalHud.COLORS[kind - 1], 2.0, true)
