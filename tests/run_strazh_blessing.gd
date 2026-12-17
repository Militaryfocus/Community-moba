extends SceneTree

var _bad: int = 0
var _total: int = 0


func _initialize() -> void:
	var cfg: Dictionary = JSON.parse_string(FileAccess.get_file_as_string("res://data/balance/strazh.json"))
	var rules := ArenaStrazhBlessing.new()
	rules.configure(cfg)
	var now: int = 300 * ArenaConstants.TICK_RATE
	var deadline: int = now + 8 * ArenaConstants.TICK_RATE
	rules.grant(0, now, 0, true)
	_check(rules.consume_wave(0).is_empty(), "pending choice does not consume a wave")
	_check(not rules.choose(1, now, 0, 2), "other team cannot spend the reward")
	_check(not rules.choose(0, now, 2, 2), "invalid route rejected")
	_check(rules.choose(0, deadline - 1, 1, 2), "valid choice received before deadline")
	_check(not rules.choose(0, deadline - 1, 0, 2), "choice cannot be overwritten")
	_check(int(rules.consume_wave(0).route) == 1, "wave uses chosen route")
	_check(not bool(rules.consume_wave(0).banner), "second wave has no banner")
	_check(bool(rules.consume_wave(0).banner), "third wave has banner")
	_check(rules.consume_wave(0).is_empty(), "no fourth enhanced wave")
	rules.refund_wave(0, int(rules.status(0).serial))
	_check(bool(rules.consume_wave(0).banner), "refunded charge returns the unspawned final wave")
	rules.refund_wave(0, int(rules.status(0).serial) + 7)
	_check(rules.consume_wave(0).is_empty(), "refund for another blessing serial is ignored")
	rules.grant(1, now, 0, true)
	_check(not rules.advance(1, deadline - 1, 1), "fallback waits full selection window")
	_check(not rules.choose(1, deadline, 0, 2), "late client choice rejected")
	_check(rules.advance(1, deadline, 1), "fallback chooses at deadline")
	_check(int(rules.consume_wave(1).route) == 1, "fallback route used")
	rules.grant(0, now, -1, false)
	_check(int(rules.consume_wave(0).route) == -1, "whole wave needs no choice")
	rules.finish()
	_check(rules.status(0).is_empty() and rules.status(1).is_empty(), "match end clears all blessings")
	_integration()
	print("STRAZH_BLESSING state: %d/%d" % [_total - _bad, _total])
	quit(0 if _bad == 0 else 1)


func _check(ok: bool, label: String) -> void:
	_total += 1
	if not ok:
		_bad += 1
		push_error(label)

func _json(path: String) -> Dictionary:
	return JSON.parse_string(FileAccess.get_file_as_string("res://data/balance/" + path + ".json")) as Dictionary


