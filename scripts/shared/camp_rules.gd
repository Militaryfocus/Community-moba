class_name ArenaCampRules
## Timing and distances shared by server, client preview and deterministic tests.
enum State { GUARD, CHASE, WINDUP, RETURN }

## Намеренно не меньше одного тика: фаза с нулевой длительностью всё равно
## проходит один тик, чтобы переход состояния был виден в снимке.
## Значения по умолчанию лагерей (= data/balance/map.json side_camps). Один источник
## для проверки конфига, сервера и предсказания (ревью №34).
const DEFAULTS: Dictionary = {
	"body_radius": 0.48, "hp": 360.0, "damage": 42.0, "bite_range": 1.55, "engage_radius": 3.1,
	"leash_radius": 5.2, "chase_speed": 2.5, "return_speed": 4.3, "windup_sec": 0.62,
	"recovery_sec": 0.95, "attack_half_deg": 42.0, "respawn_sec": 48.0, "heal_ratio": 0.105,
	"haste_mult": 1.18, "haste_sec": 13.0, "return_max_sec": 4.0,
}
## Награда лагеря, если у сайта она не указана (одинаково у клиента и сервера).
const DEFAULT_REWARD: String = "heal"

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
