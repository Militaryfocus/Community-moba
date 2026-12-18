extends SceneTree

var _checks := 0
var _bad := 0


func _initialize() -> void:
	_run.call_deferred()


func _run() -> void:
	var rules: Dictionary = JSON.parse_string(FileAccess.get_file_as_string("res://data/balance/upgrades.json"))
	var upgrades := ArenaSkillUpgrades.new()
	var copy := ArenaSkillUpgrades.new()
	upgrades.setup(rules, 100)
	copy.setup(rules, 100)
	upgrades.advance(3, 2, 0, "assassin")
	_check(upgrades.offer(3).is_empty(), "before level 3 there is no offer")
	upgrades.advance(3, 3, 1, "assassin")
	copy.advance(3, 3, 1, "assassin")
	_check(upgrades.offer(3) == copy.offer(3) and upgrades.bot_choice(3, "assassin") == copy.bot_choice(3, "assassin"),
		"same match seed yields identical offer and bot choice")
	_check(not upgrades.choose(3, 6, ArenaSkillUpgrades.Choice.POTENCY, 2), "future tier rejected")
	_check(upgrades.choose(3, 3, ArenaSkillUpgrades.Choice.POTENCY, 2)
		and not upgrades.choose(3, 3, ArenaSkillUpgrades.Choice.POTENCY, 2), "valid choice only once")
	_check(upgrades.statistics_for(3) == [{"level": 3, "offered": 1, "potency": 1, "tempo": 0}]
		and copy.statistics_for(3) == [{"level": 3, "offered": 1, "potency": 0, "tempo": 0}]
		and upgrades.statistics_for(999).is_empty(), "per-hero diagnostics count pending, committed, and absent offers")
	var base := {"kind": "projectile", "damage": 100.0, "cooldown": 10.0}
	var chosen := upgrades.effective_skill(3, 0, base)
	_check(is_equal_approx(float(chosen.damage), 100.0 * float(rules.potency_multiplier)) and base.damage == 100.0, "potency never modifies the shared hero config")
	upgrades.advance(3, 9, 3, "tank")
	var pending := upgrades.offer(3)
	_check(int(pending.level) == 6 and int(pending.slot) == 1, "crossing two levels queues the first unclaimed tier")
	_check(not upgrades.choose(3, 6, ArenaSkillUpgrades.Choice.POTENCY, int(pending.until)), "selection at deadline rejected")
	upgrades.advance(3, 9, int(pending.until), "tank")
	_check(upgrades.choices(3).get(1) == ArenaSkillUpgrades.Choice.TEMPO and int(upgrades.offer(3).level) == 9,
		"expiry uses role default and exposes queued tier 9")
	_check(is_equal_approx(float(upgrades.effective_skill(3, 1, base).cooldown), 10.0 * float(rules.cooldown_by_slot["1"])), "tempo applies only to selected slot")
	_check(is_equal_approx(ArenaSkillUpgrades.slot_factor(rules, 0, "power_by_slot", "potency_multiplier"), float(rules.potency_multiplier))
		and is_equal_approx(ArenaSkillUpgrades.slot_factor(rules, 2, "power_by_slot", "potency_multiplier"), float(rules.power_by_slot["2"])),
		"slot multiplier uses early default and late override")
	var disabled := rules.duplicate(true)
	disabled.enabled = false
	copy.setup(disabled, 100)
	copy.advance(3, 12, 1, "tank")
	_check(copy.offer(3).is_empty() and copy.choices(3).is_empty(), "feature flag restores default behavior")
	var paced := ArenaSim.new()
	paced.setup({"upgrades": rules}, {}, {}, 100)
	var hero := ArenaConstants.ENTITY_PLAYER_HERO
	paced.upgrades.advance(hero, 3, 0, "assassin")
	var opened := paced.upgrades.offer(hero)
	var ready := int(opened.bot_ready)
	paced.bot_skill_upgrade(hero, ready - 1)
	_check(ready > 0 and paced.upgrades.choices(hero).is_empty(), "bot does not select while still deciding")
	paced.bot_skill_upgrade(hero, ready)
	_check(not paced.upgrades.choices(hero).is_empty(), "bot picks at the data-driven decision time")
	var other_hero := ArenaConstants.ENTITY_BOT_HERO
	paced.upgrades.advance(other_hero, 3, 0, "assassin")
	_check(paced.choose_skill_upgrade(other_hero, 3, ArenaSkillUpgrades.Choice.POTENCY, 0),
		"human can choose without waiting the bot decision delay")
	await _enet()
	print("SKILL UPGRADES %d/%d" % [_checks - _bad, _checks])
	quit(0 if _bad == 0 else 1)


class UpgradeFixture extends ArenaGameServer:
	func _ready() -> void:
		pass


