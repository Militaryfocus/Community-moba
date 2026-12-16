class_name ArenaTeamSignalHud
extends Control

const LABELS: Array[String] = ["TEAM_SIGNAL_ATTACK", "TEAM_SIGNAL_RETREAT", "TEAM_SIGNAL_HELP", "TEAM_SIGNAL_MISSING"]
const GLYPHS: Array[String] = ["!", "▼", "+", "?"]
const COLORS: Array[Color] = [Color("#ffc96d"), Color("#ff8c8f"), Color("#78eadc"), Color("#b7adff")]

var _client: ArenaGameClient
var _minimap: ArenaMinimap
var _project: Callable
var _button: Button
var _options: VBoxContainer
var _hint: Label
var _feed: Label
var _tone: AudioStreamPlayer
var _active: Array = []
var _seen: Dictionary[int, bool] = {}
var _selected: int = 0
var _last_tick: int = -1
var _had_markers: bool = false

func setup(client: ArenaGameClient, minimap: ArenaMinimap, project: Callable) -> void:
	_client = client
	_minimap = minimap
	_project = project
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	_button = Button.new()
	_button.text = tr("TEAM_SIGNAL_BUTTON")
	_button.position = minimap.position + Vector2(ArenaMinimap.SIZE_PX.x + 8.0, 0)
	_button.custom_minimum_size.y = 44.0
	_button.focus_mode = Control.FOCUS_NONE
	_button.pressed.connect(_toggle)
	add_child(_button)
	_options = VBoxContainer.new()
	_options.position = _button.position + Vector2(0, 48)
	for i: int in LABELS.size():
		var entry := Button.new()
		entry.text = "%s  %s" % [GLYPHS[i], tr(LABELS[i])]
		entry.custom_minimum_size.y = 44.0
		entry.alignment = HORIZONTAL_ALIGNMENT_LEFT
		entry.focus_mode = Control.FOCUS_NONE
		entry.pressed.connect(_select.bind(i + 1))
		_options.add_child(entry)
	add_child(_options)
	_options.hide()
	_hint = _label(_button.position + Vector2(0, 48))
	_feed = _label(minimap.position + Vector2(0, ArenaMinimap.SIZE_PX.y + 4))
	_tone = AudioStreamPlayer.new()
	_tone.stream = _make_tone()
	add_child(_tone)
	minimap.signal_point_requested.connect(_send)
	hide()

func _label(at: Vector2) -> Label:
	var label := Label.new()
	label.position = at
	label.mouse_filter = Control.MOUSE_FILTER_IGNORE
	label.add_theme_color_override("font_shadow_color", Color.BLACK)
	label.add_theme_constant_override("shadow_offset_x", 2)
	label.add_theme_constant_override("shadow_offset_y", 2)
	add_child(label)
	return label

func _toggle() -> void:
	if _selected != 0:
		_select(0)
		return
	_options.visible = not _options.visible

func _select(kind: int) -> void:
	_options.hide()
	_selected = kind
	_hint.text = tr("TEAM_SIGNAL_TAP_MAP") if kind != 0 else ""
	_minimap.set_signal_placement(kind != 0)

func _send(pos: Vector2) -> void:
	if _selected == 0:
		return
	var accepted: bool = _client.request_team_signal(_selected, pos)
	_select(0)
	if not accepted:
		_hint.text = tr("TEAM_SIGNAL_WAIT")

func refresh(enabled: bool) -> void:
	if not enabled or not _client.last_snapshot().has("team_signals"):
		if visible:
			_select(0)
			_seen.clear()
			_last_tick = -1
			hide()
		return
	show()
	var snapshot: Dictionary = _client.last_snapshot()
	var tick: int = int(snapshot.get("tick", 0))
	if tick == _last_tick:
		if _had_markers:
			queue_redraw()
		return
	_last_tick = tick
	_active = snapshot.team_signals
	var fresh: Dictionary[int, bool] = {}
	var new_event: bool = false
	var latest: int = 0
	var latest_kind: int = 0
	for row: Dictionary in _active:
		var serial: int = int(row.serial)
		var kind: int = int(row.kind)
		if kind < 1 or kind > LABELS.size():
			continue
		fresh[serial] = true
		new_event = new_event or not _seen.has(serial)
		if serial > latest:
			latest = serial
			latest_kind = kind
	_seen = fresh
	var line: String = tr("TEAM_SIGNAL_FEED") % tr(LABELS[latest_kind - 1]) if latest_kind else ""
	if _feed.text != line:
		_feed.text = line
	if new_event:
		if _selected == 0:
			_hint.text = ""
		_tone.play()
	if not _active.is_empty():
		queue_redraw()
	elif _had_markers:
		queue_redraw()
	_had_markers = not _active.is_empty()

func _draw() -> void:
	for row: Dictionary in _active:
		var kind: int = int(row.kind)
		if kind < 1 or kind > LABELS.size():
			continue
		var point: Vector2 = _project.call(Vector2(row.pos))
		if not point.is_finite():
			continue
		point = get_global_transform_with_canvas().affine_inverse() * point
		if not Rect2(Vector2.ZERO, size).grow(-14).has_point(point):
			continue
		var color: Color = COLORS[kind - 1]
		draw_circle(point, 13, Color("#162133"))
		draw_arc(point, 13, 0, TAU, 28, color, 2.0, true)
		var font: Font = get_theme_default_font()
		var glyph: String = GLYPHS[kind - 1]
		var width: float = font.get_string_size(glyph, HORIZONTAL_ALIGNMENT_LEFT, -1, 16).x
		draw_string(font, point + Vector2(-width * 0.5, 6), glyph, HORIZONTAL_ALIGNMENT_LEFT, -1, 16, color)

## Original synthetic two-note cue; Master bus follows the user's volume setting.
func _make_tone() -> AudioStreamWAV:
	const RATE: int = 22050
	const LENGTH: float = 0.14
	var data := PackedByteArray()
	data.resize(int(RATE * LENGTH) * 2)
	var phase: float = 0.0
	for i: int in int(data.size() * 0.5):
		var t: float = float(i) / RATE
		phase += TAU * (660.0 if t < 0.06 else 880.0) / RATE
		var envelope: float = minf(t / 0.012, 1.0) * minf((LENGTH - t) / 0.05, 1.0)
		data.encode_s16(i * 2, roundi(sin(phase) * envelope * 3700.0))
	var wave := AudioStreamWAV.new()
	wave.format = AudioStreamWAV.FORMAT_16_BITS
	wave.mix_rate = RATE
	wave.data = data
	return wave
