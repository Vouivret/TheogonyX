shader_type canvas_item;

// 斜め見下ろしの地図の地面と水。頂点の色（地の色。a は 1 から岩の多さを引いた値）に、太陽の光と影・細かい質感・水の動き・
// 地面の種類の模様・星の外の氷の海と霧をかける。UV は地図の座標、CUSTOM0 は（陸らしさ, 砂漠, 氷河, 焦土）。
// ノイズは東西の 1 周でつながるように、地図の幅 × 周波数が整数になる周波数だけを使う。

#include "res://scenes/main/iso_sun.gdshaderinc"
#include "res://scenes/main/iso_height.gdshaderinc"

uniform vec3 fog_color : source_color = vec3(0.68, 0.76, 0.83);

// 地面の 1 マスの長さを、高さの単位（画面の px）で表した値
const float TILE_HEIGHT = 24.2;

varying vec2 tile_pos;
varying vec4 ground;
varying vec3 light_color;
varying vec3 face;        // 面の向き（地図の座標の法線）
varying float elevation;  // 高さ（マスの単位）

void vertex() {
	tile_pos = UV;
	ground = CUSTOM0;
	float step_tiles = 1.0 / sub;
	float height = height_at(height_map, UV);
	// 傾き（高さの差 ÷ 分割 2 つ分の長さ）
	float run = 22.0 * step_tiles * 2.2;
	float dx = (height_at(height_map, UV + vec2(step_tiles, 0.0)) - height_at(height_map, UV - vec2(step_tiles, 0.0))) / run;
	float dy = (height_at(height_map, UV + vec2(0.0, step_tiles)) - height_at(height_map, UV - vec2(0.0, step_tiles))) / run;
	vec3 normal = normalize(vec3(-dx, -dy, 1.0));
	face = normal;
	elevation = height / TILE_HEIGHT;
	vec3 sun = sun_direction(UV.y);
	// 平らな地面の明るさは太陽の高さによらず同じにして、斜面の向きの差を出す
	float light = 0.98 + daylight * 0.95 * (max(dot(normal, sun), 0.0) - sun.z);
	// 夜は影を作らず、斜面の差を弱く残す
	vec3 moon = normalize(vec3(-0.5, -0.2, 0.8));
	light += (1.0 - daylight) * 0.3 * (dot(normal, moon) - moon.z);
	light = clamp(light, 0.5, 1.5);
	light *= 1.0 - 0.38 * terrain_shadow(height_map, UV, height, sun) * daylight;
	// 光の当たる所は朝夕に赤く、影は青く
	vec3 warm = mix(vec3(1.03, 1.0, 0.96), vec3(1.2, 0.93, 0.72), lowness());
	vec3 cool = vec3(0.92, 0.97, 1.08);
	light_color = light * mix(cool, warm, smoothstep(0.7, 1.05, light));
}

float hash(vec2 p) {
	p = fract(p * vec2(123.34, 456.21));
	p += dot(p, p + 45.32);
	return fract(p.x * p.y);
}

// 横が period で 1 周する値ノイズ
float noise(vec2 p, float period) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	float x0 = mod(i.x, period);
	float x1 = mod(i.x + 1.0, period);
	return mix(mix(hash(vec2(x0, i.y)), hash(vec2(x1, i.y)), f.x), mix(hash(vec2(x0, i.y + 1.0)), hash(vec2(x1, i.y + 1.0)), f.x), f.y);
}

float tile_noise(vec2 p, float frequency, vec2 offset) {
	return noise(p * frequency + offset, map_size.x * frequency);
}

float fbm(vec2 p, float frequency, vec2 offset) {
	return tile_noise(p, frequency, offset) * 0.5 + tile_noise(p, frequency * 2.0, offset) * 0.3 + tile_noise(p, frequency * 4.0, offset) * 0.2;
}

// p は模様を読む場所。平らな所は地図の座標、急な面は（面に沿った横の位置, 高さ）
vec3 ground_color(vec2 p, vec3 base, float rock) {
	float desert = smoothstep(0.35, 0.65, ground.y + (fbm(p, 2.0, vec2(5.0)) - 0.5) * 0.5);
	float glacier = smoothstep(0.35, 0.65, ground.z + (fbm(p, 2.0, vec2(11.0)) - 0.5) * 0.5);
	float scorched = smoothstep(0.35, 0.65, ground.w + (fbm(p, 2.0, vec2(23.0)) - 0.5) * 0.5);
	float flat_ground = 1.0 - rock;
	// 大きなむら + 草や土の細かい粒。岩は横すじを強くする
	float patches = fbm(p, 0.875, vec2(0.0)) - 0.5;
	float grain = tile_noise(p, 14.0, vec2(0.0)) - 0.5;
	float speck = step(0.82, tile_noise(p, 9.0, vec2(17.0))) * 0.10 * (1.0 - max(max(desert, glacier), scorched));
	float strata = (fbm(vec2(p.x * 1.625 + p.y * 0.7, p.y * 4.4), 1.0, vec2(0.0)) - 0.5) * rock;
	vec3 color = base * (1.0 + patches * 0.22 + grain * 0.16 * (1.0 - glacier * 0.7) + strata * 0.55);
	color += vec3(speck * 0.5, speck * 0.55, speck * 0.15) * flat_ground;

	// 砂漠: 砂丘の縞。片側を明るく、反対側を暗くする
	float dune = sin((p.x * 0.625 + p.y * 1.1) * 6.2831853 + fbm(p, 0.875, vec2(41.0)) * 9.0);
	color *= 1.0 + (smoothstep(0.35, 1.0, dune) * 0.16 - smoothstep(0.55, 1.0, -dune) * 0.12) * desert * flat_ground;

	// 氷河: 青い割れ目と、白いつや
	float crack = 1.0 - smoothstep(0.006, 0.022, abs(fbm(p, 1.0, vec2(71.0)) - 0.5));
	color = mix(color, vec3(0.35, 0.60, 0.76), crack * glacier * 0.8 * (1.0 - rock * 0.5));
	color += vec3(0.07) * smoothstep(0.62, 0.8, fbm(p, 2.0, vec2(83.0))) * glacier;

	// 焦土: 灰の斑と、赤い割れ目
	color = mix(color, vec3(0.45, 0.43, 0.41), smoothstep(0.62, 0.78, fbm(p, 2.625, vec2(97.0))) * scorched * 0.6);
	return color;
}

