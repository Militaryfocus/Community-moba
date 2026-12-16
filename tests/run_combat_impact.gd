extends SceneTree

var failures: int = 0

func _initialize() -> void:
	_run.call_deferred()

func _expect(condition: bool, label: String) -> void:
	print(("PASS: " if condition else "FAIL: ") + label)
	failures += 0 if condition else 1

func _run() -> void:
	var ids: Dictionary[int, bool] = {}
	for hero: String in ["gorn", "granit", "iskra", "lada", "mgla", "omela", "ratibor", "strizh", "tikhon"]:
		var cfg: Dictionary = JSON.parse_string(FileAccess.get_file_as_string("res://data/balance/hero_%s.json" % hero))
		for skill: Dictionary in cfg.skills:
			var id: int = ArenaImpactStyle.effect_id(str(skill.name_key))
			_expect(id > 0 and not ids.has(id) and int(ArenaImpactStyle.style(id)[0]) == id, str(skill.name_key))
			ids[id] = true
	ArenaClientConfig.offline_5v5 = true
	ArenaClientConfig.player_hero = "ratibor"
	var world: Node = (load("res://scenes/client_world.tscn") as PackedScene).instantiate()
	root.add_child(world)
	current_scene = world
	var server: ArenaGameServer = world.get("_local_server")
	var client: ArenaGameClient = world.get("_client")
	for i: int in 60:
		server = world.get("_local_server")
		client = world.get("_client")
		if client != null and client.welcomed and client.snapshots > 0:
			break
		await physics_frame
		await process_frame
	if server == null or client == null or not client.welcomed or client.snapshots == 0:
		_expect(false, "real 5v5 transport delivered initial snapshots")
		quit(1)
		return
	# Hold the sim on the exact readout window regardless of render cadence.
	server.set_physics_process(false)
	var sim: ArenaSim = server.sim()
	var mine: int = client.entity_id()
	var player: Dictionary = sim._entities[mine]
	var effect: int = ArenaImpactStyle.effect_id(str(client.hero_cfg().skills[2].name_key))
	sim._try_cast(player, 2, Vector2.RIGHT)
	sim.debug_damage(mine, float(player.hp_max) * 0.35)
	_expect(await _deliver(server, client, sim), "snapshot delivered after manual tick")
	var hit: bool = false
	var marker: bool = false
	for row: Dictionary in client.last_snapshot().combat_events:
		if int(row.target) != mine:
			continue
		hit = hit or (float(row.amount) > 0.0 and bool(row.get("heavy", false)))
		marker = marker or (int(row.get("effect", 0)) == effect and float(row.amount) == 0.0)
	_expect(hit, "large single hit tagged by server and delivered on actual local transport")
	_expect(marker, "support cast effect on recipient arrived without fake damage")
	var viewport3d: ArenaBattleView3D = world.get("_view3d")
	if viewport3d != null:
		viewport3d.set_process(false)
		viewport3d._process(1.0 / 60.0)
	# The world must observe the hero alive for at least one frame before the death snapshot,
	# otherwise the 2D client has no alive->dead transition to animate.
	await process_frame
	await process_frame
	sim.debug_damage(mine, float(player.hp_max) * 2.0)
	_expect(await _deliver(server, client, sim), "snapshot delivered after manual tick")
	await process_frame
	await process_frame
	if viewport3d != null:
		viewport3d._process(1.0 / 60.0)
		var avatar: Node3D = viewport3d._nodes[mine]
		var body: Node3D = avatar.get_node("ImpactBody")
		var skeletal: ArenaRatiborAvatar = body.get_node_or_null("RatiborAvatar")
		_expect(avatar.visible and (skeletal._player.current_animation == ArenaRatiborAvatar.DEATH if skeletal != null else body.rotation.x < 0.0),
			"dead 3D hero remains visible while falling")
	else:
		_expect((world.get("_impact_fall") as Dictionary).has(mine), "dead 2D hero enters fall presentation")
	world.queue_free()
	await process_frame
	quit(1 if failures else 0)


func _deliver(server: ArenaGameServer, client: ArenaGameClient, sim: ArenaSim) -> bool:
	var before: int = client.snapshots
	for i: int in ArenaConstants.SNAPSHOT_EVERY_TICKS:
		sim.tick([])
	server._tick = sim.get_tick()
	server._send_snapshots()
	for i: int in 12:
		if client.snapshots > before:
			return true
		await physics_frame
		await process_frame
	return false
