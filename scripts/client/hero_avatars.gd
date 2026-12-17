class_name ArenaHeroAvatars
extends RefCounted
## Presentation-only catalogue. Confirmed skill slots always map in server order.

const SKILL_CLIPS := {
	"iskra": [&"bolt", &"chain", &"field"],
	"granit": [&"ram", &"stone_skin", &"quake"],
	"lada": [&"wolf_leap", &"bite", &"pack_howl"],
	"strizh": [&"piercing_arrow", &"roll", &"tailwind"],
	"mgla": [&"shadow_throw", &"mist_strike", &"dissolve"],
	"tikhon": [&"prayer", &"ward", &"gentle_word"],
	"omela": [&"poison_thorn", &"binds", &"mire"],
	"gorn": [&"hammer", &"forge_heat", &"anvil"],
}


static func actions_for(hero_id: String) -> Array[StringName]:
	if hero_id == "ratibor":
		return ArenaRatiborAvatar.ACTIONS.duplicate()
	if not SKILL_CLIPS.has(hero_id):
		return []
	var actions: Array[StringName] = [&"attack"]
	actions.append_array(SKILL_CLIPS[hero_id])
	return actions


static func make(hero_id: String) -> ArenaHeroAvatar:
	if hero_id == "ratibor":
		var ratibor := ArenaRatiborAvatar.new()
		ratibor.name = "RatiborAvatar"
		return ratibor
	var actions := actions_for(hero_id)
	if actions.is_empty():
		return null
	var path := "res://assets/hero_models/%s/%s.glb" % [hero_id, hero_id]
	if not ResourceLoader.exists(path, "PackedScene"):
		push_warning("Hero %s model unavailable; keeping the temporary avatar." % hero_id)
		return null
	var scene := load(path) as PackedScene
	if scene == null:
		return null
	var avatar := ArenaHeroAvatar.new()
	avatar.name = "HeroAvatar"
	avatar.configure(hero_id, scene, actions)
	return avatar
