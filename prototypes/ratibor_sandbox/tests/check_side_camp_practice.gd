extends SceneTree
var passed: int = 0
var failed: int = 0

func _initialize() -> void:
	_run.call_deferred()

func _run() -> void:
	var world: MapWorld = (load("res://maps/rubezh_v2.tscn") as PackedScene).instantiate() as MapWorld
	root.add_child(world)
	var c: SideCampPractice = SideCampPractice.new()
	root.add_child(c)
	c.setup(world.life)
	var player: UnitState = UnitState.new(2600)
	player.hp = 1500
	_check(c.mobs.size() == 4, "four actual encounter mobs attached to their own 3D models")
	var east: SideCampPractice.Mob = c.mobs[2]
	var west: SideCampPractice.Mob = c.mobs[0]
	var west_near: Vector3 = west.home + Vector3(0,0,-1.48)
	_check(c.hit(west, 999, Vector3.ZERO, player) == 0.0, "cannot hoard distant mobs")
	_check(c.step(.05, west_near) == 0.0 and west.phase == SideCampPractice.State.WINDUP and west.mark.visible,
		"near approach shows 3D attack warning")
	_check(c.step(.80, west.home + Vector3(0,0,1.48)) == 0.0, "leave the original 3D bite direction")
	_check(c.hit(west, 999, west_near, player) == 360.0 and player.hp > 1500.0 and not west.art.visible,
		"local west model dies and the player heals")
	c.step(55.0, Vector3.ZERO)
	_check(west.phase == SideCampPractice.State.DOWN, "one monster does not respawn by itself")
	for i: int in 3:
		c.step(4.15, Vector3.ZERO)
	var west_pair: SideCampPractice.Mob = c.mobs[1]
	c.hit(west_pair, 999, west_pair.home, player)
	c.step(48.1, Vector3.ZERO)
	_check(west.art.visible and west_pair.art.visible, "whole cleared camp respawns")
	c.hit(east, 999, east.home, player)
	_check(is_equal_approx(c.speed_factor(), 1.18), "local east haste uses authoritative camp tuning")
	c.step(13.1, Vector3.ZERO)
	_check(is_equal_approx(c.speed_factor(), 1.0), "haste expires")
	print("3D CAMPS %d/%d" % [passed, passed+failed])
	quit(0 if failed == 0 else 1)

func _check(ok: bool, label: String) -> void:
	if ok:
		passed += 1
	else:
		failed += 1
	print(("PASS: " if ok else "FAIL: ") + label)
