class_name ArenaServerHandler
extends Node

## Базовый класс обработчиков клиентских пакетов на сервере (блокер 3 ревью
## PR #8): ArenaNet доставляет on_hello/on_inputs объекту, присвоенному в
## net.server_logic; тип поля — ArenaServerHandler, так что контракт
## обработчиков проверяется компилятором, а не «утиной типизацией».
## Наследник: ArenaGameServer (scripts/server/game_server.gd). Файл лежит в
## scripts/shared/, чтобы сетевой слой не зависел от scripts/server.

func on_hello(_peer_id: int, _payload: PackedByteArray) -> void:
	pass

func on_inputs(_peer_id: int, _payload: PackedByteArray) -> void:
	pass
