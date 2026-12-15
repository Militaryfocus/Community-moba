extends SceneTree
## Герои и 5 на 5 (решение №19): данные всех героев, каждое умение каждого героя,
## состав 5 на 5, матч ботов на N минут без ошибок, офлайн-петля клиент↔сервер.
## Запуск: godot --headless --path . -s tests/run_heroes_5v5.gd [-- --minutes=6]

const KINDS: Array[String] = ["projectile", "target", "aoe", "dash", "shield", "heal", "haste", "warcry"]
const CC_KEYS: Array[String] = ["stun_sec", "root_sec", "slow_sec", "taunt_sec"]
var fails: int = 0
var checks: int = 0
var minutes: float = 6.0


func _initialize() -> void:
	for a: String in OS.get_cmdline_user_args():
		if a.begins_with("--minutes="):
			minutes = float(a.trim_prefix("--minutes="))
	_run.call_deferred()


func _run() -> void:
	_data_checks()
	for id: String in ArenaHeroRoster.order():
		_hero_skills(id)
	_lineup_checks()
	_status_snapshot()
	_rooted_dash()
	_welcome_roster()
	_slow_rule()
	_ratibor_kit()
	_mgla_in_pool()
	_ratibor_sweep_camp_and_snapshot()
	_match_smoke()
	await _offline_loop()
	print("HEROES 5V5 %d/%d" % [checks - fails, checks])
	quit(0 if fails == 0 else 1)


func _check(ok: bool, label: String) -> void:
	checks += 1
	if not ok:
		fails += 1
	print(("PASS: " if ok else "FAIL: ") + label)


func _json(path: String) -> Dictionary:
	var v: Variant = JSON.parse_string(FileAccess.get_file_as_string(path))
	return v if v is Dictionary else {}


func _map() -> Dictionary:
	var m: Dictionary = _json("res://data/balance/map.json")
	m["creeps"] = _json("res://data/balance/creep.json")
	m["tower"] = _json("res://data/balance/tower.json")
	m["strazh_boss"] = _json("res://data/balance/strazh.json")
	return m


func _data_checks() -> void:
	var csv: String = FileAccess.get_file_as_string("res://data/translations/texts.csv")
	var keys: Dictionary = {}
	for line: String in csv.split("\n"):
		var cols: PackedStringArray = line.split(",")
		if cols.size() == 6 and not cols[1].is_empty() and not cols[5].is_empty():
			keys[cols[0]] = true
	var all: Dictionary = ArenaHeroRoster.load_all()
	_check(all.size() == 9, "в ростере 9 героев (%d)" % all.size())
	var roles: Dictionary = {}
	var colors: Dictionary = {}
	for id: String in all:
		var h: Dictionary = all[id]
		roles[str(h.get("role", ""))] = true
		colors[str(h.get("color", ""))] = true
		var skills: Array = h.get("skills", [])
		var ok: bool = skills.size() == 3 and keys.has(str(h.get("name_key", ""))) and float(h.get("hp_max", 0.0)) > 0.0
		for sk: Dictionary in skills:
			var cc: int = 0
			for k: String in CC_KEYS:
				if float(sk.get(k, 0.0)) > 0.0:
					cc += 1
			ok = ok and KINDS.has(str(sk.get("kind", ""))) and cc <= 1 and float(sk.get("cooldown", 0.0)) > 0.0
			ok = ok and keys.has(str(sk.get("name_key", ""))) and keys.has(str(sk.get("short_key", "")))
		_check(ok, "%s: 3 умения, известные виды, не больше одного контроля, строки во всех 5 языках" % id)
	_check(roles.size() >= 6 and colors.size() == all.size(), "6 ролей, у каждого героя свой цвет")


