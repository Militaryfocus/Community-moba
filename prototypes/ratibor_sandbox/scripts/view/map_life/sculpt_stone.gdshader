shader_type spatial;
render_mode cull_back;

uniform sampler2D stone : source_color, repeat_enable, filter_linear_mipmap;
uniform float detail_strength : hint_range(0.0, 1.0) = 0.68;
varying vec3 sculpt_pos;
varying vec3 sculpt_normal;

void vertex() {
	sculpt_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	sculpt_normal = normalize(MODEL_NORMAL_MATRIX * NORMAL);
}
void fragment() {
	vec3 axis = pow(abs(normalize(sculpt_normal)), vec3(3.0));
	axis /= max(dot(axis, vec3(1.0)), 0.0001);
	vec3 p = sculpt_pos * 0.83;
	vec3 tx = texture(stone, p.yz).rgb;
	vec3 ty = texture(stone, p.xz + vec2(0.19, 0.37)).rgb;
	vec3 tz = texture(stone, p.xy - vec2(0.17, 0.22)).rgb;
	vec3 textured = tx * axis.x + ty * axis.y + tz * axis.z;
	vec3 contrast = clamp(vec3(0.86) + (textured - vec3(0.65)) * 1.35, vec3(0.52), vec3(1.22));
	ALBEDO = COLOR.rgb * mix(vec3(1.0), contrast, detail_strength);
	ROUGHNESS = clamp(0.81 + textured.g * 0.14, 0.0, 1.0);
	SPECULAR = 0.21;
}
