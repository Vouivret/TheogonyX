shader_type canvas_item;

// 斜め見下ろしの地形の試作。頂点の色（地の色と陰）に、細かい質感と水の動きを足す。
// UV は星のタイルの座標、CUSTOM0.x は陸らしさ（0.5 が海岸線）、頂点の色の a は 1 から岩の多さを引いた値。

float hash(vec2 p) {
	p = fract(p * vec2(123.34, 456.21));
	p += dot(p, p + 45.32);
	return fract(p.x * p.y);
}

float noise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), f.x), mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), f.x), f.y);
}

float fbm(vec2 p) {
	return noise(p) * 0.5 + noise(p * 2.13) * 0.3 + noise(p * 4.37) * 0.2;
}

varying vec2 tile_pos;
varying float landness;

void vertex() {
	tile_pos = UV;
	landness = CUSTOM0.x;
}

void fragment() {
	vec4 base = COLOR;
	float rock = 1.0 - base.a;
	// 海岸線はノイズで揺らして、画素ごとに塗り分ける
	float coast = landness + (fbm(tile_pos * 2.6) - 0.5) * 0.16;
	if (coast >= 0.5) {
		// 地面: 大きなむら + 草や土の細かい粒。岩は横すじを強くする
		float patch = fbm(tile_pos * 0.9) - 0.5;
		float grain = noise(tile_pos * 14.0) - 0.5;
		float speck = step(0.82, noise(tile_pos * 9.0 + 17.0)) * 0.10;
		float strata = (fbm(vec2(tile_pos.x * 1.6 + tile_pos.y * 0.7, tile_pos.y * 7.0)) - 0.5) * rock;
		vec3 color = base.rgb * (1.0 + patch * 0.22 + grain * 0.16 + strata * 0.55);
		color += vec3(speck * 0.5, speck * 0.55, speck * 0.15) * (1.0 - rock);
		// 波打ち際の砂と、濡れた砂
		float beach = 1.0 - smoothstep(0.55, 0.68, coast);
		color = mix(color, vec3(0.77, 0.69, 0.48) * (0.94 + grain * 0.14), beach);
		color *= 1.0 - (1.0 - smoothstep(0.50, 0.53, coast)) * 0.18;
		COLOR = vec4(color, 1.0);
	} else {
		float depth = clamp((0.5 - coast) * 2.0, 0.0, 1.0);
		// 水: 深いほど濃く、ゆっくり波打ち、浅い所には泡
		float wave = fbm(tile_pos * 1.7 + vec2(TIME * 0.12, TIME * 0.07));
		float wave2 = fbm(tile_pos * 3.1 - vec2(TIME * 0.09, TIME * 0.15));
		vec3 water = mix(vec3(0.34, 0.66, 0.63), vec3(0.16, 0.43, 0.55), clamp(depth * 2.4, 0.0, 1.0));
		water = mix(water, vec3(0.08, 0.25, 0.37), clamp((depth - 0.42) * 1.9, 0.0, 1.0));
		vec3 color = water * (0.90 + wave * 0.22);
		float glint = smoothstep(0.66, 0.80, wave2) * 0.16;
		float shore = 1.0 - smoothstep(0.02, 0.16, depth);
		float foam = shore * smoothstep(0.35, 0.65, fbm(tile_pos * 4.0 + vec2(sin(TIME * 0.8) * 0.4, TIME * 0.1)));
		color = mix(color + glint, vec3(0.86, 0.92, 0.90), foam * 0.85);
		COLOR = vec4(color, 1.0);
	}
}
