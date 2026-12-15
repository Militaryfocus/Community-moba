shader_type spatial;
render_mode unshaded, cull_disabled, depth_draw_never, shadows_disabled, blend_mix;

void fragment() {
	vec2 p = (UV - vec2(0.5)) * 2.0;
	float decay = 1.0 - smoothstep(0.02, 1.0, length(p));
	ALBEDO = vec3(0.049, 0.075, 0.068);
	ALPHA = COLOR.a * decay * decay;
}
