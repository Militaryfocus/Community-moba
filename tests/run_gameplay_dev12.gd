extends SceneTree
## Геймплей dev12: опыт и уровни, возрождение от уровня, укрепление и разгон башен,
## крипы на обеих линиях и поздние волны, Страж крепнет со временем, боты (цель боя,
## Страж, лагеря, упреждение умений), надпись нового уровня и короткий матч 5 на 5.
## Запуск: godot --headless --path . -s tests/run_gameplay_dev12.gd

var fails: int = 0
var checks: int = 0


func _initialize() -> void:
	_run.call_deferred()


func _run() -> void:
	_progression_data()
	_level_up_grows_hp()
	_damage_scales_with_level()
	_creep_xp_shared()
	_kill_bounty_and_comeback()
	_respawn_scales()
	_tower_fortify()
	_tower_ramp()
	_creep_lanes()
	_late_creeps()
	_strazh_power()
	_prediction_multipliers()
	_bot_focus()
	_bot_takes_strazh()
	_bot_clears_camp()
	_bot_leads_projectile()
	_level_up_banner()
	_short_match()
	print("GAMEPLAY DEV12 %d/%d" % [checks - fails, checks])
	quit(0 if fails == 0 else 1)


func _check(ok: bool, label: String) -> void:
	checks += 1
	if not ok:
		fails += 1
	print(("PASS: " if ok else "FAIL: ") + label)


func _json(path: String) -> Dictionary:
	var v: Variant = JSON.parse_string(FileAccess.get_file_as_string(path))
	return v if v is Dictionary else {}


## Конфиг как у сервера: карта + крипы + башни + Страж + прогрессия (опыт со временем выключен — точные числа).
func _map(trickle: bool = false) -> Dictionary:
	var m: Dictionary = _json("res://data/balance/map.json")
	m["creeps"] = _json("res://data/balance/creep.json")
	m["tower"] = _json("res://data/balance/tower.json")
	m["strazh_boss"] = _json("res://data/balance/strazh.json")
	var prog: Dictionary = _json("res://data/balance/progression.json")
	if not trickle:
		prog["xp_trickle_per_sec"] = 0.0
	m["progression"] = prog
	return m


func _duel(m: Dictionary = {}) -> ArenaSim:
	if m.is_empty():
		m = _map()
	m["lineup"] = [
		{"id": 1, "team": 0, "slot": 0.0, "hero": ArenaHeroRoster.load_hero("iskra")},
		{"id": 2, "team": 1, "slot": 0.0, "hero": ArenaHeroRoster.load_hero("granit")},
	]
	var s: ArenaSim = ArenaSim.new()
	s.setup(m, ArenaHeroRoster.load_hero("iskra"), _json("res://data/balance/core.json"), 5)
	return s


func _five(seed_value: int = 4242, m: Dictionary = {}) -> ArenaSim:
	if m.is_empty():
		m = _map()
	m["lineup"] = ArenaHeroRoster.lineup_5v5("lada", seed_value)
	var s: ArenaSim = ArenaSim.new()
	s.setup(m, ArenaHeroRoster.load_hero("iskra"), _json("res://data/balance/core.json"), seed_value)
	return s


func _progression_data() -> void:
	var p: Dictionary = _json("res://data/balance/progression.json")
	var table: Array = p.get("xp_to_level", [])
	var mono: bool = table.size() >= 2 and float(table[0]) == 0.0
	for i: int in range(1, table.size()):
		mono = mono and float(table[i]) > float(table[i - 1])
	_check(mono and int(p.get("max_level", 0)) == table.size(), "таблица опыта растёт, уровней %d" % table.size())
	_check(float(p.get("respawn_max_sec", 0.0)) >= float(p.get("respawn_base_sec", 99.0)), "возрождение: база не больше потолка")


