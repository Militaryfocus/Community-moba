extends SceneTree
## Проверка экранов сюжета и живого матча через обычный ENet-клиент.

const BOOT: PackedScene = preload("res://scenes/boot.tscn")

var _failures: int = 0


func _initialize() -> void:
	_run.call_deferred()


func _run() -> void:
	var locale: String = TranslationServer.get_locale()
	for lang: String in ["ru", "en", "id", "tl", "zh_CN"]:
		TranslationServer.set_locale(lang)
		_check(TranslationServer.translate("STORY_MATCH_CODA") != &"STORY_MATCH_CODA", "localized coda: " + lang)
	TranslationServer.set_locale(locale)

	_check_outcome(ArenaConstants.TEAM_PLAYER, "RESULT_WIN", "STORY_MATCH_WIN")
	_check_outcome(ArenaConstants.TEAM_BOT, "RESULT_LOSE", "STORY_MATCH_LOSE")
	_check_outcome(ArenaConstants.TEAM_NONE, "RESULT_DRAW", "STORY_MATCH_DRAW")
	var disconnected: ArenaMatchStory = ArenaMatchStory.new()
	root.add_child(disconnected)
	disconnected.welcome()
	disconnected.connection_lost()
	_check(disconnected._center.visible and disconnected._title.text == "STORY_MATCH_DISCONNECTED", "disconnect shows no-result view")
	_check(disconnected._coda.text.is_empty() and not disconnected._intro.visible, "disconnect never invents narrative result")
	disconnected.queue_free()

	for winner: int in [ArenaConstants.TEAM_PLAYER, ArenaConstants.TEAM_BOT, ArenaConstants.TEAM_NONE]:
		await _run_live(winner)
	await _check_regular_after_story()
	print("MATCH STORY OK" if _failures == 0 else "MATCH STORY FAIL: %d" % _failures)
	quit(0 if _failures == 0 else 1)


func _check_outcome(winner: int, title: String, dialogue: String) -> void:
	var story: ArenaMatchStory = ArenaMatchStory.new()
	root.add_child(story)
	story.present_result(-2)
	_check(not story._center.visible, "invalid result is ignored")
	story.welcome()
	_check(story._intro.visible and not story._center.visible, "welcome shows only the intro")
	story.present_result(winner)
	_check(story._center.visible and story._title.text == title and story._dialogue.text == dialogue, "server outcome selects " + title)
	_check(not story._intro.visible and story._coda.text == "STORY_MATCH_CODA", "valid result replaces intro with coda")
	_check(story._back.get_global_rect().size.y >= 48.0 or story._back.custom_minimum_size.y >= 48.0, "back is touch-sized")
	story.welcome()
	var other: int = ArenaConstants.TEAM_BOT if winner != ArenaConstants.TEAM_BOT else ArenaConstants.TEAM_PLAYER
	story.present_result(other)
	story.connection_lost()
	_check(not story._intro.visible and story._title.text == title, "late or duplicate event cannot replace ending")
	story.queue_free()


## Match is the real ArenaGameServer. Only binding and controlled damage are test fixtures.
## ENet binds to loopback with port 0: the OS assigns a port already held by the server.
class StoryFixture extends ArenaGameServer:
	func _ready() -> void:
		pass

	func end_after_opening(winner: int) -> void:
		if winner != ArenaConstants.TEAM_PLAYER:
			_sim.debug_damage(ArenaConstants.ENTITY_CORE_TEAM0, 1000000.0)
		if winner != ArenaConstants.TEAM_BOT:
			_sim.debug_damage(ArenaConstants.ENTITY_CORE_TEAM1, 1000000.0)

	func acknowledged_player_input() -> bool:
		for human: Dictionary in _humans.values():
			if int(human["last_seq"]) > 0:
				return true
		return false


