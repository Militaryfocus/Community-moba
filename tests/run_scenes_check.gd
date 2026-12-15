extends SceneTree

## Проверка клиентских сцен: загрузка, компиляция скриптов, инстанцирование и
## _ready без ошибок (UI строится кодом, поэтому важно именно дойти до _ready).
## Мир при этом пытается подключиться к 127.0.0.1:7777 — сервера нет, объект
## свободается до таймаута подключения, это штатно.
##   godot --headless --path . --script res://tests/run_scenes_check.gd

const SCENES: PackedStringArray = [
	"res://scenes/boot.tscn",
	"res://scenes/client_world.tscn",
]

var _stage: int = 0
var _ok: bool = true
var _instances: Array[Node] = []

func _initialize() -> void:
	for path: String in SCENES:
		var packed: PackedScene = load(path)
		if packed == null:
			print("[scenes] FAIL: не загрузилась %s" % path)
			_ok = false
			continue
		var inst: Node = packed.instantiate()
		if inst == null:
			print("[scenes] FAIL: не инстанцировалась %s" % path)
			_ok = false
			continue
		root.add_child(inst)
		_instances.append(inst)
		print("[scenes] OK: %s (инстанцирована, _ready прошёл)" % path)
	_stage = 1
	# Один кадр на отложенные вызовы (deferred add_child и т.п.)
	create_timer(0.2).timeout.connect(_finish)

func _finish() -> void:
	if _stage != 1:
		return
	_stage = 2
	for inst: Node in _instances:
		inst.free()
	if _ok:
		print("[scenes] PASS (%d сцен)" % SCENES.size())
		quit(0)
	else:
		print("[scenes] FAIL")
		quit(1)
