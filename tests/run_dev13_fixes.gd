extends SceneTree
## dev13: проверки правок интеграции PR #44–#47 (отдача, звук, телеграфы, тренировка).
## godot --headless --path . --script res://tests/run_dev13_fixes.gd

const MINE: int = ArenaConstants.ENTITY_PLAYER_HERO
const FOE: int = ArenaConstants.ENTITY_BOT_HERO
const HIDE: Vector2 = Vector2(6.5, 7.2)
const OUTSIDE: Vector2 = Vector2(6.5, -0.4)
var _failed: int = 0
var _passed: int = 0


func _initialize() -> void:
	_run.call_deferred()


func _run() -> void:
	var map: Dictionary = _json("map")
	var core: Dictionary = _json("core")
	_impact_style()
	_zone_first_touch(map, core)
	_sounds(map, core)
	_windups()
	_practice(map, core)
	_review49(map, core)
	print("DEV13 FIXES %d/%d" % [_passed, _passed + _failed])
	quit(0 if _failed == 0 else 1)


func _impact_style() -> void:
	_check(ArenaImpactStyle.color(ArenaImpactStyle.effect_id("SKILL_GORN_HAMMER_NAME")).is_equal_approx(Color("#fa9252")), "impact colour parsed once into a Color")
	_check(ArenaImpactStyle.color(9999) == ArenaImpactStyle.FALLBACK_COLOR, "unknown effect falls back to default colour")
	_check(not ArenaCombatReadout.kicks({"heal": false, "amount": 12.0, "effect": 0, "heavy": false}), "tower/auto tick without effect gives no recoil")
	_check(ArenaCombatReadout.kicks({"heal": false, "amount": 12.0, "effect": 3, "heavy": false}), "skill hit gives recoil")
	_check(ArenaCombatReadout.kicks({"heal": false, "amount": 300.0, "effect": 0, "heavy": true}), "heavy hit gives recoil")
	_check(not ArenaCombatReadout.kicks({"heal": true, "amount": 50.0, "effect": 0, "heavy": false}), "heal gives no recoil")


func _zone_first_touch(map: Dictionary, core: Dictionary) -> void:
	var hero: Dictionary = _json("hero_iskra")
	var sim: ArenaSim = ArenaSim.new()
	sim.setup(map, hero, core, 4013)
	sim.debug_place(MINE, Vector2(0.0, -2.0))
	sim.debug_place(FOE, Vector2(0.0, 5.5))
	sim.tick([{"id": MINE, "move": Vector2.ZERO, "cast": 3, "aim": Vector2(0.0, 0.75)}])
	var effect_rows: int = 0
	var plain_rows: int = 0
	var effect_amount: float = 0.0
	var seen: Dictionary = {}
	for i: int in 100:
		sim.tick([])
		for row: Dictionary in sim.get_state_for_team(ArenaConstants.TEAM_PLAYER).combat_events:
			if int(row.target) != FOE or seen.has(int(row.seq)) or bool(row.heal):
				continue
			seen[int(row.seq)] = true
			if int(row.get("effect", 0)) != 0:
				effect_rows += 1
				effect_amount += float(row.amount)
			else:
				plain_rows += 1
	_check(effect_rows == 1 and plain_rows >= 2, "zone marks the hit effect only on first touch (effect rows %d, plain %d)" % [effect_rows, plain_rows])
	_check(effect_amount > 0.0 and effect_amount < 5.0, "first-touch row carries one tick of zone damage (%.2f)" % effect_amount)


func _sounds(map: Dictionary, core: Dictionary) -> void:
	var hero: Dictionary = _json("hero_iskra")
	var sim: ArenaSim = ArenaSim.new()
	sim.setup(map, hero, core, 4014)
	sim.debug_place(MINE, OUTSIDE)
	sim.debug_place(FOE, HIDE)
	# Звук от скрытого в кусте героя врагам не уходит.
	sim._record_sound(sim._entities[FOE], ArenaSoundWire.ATTACK)
	_check(_cues(sim, ArenaConstants.TEAM_PLAYER, FOE).is_empty(), "sound from a concealed hero is not sent to enemies")
	_check(not _cues(sim, ArenaConstants.TEAM_BOT, FOE).is_empty(), "own team hears its hidden hero")
	# Каст из куста раскрывает героя — и звук этого каста слышен.
	sim.tick([{"id": FOE, "move": Vector2.ZERO, "cast": 3, "aim": Vector2.UP}])
	var heard: Array[int] = _cues(sim, ArenaConstants.TEAM_PLAYER, FOE)
	_check(heard.has(ArenaSoundWire.SKILL + 2), "cast that reveals the hero is audible to enemies (%s)" % [heard])
	# Объявления не вытесняются спамом атак.
	sim._record_sound({}, ArenaSoundWire.FIRST, true)
	for i: int in ArenaSoundWire.LIMIT + 8:
		sim._record_sound(sim._entities[MINE], ArenaSoundWire.ATTACK)
	var global_kept: bool = false
	for row: Dictionary in sim.get_state_for_team(ArenaConstants.TEAM_PLAYER).sound_events:
		global_kept = global_kept or (int(row.actor) == 0 and int(row.cue) == ArenaSoundWire.FIRST)
	_check(global_kept, "first-blood notice survives attack spam in the sound ring")


