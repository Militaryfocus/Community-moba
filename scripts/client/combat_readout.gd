class_name ArenaCombatReadout
extends Control
## Canvas-space tactical readout. Anchors use existing render poses; health,
## statuses, clocks, scores and events come exclusively from server snapshots.

signal back_requested
signal own_level_increased

var own_portrait: Texture2D

const BLUE := Color("#65b7ff")
const RED := Color("#ff737f")
const SHIELD := Color("#e8bf68")
const INK := Color("#101923")
const FLOAT_TIME: float = 0.9
const MAX_FLOATS: int = 36

var _snapshot: Dictionary = {}
var _me: Dictionary = {}
var _anchors: Dictionary[int, Vector2] = {}
var _impact_anchors: Dictionary[int, Vector2] = {}
var _heroes: Array[Dictionary] = []
var _floats: Array[Dictionary] = []
var _last_event: int = 0
var _shown_events: Dictionary[int, bool] = {}
var _result_panel: Control = null
var _terminal: bool = false
## Новый уровень своего героя (dev12): уровень из снимка, надпись над героем 1,6 с.
const LEVEL_UP_TIME: float = 1.6
var _wanted: Dictionary[int, bool] = {}
var _my_level: int = 0
var _my_id: int = 0
var _level_up_left: float = 0.0


func _ready() -> void:
	mouse_filter = Control.MOUSE_FILTER_IGNORE


func refresh(snapshot: Dictionary, entities: Array[Dictionary], mine: int, project: Callable, delta: float) -> void:
	if not is_same(_snapshot, snapshot):
		_wanted.clear()
		for row: Dictionary in snapshot.get("entities", []):
			if bool(row.get("wanted", false)):
				_wanted[int(row.id)] = true
	_snapshot = snapshot
	_me = {}
	for row: Dictionary in snapshot.get("entities", []):
		if int(row.id) == mine:
			_me = row
			break
	_tick_level_up(mine, delta)
	_anchors.clear()
	_impact_anchors.clear()
	_heroes.clear()
	for entity: Dictionary in entities:
		var id: int = int(entity.id)
		var is_hero: bool = int(entity.kind) == ArenaConstants.KIND_HERO
		var point: Vector2 = project.call(Vector2(entity.pos), is_hero)
		if not point.is_finite() or not Rect2(Vector2(-90, -90), size + Vector2(180, 180)).has_point(point):
			continue
		_anchors[id] = point
		_impact_anchors[id] = project.call(Vector2(entity.pos), false) if is_hero else point
		if is_hero and bool(entity.alive):
			_heroes.append(entity)
	for i: int in range(_floats.size() - 1, -1, -1):
		var floating: Dictionary = _floats[i]
		floating.age = float(floating.age) + delta
		if float(floating.age) >= FLOAT_TIME or not _anchors.has(int(floating.target)):
			_floats.remove_at(i)
	# Событие считается показанным только когда его цель на экране: повтор того же события
	# в следующем снимке ещё может всплыть, если цель только что попала в кадр (Bugbot, #40).
	var events: Array = snapshot.get("combat_events", [])
	if not events.is_empty():
		var oldest: int = int((events[0] as Dictionary).seq)
		for old: int in _shown_events.keys():
			if old < oldest:
				_shown_events.erase(old)
	for event: Dictionary in events:
		var seq: int = int(event.seq)
		if _shown_events.has(seq):
			continue
		if float(event.amount) < 0.05 and int(event.get("effect", 0)) == 0:
			_shown_events[seq] = true
			continue
		if not _anchors.has(int(event.target)):
			continue
		_shown_events[seq] = true
		_last_event = maxi(_last_event, seq)
		var item: Dictionary = event.duplicate()
		item["age"] = 0.0
		_floats.append(item)
		if _floats.size() > MAX_FLOATS:
			_floats.pop_front()
	queue_redraw()


## Уровень своего героя вырос — показать «Уровень N!». Смена героя (новый матч) не считается.
func _tick_level_up(mine: int, delta: float) -> void:
	_level_up_left = maxf(0.0, _level_up_left - delta)
	if _me.is_empty():
		return
	var level: int = int(_me.get("level", 1))
	if mine == _my_id and _my_level > 0 and level > _my_level:
		_level_up_left = LEVEL_UP_TIME
		own_level_increased.emit()
	_my_id = mine
	_my_level = level


