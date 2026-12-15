class_name ArenaClientConfig
extends RefCounted

## Параметры подключения, переносимые из сцены boot в сцену client_world.
## Статические поля: сцена мира читает их в _ready до создания клиента.

static var host: String = "127.0.0.1"
static var port: int = ArenaConstants.DEFAULT_PORT
static var ticket: String = ""
static var story_mode: bool = false
## Офлайн 5 на 5 с ботами (решение №19): матч идёт в процессе клиента, без сервера и билета.
static var offline_5v5: bool = false
static var training: bool = false
static var player_hero: String = ""

## Параметры на одно подключение не перетекают в следующую сцену матча.
static func consume_story_mode() -> bool:
	var enabled: bool = story_mode
	story_mode = false
	return enabled


static func consume_ticket() -> String:
	var pending: String = ticket
	ticket = ""
	return pending
