shader_type spatial;

uniform sampler2D current_texture : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform vec3 river_phases = vec3(0.0);
varying vec3 world_position;

void vertex() {
	world_position = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	// Both rivers follow the long axis. This layer is opaque, so it neither
	// requires depth copies nor changes the existing transparent shoreline foam.
	vec2 p = world_position.xz;
	vec2 warp = vec2(sin(p.y * 0.8 - river_phases.x) * 0.08, cos(p.x * 2.4 + river_phases.x) * 0.1);
	vec3 water = texture(current_texture, p * vec2(0.46, 0.24) + warp - vec2(0.0, river_phases.y)).rgb;
	float wave = sin(p.y * 3.2 + sin(p.x * 2.2 + p.y * 0.52) * 1.8 - river_phases.z);
	float highlight = smoothstep(0.86, 1.0, wave) * (0.50 + 0.50 * cos(p.x * 3.1 + p.y * 0.42));
	vec3 deep = vec3(0.028, 0.145, 0.18);
	ALBEDO = deep + water * vec3(0.07, 0.14, 0.15) + highlight * vec3(0.052, 0.095, 0.10);
	ROUGHNESS = mix(0.29, 0.49, highlight);
	SPECULAR = 0.57;
}
