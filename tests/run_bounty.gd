extends SceneTree

const MINE: int = ArenaConstants.ENTITY_PLAYER_HERO
const FOE: int = ArenaConstants.ENTITY_BOT_HERO
var checks: int = 0
var failures: int = 0


func _initialize() -> void:
	_run.call_deferred()


func _check(ok: bool, label: String) -> void:
	checks += 1
	failures += 0 if ok else 1
	print(("PASS: " if ok else "FAIL: ") + label)


func _row(snap: Dictionary, id: int) -> Dictionary:
	for row: Dictionary in snap.entities:
		if int(row.id) == id:
			return row
	return {}


func _wire(sim: ArenaSim, team: int) -> Dictionary:
	return ArenaProtocol.decode_snapshot(ArenaProtocol.encode_snapshot(sim.get_state_for_team(team)))


func _run() -> void:
	var server := ArenaGameServer.new()
	server.configure(null, {"mode": "5v5", "player_hero": "ratibor", "seed": 100, "local": true})
	server._start_match()
	var sim: ArenaSim = server.sim()
	var helper: int = 0
	for id: int in sim.hero_ids():
		if id != MINE and int(sim._entities[id].team) == 0:
			helper = id
			break
	# Drive credited kills through the authoritative death path rather than seeding
	# the streak under test; advance only the victims' respawn eligibility.
	for i: int in 3:
		sim.debug_damage(MINE, 1000000.0, FOE)
		sim._tick_deaths_and_respawns()
		if i == 1:
			_check(not sim.is_wanted(FOE), "two kills do not mark a hero wanted")
		sim._entities[MINE].respawn_tick = sim.get_tick()
		sim._tick_deaths_and_respawns()
	_check(sim.is_wanted(FOE) and is_equal_approx(sim._bounty_multiplier(FOE, 0), 1.25), "three kills mark the hero and award x1.25")
	# Reset levels and experience from the setup kills to isolate comeback math.
	for id: int in sim.hero_ids():
		sim._entities[id].level = 1
		sim._entities[id].xp = 0.0
	sim._sound_streak[FOE] = 8
	_check(is_equal_approx(sim._bounty_multiplier(FOE, 0), 2.0), "streak multiplier is capped at x2")
	for id: int in sim.hero_ids():
		sim.debug_place(id, Vector2(0, -23.0 if int(sim._entities[id].team) == 0 else 23.0))
	sim.debug_place(FOE, Vector2(6.5, 7.2))
	_check(_row(_wire(sim, 0), FOE).is_empty() and bool(_row(_wire(sim, 1), FOE).get("wanted", false)), "wanted flag follows team visibility into a brush")
	sim.debug_place(FOE, Vector2(0, 0))
	_check(bool(_row(_wire(sim, 0), FOE).get("wanted", false)), "visible wanted hero survives snapshot round trip")
	var hud := ArenaCombatReadout.new()
	var project: Callable = func(_at: Vector2, _hero: bool) -> Vector2: return Vector2.ZERO
	hud.refresh(_wire(sim, 0), [], MINE, project, 0.0)
	_check(hud._wanted.has(FOE), "visible authoritative snapshot supplies the marker")
	sim.debug_place(FOE, Vector2(6.5, 7.2))
	hud.refresh(_wire(sim, 0), [], MINE, project, 0.0)
	_check(not hud._wanted.has(FOE), "a new snapshot clears the marker even before the next tick")
	hud.free()
	sim.debug_place(FOE, Vector2(0, 0))
	sim.debug_give_xp(FOE, sim.xp_for_level(2))
	_check(is_equal_approx(sim._bounty_multiplier(MINE, 0), 1.0), "one level behind does not activate comeback")
	sim.debug_give_xp(FOE, sim.xp_for_level(3))
	_check(is_equal_approx(sim._bounty_multiplier(MINE, 0), 1.05), "two levels behind activate team comeback independently")
	_check(is_equal_approx(sim._bounty_multiplier(FOE, 0), 2.10), "team comeback and capped streak multiply")
	var expected: float = sim.kill_bounty_xp(sim._entities[FOE], sim._entities[MINE]) * 2.10
	var helper_xp: float = sim.hero_xp(helper)
	var mine_xp: float = sim.hero_xp(MINE)
	sim.debug_damage(FOE, 1.0, helper)
	sim.debug_damage(FOE, 1000000.0, MINE)
	sim._tick_deaths_and_respawns()
	_check(is_equal_approx(sim.hero_xp(MINE) - mine_xp, expected) and is_equal_approx(sim.hero_xp(helper) - helper_xp, expected * float(sim._prog.xp_assist_frac)), "killer and assists receive normal shares of boosted authoritative XP")
	_check(not sim.is_wanted(FOE) and sim.ended_bounties == 1, "death clears the streak and counts it once")
	var notice: Dictionary = _wire(sim, 0)
	_check(notice.bounty_events.size() == 1 and int(notice.bounty_events[0].victim) == FOE and notice.bounty_events[0].size() == 2, "death notice has victim and sequence but no killer or position")
	var old: Dictionary = ArenaProtocol.decode_snapshot(ArenaProtocol.encode_snapshot({"tick": 1}))
	_check(old.tick == 1 and not old.has("bounty_events"), "legacy snapshot without bounty TLV is unchanged")
	var raw: PackedByteArray = ArenaProtocol.encode_snapshot(sim.get_state_for_team(0))
	var partial: Dictionary = ArenaProtocol.decode_snapshot(raw.slice(0, -1))
	_check(partial.has("entities") and not partial.has("bounty_events") and partial.has("sound_events"), "truncated bounty tail cannot corrupt base data or earlier optional fields")
	sim._sound_streak[helper] = 3
	sim.debug_damage(helper, 1000000.0)
	sim._tick_deaths_and_respawns()
	_check(not sim.is_wanted(helper) and sim.ended_bounties == 1, "environmental death resets wanted status without awarding another bounty")
	# Intended: a kill landing after the killer died still credits XP/KDA, but a dead
	# hero cannot build a surviving streak and respawn already "wanted".
	_check(not bool(sim._entities[FOE].alive), "setup: bounty victim is still dead")
	var posthumous_xp: float = sim.hero_xp(FOE)
	sim.debug_damage(MINE, 1000000.0, FOE)
	sim._tick_deaths_and_respawns()
	_check(sim.hero_xp(FOE) > posthumous_xp, "posthumous kill still credits killer XP")
	_check(not bool(sim._entities[MINE].alive) and sim._sound_streak.get(FOE, 0) == 0 and not sim.is_wanted(FOE), "posthumous kill does not start a streak")
	server.free()
	print("BOUNTY %d/%d" % [checks - failures, checks])
	quit(0 if failures == 0 else 1)
