extends SceneTree
## Проверка входа через реальную сцену, касаний джойстика/кнопок и попаданий.

const GAME: PackedScene = preload("res://main.tscn")

var _failed: bool = false


func _initialize() -> void:
	_run.call_deferred()


func _run() -> void:
	TranslationServer.set_locale("ru")
	var game: Node3D = GAME.instantiate() as Node3D
	root.add_child(game)
	await process_frame
	await process_frame
	var prologue: RatiborPrologue = game.prologue
	var hud: Hud = game.hud
	var hero: HeroView = game.hero
	var kit: RatiborKit = game.kit
	var joy_origin: Vector2 = hud.joystick.get_global_rect().get_center()
	_check(prologue.step == RatiborPrologue.Step.IDLE, "sandbox starts in free mode")
	_check(prologue._start.get_global_rect().size.y >= 44.0, "start is a touch-sized button")
	for locale: String in ["ru", "en", "id", "tl", "zh_CN"]:
		TranslationServer.set_locale(locale)
		_check(TranslationServer.translate("PROLOGUE_ISKRA") != &"PROLOGUE_ISKRA", "dialogue localized: " + locale)
	TranslationServer.set_locale("ru")

	_click(prologue._start)
	_check(prologue.step == RatiborPrologue.Step.WALK, "start button opens the first objective")
	_check(prologue._marker.visible, "road marker visible")
	hud.open_items()
	_check(not prologue.visible and not prologue._marker.visible, "items modal hides prologue and marker")
	hud.items_panel.close()
	_check(prologue.visible and prologue._marker.visible, "closing items restores the objective")

	_touch(1, joy_origin, true)
	_drag(1, joy_origin + Vector2.UP * 100.0)
	_check(await _until(func() -> bool: return prologue.step == RatiborPrologue.Step.ATTACK, 100), "touch joystick takes Ratibor to the road marker")
	_check(hud.attack_button.highlighted and not hud.skill_buttons[RatiborKit.SKILL_SPEAR].highlighted, "only basic attack is highlighted")
	hud.joystick.notification(Node.NOTIFICATION_WM_WINDOW_FOCUS_OUT)
	_touch(1, joy_origin, false)
	_check(hud.joystick.output == Vector2.ZERO, "focus loss releases movement")

	# Само нажатие или удар другого типа не засчитываются.
	prologue.register_hit(RatiborKit.SKILL_DASH)
	_check(prologue.step == RatiborPrologue.Step.ATTACK, "wrong skill cannot satisfy basic attack")
	var basic: Vector2 = hud.attack_button.get_global_rect().get_center()
	_touch(2, basic, true)
	_check(await _until(func() -> bool: return prologue.step == RatiborPrologue.Step.SPEAR, 30), "real basic hit unlocks spear")
	_touch(2, basic, false)
	_check(not hud.attack_button.highlighted and hud.skill_buttons[RatiborKit.SKILL_SPEAR].highlighted, "only spear is highlighted")
	# Ждём дольше периода атаки манекена (1,5 с), чтобы он успел бы ударить.
	var wait_frames: int = ceili((DummySim.ATTACK_INTERVAL + 0.3) * float(Engine.physics_ticks_per_second))
	for i: int in range(wait_frames):
		await physics_frame
	_check(kit.state.hp == kit.state.max_hp, "dummy does not damage player in prologue")
	_check(prologue.step == RatiborPrologue.Step.SPEAR, "no automatic progression while waiting")

	var spear: Vector2 = hud.skill_buttons[RatiborKit.SKILL_SPEAR].get_global_rect().get_center()
	_touch(3, spear, true)
	_touch(3, spear, false)
	_check(await _until(func() -> bool: return prologue.step == RatiborPrologue.Step.RETURN, 30), "real spear impact unlocks return")
	_check(prologue._marker.visible, "home marker visible")
	_touch(4, joy_origin, true)
	_drag(4, joy_origin + Vector2.DOWN * 100.0)
	_check(await _until(func() -> bool: return prologue.step == RatiborPrologue.Step.COMPLETE, 120), "returning home completes the prologue")
	_touch(4, joy_origin, false)
	_check(not prologue._marker.visible, "completion hides marker")

	await process_frame
	_click(prologue._start)
	_check(prologue.step == RatiborPrologue.Step.WALK and hero.position.distance_to(game.HERO_SPAWN) < 0.1, "replay restarts from spawn")
	await process_frame
	_click(prologue._leave)
	_check(prologue.step == RatiborPrologue.Step.IDLE and not prologue._marker.visible, "skip returns to free practice")
	hero.position = game.DUMMY_SPAWN + Vector3(0, 0, 1.0)
	_check(await _until(func() -> bool: return kit.state.hp < kit.state.max_hp, 65), "normal dummy combat restored on skip")
	print("PROLOGUE FAIL" if _failed else "PROLOGUE OK")
	quit(1 if _failed else 0)


func _until(test: Callable, frames: int) -> bool:
	for i: int in range(frames):
		if bool(test.call()):
			return true
		await physics_frame
	return bool(test.call())


func _check(condition: bool, label: String) -> void:
	print(("PASS: " if condition else "FAIL: ") + label)
	if not condition:
		_failed = true


func _click(button: Button) -> void:
	for down: bool in [true, false]:
		var event: InputEventMouseButton = InputEventMouseButton.new()
		event.button_index = MOUSE_BUTTON_LEFT
		event.position = button.get_global_rect().get_center()
		event.pressed = down
		root.push_input(event, true)


func _touch(index: int, pos: Vector2, down: bool) -> void:
	var event: InputEventScreenTouch = InputEventScreenTouch.new()
	event.index = index
	event.position = pos
	event.pressed = down
	root.push_input(event, true)


func _drag(index: int, pos: Vector2) -> void:
	var event: InputEventScreenDrag = InputEventScreenDrag.new()
	event.index = index
	event.position = pos
	root.push_input(event, true)