func _duel(hero_id: String) -> ArenaSim:
	var m: Dictionary = _map()
	m["lineup"] = [
		{"id": 1, "team": 0, "slot": 0.0, "hero": ArenaHeroRoster.load_hero(hero_id)},
		{"id": 2, "team": 1, "slot": 0.0, "hero": ArenaHeroRoster.load_hero("granit")},
	]
	var s: ArenaSim = ArenaSim.new()
	s.setup(m, ArenaHeroRoster.load_hero("iskra"), _json("res://data/balance/core.json"), 5)
	return s


func _step(s: ArenaSim, inputs: Array = []) -> void:
	s._entities[1].attack_cd = 99.0
	s._entities[2].attack_cd = 99.0
	s.tick(inputs)


func _cc_on(s: ArenaSim, e: Dictionary, sk: Dictionary) -> bool:
	if float(sk.get("stun_sec", 0.0)) > 0.0:
		return float(e.stun) > 0.0
	if float(sk.get("root_sec", 0.0)) > 0.0:
		return s.is_rooted(e)
	if float(sk.get("slow_sec", 0.0)) > 0.0:
		return s.status_speed_mult(e) < 0.999
	return true


func _hero_skills(hero_id: String) -> void:
	var cfg: Dictionary = ArenaHeroRoster.load_hero(hero_id)
	var skills: Array = cfg.get("skills", [])
	for i: int in range(skills.size()):
		var sk: Dictionary = skills[i]
		var kind: String = str(sk.get("kind", ""))
		var s: ArenaSim = _duel(hero_id)
		# Поперёк карты на z = −6: путь не задевает логово Стража (тело-препятствие) и башни.
		var me_pos: Vector2 = Vector2(-9.0, -6.0)
		var dir: Vector2 = Vector2(1.0, 0.0)
		var foe_pos: Vector2 = me_pos + dir * 4.0
		match kind:
			"projectile":
				foe_pos = me_pos + dir * minf(float(sk.range) * 0.6, 6.0)
			"target":
				foe_pos = me_pos + dir * maxf(1.6, float(sk.range) * 0.7)
			"aoe":
				foe_pos = me_pos + dir * float(sk.range) * float(sk.get("place_frac", 0.6))
				if foe_pos.distance_to(me_pos) < 1.4:
					foe_pos = me_pos + dir * 1.4
			"dash":
				foe_pos = me_pos + dir * (float(sk.range) + 1.0)
			_:
				foe_pos = me_pos + Vector2(0.0, 5.0)
		s.debug_place(1, me_pos)
		s.debug_place(2, foe_pos)
		var me: Dictionary = s._entities[1]
		var foe: Dictionary = s._entities[2]
		if kind == "heal":
			s.debug_damage(1, 500.0)
		var hp0: float = float(foe.hp)
		var my_hp0: float = float(me.hp)
		var cast: Array = [{"id": 1, "cast": i + 1, "aim": dir, "move": Vector2.ZERO}]
		_step(s, cast)
		var label: String = "%s умение %d (%s)" % [hero_id, i + 1, kind]
		match kind:
			"projectile", "target", "aoe":
				var cc_seen: bool = _cc_on(s, foe, sk)
				var ticks: int = int(ceil((float(sk.get("dot_sec", 0.0)) + 1.0) * 30.0))
				for _t: int in range(ticks):
					_step(s)
					cc_seen = cc_seen or _cc_on(s, foe, sk)
				var dealt: float = hp0 - float(foe.hp)
				_check(dealt >= float(sk.damage) * 0.85 and cc_seen, "%s: урон %.0f из %.0f, контроль %s" % [label, dealt, float(sk.damage), cc_seen])
			"dash":
				var moved: float = Vector2(me.pos).distance_to(me_pos)
				var dealt2: float = hp0 - float(foe.hp)
				var hit_ok: bool = float(sk.get("damage", 0.0)) <= 0.0 or (dealt2 >= float(sk.damage) * 0.99 and _cc_on(s, foe, sk))
				_check(moved >= float(sk.range) * 0.9 and hit_ok, "%s: рывок %.1f м, урон %.0f" % [label, moved, dealt2])
			"shield":
				var sh: float = s.shield_of(1)
				var hp_before: float = float(me.hp)
				s._apply_damage(me, 100.0, 2)
				_check(is_equal_approx(sh, float(sk.amount)) and is_equal_approx(float(me.hp), hp_before), "%s: щит %.0f поглощает урон" % [label, sh])
			"heal":
				_check(float(me.hp) - my_hp0 >= float(sk.amount) - 0.5, "%s: лечение +%.0f" % [label, float(me.hp) - my_hp0])
			"haste":
				var x0: Vector2 = Vector2(me.pos)
				_step(s, [{"id": 1, "move": Vector2.RIGHT}])
				var v: float = Vector2(me.pos).distance_to(x0) * 30.0
				_check(is_equal_approx(s.status_speed_mult(me), float(sk.mult)) and v > float(cfg.move_speed) * 1.1, "%s: ускорение ×%.2f, скорость %.1f" % [label, s.status_speed_mult(me), v])
		_check(s.get_skill_cd(1, i) > 0.0, "%s: перезарядка пошла" % label)


