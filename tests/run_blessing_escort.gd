extends SceneTree

var _checks: int = 0
var _failures: int = 0

func _initialize() -> void:
	var server := ArenaGameServer.new()
	server.configure(null, {"mode": "5v5", "local": true, "seed": 100})
	server._start_match()
	var sim := server.sim()
	var cfg: Dictionary = server._cfg_bot
	var blue: Array[int] = []
	for id: int in sim.hero_ids():
		var own: bool = int(sim.get_entity_view(id).team) == ArenaConstants.TEAM_PLAYER
		if own and server._bot_ids.has(id):
			blue.append(id)
		sim.debug_place(id, Vector2(-5.0, -9.0) if own else Vector2(12.0, 27.0))
	for i: int in blue.size():
		sim.debug_place(blue[i], Vector2(-5.0, -9.0 - i))
	var actual := ArenaBotAI.new()
	_decide(actual, sim, cfg, server._bot_ids, blue[0])
	_check(actual.last_branch.get(blue[0]) != "blessing_escort", "ordinary behavior before blessing")
	var lane_x: float = float(sim.blessing_lanes()[0])
	sim.blessing.grant(ArenaConstants.TEAM_PLAYER, sim.get_tick(), 0, true)
	_check(sim.get_state_for_team(ArenaConstants.TEAM_PLAYER, false).own_blessing.is_empty(), "pending allied selection is not escortable")
	sim.blessing.grant(ArenaConstants.TEAM_PLAYER, sim.get_tick(), 0, false)
	_check(sim.get_state_for_team(ArenaConstants.TEAM_BOT, false).own_blessing.is_empty(), "opponent does not receive allied order")
	_check(float(sim.get_state_for_team(ArenaConstants.TEAM_PLAYER, false).own_blessing.lane_x) == lane_x, "own row known")
	var none := ArenaBotAI.new()
	_decide(none, sim, cfg, server._bot_ids, blue[0])
	_check(none.last_branch.get(blue[0]) != "blessing_escort", "no route assignment without live blessed wave")
	var rally_slot := blue[0]
	var saved_tick := sim.get_tick()
	sim._tick = roundi(4.0 / ArenaConstants.TICK_DT)
	var rally := ArenaBotAI.new()
	var approach := _decide(rally, sim, cfg, server._bot_ids, rally_slot)
	_check(rally.last_branch.get(rally_slot) == "blessing_rally" and Vector2(approach.move).y > 0.0,
		"available bot approaches meeting point before the first allied wave")
	var without_rally: Dictionary = cfg.duplicate(true)
	without_rally.blessing_escort.rally_enabled = false
	var ordinary := ArenaBotAI.new()
	_decide(ordinary, sim, without_rally, server._bot_ids, rally_slot)
	_check(ordinary.last_branch.get(rally_slot) != "blessing_rally", "rally feature flag preserves ordinary decision")
	sim._tick = saved_tick
	sim.debug_spawn_creep(ArenaConstants.TEAM_PLAYER, Vector2(-lane_x, -1.0))
	var w := sim.debug_spawn_creep(ArenaConstants.TEAM_PLAYER, Vector2(lane_x, -3.0))
	sim._mark_blessed(sim._entities[w], true, int(sim.blessing.status(ArenaConstants.TEAM_PLAYER).serial))
	var escort_count := 0
	var fresh := ArenaBotAI.new()
	for id: int in blue:
		var action := _decide(fresh, sim, cfg, server._bot_ids, id)
		if fresh.last_branch.get(id) == "blessing_escort":
			escort_count += 1
			_check(Vector2(action.move).y > 0.0, "escort moves toward allied banner")
	_check(escort_count == 3 and fresh.blessing_escort_bot_ticks() == 3, "three real bots only and exact counter")
	var alternate := ArenaBotAI.new()
	alternate._team_view(sim, ArenaConstants.TEAM_PLAYER)
	alternate._store_signal_order(blue[0], ArenaBotAI.SIGNAL_ATTACK, Vector2(-4.0, -6.0), sim.get_tick(), 10.0)
	var filled := 0
	for id: int in blue:
		_decide(alternate, sim, cfg, server._bot_ids, id)
		if alternate.last_branch.get(id) == "blessing_escort":
			filled += 1
	_check(alternate.last_branch.get(blue[0]) == "team_signal" and filled == 3
		and alternate.last_branch.get(blue[3]) == "blessing_escort", "available fourth bot fills the skipped nearest bot's slot")
	for cap: int in [0, 1]:
		var capped_cfg: Dictionary = cfg.duplicate(true)
		capped_cfg.blessing_escort.escort_bots = cap
		var capped := ArenaBotAI.new()
		for id: int in blue:
			_decide(capped, sim, capped_cfg, server._bot_ids, id)
		_check(capped.blessing_escort_bot_ticks() == cap, "configured escort cap %d is honored" % cap)
	_check(fresh._escort_guards.has(ArenaConstants.TEAM_PLAYER)
		and fresh._escort_guards[ArenaConstants.TEAM_PLAYER].is_empty(), "cache records an empty guard plan")
	var man := ArenaConstants.ENTITY_PLAYER_HERO
	_decide(fresh, sim, cfg, server._bot_ids, man)
	_check(fresh.last_branch.get(man) != "blessing_escort", "do not assign player")
	var e: Dictionary = sim._entities[blue[0]]
	e.hp = 0.1 * float(e.hp_max)
	var escape := ArenaBotAI.new()
	_decide(escape, sim, cfg, server._bot_ids, blue[0])
	_check(escape.last_branch.get(blue[0]) == "retreat", "emergency retreat beats escort")
	e.hp = e.hp_max
	var off: Dictionary = cfg.duplicate(true)
	off.blessing_escort.enabled = false
	var no_feature := ArenaBotAI.new()
	var output := _decide(no_feature, sim, off, server._bot_ids, blue[0])
	off.erase("blessing_escort")
	_check(output == _decide(ArenaBotAI.new(), sim, off, server._bot_ids, blue[0]), "disabled flag preserves ordinary input")
	var own_tower: Dictionary = {}
	var enemy: int
	for id: int in sim.hero_ids():
		if int(sim.get_entity_view(id).team) == ArenaConstants.TEAM_BOT:
			enemy = id
			break
	for tower: Dictionary in sim.get_state_for_team(ArenaConstants.TEAM_PLAYER, false).entities:
		if int(tower.team) == ArenaConstants.TEAM_PLAYER and int(tower.kind) == ArenaConstants.KIND_TOWER and signf(Vector2(tower.pos).x) != signf(lane_x):
			if own_tower.is_empty() or Vector2(tower.pos).distance_to(Vector2(e.pos)) < Vector2(own_tower.pos).distance_to(Vector2(e.pos)):
				own_tower = tower
	sim.debug_place(enemy, Vector2(own_tower.pos) + Vector2(1.0, 0.0))
	var defense := ArenaBotAI.new()
	_decide(defense, sim, cfg, server._bot_ids, blue[0])
	_check(defense.last_branch.get(blue[0]) != "blessing_escort", "threatened opposite tower retains a defender")
	var two: Array[Dictionary] = [sim.get_entity_view(blue[0]), sim.get_entity_view(blue[1])]
	two[0].pos = Vector2(-5.0, 16.0)
	two[1].pos = Vector2(-5.0, 20.0)
	var goal: Vector2 = own_tower.pos
	var reserved := ArenaBotAI._escort_guard({"lane_x": lane_x}, cfg.blessing_escort, cfg, server._bot_ids,
		two, [sim.get_entity_view(enemy)], [own_tower], {}, float(cfg.tower_range))
	_check(int(reserved.get("id", -1)) == blue[0] and Vector2(reserved.pos) == goal, "reserve a guard even with only two distant allied bots")
	_check(ArenaBotAI._escort_guard({"lane_x": lane_x}, cfg.blessing_escort, cfg, server._bot_ids,
		two, [], [own_tower], {}, float(cfg.tower_range)).is_empty(), "no unseen threat can reserve a guard")
	var core_id := ArenaConstants.ENTITY_CORE_TEAM0
	var old_positions: Array[Vector2] = []
	for i: int in blue.size():
		old_positions.append(sim.get_entity_view(blue[i]).pos)
		sim.debug_place(blue[i], Vector2(-5.0, 5.0 + i))
	var core_pos: Vector2 = sim.get_entity_view(core_id).pos
	sim.debug_place(enemy, core_pos + Vector2(1.0, 1.0))
	var harried_guard := ArenaBotAI.new()
	harried_guard._team_view(sim, ArenaConstants.TEAM_PLAYER)
	harried_guard._store_signal_order(blue[0], ArenaBotAI.SIGNAL_ATTACK, Vector2(-5.0, 17.0), sim.get_tick(), 10.0)
	var guard_move := _decide(harried_guard, sim, cfg, server._bot_ids, blue[0])
	_check(harried_guard.last_branch.get(blue[0]) == "blessing_defend" and Vector2(guard_move.move).y < 0.0,
		"reserved guard moves toward the threatened core instead of a queued attack detour")
	for i: int in blue.size():
		sim.debug_place(blue[i], old_positions[i])
	sim.debug_place(enemy, Vector2(12.0, 27.0))
	var gate: Dictionary = {}
	for tower: Dictionary in sim.get_state_for_team(ArenaConstants.TEAM_PLAYER, false).entities:
		if int(tower.team) == ArenaConstants.TEAM_BOT and int(tower.kind) == ArenaConstants.KIND_TOWER \
				and not sim.is_protected_id(int(tower.id)) and signf(Vector2(tower.pos).x) == signf(lane_x):
			gate = tower
			break
	var gate_pos: Vector2 = gate.pos
	var gate_id: int = int(gate.id)
	var striker := blue[0]
	var hero_cfg := sim.hero_cfg_of(striker)
	var reach := float(hero_cfg.attack_range) + sim.body_radius_of(gate_id)
	sim.debug_place(w, gate_pos - Vector2(0, 1.8))
	sim.debug_place(striker, gate_pos - Vector2(0, reach + 0.3))
	# Keep the far enemy and other allies away, and check the server recorded
	# an actual hero basic shot, not just tower HP loss from the banner.
	var siege := ArenaBotAI.new()
	var struck: bool = false
	for i: int in 60:
		var action := _decide(siege, sim, cfg, server._bot_ids, striker)
		action["id"] = striker
		sim.tick([action])
		if int(e.get("shot_target", 0)) == gate_id:
			struck = true
			break
	_check(struck and siege.blessing_escort_bot_ticks() > 0, "escort enters covered reach and lands an authoritative tower shot")
	for tower: Dictionary in sim.get_state_for_team(ArenaConstants.TEAM_PLAYER, false).entities:
		if int(tower.team) == ArenaConstants.TEAM_BOT and int(tower.kind) == ArenaConstants.KIND_TOWER and signf(Vector2(tower.pos).x) == signf(lane_x):
			sim._entities[int(tower.id)].alive = false
	var no_target := ArenaBotAI.new()
	_decide(no_target, sim, cfg, server._bot_ids, striker)
	_check(no_target.last_branch.get(striker) != "blessing_escort", "cleared selected row does not redirect escort to the other row")
	server.free()
	print("BLESSING ESCORT %d/%d" % [_checks - _failures, _checks])
	quit(0 if _failures == 0 else 1)

func _decide(brain: ArenaBotAI, sim: ArenaSim, cfg: Dictionary, bots: Array[int], id: int) -> Dictionary:
	return brain.decide(sim, id, cfg, sim.hero_cfg_of(id), bots)

func _check(ok: bool, label: String) -> void:
	_checks += 1
	if not ok:
		_failures += 1
	print(("PASS: " if ok else "FAIL: ") + label)
