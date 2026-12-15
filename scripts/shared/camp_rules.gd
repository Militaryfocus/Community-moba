class_name ArenaCampRules
## Timing and distances shared by server, client preview and deterministic tests.
enum State { GUARD, CHASE, WINDUP, RETURN }

## Намеренно не меньше одного тика: фаза с нулевой длительностью всё равно
## проходит один тик, чтобы переход состояния был виден в снимке.
static func ticks(seconds: float) -> int:
	return maxi(1, int(round(seconds * float(ArenaConstants.TICK_RATE))))

static func point(raw: Variant) -> Vector2:
	if raw is Array and raw.size() == 2:
		var x: Variant = raw[0]
		var y: Variant = raw[1]
		if (x is float or x is int) and (y is float or y is int):
			var p: Vector2 = Vector2(float(x), float(y))
			if p.is_finite():
				return p
	return Vector2.INF

static func telegraph_hits(origin: Vector2, facing: float, victim: Vector2, radius: float,
		half_angle: float, victim_radius: float) -> bool:
	var ray: Vector2 = victim - origin
	var distance: float = ray.length()
	if distance - victim_radius > radius:
		return false
	return distance < 0.001 or ray.dot(Vector2.from_angle(facing)) >= distance * cos(half_angle)
