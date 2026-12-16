extends SceneTree

var _bad: int = 0
var _total: int = 0


func _initialize() -> void:
	var cfg: Dictionary = JSON.parse_string(FileAccess.get_file_as_string("res://data/balance/strazh.json"))
	var rules := ArenaStrazhBlessing.new()
	rules.configure(cfg)
	var now: int = 300 * ArenaConstants.TICK_RATE
	var deadline: int = now + 8 * ArenaConstants.TICK_RATE
	rules.grant(0, now, 0, true)
	_check(rules.consume_wave(0).is_empty(), "pending choice does not consume a wave")
	_check(not rules.choose(1, now, 0, 2), "other team cannot spend the reward")
	_check(not rules.choose(0, now, 2, 2), "invalid route rejected")
	_check(rules.choose(0, deadline - 1, 1, 2), "valid choice received before deadline")
	_check(not rules.choose(0, deadline - 1, 0, 2), "choice cannot be overwritten")
	_check(int(rules.consume_wave(0).route) == 1, "wave uses chosen route")
	_check(not bool(rules.consume_wave(0).banner), "second wave has no banner")
	_check(bool(rules.consume_wave(0).banner), "third wave has banner")
	_check(rules.consume_wave(0).is_empty(), "no fourth enhanced wave")
	rules.grant(1, now, 0, true)
	_check(not rules.advance(1, deadline - 1, 1), "fallback waits full selection window")
	_check(not rules.choose(1, deadline, 0, 2), "late client choice rejected")
	_check(rules.advance(1, deadline, 1), "fallback chooses at deadline")
	_check(int(rules.consume_wave(1).route) == 1, "fallback route used")
	rules.grant(0, now, -1, false)
	_check(int(rules.consume_wave(0).route) == -1, "whole wave needs no choice")
	rules.finish()
	_check(rules.status(0).is_empty() and rules.status(1).is_empty(), "match end clears all blessings")
	print("STRAZH_BLESSING state: %d/%d" % [_total - _bad, _total])
	quit(0 if _bad == 0 else 1)


func _check(ok: bool, label: String) -> void:
	_total += 1
	if not ok:
		_bad += 1
		push_error(label)
