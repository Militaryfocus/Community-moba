extends SceneTree
const MAP: PackedScene = preload("res://maps/rubezh_v2.tscn")
var failed: int = 0

func _initialize() -> void:
	_run.call_deferred()

func _run() -> void:
	var world: MapWorld = MAP.instantiate() as MapWorld
	root.add_child(world)
	var boss: GuardianEncounter = GuardianEncounter.new()
	root.add_child(boss)
	boss.setup(world.guardian_art)
	var skeletons: Array[Node] = world.guardian_art.find_children("*", "Skeleton3D", true, false)
	_check(skeletons.size() == 1, "skinned 3D statue is loaded")
	_check(boss.advance(0.10, Vector3(0, 0, 7.8)) == 0.0 and boss.phase == GuardianEncounter.Phase.SLEEP, "outside the lair stays asleep")
	_check(boss.advance(0.10, Vector3(0, 0, 4.4)) == 0.0 and boss.phase == GuardianEncounter.Phase.WAKING, "hero's approach awakens it, no instant damage")
	boss.advance(0.75, Vector3(0, 0, 4.4))
	var warning: MeshInstance3D = boss.get_node("GroundWarning") as MeshInstance3D
	_check(boss.phase == GuardianEncounter.Phase.WARNING and warning.visible and warning.mesh != null, "ground telegraph starts before strike")
	var s: Skeleton3D = skeletons[0] as Skeleton3D
	var right: int = s.find_bone("ArmR")
	var rest: Quaternion = s.get_bone_pose_rotation(right)
	_check(boss.advance(0.47, Vector3(0, 0, 4.4)) == 0.0 and not s.get_bone_pose_rotation(right).is_equal_approx(rest), "rigged arm winds up before impact")
	_check(boss.advance(0.50, Vector3(4.4, 0, 0)) == 0.0 and boss.phase == GuardianEncounter.Phase.RECOVERY, "sidestep dodges the locked frontal sweep")
	boss.advance(0.95, Vector3(0, 0, 4.0))
	_check(boss.phase == GuardianEncounter.Phase.WARNING and boss.pattern == GuardianEncounter.Pattern.SWEEP, "practice repeats the online telegraphed sector")
	_check(boss.advance(GuardianEncounter.SWEEP_WARN + 0.01, Vector3(0, 0, 4.0)) == GuardianEncounter.DAMAGE, "sector deals server damage at its promised impact")
	_check(boss.advance(0.03, Vector3(0, 0, 4.0)) == 0.0, "no double damage")
	boss.advance(0.90, Vector3(0, 0, 4.0))
	_check(boss.advance(0.94, Vector3(0, 0, 4.0)) == GuardianEncounter.DAMAGE, "remaining in the frontal sweep takes damage")
	boss.advance(1.25, Vector3(0, 0, 10.1))
	_check(boss.phase == GuardianEncounter.Phase.SLEEP and not warning.visible and boss.hp == GuardianEncounter.MAX_HP, "leave the lair: attack cancels and guardian resets")
	boss.advance(.03, Vector3(0, 0, 4.0))
	_check(boss.wounded(9999.0, Vector3(0, 0, 12.0)) == 0.0 and boss.hp > 0.0, "out-of-range pokes do not injure")
	_check(boss.wounded(9999.0, Vector3(0, 0, 3.2)) == GuardianEncounter.MAX_HP and boss.phase == GuardianEncounter.Phase.DEFEATED,
		"guardian has real health and can be defeated")
	boss.advance(GuardianEncounter.RESPAWN + 1.0, Vector3(0, 0, 10.0))
	_check(boss.phase == GuardianEncounter.Phase.SLEEP and boss.hp == GuardianEncounter.MAX_HP, "repeatable practice after respawn")
	_check(world.forest_art.brush_placements.size() == 8 and world.forest_art.trees_drawn > 80, "eight brush zones and full-map 3D forest")
	var stones: SanctuaryStones = SanctuaryStones.new()
	var state: UnitState = UnitState.new(2600)
	state.hp = 1500
	var west: Vector3 = Vector3(-13, 0, 0)
	var east: Vector3 = Vector3(13, 0, 0)
	stones.tick(1.0, west, west, east, state)
	_check(is_equal_approx(state.hp, 1544.0), "western stone heals a living hero in its area")
	_check(stones.tick(0.03, east, west, east, state) and stones.speed_left == 40.0, "east stone grants forty-second speed buff on entry")
	stones.tick(40.0, east, west, east, state)
	_check(stones.speed_left == 0.0, "standing in speed does not renew it forever")
	state.hp = 0
	stones.tick(1.0, west, west, east, state)
	_check(state.hp == 0.0, "healing does not resurrect")
	print("GUARDIAN ENCOUNTER OK" if failed == 0 else "GUARDIAN ENCOUNTER FAIL: %d" % failed)
	quit(0 if failed == 0 else 1)

func _check(ok: bool, label: String) -> void:
	print(("PASS: " if ok else "FAIL: ") + label)
	if not ok:
		failed += 1