func _level_up_grows_hp() -> void:
	var s: ArenaSim = _duel()
	var e: Dictionary = s._entities[1]
	var base: float = float(e.hp_max)
	s.debug_damage(1, 100.0)
	var need: float = s.xp_for_level(3)
	s.debug_give_xp(1, need)
	var frac: float = float(_json("res://data/balance/progression.json").hp_per_level_frac)
	_check(int(e.level) == 3, "опыт %.0f → уровень 3 (есть %d)" % [need, int(e.level)])
	_check(absf(float(e.hp_max) - base * (1.0 + 2.0 * frac)) < 0.01, "hp_max растёт на %.0f%% за уровень: %.1f" % [frac * 100.0, float(e.hp_max)])
	_check(absf(float(e.hp) - (base - 100.0 + float(e.hp_max) - base)) < 0.01, "прибавка hp сразу добавлена живому герою")
	s.debug_give_xp(1, 1000000.0)
	_check(int(e.level) == s.max_level(), "уровень не выше максимума (%d)" % s.max_level())
	var off: ArenaSim = ArenaSim.new()
	off.setup(_json("res://data/balance/map.json"), ArenaHeroRoster.load_hero("iskra"), _json("res://data/balance/core.json"), 1)
	off.debug_give_xp(1, 100000.0)
	_check(int(off._entities[1].level) == 1 and not off.progression_enabled(), "без progression.json уровней нет (как раньше)")


func _damage_scales_with_level() -> void:
	var s: ArenaSim = _duel()
	s.debug_give_xp(1, s.xp_for_level(5))
	var before: float = float(s._entities[2].hp)
	s.debug_damage(2, 100.0, 1)
	var mult: float = 1.0 + 4.0 * float(_json("res://data/balance/progression.json").damage_per_level_frac)
	_check(absf(before - float(s._entities[2].hp) - 100.0 * mult) < 0.01, "урон героя 5 уровня ×%.2f" % mult)


func _creep_xp_shared() -> void:
	var s: ArenaSim = _five()
	var p: Dictionary = _json("res://data/balance/progression.json")
	var near: Array[int] = []
	var far: int = 0
	for id: int in s.hero_ids():
		if int(s._entities[id].team) == 0:
			if near.size() < 2:
				near.append(id)
			elif far == 0:
				far = id
	s.debug_place(near[0], Vector2(0.0, -3.0))
	s.debug_place(near[1], Vector2(1.5, -3.0))
	s.debug_place(far, Vector2(-14.0, -25.0))
	var c: int = s.debug_spawn_creep(1, Vector2(0.0, -1.0))
	s.debug_damage(c, 9999.0, near[0])
	s.tick([])
	var each: float = float(p.xp_creep) * (1.0 + float(p.xp_share_bonus)) / 2.0
	_check(absf(s.hero_xp(near[0]) - each) < 0.01 and absf(s.hero_xp(near[1]) - each) < 0.01, "опыт крипа поделён на двоих рядом: %.1f" % each)
	_check(s.hero_xp(far) == 0.0, "дальний герой опыта за крипа не получил")


func _kill_bounty_and_comeback() -> void:
	var s: ArenaSim = _duel()
	var even: float = s.kill_bounty_xp(s._entities[2], s._entities[1])
	s.debug_give_xp(2, s.xp_for_level(4))
	var up: float = s.kill_bounty_xp(s._entities[2], s._entities[1])
	_check(up > even * 1.5, "за героя выше уровнем награда больше (догоняющая): %.0f против %.0f" % [up, even])
	var xp0: float = s.hero_xp(1)
	s.debug_damage(2, 99999.0, 1)
	s.tick([])
	_check(absf(s.hero_xp(1) - xp0 - up) < 0.01, "убийство дало награду %.0f" % up)