func level_up_showing() -> bool:
	return _level_up_left > 0.0


static func clock_text(ticks: int, round_up: bool = true) -> String:
	# -0.0001: TICK_DT = 1/30 неточно в двоичной записи, ровные секунды не округляются вверх.
	var seconds: int = ceili(float(maxi(0, ticks)) * ArenaConstants.TICK_DT - 0.0001) if round_up else floori(float(maxi(0, ticks)) * ArenaConstants.TICK_DT + 0.0001)
	@warning_ignore("integer_division")
	var mins: int = seconds / 60
	return "%d:%02d" % [mins, seconds % 60]


func _text(c: Vector2, value: String, color: Color, font_size: int = 16) -> void:
	var font: Font = get_theme_default_font()
	var x: float = c.x - font.get_string_size(value, HORIZONTAL_ALIGNMENT_LEFT, -1, font_size).x * 0.5
	var at := Vector2(x, c.y)
	draw_string_outline(font, at, value, HORIZONTAL_ALIGNMENT_LEFT, -1, font_size, 3, Color(0.03, 0.06, 0.09, color.a))
	draw_string(font, at, value, HORIZONTAL_ALIGNMENT_LEFT, -1, font_size, color)


func _draw() -> void:
	if _terminal or _snapshot.is_empty():
		return
	var my_team: int = int(_me.get("team", ArenaConstants.TEAM_PLAYER))
	for row: Dictionary in _heroes:
		_draw_hero(_anchors[int(row.id)], row, int(row.team) == my_team)
	if _level_up_left > 0.0 and _anchors.has(_my_id) and bool(_me.get("alive", false)):
		var fade: float = clampf(_level_up_left * 2.0, 0.0, 1.0)
		var rise: float = (LEVEL_UP_TIME - _level_up_left) * 18.0
		_text(_anchors[_my_id] + Vector2(0.0, -64.0 - rise), tr("HUD_LEVEL_UP") % _my_level, Color(SHIELD, fade), 22)
	for floating: Dictionary in _floats:
		var age: float = float(floating.age)
		var anchor: Vector2 = _anchors[int(floating.target)]
		var color: Color = Color("#99efbe") if bool(floating.heal) else Color("#ffab98")
		color.a = clampf((FLOAT_TIME - age) * 4.0, 0.0, 1.0)
		var amount: float = float(floating.amount)
		var flash: float = ArenaImpactStyle.value("flash_time")
		# Ревью #44: лечение без умения (лагерь) не рисует вспышку удара.
		if age < flash and not (bool(floating.heal) and int(floating.get("effect", 0)) == 0):
			_draw_impact(_impact_anchors[int(floating.target)], int(floating.get("effect", 0)), age / flash)
		if amount < 0.05:
			continue
		var heavy: bool = bool(floating.get("heavy", false))
		if heavy:
			color = Color("#ffde77", color.a)
		var value: String = "%.1f" % amount if amount < 1.0 else str(roundi(amount))
		_text(anchor + Vector2(float(int(floating.seq) % 5 - 2) * 12.0, -42.0 - age * 45.0),
			("+" if bool(floating.heal) else "−") + value, color, int(ArenaImpactStyle.value("heavy_font_size")) if heavy else 18)
	_draw_score(my_team)
	if not _me.is_empty():
		_draw_progression()
	if not _me.is_empty() and not bool(_me.get("alive", true)):
		_draw_death()


## Ревью #44: отдача только от прямых попаданий умением (effect) или тяжёлого удара.
## Тики зон несут effect лишь на первом касании цели, башня — без effect, поэтому
## стоящий в зоне или под башней герой не дёргается. Берётся самое старое
## активное попадание: новое событие не перезапускает идущую отдачу.
static func kicks(event: Dictionary) -> bool:
	return not bool(event.get("heal", false)) and float(event.get("amount", 0.0)) > 0.0 and (int(event.get("effect", 0)) != 0 or bool(event.get("heavy", false)))

func recoil(actor: int) -> float:
	var seconds: float = ArenaImpactStyle.value("kick_time")
	for i: int in range(_floats.size()):
		var event: Dictionary = _floats[i]
		var t: float = float(event.age) / seconds
		if int(event.target) == actor and t < 1.0 and kicks(event):
			return sin(t * PI) * ArenaImpactStyle.value("kick_distance")
	return 0.0


