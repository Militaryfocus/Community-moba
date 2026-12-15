extends SceneTree
## Authoritative combat telemetry, legacy prefix compatibility, and the actual
## offline 5v5 battlefield/HUD entry point including the results button.

var failures: int = 0


func _initialize() -> void:
	_run.call_deferred()


func _check(ok: bool, label: String) -> void:
	print(("PASS: " if ok else "FAIL: ") + label)
	if not ok:
		failures += 1


func _entity(rows: Array, id: int) -> Dictionary:
	for row: Dictionary in rows:
		if int(row.id) == id:
			return row
	return {}


func _frames(count: int) -> void:
	for i: int in count:
		await physics_frame
		await process_frame


func _amount(events: Array, id: int, is_heal: bool) -> float:
	var tally: float = 0.0
	for e: Dictionary in events:
		if int(e.target) == id and bool(e.heal) == is_heal:
			tally += float(e.amount)
	return tally


func _run() -> void:
	ArenaClientConfig.offline_5v5 = true
	ArenaClientConfig.player_hero = "ratibor"
	var world: Node = (load("res://scenes/client_world.tscn") as PackedScene).instantiate()
	root.add_child(world)
	current_scene = world
	await _frames(18)
	var server: ArenaGameServer = world.get("_local_server") as ArenaGameServer
	var client: ArenaGameClient = world.get("_client") as ArenaGameClient
	var hud: ArenaCombatReadout = world.get("_battle_readout") as ArenaCombatReadout
	if server == null or client == null or hud == null:
		_check(false, "real battle screen wired to 5v5 local server")
		quit(1)
		return
	_check(client.welcomed and client.lineup().size() == 10 and client.snapshots > 0, "real battle screen receives authoritative 5v5 snapshots")
	if "--require-3d" in OS.get_cmdline_user_args():
		var view3d: ArenaBattleView3D = world.get("_view3d") as ArenaBattleView3D
		_check(view3d != null and view3d.camera() != null and not hud._anchors.is_empty(),
			"existing staged 3D map and camera project combat HUD anchors")

	var sim: ArenaSim = server.sim()
	var mine: int = client.entity_id()
	var helper: int = ArenaConstants.ALLY_HERO_IDS[0]
	var enemy: int = ArenaConstants.ENTITY_BOT_HERO
	var mine_state: Dictionary = sim._entities[mine]
	var boss: Dictionary = sim._entities[ArenaConstants.STRAZH_ID]
	_check(int(boss.respawn_tick) == 300 * ArenaConstants.TICK_RATE
		and int(client.last_snapshot().get("guardian_t", -1)) in range(8900, 9001), "Guardian countdown comes from actual 300 s server schedule")
	var sample: Dictionary = sim.get_state_for_team(0)
	var base: Dictionary = sample.duplicate(true)
	base.erase("score")
	var legacy: PackedByteArray = ArenaProtocol.encode_snapshot(base)
	var extended: PackedByteArray = ArenaProtocol.encode_snapshot(sample)
	_check(extended.slice(0, legacy.size()) == legacy and not ArenaProtocol.decode_snapshot(legacy).has("score"),
		"legacy snapshot prefix unchanged")
	_check(ArenaProtocol.decode_snapshot(extended.slice(0, extended.size() - 1)).has("entities"),
		"truncated telemetry is ignored without losing core snapshot")
	sim.debug_place(mine, Vector2(0, -19))
	mine_state.shield = 20.0
	mine_state.shield_until = sim.get_tick() + 120
	sim._apply_cc(mine_state, {"stun_sec": 3.0, "root_sec": 3.0, "slow_sec": 3.0, "taunt_sec": 3.0, "taunt_by": enemy})
	sim.debug_damage(mine, 25.0)
	sim._heal_with_readout(mine_state, 3.0)
	await _frames(8)
	var view: Dictionary = _entity(client.render_entities(), mine)
	_check(int(view.get("level", 0)) > 0 and is_equal_approx(float(view.get("shield", -1.0)), 0.0)
		and float(view.get("stun", 0.0)) > 0.0 and int(view.get("root_t", 0)) > 0 and int(view.get("slow_t", 0)) > 0
		and int(view.get("taunt_t", 0)) > 0, "local predicted pose did not drop authoritative HP, shields, level or control effects")
	_check(_amount(client.last_snapshot().get("combat_events", []), mine, false) >= 25.0
		and _amount(client.last_snapshot().get("combat_events", []), mine, true) >= 3.0, "both authoritative damage and real healing arrived over local transport")
	_check(hud._last_event > 0, "visible event inserted in battle readout")
	sim.debug_place(enemy, Vector2(6.5, 7.2))
	sim._entities[enemy].stun = 10.0
	for id: int in sim._hero_ids:
		if int(sim._entities[id].team) == 0:
			sim.debug_place(id, Vector2(-4.0, -25.0))
	sim.debug_damage(enemy, 12.0)
	await _frames(5)
	var enemy_snap: Dictionary = sim.get_state_for_team(0)
	_check(_entity(enemy_snap.entities, enemy).is_empty() and _amount(enemy_snap.combat_events, enemy, false) == 0.0, "concealed hero and damage event both absent for enemies")
	var hidden_ids: Array[int] = []
	for event: Dictionary in sim.get_state_for_team(1).combat_events:
		if int(event.target) == enemy and not bool(event.heal):
			hidden_ids.append(int(event.seq))
	sim.debug_place(enemy, Vector2(0.0, -11.0))
	await _frames(4)
	var leaked: bool = false
	for event: Dictionary in sim.get_state_for_team(0).combat_events:
		leaked = leaked or hidden_ids.has(int(event.seq))
	_check(not hidden_ids.is_empty() and not leaked, "later reveal does not leak earlier hidden event")
	# dev11: хвосты TLV — неизвестный хвост перед боевым не выключает табло и события.
	var unknown_tail := PackedByteArray([0x7f, 2, 0, 9, 9])
	var with_unknown: PackedByteArray = legacy + unknown_tail + extended.slice(legacy.size())
	_check(ArenaProtocol.decode_snapshot(with_unknown).has("score"), "unknown TLV tail before readout is skipped")
	_check(ArenaProtocol.decode_snapshot(extended + unknown_tail).has("score"), "unknown TLV tail after readout is skipped")
	# dev11: реген фонтана не пишет событий (раньше «+0.7» каждый снимок) и события живут ≤ 8 тиков.
	var fountain: Vector2 = sim._own_core_pos(int(mine_state.team))
	sim.debug_place(mine, fountain)
	mine_state.hp = float(mine_state.hp_max) * 0.5
	var hp_before: float = float(mine_state.hp)
	var seq_before: int = sim._readout_seq
	await _frames(12)
	var regen_events: float = 0.0
	for e: Dictionary in sim._readout_events:
		if int(e.seq) > seq_before and int(e.target) == mine and bool(e.heal):
			regen_events += float(e.amount)
	_check(float(mine_state.hp) > hp_before and regen_events == 0.0, "fountain regen heals without flooding combat events")
	var fresh_only: bool = true
	for e: Dictionary in sim._readout_events:
		fresh_only = fresh_only and sim._tick - int(e.tick) <= ArenaSim.READOUT_RETENTION_TICKS
	_check(fresh_only and ArenaSim.READOUT_RETENTION_TICKS <= 10, "combat events resent for at most ~10 ticks")
	_check(ArenaCombatReadout.clock_text(90) == "0:03" and ArenaCombatReadout.clock_text(91) == "0:04", "countdown does not gain a second on exact seconds")
	# Ревью #43: прицельное целевое умение не молчит, если враг сбоку или сзади.
	var enemy_state: Dictionary = sim._entities[enemy]
	sim.debug_place(mine, Vector2(0.0, 0.0))
	sim.debug_place(enemy, Vector2(0.0, -3.0))
	var behind: Dictionary = sim._aimed_hero(mine_state, 50.0, Vector2(0.0, 1.0))
	var side: Dictionary = sim._aimed_hero(mine_state, 50.0, Vector2.RIGHT)
	_check(not behind.is_empty() and not side.is_empty() and bool(enemy_state.alive), "aimed target skill falls back to enemy beside or behind the aim")
	var quake: Dictionary = {"kind": "aoe", "range": 1.0, "place_frac": 0.0}
	var placed: Dictionary = {"kind": "aoe", "range": 10.0, "place_frac": 0.6}
	_check(ArenaSim.aoe_place_frac(quake, Vector2.RIGHT, true) == 0.0 and is_equal_approx(ArenaSim.aoe_place_frac(placed, Vector2.RIGHT * 0.5, true), 0.5)
		and is_equal_approx(ArenaSim.aoe_place_frac(placed, Vector2.ZERO, false), 0.6), "self-centred zone ignores client aimed flag")
	sim.debug_damage(enemy, 15.0, helper)
	sim.debug_damage(enemy, 20000.0, mine)
	sim.debug_damage(mine, 20000.0, enemy)
	await _frames(10)
	var latest: Dictionary = client.last_snapshot()
	_check(int((latest.get("score", [0, 0]) as Array)[0]) >= 1 and int(_entity(latest.entities, helper).get("assists", 0)) == 1, "team score and actual assist reach client")
	var dead: Dictionary = _entity(latest.entities, mine)
	_check(not bool(dead.get("alive", true)) and int(dead.get("respawn_t", 0)) > 0 and not bool(hud._me.get("alive", true)), "death screen uses server respawn countdown")
	var final: Dictionary = sim.get_result()
	var roundtrip: Dictionary = ArenaProtocol.decode_result(ArenaProtocol.encode_result(final))
	_check(roundtrip.players.size() == 10 and int(_entity(roundtrip.players, helper).get("assists", 0)) == 1, "result preserves every hero and K/D/A")
	sim._finish(ArenaConstants.TEAM_PLAYER)
	await _frames(10)
	_check(hud._terminal and hud._result_panel != null, "real offline result opens score panel")
	var menu: Node = null
	if hud._result_panel != null:
		var buttons: Array[Node] = hud._result_panel.find_children("*", "Button", true, false)
		if not buttons.is_empty():
			menu = buttons[0]
	var menu_found: bool = menu != null
	if menu_found:
		(menu as Button).pressed.emit()
	await _frames(6)
	_check(menu_found and current_scene != null and current_scene.scene_file_path == "res://scenes/boot.tscn", "results button returns to menu")
	print("COMBAT READOUT %s" % ("PASS" if failures == 0 else "FAIL"))
	quit(0 if failures == 0 else 1)
