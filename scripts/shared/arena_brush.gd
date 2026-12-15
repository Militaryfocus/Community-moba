class_name ArenaBrush
extends RefCounted

## Shared geometry only: map coordinates, no scene nodes or collision bodies.
class Zone:
	var pos: Vector2
	var radii: Vector2

	func _init(center: Vector2, axis_radii: Vector2) -> void:
		pos = center
		radii = axis_radii

	func contains(point: Vector2) -> bool:
		return ((point - pos) / radii).length_squared() <= 1.0


static func zones(map_cfg: Dictionary) -> Array[Zone]:
	var result: Array[Zone] = []
	var entries: Variant = map_cfg.get("brushes", [])
	if not entries is Array:
		return result
	for raw: Variant in entries:
		if not raw is Dictionary:
			continue
		var row: Dictionary = raw
		var center: Vector2 = _pair(row.get("pos", []))
		var radius: Vector2 = _pair(row.get("radii", []))
		if center.is_finite() and radius.is_finite() and minf(radius.x, radius.y) > 0.0:
			result.append(Zone.new(center, radius))
	return result


static func index_at(all_zones: Array[Zone], point: Vector2) -> int:
	for i: int in all_zones.size():
		if all_zones[i].contains(point):
			return i
	return -1


static func _pair(raw: Variant) -> Vector2:
	if not raw is Array or raw.size() != 2:
		return Vector2.INF
	var p: Array = raw
	if not (p[0] is int or p[0] is float) or not (p[1] is int or p[1] is float):
		return Vector2.INF
	return Vector2(float(p[0]), float(p[1]))
