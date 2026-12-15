class_name ArenaNet
extends Node

## Общая сетевая обёртка для клиента и сервера. Узел обязан называться "Net"
## и лежать на одном и том же пути у обеих сторон (например "/root/Net"),
## иначе Godot не доставит RPC. Payload каждого вызова — байтовые пакеты
## ArenaProtocol (scripts/shared/protocol.gd).
## Логика: server_logic — наследник ArenaServerHandler
## (scripts/shared/server_handler.gd), client_logic — наследник ArenaClientBase
## (scripts/shared/client_base.gd). Оба базовых класса лежат в scripts/shared/,
## чтобы сетевой слой не зависел ни от scripts/client, ни от scripts/server
## (блокер 3 ревью PR #8); контракт обработчиков проверяется компилятором.

var server_logic: ArenaServerHandler = null
var client_logic: ArenaClientBase = null
## Офлайн (5 на 5 с ботами, решение №19): сервер и клиент в одном процессе без ENet.
## У каждой стороны свой ArenaNet; local_link указывает на узел другой стороны.
var local_link: ArenaNet = null:
	set(v):
		local_link = v
		if v != null:
			_local_mode = true
## Узел однажды связан в локальную пару: остаётся локальным, даже если другая сторона освобождена.
var _local_mode: bool = false
const LOCAL_PEER_ID: int = 2

## Локальная пара закрыта (выход в меню): узел больше ничего не шлёт и не принимает.
var local_closed: bool = false

## true и для закрытой локальной пары, чтобы закрытый узел не ушёл в rpc без multiplayer_peer.
func is_local() -> bool:
	return _local_mode or local_closed

## Живая другая сторона локальной пары, иначе null (ушли в меню, узел освобождён).
func _peer() -> ArenaNet:
	if local_closed or not is_instance_valid(local_link) or local_link.is_queued_for_deletion() or local_link.local_closed:
		return null
	return local_link

## Разорвать локальную пару с обеих сторон (до queue_free узлов).
func close_local() -> void:
	if is_instance_valid(local_link):
		local_link.local_closed = true
		local_link.local_link = null
	local_closed = true
	local_link = null

# ---------- отправка: по сети (rpc) или напрямую в локальную пару ----------

func send_hello(payload: PackedByteArray) -> void:
	if is_local():
		var p: ArenaNet = _peer()
		if p != null:
			p._local_hello.call_deferred(payload)
	else:
		hello.rpc(payload)

func send_inputs(payload: PackedByteArray) -> void:
	if is_local():
		var p: ArenaNet = _peer()
		if p != null and p.server_logic != null:
			p.server_logic.on_inputs(LOCAL_PEER_ID, payload)
	else:
		submit_inputs.rpc(payload)

func send_welcome(peer_id: int, payload: PackedByteArray) -> void:
	if is_local():
		var p: ArenaNet = _peer()
		if p != null:
			p._local_welcome.call_deferred(payload)
	else:
		welcome.rpc_id(peer_id, payload)

func send_snapshot(peer_id: int, payload: PackedByteArray) -> void:
	if is_local():
		var p: ArenaNet = _peer()
		if p != null and p.client_logic != null:
			p.client_logic.on_snapshot(payload)
	else:
		snapshot.rpc_id(peer_id, payload)

func send_result(peer_id: int, payload: PackedByteArray) -> void:
	if is_local():
		var p: ArenaNet = _peer()
		if p != null:
			p._local_result.call_deferred(payload)
	else:
		result.rpc_id(peer_id, payload)

func _local_hello(payload: PackedByteArray) -> void:
	if local_closed:
		return
	if server_logic != null:
		server_logic.on_hello(LOCAL_PEER_ID, payload)

func _local_welcome(payload: PackedByteArray) -> void:
	if local_closed:
		return
	if client_logic != null:
		client_logic.on_welcome(payload)

func _local_result(payload: PackedByteArray) -> void:
	if local_closed:
		return
	if client_logic != null:
		client_logic.on_result(payload)

# ---------- клиент -> сервер ----------

@rpc("any_peer", "call_remote", "reliable")
func hello(payload: PackedByteArray) -> void:
	if server_logic != null:
		server_logic.on_hello(multiplayer.get_remote_sender_id(), payload)

## Ввод: unreliable с дублями не нужен — клиент шлёт текущий ввод 30 раз в
## секунду, сервер хранит последний; потеря пакета стоит один тик движения.
@rpc("any_peer", "call_remote", "unreliable_ordered")
func submit_inputs(payload: PackedByteArray) -> void:
	if server_logic != null:
		server_logic.on_inputs(multiplayer.get_remote_sender_id(), payload)

# ---------- сервер -> клиент ----------

@rpc("authority", "call_remote", "reliable")
func welcome(payload: PackedByteArray) -> void:
	if client_logic != null:
		client_logic.on_welcome(payload)

@rpc("authority", "call_remote", "unreliable_ordered")
func snapshot(payload: PackedByteArray) -> void:
	if client_logic != null:
		client_logic.on_snapshot(payload)

@rpc("authority", "call_remote", "reliable")
func result(payload: PackedByteArray) -> void:
	if client_logic != null:
		client_logic.on_result(payload)