func _respawn_scales() -> void:
	var s: ArenaSim = _duel()
	var p: Dictionary = _json("res://data/balance/progression.json")
	s.debug_give_xp(2, s.xp_for_level(6))
	s.debug_damage(2, 99999.0)
	s.tick([])
	var expect: float = float(p.respawn_base_sec) + 5.0 * float(p.respawn_per_level_sec) + float(p.respawn_per_minute_sec) * float(s.get_tick()) / 1800.0
	var got: float = float(int(s._entities[2].respawn_tick) - s.get_tick()) / 30.0
	_check(absf(got - expect) < 0.05, "возрождение героя 6 уровня %.1f с (ожидалось %.1f)" % [got, expect])
	var s2: ArenaSim = _duel()
	s2.debug_damage(2, 99999.0)
	s2.tick([])
	var got1: float = float(int(s2._entities[2].respawn_tick) - s2.get_tick()) / 30.0
	_check(got > got1 + 5.0, "на 1 уровне возрождение быстрее (%.1f с)" % got1)


func _tower_fortify() -> void:
	var s: ArenaSim = _duel()
	var t0: Dictionary = _json("res://data/balance/tower.json")
	var early: float = float(t0.get("early_guard_sec", 0.0))
	if early > 0.0:
		var tid0: int = ArenaConstants.TOWER_ID_FIRST + 4
		s.debug_spawn_creep(0, Vector2(-5.0, 9.0))
		var h0: float = float(s._entities[tid0].hp)
		s.debug_damage(tid0, 100.0, 1)
		_check(absf(h0 - float(s._entities[tid0].hp) - 100.0 * float(t0.get("early_guard_mult", 1.0))) < 0.01, "первые %.0f с башня получает %.0f%% урона" % [early, 100.0 * float(t0.get("early_guard_mult", 1.0))])
		s = _duel()
	s._tick = int(float(t0.get("early_guard_sec", 0.0)) * 30.0) + 30
	var t: Dictionary = _json("res://data/balance/tower.json")
	var tid: int = ArenaConstants.TOWER_ID_FIRST + 4 # внешняя башня команды 1 (-5, 12.5)
	var hp0: float = float(s._entities[tid].hp)
	s.debug_damage(tid, 100.0, 1)
	_check(absf(hp0 - float(s._entities[tid].hp) - 100.0 * float(t.hero_damage_mult_without_creeps)) < 0.01, "без своих крипов башня получает %.0f%% урона героя" % (100.0 * float(t.hero_damage_mult_without_creeps)))
	s.debug_spawn_creep(0, Vector2(-5.0, 9.0))
	var hp1: float = float(s._entities[tid].hp)
	s.debug_damage(tid, 100.0, 1)
	_check(absf(hp1 - float(s._entities[tid].hp) - 100.0) < 0.01, "с крипами рядом — полный урон")


func _tower_ramp() -> void:
	var s: ArenaSim = _duel()
	var t: Dictionary = _json("res://data/balance/tower.json")
	var tid: int = ArenaConstants.TOWER_ID_FIRST + 4
	s.debug_place(2, Vector2(14.0, 25.0))
	s.debug_place(1, Vector2(-5.0, 8.0)) # 4.5 м от башни, вне атаки героя по башне не важно
	var losses: Array[float] = []
	var prev: float = float(s._entities[1].hp)
	for _i: int in range(150):
		s.tick([{"id": 1, "move": Vector2.ZERO, "attack": false}])
		var hp: float = float(s._entities[1].hp)
		if hp < prev - 0.01:
			losses.append(prev - hp)
		prev = hp
		if losses.size() >= 5 or not bool(s._entities[1].alive):
			break
	var base: float = float(t.attack_damage)
	var ok: bool = losses.size() >= 4 and absf(losses[0] - base) < 0.5 and absf(losses[1] - base * (1.0 + float(t.hero_ramp_per_hit))) < 0.5 and losses[3] > losses[2]
	_check(ok, "башня разгоняется по одному герою: %s" % str(losses))
	var cap: bool = true
	for l: float in losses:
		cap = cap and l <= base * float(t.hero_ramp_max) + 0.5
	_check(cap, "разгон не выше ×%.1f" % float(t.hero_ramp_max))


