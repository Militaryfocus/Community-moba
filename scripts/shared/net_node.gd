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
