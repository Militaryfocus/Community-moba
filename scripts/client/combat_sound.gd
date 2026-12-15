class_name ArenaCombatSound
extends Control

const SOUND_CONFIG := "res://data/balance/combat_audio.json"
static var _bank: Dictionary[String, AudioStreamWAV] = {}

var _cfg: Dictionary = {}
var _sfx: Array[AudioStreamPlayer] = []
var _next_fx: int = 0
var _voice: AudioStreamPlayer
var _banner: Label
var _timer: Timer
var _last_tick: int = -1
var _last_cue: int = 0
var _last_hit: int = 0
var _world_state: Dictionary[int, int] = {}
var _heroes: Dictionary[int, String] = {}
var _queue: Array[String] = []

func _ready() -> void:
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	_cfg = JSON.parse_string(FileAccess.get_file_as_string(SOUND_CONFIG))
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
	for key: String in _cfg.cues:
		_warm(key, _cfg.cues[key])
	for hero: String in _cfg.hero_notes:
		for i: int in ArenaConstants.SKILL_COUNT:
			var profile: Array = _cfg.skills[i].duplicate()
			profile[0] = float(_cfg.hero_notes[hero]) * float(profile[0])
			_warm("%s:%d" % [hero, i], profile)

func observe(snapshot: Dictionary, client: ArenaGameClient) -> void:
	if snapshot.is_empty() or int(snapshot.tick) <= _last_tick:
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
			_handle_cue(int(event.cue), _heroes.get(int(event.actor), ""))
	var hit: bool = false
	for event: Dictionary in snapshot.get("combat_events", []):
		if int(event.seq) <= _last_hit:
			continue
		_last_hit = int(event.seq)
		hit = hit or (not bool(event.heal) and float(event.amount) >= float(_cfg.audible_damage))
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
		elif kind == ArenaConstants.KIND_STRAZH and previous >= 0 and previous != state:
			if state == ArenaConstants.STRAZH_WINDUP:
				_play_sfx("guardian_windup")
			elif state == ArenaConstants.STRAZH_IMPACT:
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
	if not _bank.has(key):
		return
	if _queue.size() >= int(_cfg.max_notices):
		_queue.pop_front()
	_queue.append(key)
	if _timer.is_stopped():
		_next_notice()

func finish(key: String) -> void:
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
	_banner.text = key
	_voice.stream = _bank[key]
	_voice.play()
	_timer.start()

func _play_sfx(key: String) -> void:
	var sound: AudioStreamWAV = _bank.get(key)
	if sound != null:
		var player: AudioStreamPlayer = _sfx[_next_fx]
		_next_fx = (_next_fx + 1) % _sfx.size()
		player.stream = sound
		player.play()

func _warm(key: String, p: Array) -> void:
	if _bank.has(key):
		return
	var rate: int = int(_cfg.sample_rate)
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
	var clip := AudioStreamWAV.new()
	clip.format = AudioStreamWAV.FORMAT_16_BITS
	clip.mix_rate = rate
	clip.data = pcm
	_bank[key] = clip