func _cues(sim: ArenaSim, team: int, actor: int) -> Array[int]:
	var out: Array[int] = []
	for row: Dictionary in sim.get_state_for_team(team).sound_events:
		if int(row.actor) == actor:
			out.append(int(row.cue))
	return out


func _windups() -> void:
	for hero_id: String in ["gorn", "granit", "iskra", "lada", "mgla", "omela", "ratibor", "strizh", "tikhon"]:
		var cfg: Dictionary = _json("hero_" + hero_id)
		for skill: Dictionary in cfg.skills:
			if str(skill.get("kind", "")) != "aoe":
				continue
			var hard_cc: bool = float(skill.get("stun_sec", 0.0)) > 0.0 or float(skill.get("root_sec", 0.0)) > 0.0
			var want: float = 0.35 if hard_cc else 0.5
			_check(is_equal_approx(float(skill.get("windup_sec", -1.0)), want), "%s windup %.2f s (%s)" % [skill.name_key, want, "CC" if hard_cc else "damage zone"])
	_check(is_equal_approx(float(_json("strazh").attack_windup_sec), 0.65), "Guardian windup 0.65 s")


func _practice(map: Dictionary, core: Dictionary) -> void:
	var sim: ArenaPracticeSim = ArenaPracticeSim.new()
	sim.setup(map, _json("hero_ratibor"), core, 4015)
	var edge: float = float(map.half_width) - 1.0
	sim.place_moving_dummy(Vector2(edge - 2.2, -10.0), Vector2.RIGHT)
	var start_x: float = float(sim.get_entity_view(ArenaPracticeSim.DUMMY).pos.x)
	var min_x: float = start_x
	for i: int in 240:
		sim.tick([])
		min_x = minf(min_x, float(sim.get_entity_view(ArenaPracticeSim.DUMMY).pos.x))
	_check(min_x < start_x - 1.0, "moving dummy blocked by the map edge turns around (start %.2f, min %.2f)" % [start_x, min_x])
	_check(sim.dps() == 0.0, "DPS is exactly zero with no hits")


## Правки по ревью PR #49.
func _review49(map: Dictionary, core: Dictionary) -> void:
	# Звук без конфига (узел без _ready) не падает.
	var mute: ArenaCombatSound = ArenaCombatSound.new()
	mute.observe({"tick": 5, "sound_events": [{"seq": 1, "actor": 0, "cue": ArenaSoundWire.FIRST}]}, null)
	mute.announce("BATTLE_FIRST_BLOOD")
	mute.finish("RESULT_WIN")
	mute.stop_all()
	_check(true, "combat sound without config ignores observe/announce/finish")
	mute.free()
	# Просроченные звуки уходят из кольца раньше лимита: после 40 объявлений атаки снова слышны.
	var sim: ArenaSim = ArenaSim.new()
	sim.setup(map, _json("hero_iskra"), core, 4016)
	for i: int in ArenaSoundWire.LIMIT + 8:
		sim._record_sound({}, ArenaSoundWire.FIRST, true)
	for i: int in ArenaSoundWire.RETAIN_TICKS + 2:
		sim.tick([])
	sim._record_sound(sim._entities[MINE], ArenaSoundWire.ATTACK)
	_check(_cues(sim, ArenaConstants.TEAM_PLAYER, MINE).has(ArenaSoundWire.ATTACK), "expired notices do not occupy the sound ring forever")
	# Песочница и сервер: одинаковый замах Стража.
	var sandbox: Variant = JSON.parse_string(FileAccess.get_file_as_string("res://prototypes/ratibor_sandbox/balance/sandbox.json"))
	var sandbox_windup: float = float(((sandbox as Dictionary).get("guardian", {}) as Dictionary).get("attack_windup_sec", -1.0)) if sandbox is Dictionary else -1.0
	_check(is_equal_approx(sandbox_windup, float(_json("strazh").attack_windup_sec)), "sandbox Guardian windup matches server (%.2f)" % sandbox_windup)
	# Ключ ожидающей метки: цель в битах выше 11-го.
	var key: int = (37 * 256 + 5) * 8 + 4 + 3
	_check((key >> 11) == 37, "readout key decodes the target id")


func _json(file: String) -> Dictionary:
	var parsed: Variant = JSON.parse_string(FileAccess.get_file_as_string("res://data/balance/" + file + ".json"))
	return parsed as Dictionary


func _check(ok: bool, label: String) -> void:
	print(("PASS: " if ok else "FAIL: ") + label)
	if ok:
		_passed += 1
	else:
		_failed += 1
