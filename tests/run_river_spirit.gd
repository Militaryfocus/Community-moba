extends SceneTree

var checks: int = 0
var failed: int = 0

func _initialize() -> void:
	_run.call_deferred()

func _check(ok: bool, label: String) -> void:
	checks += 1
	print(("PASS: " if ok else "FAIL: ") + label)
	if not ok:
		failed += 1

func _json(which: String) -> Dictionary:
	return JSON.parse_string(FileAccess.get_file_as_string("res://data/balance/%s.json" % which))

func _row(state: Dictionary, id: int) -> Dictionary:
	for item: Dictionary in state.entities:
		if int(item.id) == id:
			return item
	return {}

func _run() -> void:
	var server := ArenaGameServer.new()
	server.configure(null, {"mode": "5v5", "player_hero": "ratibor", "seed": 100, "local": true})
	server._start_match()
	var sim: ArenaSim = server.sim()
	var config: Dictionary = _json("river_spirit")
	var match_times: Array[int] = [120, 270, 420, 480]
	var sched: Array[int] = []
	for sec: int in match_times:
		sched.append(ArenaRiverSpirit.ticks(sec))
	_check(sim.river_spirit.schedule == sched, "schedule is 2:00, 4:30, 7:00 and final 8:00")
	var sites: Array[Vector2] = sim.river_spirit.sites
	var notice: int = ArenaRiverSpirit.ticks(float(config.bot.approach_notice_sec))
	_check(not sim.river_spirit.next_position(sched[0] - notice - 1, float(config.bot.approach_notice_sec)).is_finite()
		and sim.river_spirit.next_position(sched[0] - notice, float(config.bot.approach_notice_sec)) == sites[0],
		"both teams can use only the last seconds of the public timing to approach the same bank")

	var map_cfg: Dictionary = _json("map")
	_check(sites.size() == 2 and sites[0].is_equal_approx(-sites[1]), "two mirrored river-bank sites")
	var separated: bool = true
	for site: Vector2 in sites:
		separated = separated and absf(site.x) + float(config.body_radius) < float(map_cfg.half_width) \
			and site.length() > float(map_cfg.strazh.lair_radius) + float(config.body_radius) \
			and ArenaSidePaths.path_at(sim.side_paths(), site).is_empty()
	_check(separated, "outside the Guardian lair and side paths, within playable shore")
	var spirit: int = ArenaConstants.RIVER_SPIRIT_ID
	var player: int = ArenaConstants.ENTITY_PLAYER_HERO
	var enemy: int = ArenaConstants.ENTITY_BOT_HERO
	var ally: int = ArenaConstants.ALLY_HERO_IDS[0]
	var far_ally: int = ArenaConstants.ALLY_HERO_IDS[1]
	var dead_ally: int = ArenaConstants.ALLY_HERO_IDS[2]
	var enemy_ally: int = ArenaConstants.FOE_HERO_IDS[0]
	sim._tick = sched[0] - 2
	sim.tick([])
	_check(_row(sim.get_state(), spirit).is_empty(), "does not spawn a tick early")
	sim.tick([])
	var first: Vector2 = sim.get_entity_view(spirit).pos
	_check(first.is_equal_approx(sites[0]), "first Spirit spawns on the seeded bank")
	var brush: Vector2 = Vector2(-12.35, -8.0)
	sim.debug_place(player, brush)
	sim.debug_damage(spirit, 10.0, player)
	var visible_enemy: Dictionary = sim.get_state_for_team(1)
	var payload: Dictionary = ArenaProtocol.decode_snapshot(ArenaProtocol.encode_snapshot(visible_enemy))
	var wire_spirit: Dictionary = _row(payload, spirit)
	_check(not wire_spirit.is_empty() and bool(wire_spirit.alive) and int(wire_spirit.kind) == ArenaConstants.KIND_RIVER_SPIRIT,
		"normal arena-0.7.0 snapshot framing carries the neutral marker")
	_check(float(wire_spirit.stun) > 0.0 and int(wire_spirit.target) == 0 and _row(payload, player).is_empty(),
		"both teams can see blinking without exposing the concealed attacker")
	sim.debug_place(player, first + Vector2(0, -2))
	sim.debug_place(ally, first + Vector2(0, -4))
	sim.debug_place(enemy, first + Vector2(0, 3))
	sim.debug_place(enemy_ally, first + Vector2(0, 5))
	sim.debug_place(far_ally, Vector2(0, -25))
	sim._entities[dead_ally].alive = false
	sim._entities[dead_ally].hp = 0.0
	sim._entities[dead_ally].respawn_tick = sched[1]
	var hp: float = float(sim.get_entity_view(player).hp)
	sim._tick_river_spirit()
	_check(float(sim.get_entity_view(player).hp) < hp and Vector2(sim.get_entity_view(spirit).pos) == first,
		"retaliates without following or turning toward the attacker")
	_check(sim.river_spirit.contested_count == 1, "one contested appearance once two heroes of each team approach")
	sim._tick_river_spirit()
	_check(sim.river_spirit.contested_count == 1, "contest counter cannot double count a spawn")
	var team: Array[int] = [player, ally, far_ally, dead_ally, enemy]
	var before: Array[float] = []
	for id: int in team:
		before.append(sim.hero_xp(id))
	sim._entities[player].shield = 200.0
	sim._entities[player].shield_until = sim.get_tick() + 1
	sim.debug_damage(spirit, 100000.0, ally)
	sim.debug_damage(spirit, 100000.0, enemy)
	sim._tick_river_spirit()
	_check(sim.river_spirit.kills == [1, 0], "only the lethal hit awards the team")
	var xp: float = float(config.reward_xp)
	_check(is_equal_approx(sim.hero_xp(player) - before[0], xp) and is_equal_approx(sim.hero_xp(ally) - before[1], xp) \
		and is_equal_approx(sim.hero_xp(far_ally) - before[2], xp), "all living teammates get XP, even away from the Spirit")
	_check(is_equal_approx(sim.hero_xp(dead_ally), before[3]) and is_equal_approx(sim.hero_xp(enemy), before[4]), "dead teammate and opponent get no XP")
	_check(is_equal_approx(sim.shield_of(ally), float(config.shield)) and sim.shield_of(far_ally) == 0.0 and sim.shield_of(enemy) == 0.0,
		"shield belongs only to nearby living winners")
	_check(is_equal_approx(sim.shield_of(player), 200.0), "existing strongest skill shield is not replaced or stacked")
	var hp_before: float = float(sim.get_entity_view(player).hp)
	sim.debug_damage(player, 20.0)
	_check(is_equal_approx(sim.shield_of(player), 180.0) and is_equal_approx(float(sim.get_entity_view(player).hp), hp_before),
		"overlapping shields both spend the same absorbed damage")
	sim._tick += 1
	_check(is_equal_approx(sim.shield_of(player), float(config.shield) - 20.0), "original river duration survives expiration of a skill shield")
	sim._tick += ArenaRiverSpirit.ticks(float(config.shield_sec)) - 2
	_check(sim.shield_of(ally) > 0.0, "shield remains up just before eight seconds")
	sim._tick += 1
	_check(sim.shield_of(ally) == 0.0, "shield expires at eight seconds")
	for index: int in range(1, sched.size()):
		sim._tick = sched[index] - 1
		sim.tick([])
		var view: Dictionary = sim.get_entity_view(spirit)
		_check(bool(view.alive) and Vector2(view.pos).is_equal_approx(sites[index % 2]), "scheduled bank %s without duplicate row" % index)
		if index == 1:
			var spot: Vector2 = view.pos
			var before_contests: int = sim.river_spirit.contested_count
			for member: int in [player, ally, enemy, enemy_ally]:
				sim.debug_place(member, spot + Vector2(0, 2.0))
			sim._tick_river_spirit()
			_check(sim.river_spirit.contested_count == before_contests + 1 and float(_row(sim.get_state(), spirit).stun) == 0.0,
				"presence of two living heroes per team counts without requiring a hit")

	_check(sim.river_spirit.kills == [1, 0], "an unclaimed Spirit replaced at next time grants nothing")
	sim._tick += ArenaRiverSpirit.ticks(150.0)
	sim._spawn_river_spirit_if_due()
	_check(sim.river_spirit.next == 4 and Vector2(sim.get_entity_view(spirit).pos).is_equal_approx(sites[1]), "no new spawn after 8:00")
	for id: int in sim.hero_ids():
		sim.debug_place(id, Vector2(0.0, -25.0 if int(sim.get_entity_view(id).team) == 0 else 25.0))
	sim.debug_place(player, sites[1] + Vector2(0, -1.6))
	sim._entities[player].attack_cd = 0.0
	sim.tick([{"id": player, "move": Vector2.ZERO, "attack": true}])
	_check(int(sim._entities[spirit].last_hit_by) == player and float(sim.get_entity_view(spirit).hp) < float(config.hp),
		"normal input and autoattack target an unclaimed Spirit")

	var duel := ArenaGameServer.new()
	duel.configure(null, {"mode": "1v1", "seed": 100, "local": true})
	duel._start_match()
	_check(duel.sim().river_spirit.schedule.is_empty(), "no Spirit in duel mode")
	duel.free()
	server.free()
	await _review_regressions()
	print("RIVER_SPIRIT %d/%d" % [checks - failed, checks])
	quit(0 if failed == 0 else 1)


