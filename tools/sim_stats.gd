extends SceneTree
## Статистика офлайн-матчей 5 на 5 «боты против ботов» (все 10 героев ведёт бот).
## Запуск: godot --headless --path . -s tools/sim_stats.gd -- --matches=12 --seed=100
## Печатает по матчу строку и сводку: длительность, победитель, убийства, падение башен,
## Страж и лагеря, винрейт героев, простой ботов, применение умений, средний уровень по минутам.
## SIM_IDLE_DEBUG=1 — где и в какой ветке решения боты стоят без дела.

var matches: int = 12
var seed0: int = 100
var match_offset: int = 0
var max_min: float = 20.0


func _initialize() -> void:
	for a: String in OS.get_cmdline_user_args():
		if a.begins_with("--matches="):
			matches = int(a.trim_prefix("--matches="))
		elif a.begins_with("--match-offset="):
			match_offset = maxi(0, int(a.trim_prefix("--match-offset=")))
		elif a.begins_with("--seed="):
			seed0 = int(a.trim_prefix("--seed="))
		elif a.begins_with("--max-min="):
			max_min = float(a.trim_prefix("--max-min="))
	_run.call_deferred()


func _run() -> void:
	var order: Array[String] = ArenaHeroRoster.order()
	var agg: Dictionary = {"dur": [], "kills": [], "first_tower": [], "towers": [], "strazh": 0, "camps": 0,
		"timeouts": 0, "bounty_ends": 0, "behind6": 0, "comeback6": 0, "behind6_gap2": 0, "comeback6_gap2": 0, "wins": {0: 0, 1: 0, -1: 0}, "idle": 0.0, "alive": 0.0, "casts": 0, "levels": [], "side_paths": 0, "side_path_kills": 0}
	var river_total := Vector4i.ZERO # появления, споры, убийства синих/красных
	var signals: Array[int] = [0, 0, 0, 0]
	var hero_games: Dictionary = {}
	var hero_wins: Dictionary = {}
	var hero_kda: Dictionary = {}
	var lvl_marks: Dictionary = {}
	var blessings: int = 0
	var eligible_blessings: int = 0
	var blessing_towers: int = 0
	var escort_bot_ticks: int = 0
	var rally_bot_ticks: int = 0
	var escort_matches: int = 0
	var purchased_items := 0
	var stone_healed_hp := 0.0
	var stone_speed_activations := 0
	var hard_control_ticks := 0
	var equipped_heroes := 0
	var upgrade_totals: Dictionary = {}
	var upgrade_hero_totals: Dictionary = {}
	for m: int in range(match_offset, match_offset + matches):
		var seed_value: int = seed0 + m * 37
		var player: String = order[m % order.size()]
		var r: Dictionary = _one(player, seed_value)
		stone_healed_hp += float(r.stone_healed_hp)
		stone_speed_activations += int(r.stone_speed_activations)
		hard_control_ticks += int(r.hard_control_ticks)
		signals[0] += int(r.signals.blue)
		signals[1] += int(r.signals.red)
		signals[2] += int(r.signals.reactions)
		signals[3] += int(r.signals.arrivals)
		(agg.dur as Array).append(r.dur)
		(agg.kills as Array).append(r.kills)
		(agg.towers as Array).append(r.towers)
		if r.first_tower >= 0.0:
			(agg.first_tower as Array).append(r.first_tower)
		agg.strazh = int(agg.strazh) + int(r.strazh)
		agg.camps = int(agg.camps) + int(r.camps)
		agg.bounty_ends += int(r.bounty_ends)
		if int(r.behind6) >= 0:
			agg.behind6 += 1
			if int(r.winner) == int(r.behind6) and not bool(r.timeout):
				agg.comeback6 += 1
			if int(r.level_gap6) >= 2:
				agg.behind6_gap2 += 1
				if int(r.winner) == int(r.behind6) and not bool(r.timeout):
					agg.comeback6_gap2 += 1
		river_total += Vector4i(int(r.river_spawns), int(r.river_contested), int(r.river_blue), int(r.river_red))
		agg.missed = int(agg.get("missed", 0)) + int(r.missed)
		agg.timeouts = int(agg.timeouts) + (1 if r.timeout else 0)
		agg.wins[int(r.winner)] = int(agg.wins[int(r.winner)]) + 1
		agg.idle = float(agg.idle) + float(r.idle)
		agg.alive = float(agg.alive) + float(r.alive)
		agg.casts = int(agg.casts) + int(r.casts)
		agg.side_paths += int(r.side_paths)
		agg.side_path_kills += int(r.side_path_kills)
		(agg.levels as Array).append(r.avg_level)
		for mk: int in [3, 5, 8, 10, 12, 15]:
			if (r.lvl_at as Dictionary).has(mk):
				var arr: Array = lvl_marks.get(mk, [])
				arr.append(r.lvl_at[mk])
				lvl_marks[mk] = arr
		for pick: Dictionary in r.upgrades:
			var key := int(pick.level)
			var sums: Vector3i = upgrade_totals.get(key, Vector3i.ZERO)
			upgrade_totals[key] = sums + Vector3i(int(pick.offered), int(pick.potency), int(pick.tempo))
		for p: Dictionary in r.players:
			purchased_items += int(p.items_bought)
			equipped_heroes += 1
			var h: String = str(p.hero)
			var by_level: Dictionary = upgrade_hero_totals.get(h, {})
			for pick: Dictionary in p.upgrade_offers:
				var tier := int(pick.level)
				var choice_counts: Vector3i = by_level.get(tier, Vector3i.ZERO)
				by_level[tier] = choice_counts + Vector3i(int(pick.offered), int(pick.potency), int(pick.tempo))
			upgrade_hero_totals[h] = by_level
			hero_games[h] = int(hero_games.get(h, 0)) + 1
			if int(p.team) == int(r.winner):
				hero_wins[h] = int(hero_wins.get(h, 0)) + 1
			var k: Array = hero_kda.get(h, [0, 0, 0, 0])
			k[0] += int(p.kills)
			k[1] += int(p.deaths)
			k[2] += int(p.get("assists", 0))
			k[3] += int(p.dmg_dealt)
			hero_kda[h] = k
		print("MATCH %d seed=%d player=%s: %.1f мин, победа %d%s, убийств %d (%d:%d), башен %d, первая башня %s, Страж %d, лагерей %d, простой %.1f%%, умений/мин на героя %.1f, ср.уровень %.1f" % [
			m, seed_value, player, r.dur, r.winner, " (по таймеру)" if r.timeout else "", r.kills, r.k0, r.k1, r.towers,
			("%.1f мин" % r.first_tower) if r.first_tower >= 0.0 else "—", r.strazh, r.camps,
			100.0 * float(r.idle) / maxf(1.0, float(r.alive)), float(r.casts) / maxf(0.1, r.dur) / 10.0, r.avg_level])
		blessings += int(r.blessings)
		eligible_blessings += int(r.blessings_tower_eligible)
		blessing_towers += int(r.blessing_towers)
		escort_bot_ticks += int(r.escort_bot_ticks)
		rally_bot_ticks += int(r.rally_bot_ticks)
		escort_matches += int(int(r.escort_bot_ticks) > 0)
		print("BLESSING_ESCORT_MATCH %d seed=%d: бот-тиков %d" % [m, seed_value, r.escort_bot_ticks])
		print("BLESSING_MATCH %d seed=%d: благословений %d, башен за 90 с %d" % [m, seed_value, r.blessings, r.blessing_towers])
		print("BLESSING_ELIGIBLE_MATCH %d seed=%d: благословений с целями %d" % [m, seed_value, r.blessings_tower_eligible])
		if OS.get_environment("SIM_METRICS_JSON") == "1":
			var row: Dictionary = r.duplicate()
			row["index"] = m
			row["seed"] = seed_value
			print("METRICS " + JSON.stringify(row))
		print("SIDE_PATH_MATCH %d seed=%d: проходов %d, убийств %d" % [m, seed_value, r.side_paths, r.side_path_kills])
	print("SUMMARY матчей %d: длительность ср %.1f мин (мин %.1f, макс %.1f), по таймеру %d; убийств ср %.1f; башен ср %.1f; первая башня ср %.1f мин; Страж убит %d раз; лагерей %d; победы 0/1/ничья %d/%d/%d; простой %.1f%%; умений/мин на героя %.1f; ср.уровень к концу %.1f" % [
		matches, _avg(agg.dur), _min(agg.dur), _max(agg.dur), agg.timeouts, _avg(agg.kills), _avg(agg.towers), _avg(agg.first_tower),
		agg.strazh, agg.camps, agg.wins[0], agg.wins[1], agg.wins[-1], 100.0 * float(agg.idle) / maxf(1.0, float(agg.alive)),
		float(agg.casts) / maxf(0.1, _sum(agg.dur)) / 10.0, _avg(agg.levels)])
	print("SIDE_PATHS проходов всего %d (%.2f/матч), убийств %d (%.2f/матч)" % [
		int(agg.side_paths), float(agg.side_paths) / maxf(1.0, matches),
		int(agg.side_path_kills), float(agg.side_path_kills) / maxf(1.0, matches)])
	print("BLESSINGS благословений %d, башен за 90 с %d (%.3f / благословение)" % [
		blessings, blessing_towers, float(blessing_towers) / maxf(1.0, float(blessings))])
	print("BLESSING_TOWER_ELIGIBLE благословений %d/%d, башен за 90 с %d (на подходящее благословение: %s)" % [
		eligible_blessings, blessings, blessing_towers,
		"%.3f" % (float(blessing_towers) / float(eligible_blessings)) if eligible_blessings > 0 else "—"])
	print("BLESSING_ESCORT матчей с эскортом %d/%d; бот-секунд %.1f" % [
		escort_matches, matches, float(escort_bot_ticks) * ArenaConstants.TICK_DT])
	print("BLESSING_RALLY бот-секунд раннего сбора %.1f" % (float(rally_bot_ticks) * ArenaConstants.TICK_DT))
	print("RIVER_SPIRIT появлений %d, оспорено %d (%.1f%%), добивания 0/1: %d/%d" % [
		river_total.x, river_total.y, 100.0 * float(river_total.y) / maxf(1.0, float(river_total.x)), river_total.z, river_total.w])
	print("TEAM_SIGNALS синих %d, красных %d; назначений %d, прибытий по атаке %d" % signals)
	var marks: Array[String] = []
	for mk: int in [3, 5, 8, 10, 12, 15]:
		if lvl_marks.has(mk):
			marks.append("%d мин: %.1f" % [mk, _avg(lvl_marks[mk])])
	print("LEVELS средний уровень: " + ", ".join(marks))
	print("BOUNTY прервано серий: %d; победы отстававших на 6:00: %d/%d из %d матчей; при разнице ≥2: %d/%d" % [agg.bounty_ends, agg.comeback6, agg.behind6, matches, agg.comeback6_gap2, agg.behind6_gap2])
	for level: int in upgrade_totals:
		var counts: Vector3i = upgrade_totals[level]
		print("SKILL_UPGRADES уровень %d: предложений %d, сила %d (%.1f%%), откат %d (%.1f%%)" % [
			level, counts.x, counts.y, 100.0 * float(counts.y) / maxf(1.0, float(counts.x)),
			counts.z, 100.0 * float(counts.z) / maxf(1.0, float(counts.x))])
	for hero: String in order:
		var by_level: Dictionary = upgrade_hero_totals.get(hero, {})
		for level: int in by_level:
			var counts: Vector3i = by_level[level]
			print("SKILL_UPGRADES_HERO %s уровень %d: предложений %d, сила %d (%.1f%%), откат %d (%.1f%%)" % [
				hero, level, counts.x, counts.y, 100.0 * float(counts.y) / float(counts.x),
				counts.z, 100.0 * float(counts.z) / float(counts.x)])
	print("HARD_CONTROL всего %d тиков, %.2f с на героя за матч" % [
		hard_control_ticks, float(hard_control_ticks) * ArenaConstants.TICK_DT / maxf(1.0, float(equipped_heroes))])
	print("SANCTUARY_STONES восстановлено %.1f HP; ускорений %d" % [stone_healed_hp, stone_speed_activations])
	print("ECONOMY предметов %d, героев %d (%.3f / героя)" % [purchased_items, equipped_heroes, float(purchased_items) / maxf(1.0, float(equipped_heroes))])
	print("MISSED пропущено волн крипов (пул id) за все матчи: %d" % int(agg.get("missed", 0)))
	for h: String in order:
		var g: int = int(hero_games.get(h, 0))
		var k: Array = hero_kda.get(h, [0, 0, 0, 0])
		print("HERO %-8s игр %2d побед %5.1f%%  K/D/A на игру %.1f/%.1f/%.1f  урон %d" % [h, g, 100.0 * float(hero_wins.get(h, 0)) / maxf(1.0, float(g)),
			float(k[0]) / maxf(1, g), float(k[1]) / maxf(1, g), float(k[2]) / maxf(1, g), int(float(k[3]) / maxf(1, g))])
	quit(0)


