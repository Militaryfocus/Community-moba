shader_type spatial;
render_mode unshaded, cull_disabled, depth_draw_never, shadows_disabled, blend_mix;

void fragment() {
	float u = UV.x * 0.29 - TIME * 0.50;
	float v = UV.y;
	float a = sin(6.28318 * (u + 0.28 * sin(v * 6.3 + u * 0.71)));
	float b = sin(6.28318 * (u * 1.63 - v * 0.85 + TIME * 0.091));
	float waves = smoothstep(0.44, 0.94, a) * (0.50 + 0.50 * smoothstep(-0.2, 0.76, b));
	float broken = 0.34 + 0.66 * smoothstep(-0.34, 0.88, sin(u * 17.4 + v * 4.1));
	float edge = smoothstep(0.0, 0.27, v) * smoothstep(0.0, 0.40, 1.0 - v);
	ALBEDO = mix(vec3(0.52, 0.81, 0.80), vec3(0.78, 0.96, 0.90), waves);
	ALPHA = waves * broken * edge * 0.49;
}