func _draw_impact(at: Vector2, id: int, elapsed: float) -> void:
	var profile: Array = ArenaImpactStyle.style(id)
	var count: int = int(profile[2])
	var extent: float = lerpf(5.0, float(profile[3]), elapsed)
	var tint: Color = Color(ArenaImpactStyle.color(id), 1.0 - elapsed)
	draw_circle(at, extent * (0.25 + 0.15 * elapsed), Color(tint.lerp(Color.WHITE, 0.55), (1.0 - elapsed) * 0.7))
	for ray: int in count:
		var dir: Vector2 = Vector2.from_angle(float(profile[4]) + elapsed * float(id % 3 - 1) + TAU * float(ray) / float(count))
		var tip: Vector2 = at + dir * extent
		if id % 3 == 2:
			draw_circle(tip, extent * 0.12, tint)
		elif id % 3 == 1:
			var side: Vector2 = dir.orthogonal() * extent * 0.15
			draw_colored_polygon(PackedVector2Array([tip, at + dir * extent * 0.45 + side, at + dir * extent * 0.45 - side]), tint)
		else:
			draw_line(at + dir * extent * 0.38, tip, tint, 2.0, true)


func _draw_hero(p: Vector2, row: Dictionary, ally: bool) -> void:
	var color: Color = BLUE if ally else RED
	var hp_max: float = maxf(1.0, float(row.get("hp_max", 1.0)))
	var hp: float = clampf(float(row.get("hp", 0.0)) / hp_max, 0.0, 1.0)
	var shield: float = clampf(float(row.get("shield", 0.0)) / hp_max, 0.0, 1.0)
	var bar := Rect2(p + Vector2(-33.0, -3.0), Vector2(72.0, 8.0))
	draw_rect(bar.grow(1.0), INK)
	draw_rect(Rect2(bar.position, Vector2(bar.size.x * hp, bar.size.y)), color)
	draw_rect(Rect2(bar.position + Vector2(0, 10), Vector2(bar.size.x, 3.0)), INK)
	draw_rect(Rect2(bar.position + Vector2(0, 10), Vector2(bar.size.x * shield, 3.0)), SHIELD)
	# Readout receives visible actors only; the server also filters the channel tail.
	var active: Dictionary = _snapshot.get("active_recalls", {})
	if active.has(int(row.id)) and int(row.id) != _my_id:
		var own: Dictionary = _snapshot.get("own_recall", {})
		var left := int(active[int(row.id)]) - int(_snapshot.tick)
		if left > 0:
			var progress := 1.0 - clampf(float(left) / maxf(1.0, float(own.get("duration", 1))), 0.0, 1.0)
			var channel := Rect2(bar.position + Vector2(0, 15), Vector2(bar.size.x, 3.0))
			draw_rect(channel.grow(1.0), INK)
			draw_rect(Rect2(channel.position, Vector2(channel.size.x * progress, channel.size.y)), Color("#78dce7"))
	draw_circle(p + Vector2(-43.0, 2.0), 9.0, INK)
	draw_arc(p + Vector2(-43.0, 2.0), 8.6, 0, TAU, 14, color, 1.0, true)
	_text(p + Vector2(-43.0, 6.0), str(int(row.get("level", 1))), Color.WHITE, 11)
	if _wanted.has(int(row.id)):
		_text(p + Vector2(0, -31.0), tr("BATTLE_WANTED"), SHIELD, 14)
	var effects: Array[int] = []
	if float(row.get("stun", 0.0)) > 0.0:
		effects.append(0)
	if int(row.get("root_t", 0)) > 0:
		effects.append(1)
	if int(row.get("slow_t", 0)) > 0:
		effects.append(2)
	if int(row.get("taunt_t", 0)) > 0:
		effects.append(3)
	for j: int in effects.size():
		_draw_effect(p + Vector2((float(j) - float(effects.size() - 1) * 0.5) * 19.0, -17.0), effects[j])


