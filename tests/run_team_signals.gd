extends SceneTree

var _failed := 0
var _checks := 0

class CaptureNet extends ArenaNet:
	var packets: Dictionary[int, Dictionary] = {}

	func send_snapshot(peer_id: int, payload: PackedByteArray) -> void:
		packets[peer_id] = ArenaProtocol.decode_snapshot(payload)
		super.send_snapshot(peer_id, payload)

func _initialize() -> void:
	_run.call_deferred()

func _run() -> void:
	_wire()
	await _offline()
	print("TEAM SIGNALS %d/%d" % [_checks - _failed, _checks])
	quit(0 if _failed == 0 else 1)

func _wire() -> void:
	var pos := Vector2(-4.25, 3.70)
	var request := {"serial": 12, "kind": ArenaTeamSignalWire.ATTACK, "pos": pos}
	var old := ArenaProtocol.encode_input(5, Vector2.LEFT, 2, Vector2.UP, true, true)
	var extended := ArenaProtocol.encode_input(5, Vector2.LEFT, 2, Vector2.UP, true, true, request)
	_check(extended.slice(0, old.size()) == old, "identical legacy INPUT prefix")
	_check(ArenaProtocol.decode_input(old).get("team_signal", {}).is_empty(), "legacy INPUT without a signal")
	var decoded := ArenaProtocol.decode_input(extended)
	_check(int(decoded.team_signal.kind) == ArenaTeamSignalWire.ATTACK and int(decoded.team_signal.serial) == 12 and Vector2(decoded.team_signal.pos).is_equal_approx(pos), "signal position, kind and serial round-trip")
	_check(ArenaProtocol.decode_input(extended.slice(0, extended.size() - 1)).get("team_signal", {}).is_empty(), "partial tail omitted without dropping ordinary input")
	request.kind = 7
	_check(ArenaProtocol.decode_input(ArenaProtocol.encode_input(1, Vector2.ZERO, 0, Vector2.ZERO, false, false, request)).get("team_signal", {}).is_empty(), "unknown signal invalid")
	request.kind = 1
	request.serial = 0
	_check(ArenaProtocol.decode_input(ArenaProtocol.encode_input(1, Vector2.ZERO, 0, Vector2.ZERO, false, false, request)).get("team_signal", {}).is_empty(), "zero serial invalid")
	var legacy := ArenaProtocol.encode_snapshot({"tick": 500})
	var supported := ArenaProtocol.encode_snapshot({"tick": 500, "team_signals": [], "team_signal_ack": 12, "team_signal_ready_tick": 530})
	var enabled := ArenaProtocol.decode_snapshot(supported)
	_check(supported.slice(0, legacy.size()) == legacy and not ArenaProtocol.decode_snapshot(legacy).has("team_signals"), "SNAP base unchanged; missing tag means feature unavailable")
	_check(enabled.has("team_signals") and enabled.team_signals.is_empty() and int(enabled.team_signal_ack) == 12 and int(enabled.team_signal_ready_tick) == 530, "supported empty payload and tick/ack round-trip")