func _one(player: String, seed_value: int) -> Dictionary:
	var server: ArenaGameServer = ArenaGameServer.new()
	server.configure(null, {"mode": "5v5", "player_hero": player, "seed": seed_value, "local": true})
	# Same instrumentation for the paired baseline, without enabling the mechanic.
	if OS.get_environment("SIM_CONTROL_BASELINE") == "1":
		server._cfg_map["control"] = {"enabled": false}
	server._start_match()
	server._bot_ids.push_front(ArenaConstants.ENTITY_PLAYER_HERO)
	var sim: ArenaSim = server.sim()
	var hard_control_ticks := 0
	var measured_heroes := sim.hero_ids()
	var last_pos: Dictionary = {}
	var still: Dictionary = {}
	var idle: int = 0
	var alive: int = 0
	var casts: int = 0
	var prev_cd: Dictionary = {}
	var tower_alive: Dictionary = {}
	var first_tower: float = -1.0
	var towers: int = 0
	var strazh_kills: int = 0
	var strazh_was_alive: bool = false
	var camp_alive: Dictionary = {}
	var camps: int = 0
	var ticks: int = int(max_min * 60.0 * 30.0)
	for t: int in range(ArenaConstants.TOWER_ID_FIRST, ArenaConstants.TOWER_ID_LAST + 1):
		tower_alive[t] = true
	var lvl_at: Dictionary = {}
	var behind6: int = -1
	var level_gap6: int = 0
	var idle_at: Dictionary = {}
	for i: int in range(ticks):
		server.server_tick()
		for hero_id: int in measured_heroes:
			hard_control_ticks += int(sim.has_hard_control(sim._entities[hero_id]))
		if sim.get_tick() == 6 * 60 * ArenaConstants.TICK_RATE:
			var sums: Array[int] = [0, 0]
			for hero_id: int in sim.hero_ids():
				var hero: Dictionary = sim._entities[hero_id]
				sums[int(hero.team)] += int(hero.level)
			level_gap6 = absi(sums[0] - sums[1])
			if level_gap6 > 0:
				behind6 = 0 if sums[0] < sums[1] else 1
		if sim.is_finished():
			break
		if i % 1800 == 0 and i > 0:
			var lsum: float = 0.0
			for hid: int in sim.hero_ids():
				lsum += float(sim._entities[hid].get("level", 1))
			lvl_at[i / 1800] = lsum / 10.0
		if i % 15 != 0:
			continue
		for id: int in sim.hero_ids():
			var e: Dictionary = sim._entities[id]
			var skills: Array = sim.hero_cfg_of(id).get("skills", [])
			for k: int in range(skills.size()):
				var cd: float = sim.get_skill_cd(id, k)
				var key: int = id * 8 + k
				if cd > float(prev_cd.get(key, 0.0)) + 0.01:
					casts += 1
				prev_cd[key] = cd
			if not bool(e.alive):
				last_pos.erase(id)
				continue
			alive += 1
			var p: Vector2 = Vector2(e.pos)
			var shot_recent: bool = sim.get_tick() - int(e.get("shot_tick", -999)) < 30
			var at_home: bool = p.distance_to(sim._own_core_pos(int(e.team))) < 5.0 and float(e.hp) < float(e.hp_max)
			if last_pos.has(id) and p.distance_to(last_pos[id]) < 0.05 and not shot_recent and not at_home:
				still[id] = int(still.get(id, 0)) + 1
				if int(still[id]) >= 6: # 3 с без движения и выстрелов
					idle += 1
					if OS.get_environment("SIM_IDLE_DEBUG") == "1":
						var key: String = "%d,%d/%s" % [int(round(p.x / 3.0)) * 3, int(round(p.y / 3.0)) * 3, str(server.brain().last_branch.get(id, "?"))]
						idle_at[key] = int(idle_at.get(key, 0)) + 1
						if int(still[id]) == 8:
							print("STUCK id=%d pos=%s hp=%.0f/%.0f branch=%s tick=%d" % [id, str(p), float(e.hp), float(e.hp_max), str(server.brain().last_branch.get(id, "?")), sim.get_tick()])
			else:
				still[id] = 0
			last_pos[id] = p
		for t: int in tower_alive.keys():
			var te: Dictionary = sim._entities.get(t, {})
			if bool(tower_alive[t]) and (te.is_empty() or not bool(te.alive) or float(te.hp) <= 0.0):
				tower_alive[t] = false
				towers += 1
				if first_tower < 0.0:
					first_tower = float(sim.get_tick()) / 1800.0
		var b: Dictionary = sim._entities.get(ArenaConstants.STRAZH_ID, {})
		if not b.is_empty():
			var ba: bool = bool(b.alive) and float(b.hp) > 0.0
			if strazh_was_alive and not ba:
				strazh_kills += 1
			strazh_was_alive = ba
		for c: int in range(ArenaConstants.CAMP_ID_FIRST, ArenaConstants.CAMP_ID_LAST + 1):
			var ce: Dictionary = sim._entities.get(c, {})
			if ce.is_empty():
				continue
			var ca: bool = bool(ce.alive) and float(ce.hp) > 0.0
			if bool(camp_alive.get(c, false)) and not ca:
				camps += 1
			camp_alive[c] = ca
	if not idle_at.is_empty():
		var keys: Array = idle_at.keys()
		keys.sort_custom(func(a: Variant, b: Variant) -> bool: return int(idle_at[a]) > int(idle_at[b]))
		var top: Array[String] = []
		for k: Variant in keys.slice(0, 12):
			top.append("%s:%d" % [k, idle_at[k]])
		print("IDLE_AT ", " ".join(top))
	var res: Dictionary = sim.get_result()
	var k0: int = 0
	var k1: int = 0
	var lv: float = 0.0
	for p: Dictionary in res.players:
		p["items_bought"] = sim.economy.slots(int(p.id)).size()
		p["upgrade_offers"] = sim.upgrades.statistics_for(int(p.id))
		if int(p.team) == 0:
			k0 += int(p.kills)
		else:
			k1 += int(p.kills)
		lv += float(sim._entities[int(p.id)].get("level", 1))
	var dur: float = float(sim.get_tick()) / 1800.0
	var river: Object = sim.get("river_spirit")
	var river_kills: Array = river.get("kills") if river != null else [0, 0]
	var river_spawns: int = int(river.get("next")) if river != null else 0
	var river_contested: int = int(river.get("contested_count")) if river != null else 0
	var signals := server.team_signal_stats()
	var side_paths := server.brain().side_path_completed_count()
	var escort_ticks := server.brain().blessing_escort_bot_ticks()
	var rally_ticks := server.brain().blessing_rally_bot_ticks()
	var winner := sim.get_winner_team() if sim.is_finished() else -1
	var timeout := not sim.is_finished() or _core_alive(sim)
	var bounty_ends: int = int(sim.get("ended_bounties")) if sim.has_method("is_wanted") else 0
	var upgrade_stats := sim.upgrades.statistics()
	var stone_healed := sim.stone_healed_hp
	var speed_uses := sim.stone_speed_activations
	server.free()
	return {"stone_healed_hp": stone_healed, "stone_speed_activations": speed_uses, "hard_control_ticks": hard_control_ticks, "upgrades": upgrade_stats, "bounty_ends": bounty_ends, "behind6": behind6, "level_gap6": level_gap6, "signals": signals, "dur": dur, "winner": winner, "timeout": timeout,
		"kills": k0 + k1, "k0": k0, "k1": k1, "towers": towers, "first_tower": first_tower, "strazh": strazh_kills, "camps": camps,
		"blessings": sim.blessing_activations, "blessings_tower_eligible": sim.blessing_tower_eligible_activations, "blessing_towers": sim.blessing_towers, "escort_bot_ticks": escort_ticks, "rally_bot_ticks": rally_ticks,
		"river_spawns": river_spawns, "river_contested": river_contested,
		"river_blue": int(river_kills[0]), "river_red": int(river_kills[1]),
		"side_paths": side_paths, "side_path_kills": sim.side_path_kills,
		"missed": sim.missed_waves, "idle": idle, "alive": alive, "casts": casts, "players": res.players, "avg_level": lv / maxf(1.0, float(res.players.size())), "lvl_at": lvl_at}


func _core_alive(sim: ArenaSim) -> bool:
	return float(sim._entities[ArenaConstants.ENTITY_CORE_TEAM0].hp) > 0.0 and float(sim._entities[ArenaConstants.ENTITY_CORE_TEAM1].hp) > 0.0


func _sum(a: Array) -> float:
	var s: float = 0.0
	for v: Variant in a:
		s += float(v)
	return s


func _avg(a: Array) -> float:
	return _sum(a) / maxf(1.0, float(a.size()))


func _min(a: Array) -> float:
	var m: float = INF
	for v: Variant in a:
		m = minf(m, float(v))
	return m if a.size() > 0 else 0.0


func _max(a: Array) -> float:
	var m: float = -INF
	for v: Variant in a:
		m = maxf(m, float(v))
	return m if a.size() > 0 else 0.0
