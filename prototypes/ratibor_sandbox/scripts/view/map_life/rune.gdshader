shader_type spatial;
render_mode unshaded, cull_disabled, depth_draw_never, shadows_disabled, blend_add;

uniform vec4 tint : source_color = vec4(0.30, 0.84, 0.72, 1.0);
uniform float power : hint_range(0.0, 1.0) = 0.0;
uniform float phase = 0.0;

void fragment() {
	vec2 p = (UV - vec2(0.5)) * 2.0;
	float r = length(p);
	float a = atan(p.y, p.x);
	float breath = 0.86 + 0.035 * sin(TIME * 2.0 + phase);
	float ring = 1.0 - smoothstep(0.012, 0.044, abs(r - breath));
	float ticks = (1.0 - smoothstep(0.012, 0.037, abs(r - 0.73)))
		* smoothstep(0.75, 0.98, cos(a * 12.0 - TIME * 0.55));
	float halo = pow(max(1.0 - r, 0.0), 2.25) * 0.24;
	ALBEDO = tint.rgb;
	ALPHA = power * (ring * 0.6 + ticks * 0.66 + halo);
}
