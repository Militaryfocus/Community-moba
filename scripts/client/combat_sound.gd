class_name ArenaCombatSound
extends Control

const SOUND_CONFIG := "res://data/balance/combat_audio.json"
static var _bank: Dictionary[String, AudioStreamWAV] = {}
# Ревью #45: клипы синтезируются в WorkerThreadPool, а не в главном потоке _ready.
static var _warm_task: int = -1
static var _warm_pcm: Dictionary = {}
static var _warm_mutex: Mutex = Mutex.new()

var _cfg: Dictionary = {}
var _sfx: Array[AudioStreamPlayer] = []
var _next_fx: int = 0
var _voice: AudioStreamPlayer
var _banner: Label
var _timer: Timer
var _last_tick: int = -1
var _last_cue: int = 0
var _last_hit: int = 0
var _last_bounty: int = 0
var _world_state: Dictionary[int, int] = {}
var _heroes: Dictionary[int, String] = {}
var _queue: Array[String] = []
var _guardian_end: int = 0
var _guardian_impact_due: int = 0
var _guardian_struck_at: int = -1000
var _heard_hits: Dictionary[int, bool] = {}
# Bugbot #49: пока клипы синтезируются, звуки и объявления ждут в очереди, а не теряются.
var _pending_sfx: Array[String] = []
var _pending_notices: Array[String] = []
const PENDING_SFX_MAX := 8

func _ready() -> void:
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	var parsed: Variant = JSON.parse_string(FileAccess.get_file_as_string(SOUND_CONFIG))
	if not parsed is Dictionary:
		push_error("combat_audio.json missing or invalid; combat sound disabled")
		set_process(false)
		return
	_cfg = parsed
	for _i: int in int(_cfg.polyphony):
		var player := AudioStreamPlayer.new()
		player.volume_db = float(_cfg.fx_db)
		add_child(player)
		_sfx.append(player)
	_voice = AudioStreamPlayer.new()
	_voice.volume_db = float(_cfg.notice_db)
	add_child(_voice)
	_banner = Label.new()
	_banner.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_banner.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	_banner.set_anchors_preset(Control.PRESET_TOP_WIDE)
	_banner.offset_top = float(_cfg.banner_y)
	_banner.add_theme_font_size_override("font_size", int(_cfg.banner_font))
	_banner.add_theme_constant_override("outline_size", int(_cfg.banner_outline))
	_banner.add_theme_color_override("font_outline_color", Color("#111826"))
	add_child(_banner)
	_timer = Timer.new()
	_timer.one_shot = true
	_timer.wait_time = float(_cfg.notice_seconds)
	add_child(_timer)
	_timer.timeout.connect(_next_notice)
	# Synthesizer is deterministic; warm the short original clips once per process.
	# Ревью #45: PCM считается в фоне (качество то же), клипы подхватываются в _process.
	if _bank.is_empty() and _warm_task < 0:
		var jobs: Dictionary = {}
		for key: String in _cfg.cues:
			jobs[key] = (_cfg.cues[key] as Array).duplicate()
		for hero: String in _cfg.hero_notes:
			for i: int in ArenaConstants.SKILL_COUNT:
				var profile: Array = _cfg.skills[i].duplicate()
				profile[0] = float(_cfg.hero_notes[hero]) * float(profile[0])
				jobs["%s:%d" % [hero, i]] = profile
		var rate: int = int(_cfg.sample_rate)
		_warm_task = WorkerThreadPool.add_task(_synthesize_all.bind(jobs, rate), false, "arena combat sound warmup")


func _process(_delta: float) -> void:
	if _warm_task >= 0:
		_collect_warm()
	if _bank.is_empty():
		return
	for key: String in _pending_sfx:
		_play_sfx(key)
	_pending_sfx.clear()
	var notices: Array[String] = _pending_notices.duplicate()
	_pending_notices.clear()
	for key: String in notices:
		announce(key)
	# Ревью #49: после прогрева _process больше не нужен каждый кадр.
	if _warm_task < 0:
		set_process(false)


func _exit_tree() -> void:
	# Не оставлять незавершённую задачу пула при выходе из матча/игры.
	wait_clips()


## True once every clip is in the bank (tests and the first cue use it).
static func clips_ready() -> bool:
	_collect_warm()
	return _warm_task < 0 and not _bank.is_empty()


## Blocks until the background warmup is done (tests only).
static func wait_clips() -> void:
	if _warm_task >= 0:
		WorkerThreadPool.wait_for_task_completion(_warm_task)
		_warm_task = -1
		_move_warm()


static func _collect_warm() -> void:
	if _warm_task < 0 or not WorkerThreadPool.is_task_completed(_warm_task):
		return
	WorkerThreadPool.wait_for_task_completion(_warm_task)
	_warm_task = -1
	_move_warm()