func _creep_lanes() -> void:
	var s: ArenaSim = _duel()
	var c: Dictionary = _json("res://data/balance/creep.json")
	var first: int = int(round(float(c.first_wave_sec) * 30.0))
	for _i: int in range(first + 150):
		s.tick([])
	var sides: Dictionary = {}
	for e: Dictionary in s.get_state().entities:
		if int(e.kind) == ArenaConstants.KIND_CREEP:
			sides["%d:%d" % [int(e.team), int(signf(Vector2(e.pos).x))]] = int(sides.get("%d:%d" % [int(e.team), int(signf(Vector2(e.pos).x))], 0)) + 1
	var per: int = int(c.per_wave)
	_check(int(sides.get("0:-1", 0)) == per and int(sides.get("0:1", 0)) == per and int(sides.get("1:-1", 0)) == per and int(sides.get("1:1", 0)) == per, "волна идёт по обеим линиям: %s" % str(sides))


func _late_creeps() -> void:
	var s: ArenaSim = _duel()
	var c: Dictionary = _json("res://data/balance/creep.json")
	_check(s.creep_late_mult() == 1.0, "в начале матча крипы обычные")
	s._tick = int((float(c.late_start_sec) + 180.0) * 30.0)
	var expect: float = minf(float(c.late_max_mult), 1.0 + 3.0 * float(c.late_per_min_frac))
	_check(absf(s.creep_late_mult() - expect) < 0.001, "через 3 мин после late_start крипы ×%.2f" % expect)
	var cid: int = s.debug_spawn_creep(0, Vector2(0.0, -20.0))
	_check(absf(float(s._entities[cid].hp_max) - float(c.hp_max) * expect) < 0.01, "у поздних крипов больше hp")
	s._tick = 99999999
	_check(absf(s.creep_late_mult() - float(c.late_max_mult)) < 0.001, "множитель не выше late_max_mult")


func _strazh_power() -> void:
	var s: ArenaSim = _duel()
	var sc: Dictionary = _json("res://data/balance/strazh.json")
	var b: Dictionary = s._entities[ArenaConstants.STRAZH_ID]
	s._tick = int(9.0 * 60.0 * 30.0)
	b.respawn_tick = s.get_tick() + 1
	s.tick([])
	var expect: float = float(sc.hp_max) * (1.0 + float(sc.power_per_minute_frac) * (9.0 - float(sc.spawn_sec) / 60.0))
	_check(bool(b.alive) and absf(float(b.hp_max) - expect) < 1.0, "Страж на 9-й минуте крепче: %.0f hp (ожидалось %.0f)" % [float(b.hp_max), expect])


