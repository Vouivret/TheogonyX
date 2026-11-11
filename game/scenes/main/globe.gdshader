shader_type canvas_item;

// 地球儀の段（plan/feat-planet-look.md 段 C）。星の地図（正距円筒図法）を球に貼り、回し、昼夜の境・雲・大気の縁を付ける。見た目だけ。
uniform sampler2D planet_map : filter_linear, repeat_enable;
uniform sampler2D cloud_noise : filter_linear, repeat_enable;
uniform float longitude = 0.0;   // 回転（ラジアン）
uniform float aspect = 1.78;
uniform float tilt = 0.4;        // 地軸の傾き（ラジアン）
uniform vec3 sun_dir = vec3(-0.55, -0.35, 0.76);

void fragment() {
	vec2 p = vec2((UV.x - 0.5) * 2.0 * aspect, -(UV.y - 0.5) * 2.0);
	p *= 1.0 / 0.82;
	float r2 = dot(p, p);
	vec3 space = vec3(0.01, 0.015, 0.03);
	if (r2 > 1.0) {
		float glow = exp(-(sqrt(r2) - 1.0) * 14.0);
		COLOR = vec4(space + vec3(0.25, 0.5, 1.0) * glow * 0.55, 1.0);
	} else {
		vec3 n = vec3(p.x, p.y, sqrt(1.0 - r2));
		// 地軸の傾き（x 軸まわり）
		float ct = cos(tilt), st = sin(tilt);
		vec3 q = vec3(n.x, n.y * ct + n.z * st, -n.y * st + n.z * ct);
		float lat = asin(clamp(q.y, -1.0, 1.0));
		float lon = atan(q.x, q.z) + longitude + TIME * 0.02;
		vec2 uv = vec2(lon / 6.2831853 + 0.5, 0.5 - lat / 3.1415926);
		vec3 col = texture(planet_map, uv).rgb;
		float cloud = smoothstep(0.55, 0.78, texture(cloud_noise, uv + vec2(TIME * 0.004, 0.0)).r);
		col = mix(col, vec3(1.0), cloud * 0.7);
		float light = dot(normalize(n), normalize(sun_dir));
		float day = smoothstep(-0.12, 0.2, light);
		vec3 night = col * vec3(0.05, 0.07, 0.14);
		col = mix(night, col * (0.55 + 0.6 * max(light, 0.0)), day);
		// 大気の縁
		float rim = pow(1.0 - n.z, 3.0);
		col += vec3(0.3, 0.55, 1.0) * rim * (0.35 + 0.65 * day);
		COLOR = vec4(col, 1.0);
	}
}