## Ревью #35: эффекты умений идут в снимке, предсказание под контролем = сервер.
func _status_snapshot() -> void:
	var srv: ArenaSim = _duel("lada")
	srv.debug_place(1, Vector2(-9.0, -6.0))
	srv.debug_place(2, Vector2(-3.0, -6.0))
	var me: Dictionary = srv._entities[1]
	srv._apply_cc(me, {"slow_sec": 2.0, "slow_mult": 0.5})
	me.shield = 150.0
	me.shield_until = srv.get_tick() + 60
	me.haste_until = srv.get_tick() + 45
	me.haste_mult = 1.3
	var cli: ArenaSim = _duel("lada")
	cli.restore_from_snapshot(ArenaProtocol.decode_snapshot(ArenaProtocol.encode_snapshot(srv.get_state())))
	var c: Dictionary = cli._entities[1]
	_check(is_equal_approx(cli.status_speed_mult(c), srv.status_speed_mult(me)) and is_equal_approx(cli.shield_of(1), 150.0),
		"снимок несёт замедление, ускорение и щит (×%.2f, щит %.0f)" % [cli.status_speed_mult(c), cli.shield_of(1)])
	var inp: Array = [{"id": 1, "move": Vector2.RIGHT}]
	for _i: int in range(20):
		srv.tick(inp)
		cli.tick(inp)
	_check(Vector2(srv._entities[1].pos).distance_to(Vector2(cli._entities[1].pos)) < 0.01, "движение под замедлением в предсказании совпадает с сервером")
	srv._apply_cc(srv._entities[1], {"root_sec": 1.0})
	cli.restore_from_snapshot(ArenaProtocol.decode_snapshot(ArenaProtocol.encode_snapshot(srv.get_state())))
	_check(cli.is_rooted(cli._entities[1]), "снимок несёт путы")


## Ревью #35: обездвиженный герой не делает рывок, перезарядка не тратится.
func _rooted_dash() -> void:
	var s: ArenaSim = _duel("mgla")
	s.debug_place(1, Vector2(-9.0, -6.0))
	s.debug_place(2, Vector2(-1.0, -6.0))
	s._apply_cc(s._entities[1], {"root_sec": 2.0})
	_step(s, [{"id": 1, "cast": 1, "aim": Vector2.RIGHT, "move": Vector2.ZERO}])
	_check(Vector2(s._entities[1].pos).is_equal_approx(Vector2(-9.0, -6.0)) and s.get_skill_cd(1, 0) == 0.0, "под путами рывка нет, перезарядка не потрачена")