func _prediction_multipliers() -> void:
	# Ревью #48: предсказание клиента знает поздние множители крипов и Стража из снимка.
	var srv: ArenaSim = _duel()
	srv._tick = int(11.0 * 60.0 * 30.0)
	var cid: int = srv.debug_spawn_creep(1, Vector2(0.0, 10.0))
	var rid: int = srv.debug_spawn_creep(1, Vector2(1.0, 10.0))
	srv._entities[rid].hp_max = float(srv._entities[rid].hp_max) * float(_json("res://data/balance/strazh.json").reward_creep_hp_mult) / srv.creep_late_mult() # крип с наградой Стража, рождён без позднего множителя
	var b: Dictionary = srv._entities[ArenaConstants.STRAZH_ID]
	b.alive = true
	b.hp_max = float(b.hp_max) * 1.5
	b.hp = b.hp_max
	var cli: ArenaSim = ArenaSim.new()
	var m: Dictionary = _map()
	m["lineup"] = [
		{"id": 1, "team": 0, "slot": 0.0, "hero": ArenaHeroRoster.load_hero("iskra")},
		{"id": 2, "team": 1, "slot": 0.0, "hero": ArenaHeroRoster.load_hero("granit")},
	]
	cli.setup(m, ArenaHeroRoster.load_hero("iskra"), _json("res://data/balance/core.json"), 5)
	cli.restore_from_snapshot(srv.get_state(), 1)
	_check(float(cli._entities[cid].dmg_mult) > 1.2, "предсказание: крип позднего матча бьёт сильнее (×%.2f)" % float(cli._entities[cid].dmg_mult))
	_check(float(cli._entities[rid].dmg_mult) <= cli.creep_late_mult() + 0.001, "предсказание: награда за Стража не считается поздним уроном (×%.2f, поздний ×%.2f)" % [float(cli._entities[rid].dmg_mult), cli.creep_late_mult()])
	_check(absf(float(cli._entities[ArenaConstants.STRAZH_ID].power) - 1.5) < 0.01, "предсказание: сила Стража из hp_max снимка (×%.2f)" % float(cli._entities[ArenaConstants.STRAZH_ID].power))
	var pool: ArenaSim = _five()
	pool._creep_id_high = ArenaConstants.CREEP_ID_LAST
	pool._tick = int(float(_json("res://data/balance/creep.json").first_wave_sec) * 30.0) - 1
	pool.tick([])
	_check(pool.missed_waves == 1, "волна без свободных id пропущена и посчитана (%d)" % pool.missed_waves)


func _bot_focus() -> void:
	var foes: Array[Dictionary] = [
		{"id": 134, "pos": Vector2(0.0, 5.0), "hp": 900.0, "hp_max": 900.0},
		{"id": 135, "pos": Vector2(0.0, 6.5), "hp": 150.0, "hp_max": 900.0},
		{"id": 136, "pos": Vector2(0.0, 30.0), "hp": 10.0, "hp_max": 900.0},
	]
	var cfg: Dictionary = _json("res://data/balance/bot.json")
	var pick: Dictionary = ArenaBotAI._pick_focus(Vector2.ZERO, foes, [] as Array[Dictionary], cfg, 2.0, 7.0)
	_check(int(pick.get("id", 0)) == 135, "бот выбирает раненого врага рядом, а не ближайшего (%d)" % int(pick.get("id", 0)))
	var towers: Array[Dictionary] = [{"id": 100, "pos": Vector2(0.0, 20.0), "hp": 2000.0, "hp_max": 2000.0}]
	var far: Array[Dictionary] = [{"id": 137, "pos": Vector2(0.0, 24.0), "hp": 900.0, "hp_max": 900.0}]
	var d: Dictionary = ArenaBotAI._pick_focus(Vector2(0.0, 8.0), far, towers, cfg, 2.0, 7.0)
	_check(int(d.get("id", 0)) == 137, "бот идёт защищать свою башню от врага за пределом боя")


func _team_ids(s: ArenaSim, team: int) -> Array[int]:
	var out: Array[int] = []
	for id: int in s.hero_ids():
		if int(s._entities[id].team) == team:
			out.append(id)
	return out


