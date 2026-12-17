extends SceneTree
## Tests the shipped model batches through the same viewer and SNAP transport as offline 5v5.

var checks := 0
var failures := 0

func _initialize() -> void:
	_run.call_deferred()

func _check(ok: bool, label: String) -> void:
	checks += 1
	print(("PASS: " if ok else "FAIL: ") + label)
	failures += 0 if ok else 1

func _frames(count: int) -> void:
	for i: int in count:
		await physics_frame
		await process_frame

func _run() -> void:
	for hero: String in ArenaHeroAvatars.SKILL_CLIPS.keys():
		_check_model(hero)
	if ArenaBattleView3D.available():
		for hero: String in ArenaHeroAvatars.SKILL_CLIPS.keys():
			await _battle(hero)
		await _crowded_composition()
	else:
		_check(not "--require-3d" in OS.get_cmdline_user_args(), "3D stage only needed for battle fixture")
	print("HERO AVATARS %d/%d" % [checks - failures, checks])
	quit(0 if failures == 0 else 1)

func _check_model(hero: String) -> void:
	var avatar := ArenaHeroAvatars.make(hero)
	_check(avatar != null, hero + " model can be created")
	if avatar == null:
		return
	root.add_child(avatar)
	var skeletons := avatar.find_children("*", "Skeleton3D", true, false)
	var players := avatar.find_children("*", "AnimationPlayer", true, false)
	_check(skeletons.size() == 1 and (skeletons[0] as Skeleton3D).get_bone_count() >= 16, hero + " has one full rig")
	_check(players.size() == 1 and avatar._player != null, hero + " has one player and complete clips")
	if avatar._player == null:
		avatar.queue_free()
		return
	var actions := ArenaHeroAvatars.actions_for(hero)
	for clip: StringName in actions + [ArenaHeroAvatar.IDLE, ArenaHeroAvatar.RUN, ArenaHeroAvatar.HIT, ArenaHeroAvatar.DEATH]:
		var data := avatar._player.get_animation(clip)
		var looped: bool = clip == &"idle" or clip == &"run"
		_check(data.get_track_count() > 0 and data.length > 0.0
			and (data.loop_mode == Animation.LOOP_LINEAR) == looped, hero + " bone clip and loop " + String(clip))
	var meshes := avatar.find_children("*", "MeshInstance3D", true, false)
	var triangles := 0
	var skinned := 0
	var lod_free := true
	for child: Node in meshes:
		var mesh := child as MeshInstance3D
		if mesh.skin != null:
			skinned += 1
		_check(mesh.cast_shadow != GeometryInstance3D.SHADOW_CASTING_SETTING_OFF, hero + " shadows enabled")
		var array_mesh := mesh.mesh as ArrayMesh
		if array_mesh == null:
			continue
		var surfaces: Variant = array_mesh.get("_surfaces")
		if not surfaces is Array or (surfaces as Array).size() != array_mesh.get_surface_count():
			lod_free = false
			continue
		for i: int in array_mesh.get_surface_count():
			var index_count := array_mesh.surface_get_array_index_len(i)
			var count := index_count if index_count > 0 else array_mesh.surface_get_array_len(i)
			triangles += floori(float(count) / 3.0)
			lod_free = lod_free and (surfaces[i].get("lods", []) as Array).is_empty()
	_check(lod_free, hero + " no generated LOD in imported surfaces")
	_check(skinned == 1, hero + " exactly one skinned mesh")
	_check(triangles >= 36000 and triangles <= 46000, hero + " triangles %d" % triangles)
	avatar.queue_free()

func _battle(hero: String) -> void:
	ArenaClientConfig.offline_5v5 = true
	ArenaClientConfig.player_hero = hero
	var world := (load("res://scenes/client_world.tscn") as PackedScene).instantiate()
	root.add_child(world)
	current_scene = world
	await _frames(18)
	var server: ArenaGameServer = world.get("_local_server")
	var client: ArenaGameClient = world.get("_client")
	var view: ArenaBattleView3D = world.get("_view3d")
	var avatar: ArenaHeroAvatar = view._hero_avatars.get(client.entity_id()) if view != null else null
	_check(client.welcomed and avatar != null and avatar._player != null, hero + " instantiated in actual offline 3D 5v5")
	if avatar != null and avatar._player != null:
		var sim := server.sim()
		var mine: Dictionary = sim._entities[client.entity_id()]
		var foe := ArenaConstants.ENTITY_BOT_HERO
		server._bot_ids.clear()
		sim.debug_place(client.entity_id(), Vector2(4, -10))
		sim.debug_place(foe, Vector2(4, -7.5))
		sim._entities[foe].stun = 30.0
		await _frames(6)
		for slot: int in ArenaConstants.SKILL_COUNT:
			sim.debug_place(client.entity_id(), Vector2(4, -10))
			sim.debug_place(foe, Vector2(4, -8))
			var previous := avatar.last_cue()
			sim._try_cast(mine, slot, Vector2.DOWN)
			await _frames(8)
			var clip := ArenaHeroAvatars.actions_for(hero)[slot + 1]
			var confirmed: bool = client.last_snapshot().get("sound_events", []).any(
				func(e: Dictionary) -> bool:
					return int(e.actor) == client.entity_id() and int(e.cue) == ArenaSoundWire.SKILL + slot)
			_check(confirmed and avatar.last_cue() > previous and avatar._player.current_animation == clip,
				hero + " authoritative server cue plays " + String(clip))
	world.queue_free()
	await _frames(3)

func _crowded_composition() -> void:
	ArenaClientConfig.offline_5v5 = true
	ArenaClientConfig.player_hero = "omela"
	var world := (load("res://scenes/client_world.tscn") as PackedScene).instantiate()
	root.add_child(world)
	current_scene = world
	await _frames(18)
	var server: ArenaGameServer = world.get("_local_server")
	var view: ArenaBattleView3D = world.get("_view3d")
	var sim := server.sim()
	server._bot_ids.clear()
	var i := 0
	for id: int in sim.hero_ids():
		var offset := Vector2(float(i % 5 - 2) * 1.55, -0.5 if i < 5 else 3.5)
		sim.debug_place(id, offset)
		sim._entities[id].stun = 30.0
		i += 1
	var player_creep := sim.debug_spawn_creep(ArenaConstants.TEAM_PLAYER, Vector2(-4, 0))
	var foe_creep := sim.debug_spawn_creep(ArenaConstants.TEAM_BOT, Vector2(4, 0))
	await _frames(12)
	var models := 0
	for id: int in sim.hero_ids():
		var avatar: ArenaHeroAvatar = view._hero_avatars.get(id)
		var parent: Node3D = view._nodes.get(id)
		if avatar != null and avatar._player != null and parent != null and parent.visible:
			models += 1
	_check(models == 10 and view._nodes.has(player_creep) and view._nodes.has(foe_creep),
		"actual 5v5 scene has ten visible animated heroes and creep rows")
	world.queue_free()
	await _frames(3)