func _draw_effect(p: Vector2, kind: int) -> void:
	draw_circle(p, 8.0, INK)
	match kind:
		0: # stun / lightning
			draw_colored_polygon(PackedVector2Array([p + Vector2(1,-6), p + Vector2(-4,1), p,
				p + Vector2(-1,6), p + Vector2(5,-2), p + Vector2(1,-2)]), SHIELD)
		1: # root / tied feet
			draw_line(p + Vector2(-4,-4), p + Vector2(-4,3), Color("#91e2a2"), 2, true)
			draw_line(p + Vector2(4,-4), p + Vector2(4,3), Color("#91e2a2"), 2, true)
			draw_arc(p + Vector2(0,1), 4.0, 0, PI, 12, Color("#91e2a2"), 2, true)
		2: # slow / descending chevrons
			for i: int in 2:
				var q: Vector2 = p + Vector2(0, -4 + 5 * i)
				draw_polyline(PackedVector2Array([q + Vector2(-4,0), q + Vector2(0,3), q + Vector2(4,0)]), BLUE, 1.6, true)
		3: # taunt / attention
			draw_line(p + Vector2(0,-5), p + Vector2(0,1), RED, 2.4, true)
			draw_circle(p + Vector2(0,4), 1.25, RED)


func _draw_score(my_team: int) -> void:
	var center: float = size.x * 0.5
	var clock: String = clock_text(int(_snapshot.get("tick", 0)), false)
	var score: Array = _snapshot.get("score", ["–", "–"])
	var first: int = 1 if my_team == ArenaConstants.TEAM_BOT else 0
	draw_rect(Rect2(center - 122.0, 4.0, 244.0, 54.0), Color(INK, 0.92))
	_text(Vector2(center - 80.0, 24.0), str(score[first]), BLUE, 21)
	_text(Vector2(center + 80.0, 24.0), str(score[1 - first]), RED, 21)
	_text(Vector2(center, 24.0), clock, Color.WHITE, 20)
	var guardian: int = int(_snapshot.get("guardian_t", -1))
	if guardian >= 0:
		_text(Vector2(center, 47.0), tr("BATTLE_GUARDIAN_CLOCK") % clock_text(guardian) if guardian > 0 else tr("BATTLE_GUARDIAN_UP"), SHIELD, 14)


func _draw_progression() -> void:
	var portrait := Rect2(12, 4, 36, 36)
	draw_rect(portrait, INK)
	if own_portrait != null:
		draw_texture_rect(own_portrait, portrait, false)
	if _level_up_left > 0.0:
		draw_rect(portrait.grow(2.0), Color(SHIELD, minf(1.0, _level_up_left)), false, 2.0)
	if not _snapshot.has("own_xp_progress"):
		return
	var bar := Rect2(54, 29, 100, 8)
	draw_rect(bar, INK)
	var fill: float = clampf(float(_snapshot.own_xp_progress), 0.0, 1.0)
	if fill > 0.0:
		draw_rect(Rect2(bar.position, Vector2(bar.size.x * fill, bar.size.y)), SHIELD)
	draw_rect(bar, Color(SHIELD, 0.55), false)


func _draw_death() -> void:
	draw_rect(Rect2(Vector2.ZERO, size), Color(0.08, 0.09, 0.12, 0.42))
	var c: Vector2 = size * 0.5
	draw_rect(Rect2(c - Vector2(150, 47), Vector2(300, 94)), Color(INK, 0.94))
	_text(c + Vector2(0,-11), tr("BATTLE_DEFEATED"), Color.WHITE, 22)
	var timer: int = int(_me.get("respawn_t", 0))
	var subtitle: String = tr("BATTLE_RESPAWN_CLOCK") % clock_text(timer) if timer > 0 else tr("BATTLE_WAITING_RESPAWN")
	_text(c + Vector2(0,26), subtitle, SHIELD, 16)


static func result_rows(result: Dictionary, client: ArenaGameClient, mine: int, my_team: int) -> Array[Dictionary]:
	var lines: Array[Dictionary] = []
	for row: Dictionary in result.get("players", []):
		var id: int = int(row.get("id", 0))
		var cfg: Dictionary = client.hero_cfg_of(id) if client != null else {}
		var name_key: String = str(cfg.get("name_key", ""))
		var team: int = int(row.get("team", -1))
		if team < 0 and client != null:
			for hero: Dictionary in client.lineup():
				if int(hero.id) == id:
					team = int(hero.team)
					break
		lines.append({"id": id, "key": name_key, "mine": id == mine, "ally": team == my_team or id == mine,
			"level": int(row.get("level", 0)), "stats": "%d / %d / %s" % [int(row.get("kills", 0)), int(row.get("deaths", 0)), str(row.get("assists", "–"))]})
	lines.sort_custom(func(a: Dictionary, b: Dictionary) -> bool:
		if bool(a.ally) != bool(b.ally):
			return bool(a.ally)
		return int(a.id) < int(b.id))
	return lines


