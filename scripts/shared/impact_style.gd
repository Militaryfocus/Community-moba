class_name ArenaImpactStyle
extends RefCounted

static var _data: Dictionary = {}
static var _styles: Dictionary[int, Array] = {}

static func value(key: String) -> float:
	_ensure()
	return float(_data[key])

static func heavy_fraction() -> float:
	return value("heavy_hp_fraction")

static func effect_id(key: String) -> int:
	_ensure()
	var profiles: Dictionary = _data.profiles
	return int(profiles[key][0]) if profiles.has(key) else 0

static func style(id: int) -> Array:
	_ensure()
	return _styles.get(id, [0, "#ffe4c5", 4, 17, 0.0])

static func _ensure() -> void:
	if not _data.is_empty():
		return
	_data = JSON.parse_string(FileAccess.get_file_as_string("res://data/balance/combat_impact.json"))
	for profile: Array in _data.profiles.values():
		_styles[int(profile[0])] = profile
