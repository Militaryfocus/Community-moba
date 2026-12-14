class_name ArenaClientConfig
extends RefCounted

## Параметры подключения, переносимые из сцены boot в сцену client_world.
## Статические поля: сцена мира читает их в _ready до создания клиента.

static var host: String = "127.0.0.1"
static var port: int = ArenaConstants.DEFAULT_PORT
static var ticket: String = "SMOKETICKET01"
