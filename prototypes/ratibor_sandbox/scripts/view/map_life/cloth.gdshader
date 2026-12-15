shader_type spatial;
render_mode cull_disabled;

void vertex() {
	float t = TIME * 3.0 + VERTEX.z * 0.43 + VERTEX.x * 0.18;
	float loose = UV.y * UV.y;
	VERTEX.z += (0.17 * sin(t - UV.y * 4.0 - UV.x * 2.2) + 0.05 * cos(t * 1.76 + UV.x * 6.0)) * loose;
	VERTEX.x += loose * 0.058 * cos(t - UV.y * 2.3);
}
void fragment() {
	vec2 p = vec2(abs(UV.x - 0.5), UV.y);
	float trim = 1.0 - smoothstep(0.016, 0.035, abs(p.x - 0.42));
	float trunk = (1.0 - smoothstep(0.016, 0.031, p.x)) * step(0.22, p.y) * step(p.y, 0.70);
	float stem = abs(fract((p.y + p.x * 0.75) * 10.0) - 0.5);
	float branches = (1.0 - smoothstep(0.11, 0.24, stem)) * step(0.34, p.y) * step(p.y, 0.64)
		* (1.0 - smoothstep(0.22, 0.29, p.x));
	float weave = 0.92 + 0.055 * sin(UV.x * 157.0) * sin(UV.y * 163.0);
	float folds = 0.83 + 0.17 * cos(UV.x * 13.0 - UV.y * 1.7);
	ALBEDO = mix(COLOR.rgb * weave * folds, vec3(0.72, 0.46, 0.18), max(trim, max(trunk, branches)));
	ROUGHNESS = 0.95;
}
