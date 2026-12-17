class_name ArenaRatiborAvatar
extends ArenaHeroAvatar
## Compatibility wrapper for the existing Ratibor entity and tools.

const MODEL: PackedScene = preload("res://assets/hero_models/ratibor/ratibor.glb")
const ACTIONS: Array[StringName] = [&"attack", &"spear_throw", &"shield_dash", &"warcry"]


func _init() -> void:
	configure("ratibor", MODEL, ACTIONS)


static func clips_valid(player: AnimationPlayer) -> bool:
	return ArenaHeroAvatar.has_clips(player, ACTIONS)