static func make_score_rows(lines: Array[Dictionary]) -> VBoxContainer:
	var list := VBoxContainer.new()
	list.add_theme_constant_override("separation", 3)
	var heading := Label.new()
	heading.text = "BATTLE_KDA"
	heading.horizontal_alignment = HORIZONTAL_ALIGNMENT_RIGHT
	list.add_child(heading)
	var levels: Array[Label] = []
	var kda_labels: Array[Label] = []
	for line: Dictionary in lines:
		var row := HBoxContainer.new()
		row.custom_minimum_size.y = 25.0
		list.add_child(row)
		var who := Label.new()
		var key: String = str(line.key)
		who.text = "◆ " if bool(line.mine) else ""
		who.text += String(TranslationServer.translate(key)) if not key.is_empty() else String(TranslationServer.translate("BATTLE_HERO_ID")) % int(line.id)
		who.add_theme_color_override("font_color", BLUE if bool(line.ally) else RED)
		who.size_flags_horizontal = Control.SIZE_EXPAND_FILL
		row.add_child(who)
		var level := Label.new()
		var value: int = int(line.get("level", 0))
		level.text = String(TranslationServer.translate("BATTLE_FINAL_LEVEL")) % value if value > 0 else "–"
		level.modulate = SHIELD
		level.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
		row.add_child(level)
		levels.append(level)
		var stats := Label.new()
		stats.text = str(line.stats)
		stats.horizontal_alignment = HORIZONTAL_ALIGNMENT_RIGHT
		row.add_child(stats)
		kda_labels.append(stats)
	# Use one width for every row, including long localized labels.
	var level_width: float = 56.0
	for level: Label in levels:
		level_width = maxf(level_width, level.get_combined_minimum_size().x)
	for level: Label in levels:
		level.custom_minimum_size.x = level_width
	var kda_width: float = 78.0
	for kda: Label in kda_labels:
		kda_width = maxf(kda_width, kda.get_combined_minimum_size().x)
	for kda: Label in kda_labels:
		kda.custom_minimum_size.x = kda_width
	return list


func disable_readout() -> void:
	_terminal = true
	queue_redraw()


func show_results(title: String, result: Dictionary, lines: Array[Dictionary]) -> void:
	disable_readout()
	# Экран итогов поверх джойстика, кнопок умений и «Обзора»: они больше не ловят ввод (Bugbot, #40).
	if get_parent() != null:
		get_parent().move_child(self, -1)
	var shield := ColorRect.new()
	shield.color = Color(0.045, 0.075, 0.1, 0.84)
	shield.mouse_filter = Control.MOUSE_FILTER_STOP
	add_child(shield)
	shield.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	var center := CenterContainer.new()
	shield.add_child(center)
	center.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	var panel := PanelContainer.new()
	panel.custom_minimum_size.x = minf(480.0, maxf(260.0, size.x - 38.0))
	center.add_child(panel)
	var style := StyleBoxFlat.new()
	style.bg_color = INK
	style.set_corner_radius_all(12)
	style.set_content_margin_all(15.0)
	panel.add_theme_stylebox_override("panel", style)
	var rows := VBoxContainer.new()
	rows.add_theme_constant_override("separation", 7)
	panel.add_child(rows)
	var headline := Label.new()
	headline.text = title
	headline.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	headline.add_theme_font_size_override("font_size", 28)
	rows.add_child(headline)
	var details := Label.new()
	details.text = tr("RESULT_DURATION") % clock_text(int(result.get("ticks", 0)), false)
	details.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	rows.add_child(details)
	var scroll := ScrollContainer.new()
	scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	scroll.custom_minimum_size.y = clampf(size.y - 190.0, 94.0, maxf(94.0, float(lines.size() + 1) * 28.0))
	rows.add_child(scroll)
	var list: VBoxContainer = make_score_rows(lines)
	list.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	scroll.add_child(list)
	var back := Button.new()
	back.text = tr("MATCH_MENU_BTN")
	back.custom_minimum_size.y = 43.0
	back.pressed.connect(func() -> void: back_requested.emit())
	rows.add_child(back)
	_result_panel = panel
