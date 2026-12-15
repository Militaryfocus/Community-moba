class_name ArenaPlayerSettings
extends RefCounted

const PATH: String = "user://arena_player_settings.cfg"
const SECTION: String = "player"

static func load_settings() -> Dictionary:
	var cfg := ConfigFile.new()
	cfg.load(PATH)
	return {"auto_attack": bool(cfg.get_value(SECTION, "auto_attack", false))}

static func set_auto_attack(enabled: bool) -> Error:
	var cfg := ConfigFile.new()
	cfg.load(PATH)
	cfg.set_value(SECTION, "auto_attack", enabled)
	return cfg.save(PATH)
