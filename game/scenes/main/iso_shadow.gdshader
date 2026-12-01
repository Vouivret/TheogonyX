shader_type canvas_item;

// 斜め見下ろしの地図の、木や岩の影。絵を太陽と反対の向きに倒して、地面に暗く描く。朝夕は長く、昼は短く、夜は消す。
// VERTEX は足元の画面の位置、CUSTOM0 は（足元からの横, 足元からの高さ, 足元の地図の y, 足元の地図の x）。

#include "res://scenes/main/iso_sun.gdshaderinc"

void vertex() {
	vec3 sun = sun_direction(CUSTOM0.z);
	float across = length(sun.xy);
	vec2 away = across > 0.001 ? -sun.xy / across : vec2(0.0);
	// 高さ 1 あたりに、影が地図の上で伸びるマスの数
	float tiles = min(across / sun.z, 2.6) / TILE_LENGTH * 0.55;
	vec2 screen = vec2((away.x - away.y) * 22.0, (away.x + away.y) * 11.0) * tiles;
	// 昼の短い影でも、足元に平たい影が残るようにする
	VERTEX += vec2(CUSTOM0.x, 0.0) + (screen + vec2(0.04, -0.14)) * CUSTOM0.y;
}

void fragment() {
	COLOR = vec4(0.03, 0.05, 0.04, texture(TEXTURE, UV).a * 0.36 * daylight);
}