static func _move_warm() -> void:
	_warm_mutex.lock()
	var ready: Dictionary = _warm_pcm
	_warm_pcm = {}
	_warm_mutex.unlock()
	for key: String in ready:
		var clip := AudioStreamWAV.new()
		clip.format = AudioStreamWAV.FORMAT_16_BITS
		clip.mix_rate = int(ready[key][0])
		clip.data = ready[key][1]
		_bank[key] = clip


static func _synthesize_all(jobs: Dictionary, rate: int) -> void:
	var out: Dictionary = {}
	for key: String in jobs:
		out[key] = [rate, _synthesize(key, jobs[key], rate)]
	_warm_mutex.lock()
	_warm_pcm = out
	_warm_mutex.unlock()


## Ревью #45: при обрыве связи или неподтверждённом итоге объявления не продолжают играть.
func stop_all() -> void:
	_pending_sfx.clear()
	_pending_notices.clear()
	_queue.clear()
	if _timer != null:
		_timer.stop()
	if _banner != null:
		_banner.text = ""
	if _voice != null:
		_voice.stop()
	for voice: AudioStreamPlayer in _sfx:
		voice.stop()

func observe(snapshot: Dictionary, client: ArenaGameClient) -> void:
	# Bugbot #49: без combat_audio.json звук выключен, а не падает.
	if _cfg.is_empty() or snapshot.is_empty() or int(snapshot.tick) <= _last_tick:
		return
	var initial: bool = _last_tick < 0
	_last_tick = int(snapshot.tick)
	if _heroes.is_empty():
		for hero: Dictionary in client.lineup():
			_heroes[int(hero.id)] = str(hero.hero_id)
	for event: Dictionary in snapshot.get("sound_events", []):
		var seq: int = int(event.seq)
		if seq <= _last_cue:
			continue
		_last_cue = seq
		if not initial:
			var actor: int = int(event.actor)
			# Ревью #45 (Codex/Bugbot): в 1 на 1 состава нет — герой берётся из конфига сущности.
			if actor != 0 and not _heroes.has(actor):
				_heroes[actor] = str(client.hero_cfg_of(actor).get("id", ""))
			_handle_cue(int(event.cue), _heroes.get(actor, ""))
	for event: Dictionary in snapshot.get("bounty_events", []):
		var seq: int = int(event.seq)
		if seq <= _last_bounty:
			continue
		_last_bounty = seq
		if not initial:
			var victim: int = int(event.victim)
			var hero: String = _heroes.get(victim, "")
			if hero.is_empty():
				hero = str(client.hero_cfg_of(victim).get("id", ""))
			if ArenaHeroRoster.order().has(hero):
				announce("BATTLE_BOUNTY_ENDED|HERO_%s_NAME" % hero.to_upper())
	# Bugbot #49: каждое событие по seq слышно один раз, даже если раскрылось из тумана позже.
	var hit: bool = false
	var still: Dictionary[int, bool] = {}
	for event: Dictionary in snapshot.get("combat_events", []):
		var hit_seq: int = int(event.seq)
		still[hit_seq] = true
		if _heard_hits.has(hit_seq):
			continue
		_last_hit = maxi(_last_hit, hit_seq)
		hit = hit or (not bool(event.heal) and float(event.amount) >= float(_cfg.audible_damage))
	_heard_hits = still
	if hit and not initial:
		_play_sfx("hit")
	for entity: Dictionary in snapshot.get("entities", []):
		var kind: int = int(entity.kind)
		if kind not in [ArenaConstants.KIND_TOWER, ArenaConstants.KIND_STRAZH]:
			continue
		var id: int = int(entity.id)
		var state: int = -1
		if bool(entity.alive):
			state = (int(entity.level) >> ArenaConstants.STRAZH_PHASE_SHIFT) & ArenaConstants.STRAZH_PHASE_MASK if kind == ArenaConstants.KIND_STRAZH else 0
		var previous: int = _world_state.get(id, -1)
		_world_state[id] = state
		if previous >= 0 and state < 0:
			announce("BATTLE_TOWER_FALL" if kind == ArenaConstants.KIND_TOWER else "BATTLE_GUARDIAN_FALL")
			if kind == ArenaConstants.KIND_STRAZH:
				_guardian_impact_due = 0
		elif kind == ArenaConstants.KIND_STRAZH and state == ArenaConstants.STRAZH_IMPACT and previous != ArenaConstants.STRAZH_IMPACT:
			# Bugbot #49: снимок замаха потерялся или пришёл позже удара — звук удара по фазе.
			if int(snapshot.tick) - _guardian_struck_at > ArenaConstants.SNAPSHOT_EVERY_TICKS * 3:
				_guardian_struck_at = int(snapshot.tick)
				_guardian_impact_due = 0
				if not initial:
					_play_sfx("guardian_impact")
	# Bugbot #45: замах Стража по guardian_windup_end (тик удара от сервера), а не по смене фазы
	# между двумя снимками — склеенный или запоздавший снимок не теряет звук удара.
	var windup_end: int = int(snapshot.get("guardian_windup_end", 0))
	if windup_end > 0 and windup_end != _guardian_end:
		_guardian_end = windup_end
		if not initial:
			_play_sfx("guardian_windup")
		_guardian_impact_due = windup_end
	if _guardian_impact_due > 0 and int(snapshot.tick) >= _guardian_impact_due:
		_guardian_impact_due = 0
		if int(snapshot.tick) - _guardian_struck_at > ArenaConstants.SNAPSHOT_EVERY_TICKS * 3:
			_guardian_struck_at = int(snapshot.tick)
			if not initial:
				_play_sfx("guardian_impact")

