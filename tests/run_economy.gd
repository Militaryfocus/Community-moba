extends SceneTree

var _checks := 0
var _bad := 0
const ID := ArenaConstants.ENTITY_PLAYER_HERO
const FOE := ArenaConstants.ENTITY_BOT_HERO


func _initialize() -> void:
	_run.call_deferred()


func _run() -> void:
	_simulation()
	_attack_items()
	_wire()
	await _enet()
	print("ECONOMY %d/%d" % [_checks - _bad, _checks])
	quit(0 if _bad == 0 else 1)


func _new_sim(enabled: bool = true, hero: Dictionary = {}) -> ArenaSim:
	var sim := ArenaSim.new()
	sim.setup({"economy": {"enabled": enabled, "starting_gold": 160,
			"passive_gold_per_sec": 1.7, "creep_last_hit_gold": 14, "item_slots": 3},
		"items": {"items": [{"id": 1, "price": 55, "hp": 105}, {"id": 2, "price": 40, "move_speed": 0.15},
			{"id": 3, "price": 50, "cooldown_reduction": 0.045}, {"id": 4, "price": 15, "attack_damage": 5},
			{"id": 5, "price": 999}]}}, hero, {}, 123)
	return sim


func _simulation() -> void:
	var sim := _new_sim()
	var second := _new_sim()
	for tick: int in 60:
		sim.tick([])
		second.tick([])
	_check(sim.economy.gold(ID) == 163 and sim.economy.gold(ID) == second.economy.gold(ID), "fixed-point passive income on same seed")
	var creep := sim.debug_spawn_creep(1, Vector2(8, -12))
	sim.debug_damage(creep, 100000.0, ID)
	sim.tick([])
	_check(sim.economy.gold(ID) == 177 and sim.economy.gold(FOE) == 163, "last hit rewards only finisher")
	var denied_creep := sim.debug_spawn_creep(1, Vector2(8, -12))
	var allied_creep := sim.debug_spawn_creep(0, Vector2(8, -14))
	sim.debug_damage(denied_creep, 1.0, ID)
	sim.debug_damage(denied_creep, 100000.0, allied_creep)
	sim.tick([])
	_check(sim.economy.gold(ID) == 177, "no last-hit reward for merely damaging creep")
	sim.debug_place(ID, Vector2(0, 0))
	_check(not sim.buy_equipment(ID, 1), "purchase rejected outside fountain")
	sim.debug_place(ID, sim._hero_spawn_pos(1))
	_check(not sim.buy_equipment(ID, 1), "purchase rejected in enemy fountain")
	sim.debug_place(ID, sim._hero_spawn_pos(0))
	_check(not sim.buy_equipment(ID, 255) and not sim.buy_equipment(ID, 5), "unknown or unaffordable purchase rejected")
	var hp_before := float(sim.get_entity_view(ID).hp_max)
	_check(sim.buy_equipment(ID, 1) and float(sim.get_entity_view(ID).hp_max) == hp_before + 105 and sim.economy.gold(ID) == 122,
		"HP purchase debits exact price and increases HP")
	_check(not sim.buy_equipment(ID, 1), "duplicate rejected")
	_check(sim.buy_equipment(ID, 2) and sim.buy_equipment(ID, 3) and not sim.buy_equipment(ID, 4)
		and sim.economy.slots(ID) == [1, 2, 3] and sim.economy.gold(ID) == 32, "three slots, extra purchase rejected")
	sim.debug_damage(FOE, 100000.0)
	_check(not sim.buy_equipment(FOE, 1), "lethal HP prevents purchase before death bookkeeping")
	var disabled := _new_sim(false)
	_check(not disabled.buy_equipment(ID, 1) and disabled.economy.gold(ID) == 0, "data flag disables feature")


func _attack_items() -> void:
	var iskra: Dictionary = ArenaHeroRoster.load_hero("iskra")
	var ratibor: Dictionary = ArenaHeroRoster.load_hero("ratibor")
	var enhanced: Dictionary = ratibor.basic_enhance
	_check(is_equal_approx(_landed_damage(iskra, 0, true) - _landed_damage(iskra, 0, false), 5.0),
		"equipped damage applies to a regular hero hit")
	_check(is_equal_approx(_landed_damage(ratibor, 0, true) - _landed_damage(ratibor, 0, false), 5.0),
		"equipped damage applies to Ratibor ordinary hit")
	var before_sweep := int(enhanced.every) - 1
	_check(is_equal_approx(_landed_damage(ratibor, before_sweep, true) - _landed_damage(ratibor, before_sweep, false),
		5.0 * float(enhanced.mult)), "Ratibor enhanced hit multiplies the bonus once")