func _run_live(winner: int) -> void:
	var server_peer: ENetMultiplayerPeer = ENetMultiplayerPeer.new()
	server_peer.set_bind_ip("127.0.0.1")
	var err: Error = server_peer.create_server(0, 3)
	_check(err == OK, "fixture binds an ephemeral loopback port")
	if err != OK:
		return
	var fixture_root: Node = Node.new()
	fixture_root.name = "Fixture"
	root.add_child(fixture_root)
	var fixture_path: NodePath = fixture_root.get_path()
	var api: MultiplayerAPI = MultiplayerAPI.create_default_interface()
	set_multiplayer(api, fixture_path)
	api.multiplayer_peer = server_peer
	var net: ArenaNet = ArenaNet.new()
	net.name = "Net"
	fixture_root.add_child(net)
	var fixture: StoryFixture = StoryFixture.new()
	fixture.configure(net, {"seed": 42, "sim_speed": 1.0, "require_ticket": true})
	net.server_logic = fixture
	fixture_root.add_child(fixture)

	var port: int = server_peer.get_host().get_local_port()
	ArenaClientConfig.port = port
	ArenaClientConfig.host = "127.0.0.1"
	ArenaClientConfig.ticket = ""
	change_scene_to_packed(BOOT)
	await scene_changed
	var boot: Control = current_scene as Control
	var start: Button = boot.find_child("OpenStoryMatch", true, false) as Button
	_check(start != null, "story entry is available in connection scene")
	if start == null:
		_free_fixture(fixture_root, server_peer)
		return

	start.pressed.emit()
	_check(current_scene == boot and boot._status.text == "CONNECT_TICKET_REQUIRED", "no implicit test ticket")
	boot._ticket_edit.text = "SMOKETICKET01"
	start.pressed.emit()
	await scene_changed
	var world: Node2D = current_scene as Node2D
	_check(world != null and world._story != null, "explicit entry opens the narrative world")
	var story: ArenaMatchStory = world._story
	_check(await _until(func() -> bool: return story._welcome_seen, 8.0), "real WELCOME opens the intro")
	_check(not ArenaClientConfig.story_mode and ArenaClientConfig.ticket.is_empty(), "mode and ticket are consumed once")
	var client: ArenaGameClient = world._client
# Ревью «Пятого удара» п.6: доступ к приватным _humans/_sim сервера — осознанная
# связь только внутри теста (публичного API «уронить Ядро после заставки» нет).
	_check(client.welcomed, "client was welcomed before the ending fixture")
	_check(await _until(fixture.acknowledged_player_input, 3.0) and story._intro.visible, "intro does not block actual match input")
	fixture.end_after_opening(winner)
	_check(await _until(func() -> bool: return story._resolved, 5.0), "live match reached an ending")
	var result: Dictionary = client.result_payload()
	var expected: String = "RESULT_DRAW"
	if winner == ArenaConstants.TEAM_PLAYER:
		expected = "RESULT_WIN"
	elif winner == ArenaConstants.TEAM_BOT:
		expected = "RESULT_LOSE"
	_check(int(result.get("winner_team", -2)) == winner and story._title.text == expected, "real ENet RESULT shows " + expected)
	story._back.pressed.emit()
	await scene_changed
	await process_frame
	_check(current_scene.scene_file_path == "res://scenes/boot.tscn" and not ArenaClientConfig.story_mode, "return leaves story mode and opens connection scene")
	_check(not root.has_node("Net"), "return frees old ENet node")
	_free_fixture(fixture_root, server_peer)
	await process_frame


func _free_fixture(fixture_root: Node, server_peer: ENetMultiplayerPeer) -> void:
	server_peer.close()
	set_multiplayer(null, fixture_root.get_path())
	fixture_root.queue_free()


func _check_regular_after_story() -> void:
	var boot: Control = current_scene as Control
	if boot == null or boot.scene_file_path != "res://scenes/boot.tscn":
		_check(false, "boot is available for regular mode after a story match")
		return
	boot._ticket_edit.text = "SMOKETICKET01"
	var start: Button = boot.find_child("OpenMatch", true, false) as Button
	start.pressed.emit()
	await scene_changed
	var world: Node2D = current_scene as Node2D
	_check(world != null and world._story == null, "ordinary connect after story has no narrative overlay")


func _until(test: Callable, timeout: float) -> bool:
	var deadline: int = Time.get_ticks_msec() + roundi(timeout * 1000.0)
	while Time.get_ticks_msec() < deadline:
		if bool(test.call()):
			return true
		await process_frame
	return bool(test.call())


func _check(condition: bool, label: String) -> void:
	print(("PASS: " if condition else "FAIL: ") + label)
	if not condition:
		_failures += 1