// 模様を三方向から貼り、面の傾きで混ぜる。上からだけ貼ると、急な面で模様が縦に伸びて縦じまになるので、
// 急な面は横から（東西を向く面は南北の位置と高さ、南北を向く面は東西の位置と高さで）読む
vec3 surface_color(vec3 base, float rock) {
	vec3 weight = pow(abs(normalize(face)), vec3(4.0));
	weight /= weight.x + weight.y + weight.z;
	// ほぼ平らな地面は、上からの 1 回だけ読む
	float side = smoothstep(0.03, 0.12, weight.x + weight.y);
	if (side <= 0.0) {
		return ground_color(tile_pos, base, rock);
	}
	weight.xy *= side;
	weight.z = 1.0 - weight.x - weight.y;
	vec3 color = ground_color(tile_pos, base, rock) * weight.z;
	color += ground_color(vec2(tile_pos.y, elevation + 37.0), base, rock) * weight.x;
	color += ground_color(vec2(tile_pos.x, elevation + 91.0), base, rock) * weight.y;
	return color;
}

void fragment() {
	vec4 base = COLOR;
	float rock = 1.0 - base.a;
	float outside = max(-tile_pos.y, tile_pos.y - map_size.y);
	// 海岸線はノイズで揺らして、画素ごとに塗り分ける
	float coast = ground.x + (fbm(tile_pos, 2.625, vec2(0.0)) - 0.5) * 0.16;
	vec3 color;
	vec3 glow = vec3(0.0);
	if (coast >= 0.5) {
		color = surface_color(base.rgb, rock);
		// 波打ち際の砂と、濡れた砂
		float beach = 1.0 - smoothstep(0.55, 0.68, coast);
		vec3 sand = mix(vec3(0.77, 0.69, 0.48), vec3(0.85, 0.92, 0.95), ground.z);
		sand = mix(sand, vec3(0.34, 0.31, 0.29), ground.w);
		color = mix(color, sand * (0.94 + (tile_noise(tile_pos, 14.0, vec2(0.0)) - 0.5) * 0.14), beach);
		color *= 1.0 - (1.0 - smoothstep(0.50, 0.53, coast)) * 0.18;
		float fire = 1.0 - smoothstep(0.004, 0.018, abs(fbm(tile_pos, 1.625, vec2(113.0)) - 0.5));
		glow = vec3(0.78, 0.24, 0.05) * fire * smoothstep(0.55, 0.9, ground.w);
	} else {
		float depth = clamp((0.5 - coast) * 2.0, 0.0, 1.0);
		// 水: 深いほど濃く、ゆっくり波打ち、浅い所には泡
		float wave = fbm(tile_pos, 1.625, vec2(TIME * 0.12, TIME * 0.07));
		float wave2 = fbm(tile_pos, 3.125, -vec2(TIME * 0.09, TIME * 0.15));
		vec3 water = mix(vec3(0.34, 0.66, 0.63), vec3(0.16, 0.43, 0.55), clamp(depth * 2.4, 0.0, 1.0));
		water = mix(water, vec3(0.08, 0.25, 0.37), clamp((depth - 0.42) * 1.9, 0.0, 1.0));
		color = water * (0.90 + wave * 0.22);
		float glint = smoothstep(0.66, 0.80, wave2) * 0.16;
		float shore = 1.0 - smoothstep(0.02, 0.16, depth);
		float foam = shore * smoothstep(0.35, 0.65, fbm(tile_pos, 4.0, vec2(sin(TIME * 0.8) * 0.4, TIME * 0.1)));
		color = mix(color + glint, vec3(0.86, 0.92, 0.90), foam * 0.85);
	}
	// 星の南北の端に近づくと流氷が浮き、外では氷の海が霧に消える
	float floe_amount = smoothstep(-5.0, 6.0, outside);
	if (floe_amount > 0.0 && coast < 0.5) {
		// 流氷の縁が格子の向きに角張らないよう、読む場所をうねらせてから形を作る
		vec2 floe_warp = vec2(fbm(tile_pos, 0.45, vec2(31.0)), fbm(tile_pos, 0.45, vec2(57.0))) - 0.5;
		float floe = fbm(tile_pos + floe_warp * 5.0, 0.875, vec2(131.0)) + floe_amount * 0.22;
		vec3 ice = vec3(0.80, 0.88, 0.93) * (0.92 + tile_noise(tile_pos, 4.0, vec2(3.0)) * 0.16);
		color = mix(color, vec3(0.30, 0.48, 0.58), smoothstep(0.66, 0.72, floe));
		color = mix(color, ice, smoothstep(0.71, 0.75, floe));
	}
	color = color * light_color + glow;
	COLOR = vec4(mix(color, fog_color, smoothstep(0.0, 20.0, outside)), 1.0);
}