## Ревью #35: слабое замедление не перебивает сильное.
func _slow_rule() -> void:
	var s: ArenaSim = _duel("lada")
	var e: Dictionary = s._entities[1]
	s._apply_cc(e, {"slow_sec": 2.0, "slow_mult": 0.5})
	s._apply_cc(e, {"slow_sec": 1.0, "slow_mult": 0.8})
	_check(is_equal_approx(s.status_speed_mult(e), 0.5), "слабое замедление не ослабляет сильное (×%.2f)" % s.status_speed_mult(e))


## Ратибор по дизайну PR #3: провокация, пассивка, «Размах копья».
func _ratibor_kit() -> void:
	var s: ArenaSim = _duel("ratibor")
	s.debug_place(1, Vector2(-9.0, -6.0))
	s.debug_place(2, Vector2(-5.2, -6.0))
	var foe: Dictionary = s._entities[2]
	var me: Dictionary = s._entities[1]
	_step(s, [{"id": 1, "cast": 3, "aim": Vector2.RIGHT}])
	_check(s.taunter_of(foe).get("id", 0) == 1, "Клич Рубежа: враг в 4 м спровоцирован")
	var hp0: float = float(me.hp)
	s._apply_damage(me, 100.0, 2)
	_check(is_equal_approx(hp0 - float(me.hp), 65.0), "Клич Рубежа: снижение урона 35%% (%.0f из 100)" % (hp0 - float(me.hp)))
	var p0: Vector2 = Vector2(foe.pos)
	_step(s, [{"id": 2, "move": Vector2.RIGHT, "cast": 1, "aim": Vector2.RIGHT}])
	_check(Vector2(foe.pos).x < p0.x and s.get_skill_cd(2, 0) == 0.0, "спровоцированный идёт к Ратибору и не колдует")
	var snap: Dictionary = ArenaProtocol.decode_snapshot(ArenaProtocol.encode_snapshot(s.get_state()))
	var cli: ArenaSim = _duel("ratibor")
	cli.restore_from_snapshot(snap)
	_check(cli.taunter_of(cli._entities[2]).get("id", 0) == 1, "снимок несёт провокацию")
	# пассивка
	var s2: ArenaSim = _duel("ratibor")
	var r: Dictionary = s2._entities[1]
	s2._apply_damage(r, float(r.hp_max) * 0.65, 2)
	var sh: float = s2.shield_of(1)
	_check(is_equal_approx(sh, float(r.hp_max) * 0.12), "Стойкость Рубежа: щит 12%% hp ниже 40%% (%.0f)" % sh)
	r.shield = 0.0
	s2._apply_damage(r, 10.0, 2)
	_check(s2.shield_of(1) == 0.0, "Стойкость Рубежа: внутренняя перезарядка 30 с")
	# размах копья: 4-й удар бьёт конусом
	var s3: ArenaSim = _duel("ratibor")
	s3.debug_place(1, Vector2(-9.0, -6.0))
	s3.debug_place(2, Vector2(-7.5, -6.0))
	var f3: Dictionary = s3._entities[2]
	for eid: int in s3._entity_ids:
		if int(s3._entities[eid].kind) == ArenaConstants.KIND_TOWER:
			s3._entities[eid].alive = false # башня рядом не мешает счёту
	var hits: Array[float] = []
	var guard: int = 0
	while hits.size() < 4 and guard < 400:
		guard += 1
		var before: float = float(f3.hp)
		s3._entities[2].attack_cd = 99.0
		s3.tick([])
		if float(f3.hp) < before:
			hits.append(before - float(f3.hp))
			print("DBG ", before - float(f3.hp), " ", s3._entities[1].get("attack_count", -1), " ", s3.get_tick(), " ", f3.get("dr_until", 0), " ", f3.get("shield", 0))
		f3.hp = float(f3.hp_max)
	var atk: float = float(ArenaHeroRoster.load_hero("ratibor").attack_damage)
	_check(hits.size() == 4 and is_equal_approx(hits[3], atk * 1.2) and is_equal_approx(hits[0], atk), "Размах копья: 4-й удар ×1.2 (%s)" % str(hits))


