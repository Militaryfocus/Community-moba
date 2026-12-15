class_name ArenaPlayerSettings
extends RefCounted

const PATH: String = "user://arena_player_settings.cfg"
const SECTION: String = "player"
const MIN_BUTTON_SCALE: float = 0.8
const MAX_BUTTON_SCALE: float = 1.2


static func load_settings() -> Dictionary:
	var cfg := ConfigFile.new()
	cfg.load(PATH)
	var volume: Variant = cfg.get_value(SECTION, "volume", 1.0)
	var scale: Variant = cfg.get_value(SECTION, "button_scale", 1.0)
	return {
		"volume": clampf(float(volume), 0.0, 1.0) if _valid_number(volume) else 1.0,
		"button_scale": clampf(float(scale), MIN_BUTTON_SCALE, MAX_BUTTON_SCALE) if _valid_number(scale) else 1.0,
		"auto_attack": cfg.get_value(SECTION, "auto_attack", false) == true,
		"left_handed": cfg.get_value(SECTION, "left_handed", false) == true,
	}


static func _valid_number(value: Variant) -> bool:
	return (value is float or value is int) and is_finite(float(value))


static func save_settings(settings: Dictionary) -> Error:
	var cfg := ConfigFile.new()
	cfg.load(PATH)
	for key: String in ["volume", "button_scale", "auto_attack", "left_handed"]:
		if settings.has(key):
			cfg.set_value(SECTION, key, settings[key])
	return cfg.save(PATH)


static func set_auto_attack(enabled: bool) -> Error:
	return save_settings({"auto_attack": enabled})


static func apply_volume(volume: float) -> void:
	var master: int = AudioServer.get_bus_index("Master")
	if master >= 0:
		AudioServer.set_bus_mute(master, volume <= 0.0)
		AudioServer.set_bus_volume_db(master, linear_to_db(maxf(volume, 0.0001)))