func _bot_takes_strazh() -> void:
	var s: ArenaSim = _five()
	var brain: ArenaBotAI = ArenaBotAI.new()
	var cfg: Dictionary = _json("res://data/balance/bot.json")
	var b: Dictionary = s._entities[ArenaConstants.STRAZH_ID]
	b.alive = true
	var mine: Array[int] = _team_ids(s, 0)
	var foes: Array[int] = _team_ids(s, 1)
	s.debug_damage(foes[0], 99999.0)
	s.debug_damage(foes[1], 99999.0)
	s.tick([])
	for i: int in range(mine.size()):
		s.debug_place(mine[i], Vector2(-3.0 + 1.5 * float(i), -11.0))
	for i: int in range(2, foes.size()):
		s.debug_place(foes[i], Vector2(-14.0 + float(i), 25.0))
	s.tick([])
	var out: Dictionary = brain.decide(s, mine[2], cfg, s.hero_cfg_of(mine[2]))
	_check(str(brain.last_branch.get(mine[2], "")) == "boss" and Vector2(out.move).y > 0.5, "при перевесе 5 на 3 бот идёт к Стражу (%s)" % str(brain.last_branch.get(mine[2], "")))
	var hp0: float = float(b.hp)
	var server_inputs: Array = []
	for _t: int in range(30 * 20):
		server_inputs.clear()
		for id: int in mine:
			var inp: Dictionary = brain.decide(s, id, cfg, s.hero_cfg_of(id))
			inp["id"] = id
			server_inputs.append(inp)
		s.tick(server_inputs)
		if not bool(b.alive):
			break
	_check(float(b.hp) < hp0 or not bool(b.alive), "команда ботов бьёт Стража (hp %.0f → %.0f, жив %s)" % [hp0, float(b.hp), str(b.alive)])
	var s2: ArenaSim = _five()
	s2._entities[ArenaConstants.STRAZH_ID].alive = true
	var brain2: ArenaBotAI = ArenaBotAI.new()
	var m2: Array[int] = _team_ids(s2, 0)
	for i: int in range(m2.size()):
		s2.debug_place(m2[i], Vector2(-3.0 + 1.5 * float(i), -11.0))
	s2.tick([])
	brain2.decide(s2, m2[2], cfg, s2.hero_cfg_of(m2[2]))
	_check(str(brain2.last_branch.get(m2[2], "")) != "boss", "при равенстве 5 на 5 к Стражу не идёт")


func _bot_clears_camp() -> void:
	var s: ArenaSim = _five()
	var cfg: Dictionary = _json("res://data/balance/bot.json")
	var brain: ArenaBotAI = ArenaBotAI.new()
	var fighter: int = 0
	for id: int in _team_ids(s, 0):
		if (cfg.camp_roles as Array).has(str(s.hero_cfg_of(id).get("role", ""))):
			fighter = id
			break
	_check(fighter != 0, "в составе есть боец или убийца")
	if fighter == 0:
		return
	for id: int in s.hero_ids():
		if id != fighter:
			s.debug_place(id, Vector2(-14.0 if int(s._entities[id].team) == 0 else 14.0, -26.0 if int(s._entities[id].team) == 0 else 26.0))
	s.debug_place(fighter, Vector2(-6.0, -4.0))
	s.tick([])
	var hp0: float = 0.0
	var camp_ids: Array[int] = []
	for id: int in range(ArenaConstants.CAMP_ID_FIRST, ArenaConstants.CAMP_ID_LAST + 1):
		if s._entities.has(id) and Vector2(s._entities[id].pos).x < 0.0:
			camp_ids.append(id)
			hp0 += float(s._entities[id].hp)
	var took: bool = false
	for _t: int in range(30 * 25):
		var inp: Dictionary = brain.decide(s, fighter, cfg, s.hero_cfg_of(fighter))
		inp["id"] = fighter
		took = took or str(brain.last_branch.get(fighter, "")) == "camp"
		s.tick([inp])
	var hp1: float = 0.0
	for id: int in camp_ids:
		hp1 += float(s._entities[id].hp) if bool(s._entities[id].alive) else 0.0
	_check(took and hp1 < hp0 * 0.5, "боец в затишье чистит лагерь: hp зверей %.0f → %.0f" % [hp0, hp1])