func _offline() -> void:
	var net := CaptureNet.new()
	root.add_child(net)
	var server := ArenaGameServer.new()
	server.configure(net, {"mode": "5v5", "local": true, "require_ticket": false, "seed": 100})
	net.server_logic = server
	root.add_child(server)
	server.set_physics_process(false)
	var client_net := ArenaNet.new()
	root.add_child(client_net)
	var client := ArenaGameClient.new()
	client.attach(client_net)
	client.connect_local(net)
	for i: int in 10:
		if client.welcomed:
			break
		await process_frame
	_check(client.welcomed and server._bot_ids.size() == 9, "actual offline welcome: one player and nine bots")
	if not client.welcomed:
		return
	var human := ArenaConstants.ENTITY_PLAYER_HERO
	var foe := ArenaConstants.ENTITY_BOT_HERO
	var peer := ArenaNet.LOCAL_PEER_ID
	var opponent_peer := peer + 1
	# A second joined row is only a capture recipient, not a local second client.
	server._humans[opponent_peer] = {"hero_id": foe, "last_seq": 0}
	server._send_snapshots()
	_check(client.last_snapshot().has("team_signals"), "real offline 5v5 advertises capability")
	var point := Vector2(0, -7)
	_check(client.request_team_signal(ArenaTeamSignalWire.ATTACK, point), "tap queued on actual client")
	client.send_input(Vector2.ZERO, 0, Vector2.ZERO)
	client.send_input(Vector2.ZERO, 0, Vector2.ZERO) # retries with different INPUT seq
	server.server_tick()
	server._send_snapshots()
	var blue: Dictionary = net.packets[peer]
	var red: Dictionary = net.packets[opponent_peer]
	var rows: Array = blue.get("team_signals", [])
	_check(rows.size() == 1 and int(rows[0].sender) == human and Vector2(rows[0].pos).is_equal_approx(point), "exactly one accepted signal from authoritative hero despite retry")
	_check(red.get("team_signals", []).is_empty() and int(red.team_signal_ack) == 0 and int(blue.team_signal_ack) == 1, "encoded red snapshot has neither blue position nor blue ack")
	_check(client._signal_request.is_empty() and not client.request_team_signal(ArenaTeamSignalWire.HELP, point), "client ack stops resend; authoritative cooldown enforced")
	var retry := {"serial": 2, "kind": ArenaTeamSignalWire.HELP, "pos": point}
	net.server_logic.on_inputs(peer, ArenaProtocol.encode_input(3, Vector2.ZERO, 0, Vector2.ZERO, false, false, retry))
	_check(int(server._humans[peer].signal_ack) == 2 and int(server.team_signal_stats().blue) == 1, "server acks and rejects early new request")
	var ready := server._team_signals.ready_tick(human)
	server._tick = ready - 1
	net.server_logic.on_inputs(peer, ArenaProtocol.encode_input(4, Vector2.ZERO, 0, Vector2.ZERO, false, false,
		{"serial": 3, "kind": ArenaTeamSignalWire.RETREAT, "pos": point}))
	_check(int(server.team_signal_stats().blue) == 1, "server rejects one tick before deadline")
	server._tick = ready
	net.server_logic.on_inputs(peer, ArenaProtocol.encode_input(5, Vector2.ZERO, 0, Vector2.ZERO, false, false, retry))
	_check(int(server.team_signal_stats().blue) == 1, "previous rejected retry does not execute after cooldown")
	net.server_logic.on_inputs(peer, ArenaProtocol.encode_input(6, Vector2.ZERO, 0, Vector2.ZERO, false, false,
		{"serial": 4, "kind": ArenaTeamSignalWire.HELP, "pos": Vector2(50, 0)}))
	_check(int(server.team_signal_stats().blue) == 1, "off-map coordinate rejected instead of clamped")
	net.server_logic.on_inputs(peer, ArenaProtocol.encode_input(7, Vector2.ZERO, 0, Vector2.ZERO, false, false,
		{"serial": 5, "kind": ArenaTeamSignalWire.MISSING, "pos": point}))
	_check(int(server.team_signal_stats().blue) == 2, "new request accepted at exact deadline")
	var red_sender := server.sim().get_entity_view(foe)
	_check(server._team_signals.admit(red_sender, ArenaTeamSignalWire.RETREAT, Vector2(3, 5), ready), "cooldown independent for enemy sender")
	server._send_snapshots()
	blue = net.packets[peer]
	red = net.packets[opponent_peer]
	_check(blue.team_signals.all(func(row: Dictionary) -> bool: return int(row.sender) == human)
		and red.team_signals.size() == 1 and int(red.team_signals[0].sender) == foe, "neither recipient gets opposing team events")
	var cfg: Dictionary = JSON.parse_string(FileAccess.get_file_as_string("res://data/balance/team_signals.json"))
	var expire := ceili(float(cfg.marker_sec) / ArenaConstants.TICK_DT)
	_check(server._team_signals.for_team(0, ready + expire - 1).size() == 1, "new marker retained through penultimate tick")
	_check(server._team_signals.for_team(0, ready + expire).is_empty() and server._team_signals.for_team(1, ready + expire).is_empty(), "markers expire on exact tick")
	net.server_logic.on_inputs(peer, ArenaProtocol.encode_input(8, Vector2.ZERO, 0, Vector2.ZERO, false, false,
		{"serial": 4294967295, "kind": ArenaTeamSignalWire.HELP, "pos": point}))
	_check(int(server._humans[peer].signal_ack) == 5, "forged huge serial is ignored, not acked")
	server._tick = server._team_signals.ready_tick(human)
	net.server_logic.on_inputs(peer, ArenaProtocol.encode_input(9, Vector2.ZERO, 0, Vector2.ZERO, false, false,
		{"serial": 6, "kind": ArenaTeamSignalWire.HELP, "pos": point}))
	_check(int(server._humans[peer].signal_ack) == 6 and int(server.team_signal_stats().blue) == 3, "normal requests still work after a forged serial")
	var fresh := {"hero_id": human}
	server._handle_signal_request(fresh, {"serial": 100, "kind": ArenaTeamSignalWire.HELP, "pos": point})
	_check(int(fresh.get("signal_ack", 0)) == 100, "new connection adopts the client's running serial (reconnect)")
	client_net.queue_free()
	net.queue_free()
	server.queue_free()

func _check(condition: bool, label: String) -> void:
	_checks += 1
	if not condition:
		_failed += 1
		printerr("FAIL: ", label)