## Ревью #35: 4-й удар бьёт и лагерь (TEAM_NONE); снимок несёт снижение урона, счётчик ударов, перезарядку пассивки.
func _ratibor_sweep_camp_and_snapshot() -> void:
	var s: ArenaSim = _duel("ratibor")
	var camp_id: int = -1
	for eid: int in s._entity_ids:
		if int(s._entities[eid].kind) == ArenaConstants.KIND_CAMP:
			camp_id = eid
			break
	if camp_id < 0:
		_check(false, "в карте есть лагерь")
		return
	var camp: Dictionary = s._entities[camp_id]
	var r: Dictionary = s._entities[1]
	s.debug_place(1, Vector2(camp.pos) + Vector2(1.2, 0.0))
	r.attack_count = 3
	var hp0: float = float(camp.hp)
	s._basic_sweep(r, camp, {"every": 4, "cone_deg": 120.0, "range": 2.0, "mult": 1.2}, 62.0)
	_check(hp0 - float(camp.hp) > 0.0, "Размах копья бьёт лагерь (%.1f)" % (hp0 - float(camp.hp)))
	r.dr_until = s.get_tick() + 60
	r.dr_mult = 0.65
	r.attack_count = 2
	r.passive_ready_tick = s.get_tick() + 300
	var cli: ArenaSim = _duel("ratibor")
	cli.restore_from_snapshot(ArenaProtocol.decode_snapshot(ArenaProtocol.encode_snapshot(s.get_state())))
	var c: Dictionary = cli._entities[1]
	_check(int(c.dr_until) - cli.get_tick() == 60 and is_equal_approx(float(c.dr_mult), 0.65) and int(c.attack_count) == 2 and int(c.passive_ready_tick) - cli.get_tick() == 300,
		"снимок несёт снижение урона, счётчик ударов и перезарядку пассивки")


## Мгла (убийца) попадает в состав ботов при некоторых сидах.
func _mgla_in_pool() -> void:
	var seen: bool = false
	for seed_value: int in range(1, 40):
		for row: Dictionary in ArenaHeroRoster.lineup_5v5("iskra", seed_value):
			seen = seen or str(row.hero_id) == "mgla"
	_check(seen, "Мгла (убийца) попадает в состав ботов")


## Ревью #35: состав матча приходит в WELCOME.
func _welcome_roster() -> void:
	var roster: Array = [{"id": 1, "team": 0, "slot": 0.0, "hero_id": "omela"}, {"id": 134, "team": 1, "slot": -2.0, "hero_id": "granit"}]
	var w: Dictionary = ArenaProtocol.decode_welcome(ArenaProtocol.encode_welcome(true, 7, 1, roster))
	var got: Array = w.get("roster", [])
	_check(got.size() == 2 and str(got[1].hero_id) == "granit" and int(got[1].id) == 134 and is_equal_approx(float(got[1].slot), -2.0), "WELCOME несёт состав 5 на 5")
	_check(ArenaProtocol.decode_welcome(ArenaProtocol.encode_welcome(true, 7, 1)).get("roster", [1]).is_empty(), "WELCOME 1 на 1 — без состава")


func _lineup_checks() -> void:
	for seed_value: int in [1, 77, 4242]:
		var lu: Array[Dictionary] = ArenaHeroRoster.lineup_5v5("strizh", seed_value)
		var teams: Dictionary = {0: [], 1: []}
		var ids: Dictionary = {}
		for row: Dictionary in lu:
			(teams[int(row.team)] as Array).append(str(row.hero_id))
			ids[int(row.id)] = true
		var uniq0: bool = (teams[0] as Array).size() == 5 and _unique(teams[0])
		var uniq1: bool = (teams[1] as Array).size() == 5 and _unique(teams[1])
		_check(uniq0 and uniq1 and ids.size() == 10 and str(lu[0].hero_id) == "strizh" and not bool(lu[0].bot),
			"состав 5 на 5 (сид %d): %s против %s" % [seed_value, ",".join(teams[0]), ",".join(teams[1])])