func _enet() -> void:
	var peer := ENetMultiplayerPeer.new()
	peer.set_bind_ip("127.0.0.1")
	var err := peer.create_server(0, 3)
	_check(err == OK, "ENet binds loopback")
	if err != OK:
		return
	var fixture_root := Node.new()
	fixture_root.name = "UpgradeFixture"
	root.add_child(fixture_root)
	var fixture_path := fixture_root.get_path()
	var api := MultiplayerAPI.create_default_interface()
	set_multiplayer(api, fixture_path)
	api.multiplayer_peer = peer
	var net := ArenaNet.new()
	net.name = "Net"
	fixture_root.add_child(net)
	var server := UpgradeFixture.new()
	server.configure(net, {"seed": 100, "mode": "5v5", "require_ticket": false})
	server._cfg_map.economy["enabled"] = false
	net.server_logic = server
	fixture_root.add_child(server)
	ArenaClientConfig.offline_5v5 = false
	ArenaClientConfig.host = "127.0.0.1"
	ArenaClientConfig.port = peer.get_host().get_local_port()
	ArenaClientConfig.ticket = ""
	var world: Node = (load("res://scenes/client_world.tscn") as PackedScene).instantiate()
	root.add_child(world)
	var client: ArenaGameClient
	for i: int in 120:
		client = world.get("_client")
		if client != null and client.welcomed:
			break
		await physics_frame
	_check(client != null and client.welcomed, "real ENet WELCOME")

	if client != null and client.welcomed:
		server._bot_ids.clear()
		# This test jumps levels immediately before tearing down the headless client.
		# Silence only the level-up cue so its playback cannot outlive the fixture.
		var readout: ArenaCombatReadout = world.get("_battle_readout")
		var sound: ArenaCombatSound = world.get("_battle_audio")
		readout.own_level_increased.disconnect(sound.play_level_up)
		var sim := server.sim()
		var hero := client.entity_id()
		var ally := 0
		var enemy := 0
		for id: int in sim.hero_ids():
			if id == hero:
				continue
			if int(sim.get_entity_view(id).team) == 0:
				ally = id
			else:
				enemy = id
		_check(ally > 0 and enemy > 0, "5v5 fixture has ally and enemy")
		if ally > 0 and enemy > 0:
			sim.debug_give_xp(ally, sim.xp_for_level(6) + 1.0)
			sim.debug_give_xp(enemy, sim.xp_for_level(3) + 1.0)
			sim.choose_skill_upgrade(ally, 3, ArenaSkillUpgrades.Choice.POTENCY, sim.get_tick())
			sim.choose_skill_upgrade(enemy, 3, ArenaSkillUpgrades.Choice.POTENCY, sim.get_tick())
			for i: int in 18:
				await physics_frame
			var observed := client.last_snapshot()
			_check(not observed.has("own_upgrade") and int(sim.upgrades.offer(ally).get("level", 0)) == 6, "pending ally offer stays private")
			_check(observed.get("skill_upgrades", {}).has(ally) and not observed.get("skill_upgrades", {}).has(enemy),
				"confirmed upgrades sent to allies only")
			var loadouts: ArenaShopHud = world.get("_shop")
			_check(loadouts.visible and not observed.has("own_shop"), "ally choices remain inspectable with economy disabled")
			loadouts._toggle.pressed.emit()
			await process_frame
			await process_frame
			_check(loadouts._shown_skill_picks.has(ally) and not loadouts._shown_skill_picks.has(enemy), "ally choices rendered independently of shop")
			sim.debug_give_xp(hero, sim.xp_for_level(3) + 1.0)
			var hud: ArenaSkillUpgradeHud = world.get("_upgrade_hud")
			for i: int in 60:
				if hud.visible:
					break
				await physics_frame
			_check(hud.visible and int(client.last_snapshot().get("own_upgrade", {}).get("level", 0)) == 3, "own offer reaches the live HUD")
			if hud.visible:
				hud._tempo.pressed.emit()
			for i: int in 60:
				if client.last_snapshot().get("skill_upgrades", {}).get(hero, {}).has(0):
					break
				await physics_frame
			_check(sim.upgrades.choices(hero).get(0) == ArenaSkillUpgrades.Choice.TEMPO and
				client.last_snapshot().get("skill_upgrades", {}).get(hero, {}).get(0) == ArenaSkillUpgrades.Choice.TEMPO,
				"real ENet confirms the selected card")
			var base_skill: Dictionary = sim.hero_cfg_of(hero).skills[0]
			var expected_cd := float(base_skill.cooldown) * float(server._cfg_map.upgrades.cooldown_multiplier)
			_check(is_equal_approx(float(client.own_skill_view(0).cooldown), expected_cd), "received choice drives client cooldown prediction")
			sim._try_cast(sim._entities[hero], 0, Vector2.RIGHT)
			_check(is_equal_approx(sim.get_skill_cd(hero, 0), expected_cd), "authoritative cast receives the chosen cooldown")
	world.set_physics_process(false)
	var client_net: ArenaNet = world.get("_net")
	var client_peer := client_net.multiplayer.multiplayer_peer
	if client_peer != null:
		client_peer.close()
	client_net.queue_free()
	world.queue_free()
	await process_frame
	peer.close()
	set_multiplayer(null, fixture_path)
	fixture_root.queue_free()
	await process_frame


func _check(ok: bool, label: String) -> void:
	_checks += 1
	if ok:
		print("PASS: ", label)
	else:
		_bad += 1
		push_error(label)
