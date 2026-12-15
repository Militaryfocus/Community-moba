class_name ItemsPanel
extends Control
## Превью предметов (арт v1): 3 × 3 значка с названиями. Магазина и логики пока нет.
## Тексты — ключи перевода из i18n/items.csv (ru, en, id, tl, zh_CN).

signal closed

const ITEMS: Array[Array] = [
	["bulat_sword", "ITEM_BULAT_SWORD", 0],
	["varyag_axe", "ITEM_VARYAG_AXE", 0],
	["falcon_bow", "ITEM_FALCON_BOW", 0],
	["chainmail", "ITEM_CHAINMAIL", 1],
	["ostrog_shield", "ITEM_OSTROG_SHIELD", 1],
	["vityaz_helmet", "ITEM_VITYAZ_HELMET", 1],
	["volkhv_staff", "ITEM_VOLKHV_STAFF", 2],
	["obereg", "ITEM_OBEREG", 2],
	["skorokhody_boots", "ITEM_SKOROKHODY", 2],
]
const GROUPS: Array[String] = ["ITEM_GROUP_ATTACK", "ITEM_GROUP_DEFENSE", "ITEM_GROUP_MAGIC"]
const GROUP_COLORS: Array[Color] = [Color(1.0, 0.5, 0.4), Color(0.5, 0.75, 1.0), Color(0.45, 0.95, 0.8)]


func _ready() -> void:
	set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	mouse_filter = Control.MOUSE_FILTER_STOP
	var dim: ColorRect = ColorRect.new()
	dim.color = Color(0, 0, 0, 0.55)
	dim.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	dim.mouse_filter = Control.MOUSE_FILTER_STOP
	dim.gui_input.connect(func(e: InputEvent) -> void:
		if (e is InputEventMouseButton and (e as InputEventMouseButton).pressed) or (e is InputEventScreenTouch and (e as InputEventScreenTouch).pressed):
			close())
	add_child(dim)
	var panel: PanelContainer = PanelContainer.new()
	var sb: StyleBoxFlat = StyleBoxFlat.new()
	sb.bg_color = Color(0.08, 0.09, 0.11, 0.95)
	sb.set_corner_radius_all(12)
	sb.border_color = Color(1, 0.7, 0.12, 0.85)
	sb.set_border_width_all(2)
	sb.set_content_margin_all(14)
	panel.add_theme_stylebox_override("panel", sb)
	panel.set_anchors_and_offsets_preset(Control.PRESET_CENTER)
	panel.grow_horizontal = Control.GROW_DIRECTION_BOTH
	panel.grow_vertical = Control.GROW_DIRECTION_BOTH
	add_child(panel)
	var col: VBoxContainer = VBoxContainer.new()
	col.add_theme_constant_override("separation", 8)
	panel.add_child(col)
	var title: Label = Label.new()
	title.text = "ITEMS_TITLE"
	title.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	title.add_theme_font_size_override("font_size", 20)
	title.add_theme_color_override("font_color", Color(1, 0.85, 0.5))
	col.add_child(title)
	var grid: GridContainer = GridContainer.new()
	grid.columns = 3
	grid.add_theme_constant_override("h_separation", 18)
	grid.add_theme_constant_override("v_separation", 6)
	col.add_child(grid)
	for it: Array in ITEMS:
		var cell: VBoxContainer = VBoxContainer.new()
		cell.custom_minimum_size = Vector2(170, 0)
		cell.add_theme_constant_override("separation", 0)
		var icon: TextureRect = TextureRect.new()
		icon.texture = load("res://assets/art/items/%s.png" % it[0]) as Texture2D
		icon.custom_minimum_size = Vector2(96, 96)
		icon.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
		icon.stretch_mode = TextureRect.STRETCH_KEEP_ASPECT_CENTERED
		cell.add_child(icon)
		var name_label: Label = Label.new()
		name_label.text = it[1]
		name_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
		name_label.add_theme_font_size_override("font_size", 16)
		cell.add_child(name_label)
		var g: int = it[2]
		var group: Label = Label.new()
		group.text = GROUPS[g]
		group.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
		group.add_theme_font_size_override("font_size", 12)
		group.add_theme_color_override("font_color", GROUP_COLORS[g])
		cell.add_child(group)
		grid.add_child(cell)
	var close_btn: Button = Button.new()
	close_btn.text = "ITEMS_CLOSE"
	close_btn.focus_mode = Control.FOCUS_NONE
	close_btn.add_theme_font_size_override("font_size", 18)
	close_btn.custom_minimum_size = Vector2(160, 40)
	close_btn.size_flags_horizontal = Control.SIZE_SHRINK_CENTER
	close_btn.pressed.connect(close)
	col.add_child(close_btn)


func close() -> void:
	visible = false
	closed.emit()
