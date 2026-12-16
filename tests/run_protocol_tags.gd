extends SceneTree
## Every optional TLV tail of INPUT/SNAP/RESULT must have its own tag: two features
## with one tag silently drop one tail in _read_tails (last one wins).
## godot --headless --path . -s tests/run_protocol_tags.gd

func _initialize() -> void:
	var re := RegEx.new()
	re.compile("^const\\s+(\\w*TAG\\w*)\\s*(?::\\s*int)?\\s*:?=\\s*0x([0-9a-fA-F]+)")
	var seen: Dictionary = {}
	var failed := 0
	var count := 0
	for file: String in DirAccess.get_files_at("res://scripts/shared"):
		if not file.ends_with(".gd"):
			continue
		var path := "res://scripts/shared/" + file
		for line: String in FileAccess.get_file_as_string(path).split("\n"):
			var m := re.search(line.strip_edges())
			if m == null:
				continue
			count += 1
			var value := m.get_string(2).hex_to_int()
			var owner := "%s:%s" % [file, m.get_string(1)]
			if seen.has(value):
				failed += 1
				printerr("FAIL: tag 0x%02x used by %s and %s" % [value, seen[value], owner])
			else:
				seen[value] = owner
	if count < 6:
		failed += 1
		printerr("FAIL: expected at least 6 protocol tags, found %d" % count)
	print("PROTOCOL TAGS %d/%d unique" % [count - failed, count])
	quit(1 if failed > 0 else 0)
