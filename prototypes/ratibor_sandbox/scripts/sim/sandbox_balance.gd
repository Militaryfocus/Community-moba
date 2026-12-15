class_name SandboxBalance
extends RefCounted
## Числа баланса песочницы живут в res://balance/sandbox.json (а не в коде):
## секция "ratibor" — набор Ратибора (RatiborKit), "dummy" — манекен (DummySim).
## Файл читается один раз. Нет файла, секции или ключа — громкая ошибка:
## push_error и assert (в отладке останавливает игру и тесты), а не тихий 0.

const PATH: String = "res://balance/sandbox.json"

static var _data: Dictionary = {}


static func section(name: String) -> Dictionary:
	if _data.is_empty():
		var parsed: Variant = JSON.parse_string(FileAccess.get_file_as_string(PATH))
		if parsed is Dictionary:
			_data = parsed
		else:
			push_error("SandboxBalance: не прочитан %s" % PATH)
			assert(false, "SandboxBalance: не прочитан " + PATH)
	var s: Variant = _data.get(name, null)
	if not (s is Dictionary):
		push_error("SandboxBalance: нет секции %s в %s" % [name, PATH])
		assert(false, "SandboxBalance: нет секции " + name)
		return {}
	return s


static func num(sec: Dictionary, key: String) -> float:
	if not sec.has(key):
		push_error("SandboxBalance: нет ключа %s в %s" % [key, PATH])
		assert(false, "SandboxBalance: нет ключа " + key)
		return 0.0
	return float(sec[key])