func _unique(a: Array) -> bool:
	var d: Dictionary = {}
	for x: Variant in a:
		d[x] = true
	return d.size() == a.size()


func _match_smoke() -> void:
	var server: ArenaGameServer = ArenaGameServer.new()
	server.configure(null, {"mode": "5v5", "player_hero": "omela", "seed": 4242, "local": true})
	server._start_match()
	server._bot_ids.push_front(ArenaConstants.ENTITY_PLAYER_HERO) # в тесте и игрока ведёт бот
	var sim: ArenaSim = server.sim()
	var per_team: Dictionary = {0: 0, 1: 0}
	for id: int in sim.hero_ids():
		per_team[int(sim.get_entity_view(id).team)] += 1
	_check(int(per_team[0]) == 5 and int(per_team[1]) == 5, "в матче по 5 героев в команде")
	var kinds_cast: Dictionary = {}
	var prev_cd: Dictionary = {}
	var tower_hp0: float = 0.0
	for t: int in range(ArenaConstants.TOWER_ID_FIRST, ArenaConstants.TOWER_ID_LAST + 1):
		tower_hp0 += float(sim.get_entity_view(t).get("hp", 0.0))
	var strazh_woke: bool = false
	var max_creeps: int = 0
	var low_retreats: int = 0
	var ticks: int = int(minutes * 60.0 * 30.0)
	var t0: int = Time.get_ticks_usec()
	var done: int = 0
	for _i: int in range(ticks):
		server.server_tick()
		done += 1
		if sim.is_finished():
			break
		if done % 15 != 0:
			continue
		var creeps: int = 0
		for e: Dictionary in sim.get_state().entities:
			if int(e.kind) == ArenaConstants.KIND_CREEP:
				creeps += 1
			if int(e.kind) == ArenaConstants.KIND_STRAZH and (int(e.level) >> ArenaConstants.STRAZH_PHASE_SHIFT) & 3 != ArenaConstants.STRAZH_SLEEP:
				strazh_woke = true
		max_creeps = maxi(max_creeps, creeps)
		for id: int in sim.hero_ids():
			var cfg: Dictionary = sim.hero_cfg_of(id)
			var skills: Array = cfg.get("skills", [])
			for k: int in range(skills.size()):
				var cd: float = sim.get_skill_cd(id, k)
				var key: String = "%d:%d" % [id, k]
				if cd > float(prev_cd.get(key, 0.0)) + 0.01:
					kinds_cast[str(skills[k].kind)] = int(kinds_cast.get(str(skills[k].kind), 0)) + 1
				prev_cd[key] = cd
			if server.brain().is_retreating(id):
				low_retreats += 1
	var sec: float = float(Time.get_ticks_usec() - t0) / 1000000.0
	var tps: float = float(done) / maxf(0.001, sec)
	var tower_hp1: float = 0.0
	for t: int in range(ArenaConstants.TOWER_ID_FIRST, ArenaConstants.TOWER_ID_LAST + 1):
		tower_hp1 += maxf(0.0, float(sim.get_entity_view(t).get("hp", 0.0)))
	var kills: int = 0
	for p: Dictionary in sim.get_result().players:
		kills += int(p.kills)
	print("[5v5] тиков %d (%.1f мин игры) за %.2f с: %.0f тиков/с (нужно 30), тик сервера с ботами %.0f мкс; убийств %d; урон башням %.0f; крипов до %d; умения %s; Страж проснулся %s; итог %s" % [
		done, float(done) / 1800.0, sec, tps, server.avg_tick_usec(), kills, tower_hp0 - tower_hp1, max_creeps, str(kinds_cast), strazh_woke, str(sim.get_winner_team()) if sim.is_finished() else "идёт"])
	_check(tps > 300.0, "5 на 5 считается быстрее реального времени в 10 раз (%.0f тиков/с)" % tps)
	_check(kills > 0 and tower_hp0 - tower_hp1 > 0.0 and max_creeps > 0, "боты дерутся, ломают башни, крипы ходят")
	_check(low_retreats > 0, "боты отступают при малом hp")
	var all_kinds: bool = true
	for k: String in ["dash", "shield", "heal", "projectile", "aoe", "target", "warcry"]:
		var present: bool = false
		for id: int in sim.hero_ids():
			for sk: Variant in sim.hero_cfg_of(id).get("skills", []):
				present = present or str((sk as Dictionary).kind) == k
		if present and int(kinds_cast.get(k, 0)) == 0:
			all_kinds = false
			print("  вид %s есть в составе, но не применялся" % k)
	_check(all_kinds, "боты применяют все виды умений своего состава")
	if minutes >= 5.5:
		_check(strazh_woke or sim.is_finished(), "Страж просыпается после 5-й минуты и боты его задевают или обходят")


