class_name ArenaPerfRecorder
extends Button

## A local debug-only benchmark. No upload, identifiers, or gameplay changes.
const WARMUP_USEC: int = 15_000_000
const RUN_USEC: int = 60_000_000
const FIGHT_USEC: int = 10_000_000
const CAPACITY: int = 60_000

var server: ArenaGameServer
var viewport_source: Viewport
var match_seed: int
var _warmup_until: int
var _last: int
var _elapsed: int
var _fight_until: int
var _fight_started: bool
var _frame_count: int
var _fight_count: int
var _frames: PackedInt64Array
var _fight_frames: PackedInt64Array
var _draw_sum: float
var _sim_ticks_at_start: int
var _sim_usec_at_start: int
var _report: String


func _ready() -> void:
	text = tr("PERF_START")
	pressed.connect(_on_pressed)
	set_process(false)


func _on_pressed() -> void:
	if not _report.is_empty():
		DisplayServer.clipboard_set(_report)
		text = tr("PERF_COPIED")
	elif not is_processing():
		_reset(Time.get_ticks_usec())
		set_process(true)
		text = tr("PERF_WARMUP")
	elif _last > 0 and not _fight_started and _elapsed < RUN_USEC - FIGHT_USEC:
		_fight_until = _last + FIGHT_USEC
		_fight_started = true
		text = tr("PERF_RECORDING")


func _reset(now: int) -> void:
	_frames.resize(CAPACITY)
	_fight_frames.resize(CAPACITY)
	_warmup_until = now + WARMUP_USEC
	_last = 0
	_elapsed = 0
	_fight_until = 0
	_fight_started = false
	_frame_count = 0
	_fight_count = 0
	_draw_sum = 0.0


func _notification(what: int) -> void:
	if what == NOTIFICATION_APPLICATION_FOCUS_OUT and is_processing():
		set_process(false)
		text = tr("PERF_START")


func _process(_delta: float) -> void:
	# Матч кончился: экран итогов и стоящая симуляция не попадают в замер (Bugbot, #41).
	if server == null or server.sim() == null or server.sim().is_finished():
		set_process(false)
		text = tr("PERF_START")
		return
	var now: int = Time.get_ticks_usec()
	if now < _warmup_until:
		return
	if _last == 0:
		_last = now
		_sim_ticks_at_start = server.perf_ticks
		_sim_usec_at_start = server.perf_usec
		text = tr("PERF_MARK_FIGHT")
		return
	var usec: int = maxi(1, now - _last)
	_elapsed += usec
	_frames[_frame_count] = usec
	_frame_count += 1
	_draw_sum += Performance.get_monitor(Performance.RENDER_TOTAL_DRAW_CALLS_IN_FRAME)
	if _fight_until > _last:
		_fight_frames[_fight_count] = usec
		_fight_count += 1
	_last = now
	if not _fight_started and _elapsed >= RUN_USEC - FIGHT_USEC and text != tr("PERF_RECORDING"):
		text = tr("PERF_RECORDING")
	if _elapsed >= RUN_USEC or _frame_count >= CAPACITY:
		_finish()


static func stats(samples: PackedInt64Array, count: int) -> Dictionary:
	if count <= 0:
		return {}
	var sorted: PackedInt64Array = samples.slice(0, count)
	sorted.sort()
	var total: int = 0
	for usec: int in sorted:
		total += usec
	var tail: int = maxi(1, ceili(float(count) * 0.01))
	var tail_usec: int = 0
	for i: int in range(count - tail, count):
		tail_usec += sorted[i]
	return {
		"frames": count,
		"seconds": float(total) / 1e6,
		"mean_fps": float(count) * 1e6 / float(maxi(1, total)),
		"min_fps": 1e6 / float(maxi(1, sorted[count - 1])),
		"one_percent_low_fps": float(tail) * 1e6 / float(maxi(1, tail_usec)),
	}


func _finish() -> void:
	set_process(false)
	var viewport_size: Vector2i = Vector2i(viewport_source.get_visible_rect().size)
	var ticks: int = server.perf_ticks - _sim_ticks_at_start
	var result: Dictionary = {
		"format": 1,
		"build": str(ProjectSettings.get_setting("application/config/version", "")),
		"revision": str(ProjectSettings.get_setting("arena/perf/revision", "unspecified")),
		"platform": OS.get_name(),
		"renderer": RenderingServer.get_current_rendering_method(),
		"viewport": [viewport_size.x, viewport_size.y],
		"window": [DisplayServer.window_get_size().x, DisplayServer.window_get_size().y],
		"vsync": DisplayServer.window_get_vsync_mode(),
		"max_fps": Engine.max_fps,
		"seed": match_seed,
		"mode": "offline_5v5",
		"battle": stats(_frames, _frame_count),
		"teamfight": stats(_fight_frames, _fight_count),
		"draw_calls_mean": _draw_sum / float(maxi(1, _frame_count)),
		"sim_usec_per_tick": float(server.perf_usec - _sim_usec_at_start) / float(maxi(1, ticks)),
		"sim_ticks": ticks,
	}
	_report = JSON.stringify(result, "  ")
	var dest := FileAccess.open("user://arena-perf-last.json", FileAccess.WRITE)
	if dest != null:
		dest.store_string(_report)
	print("ARENA_PERF ", JSON.stringify(result))
	text = tr("PERF_COPY")
