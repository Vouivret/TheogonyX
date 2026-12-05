shader_type canvas_item;

// 村の地図の地面と水（VillageGround）。頂点の色は地の色、UV は村の座標（m）、CUSTOM0 は（東への傾き, 南への傾き, 水ぎわまでの距離 m, 霞の濃さ）、
// CUSTOM1.x はいちばん近い建物の中心までの距離（m）。太陽の光・細かい質感・水の動き・建物の足元の土・霞をかける。

#include "res://scenes/main/iso_sun.gdshaderinc"

uniform vec3 fog_color : source_color = vec3(0.68, 0.76, 0.83);
uniform float village_y = 36.0;  // 村のある緯度（星の地図の行）
uniform float frozen = 0.0;      // 氷河なら 1（水は凍る）

varying vec2 place;
varying vec2 water_haze;
varying float pad;
varying vec3 light_color;

void vertex() {
	place = UV;
	water_haze = CUSTOM0.zw;
	pad = CUSTOM1.x;
	vec3 normal = normalize(vec3(-CUSTOM0.x, -CUSTOM0.y, 1.0));
	vec3 sun = sun_direction(village_y);
	float light = 0.98 + daylight * 0.95 * (max(dot(normal, sun), 0.0) - sun.z);
	vec3 moon = normalize(vec3(-0.5, -0.2, 0.8));
	light += (1.0 - daylight) * 0.3 * (dot(normal, moon) - moon.z);
	light = clamp(light, 0.5, 1.5);
	vec3 warm = mix(vec3(1.03, 1.0, 0.96), vec3(1.2, 0.93, 0.72), lowness());
	vec3 cool = vec3(0.92, 0.97, 1.08);
	light_color = light * mix(cool, warm, smoothstep(0.7, 1.05, light));
}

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

// 画面の 1 画素より細かい模様は、消してちらつかないようにする。格子の向きが見えないよう、向きと細かさの違う 2 つを重ねる
float detail(vec2 p, float size) {
	float fine = 1.0 - smoothstep(0.35, 1.0, max(fwidth(p.x), fwidth(p.y)) / size);
	vec2 turned = mat2(vec2(0.80, 0.60), vec2(-0.60, 0.80)) * p / size;
	vec2 other = mat2(vec2(0.28, -0.96), vec2(0.96, 0.28)) * p / size * 1.37 + 19.0;
	return ((noise(turned) + noise(other)) * 0.5 - 0.5) * 1.3 * fine;
}

void fragment() {
	// 草と土のむらと粒（大きさは m）
	vec3 color = COLOR.rgb * (1.0 + detail(place, 11.0) * 0.16 + detail(place + 37.0, 2.6) * 0.14 + detail(place + 91.0, 0.55) * 0.18);
	color += vec3(0.05, 0.06, 0.01) * step(0.8, noise(place / 0.9 + 13.0)) * detail(place, 0.9) * 2.0;
	// 建物の足元の踏み固めた土
	float soil = 1.0 - smoothstep(4.2, 8.5, pad + detail(place, 3.0) * 4.0);
	color = mix(color, vec3(0.55, 0.43, 0.28) * (1.0 + detail(place, 0.6) * 0.2), soil * 0.85);

	float edge = water_haze.x + detail(place, 4.0) * 1.6;
	float shore = 1.0 - smoothstep(0.6, 3.5, edge);
	color = mix(color, vec3(0.69, 0.63, 0.44) * (1.0 + detail(place, 0.5) * 0.15), shore * (1.0 - frozen));
	if (edge < 0.6) {
		float depth = clamp((0.6 - edge) / 7.0, 0.0, 1.0);
		float wave = noise(place / 3.0 + vec2(TIME * 0.35, TIME * 0.2));
		vec3 water = mix(vec3(0.30, 0.55, 0.57), vec3(0.14, 0.33, 0.45), depth) * (0.92 + wave * 0.16);
		water += smoothstep(0.72, 0.9, noise(place / vec2(1.4, 0.7) - vec2(TIME * 0.6, 0.0))) * 0.10;
		water = mix(water, vec3(0.78, 0.86, 0.91) * (0.95 + detail(place, 2.0) * 0.12), frozen);
		color = mix(water, vec3(0.86, 0.92, 0.90), (1.0 - smoothstep(0.0, 0.45, 0.6 - edge)) * 0.6);
	}
	COLOR = vec4(mix(color * light_color, fog_color, water_haze.y), 1.0);
}
