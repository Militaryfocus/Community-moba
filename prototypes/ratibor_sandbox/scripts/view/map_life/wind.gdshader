shader_type spatial;
render_mode cull_back;

uniform sampler2D canopy : source_color, filter_linear_mipmap, repeat_enable;

void vertex() {
	// The static mesh is one batch. Only leaf surfaces get this override; roots stay put.
	vec2 p = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xz;
	float weight = smoothstep(0.06, 2.8, VERTEX.y);
	float gust = sin(TIME * 1.28 + p.x * 0.57 + p.y * 0.34);
	float flutter = sin(TIME * 3.18 + p.x * 1.8 - p.y * 0.73);
	VERTEX.x += (gust * 0.094 + flutter * 0.029) * weight;
	VERTEX.z += cos(TIME * 1.41 + p.y * 0.68) * 0.064 * weight;
}
void fragment() {
	ALBEDO = texture(canopy, UV).rgb * COLOR.rgb;
	ROUGHNESS = 0.91;
	SPECULAR = 0.25;
}