func _bot_leads_projectile() -> void:
	var s: ArenaSim = _duel()
	var brain: ArenaBotAI = ArenaBotAI.new()
	s.debug_place(1, Vector2(0.0, 0.0))
	s.debug_place(2, Vector2(0.0, 8.0))
	brain._update_track(0, s.get_state_for_team(0, false), 10)
	s.debug_place(2, Vector2(1.0, 8.0))
	brain._update_track(0, s.get_state_for_team(0, false), 16)
	var vel: Vector2 = brain.foe_velocity(0, 2)
	_check(absf(vel.x - 5.0) < 0.01, "скорость цели по наблюдениям: %s" % str(vel))
	var out: Dictionary = {"cast": 1, "aim": Vector2(0.0, 1.0)}
	brain._aim_skill(out, s, 1, ArenaHeroRoster.load_hero("iskra"), 0, Vector2.ZERO, s.get_entity_view(2))
	_check(Vector2(out.aim).x > 0.2, "снаряд летит с упреждением: aim %s" % str(out.aim))
	var out2: Dictionary = {"cast": 2, "aim": Vector2(0.0, 1.0)}
	brain._aim_skill(out2, s, 1, ArenaHeroRoster.load_hero("iskra"), 0, Vector2.ZERO, s.get_entity_view(2))
	_check(bool(out2.get("aimed", false)), "умение на цель — с прицелом в выбранного врага")
	var out3: Dictionary = {"cast": 3, "aim": Vector2(0.0, 1.0)}
	brain._aim_skill(out3, s, 1, ArenaHeroRoster.load_hero("iskra"), 0, Vector2.ZERO, s.get_entity_view(2))
	_check(bool(out3.get("aimed", false)) and Vector2(out3.aim).length() < 1.0 and Vector2(out3.aim).length() > 0.5, "зона ставится на дистанцию цели: %s" % str(out3.aim))


func _level_up_banner() -> void:
	var r: ArenaCombatReadout = ArenaCombatReadout.new()
	r.size = Vector2(800, 400)
	var proj: Callable = func(p: Vector2, _hero: bool) -> Vector2: return Vector2(400, 200) + p * 10.0
	var row: Dictionary = {"id": 1, "team": 0, "kind": ArenaConstants.KIND_HERO, "alive": true, "pos": Vector2.ZERO, "hp": 900.0, "hp_max": 900.0, "level": 1}
	var ents: Array[Dictionary] = [row]
	r.refresh({"entities": [row]}, ents, 1, proj, 0.016)
	_check(not r.level_up_showing(), "без роста уровня надписи нет")
	var row2: Dictionary = row.duplicate()
	row2.level = 2
	var ents2: Array[Dictionary] = [row2]
	r.refresh({"entities": [row2]}, ents2, 1, proj, 0.016)
	_check(r.level_up_showing(), "новый уровень своего героя — надпись «Уровень N!»")
	r.refresh({"entities": [row2]}, ents2, 1, proj, 2.0)
	_check(not r.level_up_showing(), "надпись гаснет")
	r.free()


func _short_match() -> void:
	var server: ArenaGameServer = ArenaGameServer.new()
	server.configure(null, {"mode": "5v5", "player_hero": "strizh", "seed": 777, "local": true})
	server._start_match()
	server._bot_ids.push_front(ArenaConstants.ENTITY_PLAYER_HERO)
	var sim: ArenaSim = server.sim()
	var lanes: Dictionary = {}
	for i: int in range(4 * 60 * 30):
		server.server_tick()
		if sim.is_finished():
			break
		if i % 300 == 0:
			for e: Dictionary in sim.get_state().entities:
				if int(e.kind) == ArenaConstants.KIND_CREEP and absf(Vector2(e.pos).y) < 12.0:
					lanes[int(signf(Vector2(e.pos).x))] = true
	var lv: float = 0.0
	var min_lv: int = 99
	for id: int in sim.hero_ids():
		lv += float(sim._entities[id].level)
		min_lv = mini(min_lv, int(sim._entities[id].level))
	lv /= 10.0
	_check(lv >= 2.5 and lv <= 6.0, "за 4 минуты средний уровень %.1f (ожидание 2.5–6)" % lv)
	_check(min_lv >= 2, "никто не застрял на 1 уровне (минимум %d)" % min_lv)
	_check(lanes.has(-1) and lanes.has(1), "крипы дошли до центра по обеим линиям")
	_check(not sim.is_finished(), "за 4 минуты матч не закончился")
	server.free()