func _integration() -> void:
	var cfg: Dictionary = _json("map")
	cfg.strazh_boss = _json("strazh")
	cfg.strazh_boss.spawn_sec = 0.0
	cfg.creeps = _json("creep")
	cfg.tower = _json("tower")
	var sim := ArenaSim.new()
	sim.setup(cfg, _json("hero_ratibor"), _json("core"), 101)
	var human: int = ArenaConstants.ENTITY_PLAYER_HERO
	var boss: int = ArenaConstants.STRAZH_ID
	sim.debug_place(human, Vector2(0, -5))
	sim.debug_damage(boss, 100000.0, human)
	var opening_input: Array = [{"id": human, "human_controlled": true}]
	sim.tick(opening_input)
	_check(bool(sim.blessing.status(0).get("selecting", false)), "authoritative Guardian kill opens player choice")
	var jitter := ArenaSim.new()
	jitter.setup(cfg, _json("hero_ratibor"), _json("core"), 101)
	jitter.debug_place(human, Vector2(0, -5))
	jitter.tick([{"id": human, "human_controlled": true}])
	jitter.debug_damage(boss, 100000.0, human)
	jitter.tick([])
	_check(bool(jitter.blessing.status(0).get("selecting", false)), "lost human input on the kill tick still opens player choice")
	_check((sim.get_state_for_team(1).blessing as Array).is_empty(), "opponent does not see pending choice")
	_check((sim.get_state_for_team(0).blessing as Array).size() == 1, "ally sees selection metadata")
	var choice := ArenaProtocol.encode_input(1, Vector2.ZERO, 0, Vector2.ZERO, false, false, {}, 1)
	var inp: Dictionary = ArenaProtocol.decode_input(choice)
	inp.id = human
	_check(int(inp.blessing_route) == 1, "optional input on wire")
	_check(int(ArenaProtocol.decode_input(choice.slice(0, choice.size() - 1)).blessing_route) == -1, "old input stays supported")
	_check(not inp.has("human_controlled"), "wire cannot assert participant provenance")
	sim.tick([inp])
	_check(sim.blessing_activations == 0, "input without recorded player provenance cannot pick a route")
	inp["human_controlled"] = true
	sim.tick([inp])
	_check(sim.blessing_activations == 1, "accepted choice is counted once")
	_check(sim.blessing_tower_eligible_activations == 1, "confirmed grant with enemy towers counts in both denominators")
	var late := ArenaSim.new()
	late.setup(cfg, _json("hero_ratibor"), _json("core"), 101)
	_destroy_enemy_towers(late)
	late.debug_place(human, Vector2(0, -5))
	late.debug_damage(boss, 100000.0, human)
	late.tick([])
	_check(late.blessing_activations == 1 and late.blessing_tower_eligible_activations == 0,
		"an automatic grant with no enemy towers still exists but is not eligible")
	_destroy_enemy_towers(jitter)
	jitter.tick([inp])
	_check(jitter.blessing_activations == 1 and jitter.blessing_tower_eligible_activations == 1,
		"delayed choice uses tower inventory at the original grant")

	var snap: Dictionary = ArenaProtocol.decode_snapshot(ArenaProtocol.encode_snapshot(sim.get_state_for_team(1)))
	var rows: Array = snap.get("blessing", [])
	_check(rows.size() == 1 and int(rows[0].route) == 1 and is_equal_approx(float(rows[0].lane_x), 5.0), "both teams see confirmed row over the wire")
	var replay := ArenaSim.new()
	replay.setup(cfg, _json("hero_ratibor"), _json("core"), 101)
	replay.debug_place(human, Vector2(0, -5))
	replay.debug_damage(boss, 100000.0, human)
	replay.tick(opening_input)
	var unsolicited: Dictionary = inp.duplicate()
	unsolicited.erase("human_controlled")
	replay.tick([unsolicited])
	replay.tick([inp])
	_check(replay.blessing.status(0) == sim.blessing.status(0), "replaying recorded human ticks preserves the route and deadline")
	sim.tick([inp])
	_check(sim.blessing_tower_eligible_activations == 1, "duplicate input cannot count a grant twice")
	var regular_id: int = sim.debug_spawn_creep(0, Vector2(-4, -26))
	var normal_hp: float = float(sim.get_entity_view(regular_id).hp_max)
	var banner: Dictionary = {}
	var minion: Dictionary = {}
	for wave: int in range(4):
		var first: int = roundi(float(cfg.creeps.first_wave_sec) * ArenaConstants.TICK_RATE)
		var interval: int = roundi(float(cfg.creeps.wave_interval_sec) * ArenaConstants.TICK_RATE)
		sim._tick = first + interval * wave
		var before_ids: Array[int] = sim._entity_ids.duplicate()
		sim._tick_creep_waves()
		var marked: int = 0
		var banners: int = 0
		for id: int in sim._entity_ids:
			if id in before_ids:
				continue
			var e: Dictionary = sim._entities[id]
			if int(e.kind) == ArenaConstants.KIND_CREEP and int(e.level) > 1:
				marked += 1
				_check(int(e.team) == 0 and float(e.lane) > 0.0, "only winning selected row is enhanced")
				if int(e.level) == ArenaStrazhBlessing.BANNER:
					banners += 1
					banner = e
				else:
					minion = e
		_check(marked == (int(cfg.creeps.per_wave) if wave < 3 else 0), "exactly three waves of the selected row")
		_check(banners == (1 if wave == 2 else 0), "one Flagbearer in the third wave")
	if not banner.is_empty() and not minion.is_empty():
		_check(is_equal_approx(float(minion.hp_max), normal_hp * float(sim._strazh_cfg.blessing_creep_hp_mult)), "creep HP multiplier")
		_check(is_equal_approx(float(banner.hp_max), float(minion.hp_max) * float(sim._strazh_cfg.blessing_banner_hp_mult)), "Flagbearer HP multiplier")
		banner.pos = minion.pos
		_check(is_equal_approx(sim._blessing_attack_speed(minion), float(sim._strazh_cfg.blessing_banner_speed_mult)), "nearby ally gets attack speed")
		var newer: int = sim.debug_spawn_creep(0, Vector2(-13.0, 0.0))
		sim._mark_blessed(sim._entities[newer], true)
		_check(is_equal_approx(sim._blessing_attack_speed(minion), float(sim._strazh_cfg.blessing_banner_speed_mult)), "a newer distant flagbearer does not overwrite the old aura")
		sim._entities[newer].pos = minion.pos
		_check(is_equal_approx(sim._blessing_attack_speed(minion), float(sim._strazh_cfg.blessing_banner_speed_mult)), "overlapping friendly auras do not stack")
		sim._entities[newer].hp = 0.0
		sim._tick_deaths_and_respawns()
		_check(is_equal_approx(sim._blessing_attack_speed(minion), float(sim._strazh_cfg.blessing_banner_speed_mult)), "older living flagbearer keeps buffing after newer one dies")
		_check(not sim._blessing_banners.has(newer), "dead flagbearer is removed before its creep id can be reused")
		banner.pos = Vector2(0, 0)
		_check(is_equal_approx(sim._blessing_attack_speed(minion), 1.0), "out of radius no speed")
		var gated: Dictionary = {}
		for id: int in range(ArenaConstants.TOWER_ID_FIRST, ArenaConstants.TOWER_ID_LAST + 1):
			var tower: Dictionary = sim._entities[id]
			if int(tower.team) == 1 and sim.is_protected(tower):
				gated = tower
				break
		_check(not gated.is_empty(), "fixture has a protected tower")
		if not gated.is_empty():
			var before: float = float(gated.hp)
			sim.debug_damage(int(gated.id), 50.0, int(minion.id))
			_check(is_equal_approx(float(gated.hp), before), "enhanced creep cannot bypass the gate")
		var open: Dictionary = {}
		for id: int in range(ArenaConstants.TOWER_ID_FIRST, ArenaConstants.TOWER_ID_LAST + 1):
			var tower: Dictionary = sim._entities[id]
			if int(tower.team) == 1 and not sim.is_protected(tower):
				open = tower
				break
		_check(not open.is_empty(), "fixture has an open tower")
		if not open.is_empty():
			var before: float = float(open.hp)
			sim.debug_damage(int(open.id), 20.0, int(minion.id))
			var expected: float = 20.0 * float(minion.dmg_mult) * float(sim._strazh_cfg.blessing_creep_damage_mult) * float(sim._strazh_cfg.blessing_tower_damage_mult) * float(cfg.tower.creep_damage_mult)
			if float(sim.get_tick()) * ArenaConstants.TICK_DT < float(cfg.tower.early_guard_sec):
				expected *= float(cfg.tower.early_guard_mult)
			_check(is_equal_approx(before - float(open.hp), expected), "tower bonus is applied over ordinary enhanced damage")
		var before_hp: float = float(sim._entities[ArenaConstants.ENTITY_BOT_HERO].hp)
		sim.debug_damage(ArenaConstants.ENTITY_BOT_HERO, 20.0, int(minion.id))
		var after_hp: float = float(sim._entities[ArenaConstants.ENTITY_BOT_HERO].hp)
		_check(is_equal_approx(before_hp - after_hp, 20.0 * float(minion.dmg_mult) * float(sim._strazh_cfg.blessing_creep_damage_mult)), "ordinary damage modifier applies only to enhanced creep")
	sim._finish(0)
	_check(sim.get_state().blessing.is_empty(), "final snapshot contains no blessing")

func _destroy_enemy_towers(sim: ArenaSim) -> void:
	for id: int in range(ArenaConstants.TOWER_ID_FIRST, ArenaConstants.TOWER_ID_LAST + 1):
		var tower: Dictionary = sim.get_entity_view(id)
		if not tower.is_empty() and int(tower.team) == ArenaConstants.TEAM_BOT:
			sim.debug_damage(id, 100000.0)
	sim.tick([])
