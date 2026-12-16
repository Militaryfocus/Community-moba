extends SceneTree

var failures: int = 0

func _initialize() -> void:
	_run.call_deferred()

func _check(ok: bool, label: String) -> void:
	print(("PASS: " if ok else "FAIL: ") + label)
	if not ok:
		failures += 1

func _frames(count: int) -> void:
	for _i: int in count:
		await physics_frame
		await process_frame

func _run() -> void:
	ArenaClientConfig.offline_5v5 = true
	ArenaClientConfig.player_hero = "ratibor"
	var world: Node = (load("res://scenes/client_world.tscn") as PackedScene).instantiate()
	root.add_child(world)
	current_scene = world
	await _frames(18)
	var server: ArenaGameServer = world.get("_local_server")
	var client: ArenaGameClient = world.get("_client")
	var sound: ArenaCombatSound = world.get("_battle_audio")
	_check(client.welcomed and client.lineup().size() == 10 and sound._last_tick > 0, "offline 5v5 sound observer receives match snapshots")
	# dev13 (ревью #45): синтез в фоне; ждём готовности банка, а не блокируем _ready.
	ArenaCombatSound.wait_clips()
	_check(ArenaCombatSound.clips_ready(), "clips synthesized by the background warmup")
	if "--require-3d" in OS.get_cmdline_user_args():
		_check(world.get("_view3d") != null, "staged 3D world loaded")
	var fingerprints: Dictionary = {}
	for hero: String in ArenaHeroRoster.order():
		for i: int in ArenaConstants.SKILL_COUNT:
			var clip: AudioStreamWAV = sound._bank.get("%s:%d" % [hero, i])
			if clip != null and clip.get_length() > 0.1:
				fingerprints[hash(clip.data)] = true
	_check(fingerprints.size() == 27 and sound._bank.size() == 45 and sound._bank.has("level_up"), "all 27 ability clips are distinct; 45 cues total including the reused bounty sound")
	var left: AudioStreamWAV = sound._bank.get("BATTLE_GUARDIAN_BLESS_LEFT")
	var right: AudioStreamWAV = sound._bank.get("BATTLE_GUARDIAN_BLESS_RIGHT")
	_check(left != null and right != null and left.data != right.data, "two distinct original Guardian blessing cues")
	var sim: ArenaSim = server.sim()
	var mine: Dictionary = sim._entities[client.entity_id()]
	var enemy: Dictionary = sim._entities[ArenaConstants.ENTITY_BOT_HERO]
	sim.debug_place(int(enemy.id), Vector2(6.5, 7.2))
	enemy.stun = 10.0
	for id: int in sim._hero_ids:
		if int(sim._entities[id].team) == int(mine.team):
			sim.debug_place(id, Vector2(-4.0, -25.0))
	sim._record_sound(enemy, ArenaSoundWire.SKILL)
	var away: Dictionary = sim.get_state_for_team(int(enemy.team))
	var friendly: Dictionary = sim.get_state_for_team(int(mine.team))
	_check(away.sound_events.any(func(e: Dictionary) -> bool: return int(e.actor) == int(enemy.id))
		and not friendly.sound_events.any(func(e: Dictionary) -> bool: return int(e.actor) == int(enemy.id)), "private cue stays filtered by team fog")
	var before: int = sim._sound_seq
	sim._try_cast(mine, 0, Vector2.RIGHT)
	sim._try_cast(mine, 0, Vector2.RIGHT)
	_check(sim._sound_seq == before + 1, "actual cast confirmed once; rejected cooldown emits no sound")
	friendly = sim.get_state_for_team(int(mine.team))
	var payload: PackedByteArray = ArenaProtocol.encode_snapshot(friendly)
	var decoded: Dictionary = ArenaProtocol.decode_snapshot(payload)
	_check(decoded.sound_events.size() == friendly.sound_events.size() and decoded.has("combat_events"), "audio extension round trips with damage HUD")
	_check(ArenaSoundWire.decode(PackedByteArray([1, 2])).is_empty()
		and ArenaProtocol.decode_snapshot(payload.slice(0, -1)).has("entities"), "truncated audio extension cannot corrupt entity snapshot")
	await _frames(6)
	_check(sound._last_cue > 0 and sound._sfx.any(func(p: AudioStreamPlayer) -> bool: return p.stream == sound._bank["ratibor:0"]), "authoritative ability cue reaches match audio playback")
	sim._record_hero_death_sound(enemy, int(mine.id))
	sim._record_hero_death_sound(enemy, int(mine.id))
	await _frames(6)
	_check(sound._banner.text == "BATTLE_FIRST_BLOOD" and sound._queue.has("BATTLE_KILL_STREAK_2"), "first blood then second kill streak queued")
	var last_cue: int = sound._last_cue
	var queued: int = sound._queue.size()
	await _frames(7)
	_check(sound._last_cue == last_cue and sound._queue.size() == queued, "repeated event window did not double-play")
	var tower: Dictionary = sim._entities[ArenaConstants.TOWER_ID_FIRST]
	tower.hp = 0.0
	await _frames(5)
	_check(sound._queue.has("BATTLE_TOWER_FALL"), "tower defeat read from authoritative state")
	var boss: Dictionary = sim._entities[ArenaConstants.STRAZH_ID]
	boss.respawn_tick = sim.get_tick() + 1
	await _frames(6)
	boss.hp = 0.0
	await _frames(6)
	_check(sound._queue.has("BATTLE_GUARDIAN_FALL"), "Guardian defeat read from authoritative state")
	sim._record_ended_bounty(int(enemy.id))
	await _frames(8)
	var enemy_key: String = "HERO_%s_NAME" % str(client.hero_cfg_of(int(enemy.id)).get("id", "")).to_upper()
	var bounty_key: String = "BATTLE_BOUNTY_ENDED|" + enemy_key
	var bounty_text: String = tr("BATTLE_BOUNTY_ENDED") % tr(enemy_key)
	_check(sound._last_bounty > 0 and (sound._queue.has(bounty_key) or (sound._banner.text == bounty_text
		and sound._voice.stream == sound._bank["BATTLE_BOUNTY_ENDED"])), "bounty notice queues the victim's localized name with audio")
	world.call("_on_finished", {"winner_team": int(mine.team), "players": []})
	_check(sound._voice.stream == sound._bank["RESULT_WIN"] and sound._queue.is_empty(), "authoritative victory replaces queued notices")
	world.queue_free()
	await process_frame
	quit(0 if failures == 0 else 1)
