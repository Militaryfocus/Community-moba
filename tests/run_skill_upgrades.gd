extends SceneTree

var _checks := 0
var _bad := 0


func _initialize() -> void:
	var rules: Dictionary = JSON.parse_string(FileAccess.get_file_as_string("res://data/balance/upgrades.json"))
	var upgrades := ArenaSkillUpgrades.new()
	var copy := ArenaSkillUpgrades.new()
	upgrades.setup(rules, 100)
	copy.setup(rules, 100)
	upgrades.advance(3, 2, 0, "assassin")
	_check(upgrades.offer(3).is_empty(), "before level 3 there is no offer")
	upgrades.advance(3, 3, 1, "assassin")
	copy.advance(3, 3, 1, "assassin")
	_check(upgrades.offer(3) == copy.offer(3) and upgrades.bot_choice(3, "assassin") == copy.bot_choice(3, "assassin"),
		"same match seed yields identical offer and bot choice")
	_check(not upgrades.choose(3, 6, ArenaSkillUpgrades.Choice.POTENCY, 2), "future tier rejected")
	_check(upgrades.choose(3, 3, ArenaSkillUpgrades.Choice.POTENCY, 2)
		and not upgrades.choose(3, 3, ArenaSkillUpgrades.Choice.POTENCY, 2), "valid choice only once")
	var base := {"kind": "projectile", "damage": 100.0, "cooldown": 10.0}
	var chosen := upgrades.effective_skill(3, 0, base)
	_check(is_equal_approx(float(chosen.damage), 103.5) and base.damage == 100.0, "potency never modifies the shared hero config")
	upgrades.advance(3, 9, 3, "tank")
	var pending := upgrades.offer(3)
	_check(int(pending.level) == 6 and int(pending.slot) == 1, "crossing two levels queues the first unclaimed tier")
	_check(not upgrades.choose(3, 6, ArenaSkillUpgrades.Choice.POTENCY, int(pending.until)), "selection at deadline rejected")
	upgrades.advance(3, 9, int(pending.until), "tank")
	_check(upgrades.choices(3).get(1) == ArenaSkillUpgrades.Choice.TEMPO and int(upgrades.offer(3).level) == 9,
		"expiry uses role default and exposes queued tier 9")
	_check(is_equal_approx(float(upgrades.effective_skill(3, 1, base).cooldown), 9.65), "tempo applies only to selected slot")
	var disabled := rules.duplicate(true)
	disabled.enabled = false
	copy.setup(disabled, 100)
	copy.advance(3, 12, 1, "tank")
	_check(copy.offer(3).is_empty() and copy.choices(3).is_empty(), "feature flag restores default behavior")
	print("SKILL UPGRADES %d/%d" % [_checks - _bad, _checks])
	quit(0 if _bad == 0 else 1)


func _check(ok: bool, label: String) -> void:
	_checks += 1
	if ok:
		print("PASS: ", label)
	else:
		_bad += 1
		push_error(label)