func _landed_damage(hero: Dictionary, prior_attacks: int, buy: bool) -> float:
	var sim := _new_sim(true, hero)
	if buy:
		_check(sim.buy_equipment(ID, 4), "damage item purchased at fountain")
	sim.debug_place(ID, Vector2(0, 0))
	sim.debug_place(FOE, Vector2(1.0, 0))
	sim._entities[ID].attack_count = prior_attacks
	var before := float(sim.get_entity_view(FOE).hp)
	sim.tick([{"id": ID, "move": Vector2.ZERO, "attack": true},
		{"id": FOE, "move": Vector2.ZERO, "attack": false}])
	return before - float(sim.get_entity_view(FOE).hp)


func _wire() -> void:
	var old := ArenaProtocol.encode_input(1, Vector2.ZERO, 0, Vector2.ZERO)
	var packet := ArenaProtocol.encode_input(1, Vector2.ZERO, 0, Vector2.ZERO, false, false, {}, -1, false, {"serial": 12, "item": 2})
	_check(packet.slice(0, old.size()) == old, "INPUT prefix unchanged")
	_check(ArenaProtocol.decode_input(packet).purchase == {"serial": 12, "item": 2}, "purchase request TLV")
	_check(not ArenaProtocol.decode_input(packet.slice(0, packet.size() - 1)).has("purchase"), "truncated request ignored")
class EconomyFixture extends ArenaGameServer:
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
	fixture_root.name = "EconomyFixture"
	root.add_child(fixture_root)
	var fixture_path := fixture_root.get_path()
	var api := MultiplayerAPI.create_default_interface()
	set_multiplayer(api, fixture_path)
	api.multiplayer_peer = peer
	var net := ArenaNet.new()
	net.name = "Net"
	fixture_root.add_child(net)
	var server := EconomyFixture.new()
	server.configure(net, {"seed": 100, "require_ticket": false})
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
		var sim := server.sim()
		sim.economy._gold[ID] = 900 * ArenaEconomy.MILLI
		sim.economy._gold[FOE] = 1800 * ArenaEconomy.MILLI
		_check(sim.buy_equipment(FOE, 8), "equip enemy before visibility transitions")
		for i: int in 30:
			if int(client.last_snapshot().get("own_shop", {}).get("gold", 0)) >= 900:
				break
			await physics_frame
		_check(int(client.last_snapshot().get("own_shop", {}).get("gold", 0)) < 1000, "only owner wallet in ENet snapshot")
		var shop: ArenaShopHud = world.get("_shop")
		var actual: Button = shop._buttons[9]
		_check(actual.icon != null and not actual.disabled, "real shop button shows icon and permits affordable item")
		actual.pressed.emit()
		var replay := shop.pending_purchase().duplicate()
		for i: int in 60:
			if int(client.last_snapshot().get("own_shop", {}).get("ack", 0)) == 1:
				break
			await physics_frame
		_check(sim.economy.slots(ID) == [9] and client.last_snapshot().get("equipment", {}).get(ID, []) == [9],
			"actual ENet purchase and equipment replication")
		client.send_input(Vector2.ZERO, 0, Vector2.ZERO, false, false, -1, false, replay)
		for i: int in 12:
			await physics_frame
		_check(sim.economy.gold(ID) >= 500 and sim.economy.gold(ID) < 510, "retransmit cannot debit a second time")
		shop._toggle.pressed.emit()
		shop._show_loadouts(true)
		var hidden := false
		for row: Dictionary in server._cfg_map.brushes:
			sim.debug_place(FOE, Vector2(float(row.pos[0]), float(row.pos[1])))
			if not sim._team_can_see(0, sim.get_entity_view(FOE)):
				hidden = true
				break
		_check(hidden, "fixture finds hidden enemy")
		for i: int in 16:
			await physics_frame
		_check(not client.last_snapshot().get("equipment", {}).has(FOE)
			and not shop._shown_loadouts.has(FOE), "hidden enemy gear absent from packet and menu")
		sim.debug_place(FOE, Vector2(0, 0))
		for i: int in 16:
			await physics_frame
		_check(client.last_snapshot().get("equipment", {}).get(FOE, []) == [8]
			and shop._shown_loadouts.get(FOE, []) == [8], "visible enemy gear replicated and shown in menu")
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
