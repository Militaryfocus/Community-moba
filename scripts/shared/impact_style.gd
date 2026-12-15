class_name ArenaImpactStyle
extends RefCounted

static var _data: Dictionary = {}
static var _styles: Dictionary[int, Array] = {}
static var _colors: Dictionary[int, Color] = {}
const FALLBACK_COLOR := Color("#ffe4c5")
const DEFAULTS := {"heavy_hp_fraction": 0.15, "kick_time": 0.19, "kick_distance": 0.21, "fall_time": 0.52, "flash_time": 0.26, "heavy_font_size": 29}

static func value(key: String) -> float:
	_ensure()
	return float(_data.get(key, DEFAULTS.get(key, 0.0)))

static func heavy_fraction() -> float:
	return value("heavy_hp_fraction")

static func effect_id(key: String) -> int:
	_ensure()
	var profiles: Dictionary = _data.get("profiles", {})
	return int(profiles[key][0]) if profiles.has(key) else 0

static func style(id: int) -> Array:
	_ensure()
	return _styles.get(id, [0, "#ffe4c5", 4, 17, 0.0])

## Ревью #44: цвет разбирается один раз при загрузке, а не на каждую вспышку в кадре.
static func color(id: int) -> Color:
	_ensure()
	return _colors.get(id, FALLBACK_COLOR)

static func _ensure() -> void:
	if not _data.is_empty():
		return
	var parsed: Variant = JSON.parse_string(FileAccess.get_file_as_string("res://data/balance/combat_impact.json"))
	if not parsed is Dictionary or not (parsed as Dictionary).get("profiles", null) is Dictionary:
		# Ревью #44: битый или пропавший JSON не роняет клиент и сервер — пустые профили.
		push_error("combat_impact.json missing or invalid; impact styles disabled")
		_data = {"profiles": {}, "_invalid": true}
		return
	_data = parsed
	for profile: Variant in (_data.profiles as Dictionary).values():
		if profile is Array and (profile as Array).size() >= 5:
			_styles[int(profile[0])] = profile
			_colors[int(profile[0])] = Color.from_string(str(profile[1]), FALLBACK_COLOR)