func _review_regressions() -> void:
	var local_client := ArenaNet.new()
	var local_server := ArenaNet.new()
	var server := ArenaGameServer.new()
	root.add_child(local_client)
	root.add_child(local_server)
	server.configure(local_server, {"mode": "5v5", "player_hero": "ratibor", "seed": 100, "local": true, "require_ticket": false})
	local_server.server_logic = server
	var client := ArenaGameClient.new()
	client.attach(local_client)
	client.connect_local(local_server)
	for _i: int in 8:
		if client.welcomed:
			break
		await process_frame
	var sim: ArenaSim = server.sim()
	var human: int = ArenaConstants.ENTITY_PLAYER_HERO
	var first_bot: int = ArenaConstants.ALLY_HERO_IDS[0]
	var second_bot: int = ArenaConstants.ALLY_HERO_IDS[1]
	var third_bot: int = ArenaConstants.ALLY_HERO_IDS[2]
	var connected: bool = client.welcomed and sim != null and server._humans.size() == 1 and server._bot_ids.size() == 9
	_check(connected and not server._bot_ids.has(human), "real local handshake registers one human and nine bots")
	if not connected:
		server.free()
		local_client.free()
		local_server.free()
		return
	var cfg: Dictionary = _json("river_spirit")
	var spirit: int = ArenaConstants.RIVER_SPIRIT_ID
	sim._tick = sim.river_spirit.schedule[0]
	sim._spawn_river_spirit_if_due()
	var goal: Vector2 = sim.get_entity_view(spirit).pos
	for id: int in sim.hero_ids():
		sim.debug_place(id, Vector2(0, -25 if int(sim.get_entity_view(id).team) == 0 else 25))
	sim.debug_place(human, goal + Vector2(0, -0.5))
	sim.debug_place(first_bot, goal + Vector2(0, -2.0))
	sim.debug_place(second_bot, goal + Vector2(0, -3.0))
	sim.debug_place(third_bot, goal + Vector2(0, -4.0))
	var brain: ArenaBotAI = server.brain()
	brain._team_view(sim, 0) # инициализировать память нового матча до тестовой брони
	brain._side_orders[first_bot] = {"team": 0, "retreat": false}
	_check(brain.side_path_reservations(0) == 1, "fixture starts with a reserved forest slot")
	server._bot_input_for(first_bot)
	server._bot_input_for(second_bot)
	server._bot_input_for(third_bot)
	_check(brain.last_branch.get(first_bot) == "river_spirit" and brain.last_branch.get(second_bot) == "river_spirit" 		and brain.last_branch.get(third_bot) != "river_spirit", "human closest to the Spirit does not occupy either bot slot")
	_check(brain.side_path_reservations(0) == 0 and not brain._side_orders.has(first_bot)
		and int(brain._side_ready_at.get(first_bot, 0)) > sim.get_tick(),
		"river takeover releases the route and cannot resume its stale waypoint")

	# Existing damage events are queued by the normal combat readout on the last
	# even and odd ticks of this life, before the schedule replaces the same ID.
	sim._tick = sim.river_spirit.schedule[1] - 2
	sim.debug_damage(spirit, 31.0, human)
	sim._flush_readout()
	sim._tick += 1
	sim.debug_damage(spirit, 43.0, human)
	sim._record_readout(sim._entities[human], 7.0, false)
	var old: Dictionary = _row(sim.get_state(), spirit)
	_check(int(old.level) == 1 and bool(old.alive), "first life is still alive as its bank changes")
	_check(_has_damage_for(sim._readout_events, spirit) and _has_damage_for(sim._readout_pending.values(), spirit),
		"old Spirit has retained and pending damage before the swap")
	sim._tick += 1
	sim._spawn_river_spirit_if_due()
	var next: Dictionary = _row(sim.get_state(), spirit)
	_check(int(next.level) == 2 and int(next.id) == int(old.id) and Vector2(next.pos) != Vector2(old.pos)
		and is_equal_approx(float(next.hp), float(cfg.hp)), "next bank starts a new full-health life with the same wire ID")
	_check(not _has_damage_for(sim._readout_events, spirit) and not _has_damage_for(sim._readout_pending.values(), spirit)
		and _has_damage_for(sim._readout_pending.values(), human), "only previous-life readout is erased")
	sim.debug_damage(spirit, 12.0, human)
	sim._flush_readout()
	var new_readout: Array[Dictionary] = []
	for row: Dictionary in sim._readout_events:
		if int(row.target) == spirit:
			new_readout.append(row)
	_check(new_readout.size() == 1 and float(new_readout[0].amount) < 31.0, "new readout contains only the new attack")

	var node := Node3D.new()
	_check(ArenaBattleView3D._refresh_river_life(node, old) and not ArenaBattleView3D._refresh_river_life(node, old)
		and ArenaBattleView3D._refresh_river_life(node, next), "reused 3D actor resets transform and HP exactly once per life")
	var same_position: Dictionary = next.duplicate()
	same_position.pos = old.pos
	_check(not client._same_body(old, same_position), "snapshot interpolation never blends separate lives even when positions coincide")
	node.free()
	server.free()
	local_client.free()
	local_server.free()


func _has_damage_for(events: Array, id: int) -> bool:
	for event: Dictionary in events:
		if int(event.target) == id:
			return true
	return false
