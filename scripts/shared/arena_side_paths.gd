class_name ArenaSidePaths
extends RefCounted
## Route data and geometry use simulation metres: +y faces the red base.

static func paths(map_cfg: Dictionary) -> Array[Dictionary]:
	var routes: Array[Dictionary] = []
	for raw: Variant in map_cfg.get("side_paths", []):
		if not raw is Dictionary:
			continue
		var record: Dictionary = raw
		var points := PackedVector2Array()
		var width: float = float(record.get("width", 0.0))
		for xy: Variant in record.get("points", []):
			if xy is Array and xy.size() == 2:
				points.append(Vector2(float(xy[0]), float(xy[1])))
		if width <= 0.0 or points.size() < 2:
			continue
		var bounds := Rect2(points[0], Vector2.ZERO)
		for point: Vector2 in points:
			bounds = bounds.expand(point)
		routes.append({"id": str(record.get("id", "")), "team": int(record.get("team", -1)),
			"width": width, "points": points, "bounds": bounds.grow(width * 0.5)})
	return routes


static func path_at(routes: Array[Dictionary], at: Vector2) -> String:
	for route: Dictionary in routes:
		if not (route.bounds as Rect2).has_point(at):
			continue
		var points: PackedVector2Array = route.points
		var radius: float = float(route.width) * 0.5
		for i: int in range(1, points.size()):
			var nearest: Vector2 = Geometry2D.get_closest_point_to_segment(at, points[i - 1], points[i])
			if nearest.distance_squared_to(at) <= radius * radius:
				return str(route.id)
	return ""