func _offline_loop() -> void:
	var srv_net: ArenaNet = ArenaNet.new()
	srv_net.name = "SrvNet"
	root.add_child(srv_net)
	var server: ArenaGameServer = ArenaGameServer.new()
	srv_net.server_logic = server
	server.configure(srv_net, {"local": true, "require_ticket": false, "mode": "5v5", "player_hero": "ratibor", "seed": 99})
	root.add_child(server)
	var cli_net: ArenaNet = ArenaNet.new()
	cli_net.name = "CliNet"
	root.add_child(cli_net)
	var client: ArenaGameClient = ArenaGameClient.new()
	client.attach(cli_net)
	client.connect_local(srv_net)
	var frames: int = 0
	while frames < 240:
		await physics_frame
		frames += 1
		if client.welcomed:
			client.send_input(Vector2(0.3, 1.0), 1 if frames == 60 else 0, Vector2.UP)
	var heroes: int = 0
	for e: Dictionary in client.render_entities():
		if int(e.kind) == ArenaConstants.KIND_HERO:
			heroes += 1
	_check(client.welcomed and client.snapshots > 10 and heroes >= 5, "офлайн-петля: welcome, снимков %d, героев в кадре %d" % [client.snapshots, heroes])
	_check(str(client.hero_cfg().get("id", "")) == "ratibor" and client.lineup().size() == 10, "клиент знает своего героя и состав")
	var mine: Dictionary = client.predicted_hero()
	var srv: Dictionary = server.sim().get_entity_view(1)
	_check(not mine.is_empty() and Vector2(mine.pos).distance_to(Vector2(srv.pos)) < 1.0, "предсказание своего героя совпадает с сервером")
	# Выход в меню: пара разорвана, сервер освобождён, а клиент в том же кадре ещё шлёт ввод — без падения.
	cli_net.close_local()
	srv_net.close_local()
	server.queue_free()
	srv_net.queue_free()
	client.send_input(Vector2.UP, 0, Vector2.UP)
	await physics_frame
	await physics_frame
	client.send_input(Vector2.UP, 0, Vector2.UP)
	_check(not is_instance_valid(srv_net) and cli_net._peer() == null, "выход из офлайн-матча: пара разорвана, ввод после освобождения сервера не падает")
	cli_net.queue_free()
	# Исходный сценарий падения: сторону пары освободили без close_local().
	var na: ArenaNet = ArenaNet.new()
	var nb: ArenaNet = ArenaNet.new()
	root.add_child(na)
	root.add_child(nb)
	na.local_link = nb
	nb.local_link = na
	nb.queue_free()
	na.send_inputs(PackedByteArray([1, 2, 3]))
	await physics_frame
	na.send_inputs(PackedByteArray([1, 2, 3]))
	na.send_hello(PackedByteArray([1]))
	na.send_snapshot(2, PackedByteArray([1]))
	_check(na._peer() == null and na.is_local(), "освобождённая сторона пары без close_local: отправки не падают")
	na.queue_free()
