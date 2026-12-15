shader_type spatial;
render_mode cull_disabled, diffuse_burley;

uniform float amplitude = 0.075;
uniform bool brush = false;
uniform bool fade_local = false;
uniform vec3 viewer;
varying vec3 world_position;
varying vec3 local_position;

void vertex() {
	vec3 pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	float bend = smoothstep(0.10, brush ? 0.9 : 2.8, VERTEX.y);
	float gust = sin(TIME * 1.63 + pos.x * 0.38 + pos.z * 0.25);
	float crosswind = sin(TIME * 2.89 + pos.z * 0.29);
	VERTEX.x += (gust + crosswind * 0.18) * bend * amplitude;
	VERTEX.z += cos(TIME * 1.96 + pos.z * 0.36) * bend * amplitude * 0.44;
	local_position = VERTEX;
	world_position = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}
void fragment() {
	// A player inside the brush can still read their own unit. This is purely visual.
	if (brush && fade_local && distance(world_position.xz, viewer.xz) < 0.67 &&
			dot(world_position.yz, vec2(0.74, 0.67)) > dot(viewer.yz, vec2(0.74, 0.67)) - 0.34) {
		discard;
	}
	float grain = sin(local_position.x * 34.0 + local_position.y * 22.0) *
		cos(local_position.z * 27.0 + local_position.y * 19.0);
	ALBEDO = COLOR.rgb * (0.97 + 0.055 * grain);
	ROUGHNESS = 0.91;
	SPECULAR = 0.16;
}
