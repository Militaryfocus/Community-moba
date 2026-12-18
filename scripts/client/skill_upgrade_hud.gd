class_name ArenaSkillUpgradeHud
extends PanelContainer
## The two cards send a choice only; a server snapshot advances the offer.

var _title: Label
var _potency: Button
var _tempo: Button
var _level := 0
var _request: Dictionary = {}
var _seconds := -1


func _ready() -> void:
	var column := VBoxContainer.new()
	add_child(column)
	_title = Label.new()
	_title.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	column.add_child(_title)
	var cards := HBoxContainer.new()
	column.add_child(cards)
	_potency = _button(cards, ArenaSkillUpgrades.Choice.POTENCY)
	_tempo = _button(cards, ArenaSkillUpgrades.Choice.TEMPO)
	hide()


func _button(parent: Control, choice: int) -> Button:
	var card := Button.new()
	card.custom_minimum_size = Vector2(116, 44)
	card.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	card.pressed.connect(_pick.bind(choice))
	parent.add_child(card)
	return card


func _pick(choice: int) -> void:
	if not visible or _level <= 0 or not _request.is_empty():
		return
	_request = {"level": _level, "choice": choice}
	_potency.disabled = true
	_tempo.disabled = true


func request() -> Dictionary:
	return _request


func refresh(snapshot: Dictionary, skill: Dictionary, rules: Dictionary, active: bool) -> void:
	var offer: Dictionary = snapshot.get("own_upgrade", {})
	var remaining := int(offer.get("until", 0)) - int(snapshot.get("tick", 0))
	var level := int(offer.get("level", 0)) if active and remaining > 0 else 0
	if _level != level:
		_level = level
		_request = {}
		_seconds = -1
		_potency.disabled = false
		_tempo.disabled = false
		var power_key := "BATTLE_UPGRADE_POTENCY"
		var kind := String(skill.get("kind", ""))
		match kind:
			"haste":
				power_key = "BATTLE_UPGRADE_DURATION"
			"warcry":
				power_key = "BATTLE_UPGRADE_DEFENSE_DURATION"
			"heal":
				power_key = "BATTLE_UPGRADE_HEAL"
			"shield":
				power_key = "BATTLE_UPGRADE_SHIELD"
			"dash":
				if float(skill.get("damage", 0.0)) <= 0.0:
					power_key = "BATTLE_UPGRADE_DISTANCE"
		var slot := int(offer.get("slot", -1))
		_potency.text = tr(power_key) % ((ArenaSkillUpgrades.potency_for(rules, slot, skill) - 1.0) * 100.0)
		_tempo.text = tr("BATTLE_UPGRADE_TEMPO") % ((1.0 - ArenaSkillUpgrades.slot_factor(rules, slot, "cooldown_by_slot", "cooldown_multiplier")) * 100.0)
	visible = level > 0
	if not visible:
		return
	var seconds := ceili(float(remaining) / ArenaConstants.TICK_RATE)
	if seconds != _seconds:
		_seconds = seconds
		_title.text = tr("BATTLE_UPGRADE_OFFER") % [tr(String(skill.get("name_key", "BATTLE_UPGRADE_SKILL"))), seconds]