func _handle_cue(cue: int, hero: String) -> void:
	match cue:
		ArenaSoundWire.ATTACK: _play_sfx("attack")
		ArenaSoundWire.DEATH: _play_sfx("death")
		ArenaSoundWire.FIRST: announce("BATTLE_FIRST_BLOOD")
		_:
			if cue >= ArenaSoundWire.STREAK:
				announce("BATTLE_KILL_STREAK_%d" % (ArenaSoundWire.MIN_STREAK + cue - ArenaSoundWire.STREAK))
			else:
				_play_sfx("%s:%d" % [hero, cue - ArenaSoundWire.SKILL])

func announce(key: String) -> void:
	if _cfg.is_empty():
		return
	if _bank.is_empty():
		if _pending_notices.size() < int(_cfg.max_notices):
			_pending_notices.append(key)
		set_process(true)
		return
	if not _bank.has(key.get_slice("|", 0)):
		return
	if _queue.size() >= int(_cfg.max_notices):
		_queue.pop_front()
	_queue.append(key)
	if _timer.is_stopped():
		_next_notice()

func finish(key: String) -> void:
	_pending_sfx.clear()
	_pending_notices.clear()
	if _cfg.is_empty():
		return
	_queue.clear()
	_timer.stop()
	_banner.text = ""
	_voice.stop()
	for voice: AudioStreamPlayer in _sfx:
		voice.stop()
	# The result panel provides the localized text.
	if _bank.has(key):
		_voice.stream = _bank[key]
		_voice.play()

func _next_notice() -> void:
	if _queue.is_empty():
		_banner.text = ""
		return
	var key: String = _queue.pop_front()
	var cue: String = key.get_slice("|", 0)
	var hero_key: String = key.get_slice("|", 1) if key.contains("|") else ""
	_banner.text = cue if hero_key.is_empty() else tr(cue) % tr(hero_key)
	_voice.stream = _bank[cue]
	_voice.play()
	_timer.start()

func play_level_up() -> void:
	_play_sfx("level_up")


func _play_sfx(key: String) -> void:
	if _sfx.is_empty():
		return
	if _bank.is_empty():
		if _pending_sfx.size() < PENDING_SFX_MAX:
			_pending_sfx.append(key)
		set_process(true)
		return
	var sound: AudioStreamWAV = _bank.get(key, null)
	if sound != null:
		var player: AudioStreamPlayer = _sfx[_next_fx]
		_next_fx = (_next_fx + 1) % _sfx.size()
		player.stream = sound
		player.play()

static func _synthesize(key: String, p: Array, rate: int) -> PackedByteArray:
	var samples: int = int(roundf(rate * float(p[1])))
	var pcm := PackedByteArray()
	pcm.resize(samples * 2)
	var rng := RandomNumberGenerator.new()
	rng.seed = hash(key)
	var phase: float = 0.0
	for i: int in samples:
		var t: float = float(i) / float(samples)
		var curve: float = 0.65 * pow(1.0 - t, 3.0) + 0.35
		var octave: float = lerpf(1.0, float(p[2]), t)
		var step: int = floori(t * float(p[5]))
		var pitch: float = float(p[0]) * octave * pow(float(p[6]), float(step))
		phase += TAU * pitch / float(rate)
		var harmonic: float = sin(phase) + float(p[4]) * sin(phase * 2.003) + 0.13 * sin(phase * 3.01)
		var amp: float = smoothstep(0.0, 0.035, t) * (1.0 - smoothstep(0.0, 1.0, t))
		var wave: float = harmonic * amp + rng.randf_range(-1.0, 1.0) * float(p[3]) * curve * amp
		pcm.encode_s16(i * 2, roundi(clampf(wave * 0.55, -1.0, 1.0) * 32767.0))
	return pcm
