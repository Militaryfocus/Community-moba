extends SceneTree
## Баланс и строки песочницы вынесены из кода (Codex/Bugbot): числа —
## res://balance/sandbox.json, тексты — i18n/sandbox.csv. Поведение прежнее:
## значения совпадают с бывшими константами кода.

var _failed: bool = false


func _initialize() -> void:
	var expect: Dictionary = {
		"MAX_HP": 2600.0, "ATTACK": 115.0, "MOVE_SPEED": 5.0, "BODY_RADIUS": 0.45, "ATTACK_RANGE": 1.8,
		"ATTACK_INTERVAL": 1.0 / 0.9, "ACQUIRE_RANGE": 7.0, "CONE_HALF_ANGLE_DEG": 60.0, "CONE_RANGE": 2.0,
		"CONE_MULT": 1.2, "SPEAR_RANGE": 9.0, "SPEAR_SPEED": 20.0, "SPEAR_WIDTH": 0.8, "SPEAR_SLOW": 0.3,
		"SPEAR_SLOW_TIME": 1.5, "DASH_DISTANCE": 5.0, "DASH_TIME": 0.25, "DASH_STUN": 0.75, "ULT_RADIUS": 4.0,
		"ULT_DR": 0.35, "ULT_DR_TIME": 4.0, "ULT_TAUNT": 1.25, "PASSIVE_THRESHOLD": 0.4, "PASSIVE_SHIELD": 0.12,
		"PASSIVE_TIME": 4.0, "PASSIVE_CD": 30.0, "RESPAWN_TIME": 3.0,
	}
	var kit_values: Dictionary = {
		"MAX_HP": RatiborKit.MAX_HP, "ATTACK": RatiborKit.ATTACK, "MOVE_SPEED": RatiborKit.MOVE_SPEED,
		"BODY_RADIUS": RatiborKit.BODY_RADIUS, "ATTACK_RANGE": RatiborKit.ATTACK_RANGE,
		"ATTACK_INTERVAL": RatiborKit.ATTACK_INTERVAL, "ACQUIRE_RANGE": RatiborKit.ACQUIRE_RANGE,
		"CONE_HALF_ANGLE_DEG": RatiborKit.CONE_HALF_ANGLE_DEG, "CONE_RANGE": RatiborKit.CONE_RANGE,
		"CONE_MULT": RatiborKit.CONE_MULT, "SPEAR_RANGE": RatiborKit.SPEAR_RANGE, "SPEAR_SPEED": RatiborKit.SPEAR_SPEED,
		"SPEAR_WIDTH": RatiborKit.SPEAR_WIDTH, "SPEAR_SLOW": RatiborKit.SPEAR_SLOW, "SPEAR_SLOW_TIME": RatiborKit.SPEAR_SLOW_TIME,
		"DASH_DISTANCE": RatiborKit.DASH_DISTANCE, "DASH_TIME": RatiborKit.DASH_TIME, "DASH_STUN": RatiborKit.DASH_STUN,
		"ULT_RADIUS": RatiborKit.ULT_RADIUS, "ULT_DR": RatiborKit.ULT_DR, "ULT_DR_TIME": RatiborKit.ULT_DR_TIME,
		"ULT_TAUNT": RatiborKit.ULT_TAUNT, "PASSIVE_THRESHOLD": RatiborKit.PASSIVE_THRESHOLD,
		"PASSIVE_SHIELD": RatiborKit.PASSIVE_SHIELD, "PASSIVE_TIME": RatiborKit.PASSIVE_TIME,
		"PASSIVE_CD": RatiborKit.PASSIVE_CD, "RESPAWN_TIME": RatiborKit.RESPAWN_TIME,
	}
	for key: String in expect.keys():
		_check(is_equal_approx(float(kit_values[key]), float(expect[key])), "RatiborKit.%s = %s" % [key, str(kit_values[key])])
	_check(RatiborKit.CONE_EVERY == 4, "CONE_EVERY = 4")
	_check(RatiborKit.COOLDOWNS == [7.0, 11.0, 50.0], "перезарядки 7/11/50: %s" % str(RatiborKit.COOLDOWNS))
	_check(is_equal_approx(RatiborKit.spear_damage(), 180.0 + 0.7 * 115.0), "урон копья 260.5: %s" % RatiborKit.spear_damage())
	_check(is_equal_approx(RatiborKit.dash_damage(), 140.0 + 0.5 * 115.0), "урон рывка 197.5: %s" % RatiborKit.dash_damage())
	var kit: RatiborKit = RatiborKit.new()
	_check(is_equal_approx(kit.state.max_hp, 2600.0), "новый набор с hp из данных")
	_check(is_equal_approx(DummySim.MAX_HP, 5000.0) and is_equal_approx(DummySim.BODY_RADIUS, 0.5) and is_equal_approx(DummySim.ATTACK_DAMAGE, 40.0) and is_equal_approx(DummySim.ATTACK_INTERVAL, 1.5) and is_equal_approx(DummySim.ATTACK_RANGE, 2.0) and is_equal_approx(DummySim.RESPAWN_TIME, 3.0), "манекен: числа из данных")
	# Ревью PR #34 п.4: тренировочный Страж — те же числа, что у сервера (data/balance/strazh.json корня).
	var srv_path: String = ProjectSettings.globalize_path("res://").path_join("../../data/balance/strazh.json")
	var srv: Variant = JSON.parse_string(FileAccess.get_file_as_string(srv_path))
	if srv is Dictionary:
		var local: Dictionary = SandboxBalance.section("guardian")
		for key: String in ["hp_max", "attack_range", "attack_damage", "attack_cooldown", "attack_windup_sec", "attack_half_angle_deg", "respawn_sec"]:
			_check(is_equal_approx(float(local.get(key, -1.0)), float((srv as Dictionary).get(key, -2.0))), "Страж песочницы = сервер: " + key)
		_check(is_equal_approx(GuardianEncounter.MAX_HP, float((srv as Dictionary).hp_max)) and is_equal_approx(GuardianEncounter.SWEEP_M, float((srv as Dictionary).attack_range)), "GuardianEncounter читает эти числа")
	else:
		print("SKIP: серверный strazh.json не найден рядом (отдельная копия песочницы)")
	var dummy: DummySim = DummySim.new()
	_check(is_equal_approx(dummy.state.max_hp, 5000.0) and is_equal_approx(dummy.attack_timer, 1.5), "новый манекен с числами из данных")
	# Тексты: каждый ключ sandbox.csv переведён на 5 языков, плейсхолдеры как в ru.
	var file: FileAccess = FileAccess.open("res://i18n/sandbox.csv", FileAccess.READ)
	var header: PackedStringArray = file.get_csv_line()
	var keys: Array[String] = []
	while not file.eof_reached():
		var row: PackedStringArray = file.get_csv_line()
		if row.size() == header.size() and not row[0].is_empty():
			keys.append(row[0])
			var ru_marks: int = row[1].count("%d")
			for col: int in range(1, header.size()):
				_check(not row[col].is_empty() and row[col].count("%d") == ru_marks, "%s/%s заполнен, плейсхолдеров %d" % [row[0], header[col], ru_marks])
	_check(keys.size() >= 20, "ключей текстов песочницы: %d" % keys.size())
	for locale: String in ["ru", "en", "id", "tl", "zh_CN"]:
		TranslationServer.set_locale(locale)
		for key: String in keys:
			_check(TranslationServer.translate(key) != StringName(key), "перевод %s для %s (нужен --import)" % [key, locale])
	TranslationServer.set_locale("ru")
	_check(TranslationServer.translate("SB_ULT_TOAST") % [35, 4] == "Клич Рубежа! −35% урона на 4 с", "русский текст клича прежний")
	# В коде песочницы не осталось пользовательских строк кириллицей.
	var cyr: RegEx = RegEx.create_from_string("\"[^\"]*[\\x{0400}-\\x{04FF}][^\"]*\"")
	for path: String in ["res://scripts/main.gd", "res://scripts/ui/hud.gd"]:
		var lines: PackedStringArray = FileAccess.get_file_as_string(path).split("\n")
		for i: int in range(lines.size()):
			var ln: String = lines[i].strip_edges()
			if ln.begins_with("#") or ln.contains("push_warning") or ln.contains("push_error"):
				continue
			_check(cyr.search(ln) == null, "%s:%d без строк в коде: %s" % [path, i + 1, ln])
	print("SANDBOX DATA OK" if not _failed else "SANDBOX DATA FAILED")
	quit(1 if _failed else 0)


func _check(condition: bool, label: String) -> void:
	if not condition:
		_failed = true
		print("FAIL: " + label)
