shader_type spatial;

uniform sampler2D original_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D surface_color : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D surface_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D surface_orm : filter_linear_mipmap_anisotropic, repeat_enable;
uniform float detail_strength : hint_range(0.0, 1.0) = 0.72;
uniform float normal_strength : hint_range(0.0, 1.0) = 0.35;
uniform float uv_multiplier = 1.0;

void fragment() {
	vec2 detail_uv = UV * uv_multiplier;
	vec3 tint = mix(vec3(0.58), clamp(COLOR.rgb * 1.24, vec3(0.18), vec3(1.0)), 0.53);
	vec3 old_color = texture(original_albedo, UV).rgb * COLOR.rgb;
	vec3 new_color = texture(surface_color, detail_uv).rgb * tint;
	ALBEDO = mix(old_color, new_color, detail_strength);

	// The existing baked map has no tangents. Reconstruct the UV frame from the
	// same projected UVs used by its color map; retain the mesh normal at a seam.
	vec3 dx = dFdx(VERTEX);
	vec3 dy = dFdy(VERTEX);
	vec2 ux = dFdx(detail_uv);
	vec2 uy = dFdy(detail_uv);
	vec3 t = cross(dy, NORMAL) * ux.x + cross(NORMAL, dx) * uy.x;
	vec3 b = cross(dy, NORMAL) * ux.y + cross(NORMAL, dx) * uy.y;
	float frame_length_sq = max(dot(t, t), dot(b, b));
	// Неявные производные сэмплера определены только вне расходящейся ветки.
	vec2 bumps = texture(surface_normal, detail_uv).rg * 2.0 - 1.0;
	if (frame_length_sq > 1e-14) {
		NORMAL = normalize(NORMAL + (t * bumps.x + b * bumps.y) * inversesqrt(frame_length_sq) * normal_strength);
	}
	vec3 orm = texture(surface_orm, detail_uv).rgb;
	AO = mix(1.0, orm.r, 0.55);
	ROUGHNESS = mix(0.89, orm.g, 0.78);
}
