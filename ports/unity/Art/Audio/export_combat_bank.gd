extends SceneTree

func _initialize() -> void:
	var cfg := JSON.parse_string(FileAccess.get_file_as_string("res://data/balance/combat_audio.json")) as Dictionary
	var rate: int = int(cfg.sample_rate)
	var dir := OS.get_environment("RUBEZH_WAV_OUT")
	if dir.is_empty() or DirAccess.make_dir_recursive_absolute(dir) != OK:
		push_error("Cannot open combat WAV export directory")
		quit(1)
		return
	var rows: Dictionary = {}
	for cue: String in cfg.cues:
		rows[cue] = [cue, cfg.cues[cue]]
	for hero: String in cfg.hero_notes:
		for slot: int in range(cfg.skills.size()):
			var shape: Array = cfg.skills[slot].duplicate()
			shape[0] = float(shape[0]) * float(cfg.hero_notes[hero])
			rows["%s_skill_%d" % [hero, slot + 1]] = ["%s:%d" % [hero, slot], shape]
	for name: String in rows:
		var spec: Array = rows[name]
		var pcm: PackedByteArray = ArenaCombatSound._synthesize(spec[0], spec[1], rate)
		var file := FileAccess.open(dir.path_join(name + ".wav"), FileAccess.WRITE)
		if file == null or pcm.is_empty():
			push_error("Failed to export " + name)
			quit(2)
			return
		file.store_buffer("RIFF".to_ascii_buffer())
		file.store_32(36 + pcm.size())
		file.store_buffer("WAVEfmt ".to_ascii_buffer())
		file.store_32(16)
		file.store_16(1)
		file.store_16(1)
		file.store_32(rate)
		file.store_32(2 * rate)
		file.store_16(2)
		file.store_16(16)
		file.store_buffer("data".to_ascii_buffer())
		file.store_32(pcm.size())
		file.store_buffer(pcm)
		file.close()
	print("ORIGINAL_AUDIO_BANK ", rows.size(), " clips @ ", rate)
	quit()
