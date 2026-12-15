extends SceneTree

var _failed: int = 0

func _initialize() -> void:
	call_deferred("_run")

func check(condition: bool, label: String) -> void:
	print(("PASS " if condition else "FAIL ") + label)
	if not condition:
		_failed += 1

func frames(count: int) -> void:
	for i: int in count:
		await physics_frame
		await process_frame

func _run() -> void:
	change_scene_to_file("res://scenes/boot.tscn")
	await frames(3)
	var training_button := current_scene.find_child("OpenTraining", true, false) as Button
	check(training_button != null, "boot has training button")
	training_button.pressed.emit()
	await frames(3)
	var choose_ratibor := current_scene.find_child("Hero_ratibor", true, false) as Button
	choose_ratibor.pressed.emit()
	(current_scene.find_child("Start", true, false) as Button).pressed.emit()
	await frames(12)
	var server := root.get_node("LocalServer") as ArenaGameServer
	var sim := server.practice()
	check(sim != null and server.lineup().size() == 2, "local sandbox has only player and dummy")
	check(sim.hero_cfg_of(ArenaPracticeSim.PLAYER).id == "ratibor", "selected hero controls training")
	var dummy := sim.get_entity_view(ArenaPracticeSim.DUMMY)
	var world := current_scene
	var client := world.get("_client") as ArenaGameClient
	client.send_input(Vector2.ZERO, 1, Vector2.DOWN, false, true)
	await frames(14)
	check(sim.get_skill_cd(ArenaPracticeSim.PLAYER, 0) > 0.0, "cast uses normal cooldown")
	check(sim.dps() > 0.0, "actual spear hit increases DPS")
	sim.debug_damage(ArenaPracticeSim.DUMMY, float(dummy.hp_max) * 2.0, ArenaPracticeSim.PLAYER)
	await frames(3)
	var after := sim.get_entity_view(ArenaPracticeSim.DUMMY)
	check(bool(after.alive) and is_equal_approx(float(after.hp), float(after.hp_max)), "overkill never kills dummy")
	(world.find_child("ResetCooldowns", true, false) as Button).pressed.emit()
	await frames(4)
	check(sim.get_skill_cd(ArenaPracticeSim.PLAYER, 0) == 0.0, "reset button clears server skill cooldown")
	var cds: PackedFloat32Array = client.last_snapshot().get("own_skill_cds", PackedFloat32Array())
	check(cds.size() == 3 and cds[0] == 0.0, "reset reflected in client snapshot")
	var hero_now: Dictionary = sim.get_entity_view(ArenaPracticeSim.PLAYER)
	(world.find_child("MovingDummy", true, false) as Button).pressed.emit()
	var start := Vector2(sim.get_entity_view(ArenaPracticeSim.DUMMY).pos)
	# dev13 (ревью #47): rot в сим — dir.angle(), значит from_angle(rot) — «вперёд»: манекен перед героем.
	var forward: Vector2 = Vector2.from_angle(float(hero_now.rot))
	check((start - Vector2(hero_now.pos)).dot(forward) > 0.0, "moving dummy appears in front of the hero")
	var view3d: Variant = world.get("_view3d")
	if view3d != null:
		# dev13: манекен в 3D собран под ImpactBody (#44 + #47 вместе не падают).
		check((view3d.get("_impact_bodies") as Dictionary).has(ArenaPracticeSim.DUMMY), "3D dummy has an ImpactBody")
	await frames(18)
	check(Vector2(sim.get_entity_view(ArenaPracticeSim.DUMMY).pos).distance_to(start) > 0.2, "moving dummy walks")
	for i: int in ceili(3.0 / ArenaConstants.TICK_DT) + 2:
		server.server_tick()
	check(sim.dps() == 0.0, "DPS is exactly zero when damage leaves rolling window")
	(world.find_child("ChangeHero", true, false) as Button).pressed.emit()
	await frames(5)
	check(root.get_node_or_null("LocalServer") == null, "change hero disposes local server")
	check(ArenaClientConfig.training, "hero select retains training mode")
	var choose_iskra := current_scene.find_child("Hero_iskra", true, false) as Button
	choose_iskra.pressed.emit()
	(current_scene.find_child("Start", true, false) as Button).pressed.emit()
	await frames(10)
	server = root.get_node("LocalServer") as ArenaGameServer
	check(server.practice().hero_cfg_of(ArenaPracticeSim.PLAYER).id == "iskra", "new hero enters fresh training")
	var remote := ArenaGameServer.new()
	remote.configure(null, {"local": false, "mode": "training"})
	remote._start_match()
	check(remote.practice() == null, "remote configuration cannot enable training")
	remote.free()
	current_scene.call("_return_to_lobby")
	await frames(3)
	check(not ArenaClientConfig.training and root.get_node_or_null("NetLocalServer") == null, "lobby clears training and transport")
	quit(0 if _failed == 0 else 1)
