// 斜め見下ろしの地図の太陽と、山や丘が落とす影（docs/domain/camera-views.md の「太陽の動き」）。
// 地図の座標は、マス (列, 行) が (列, 行) から +1 を占める。x が東、y が南、z が上。

uniform sampler2D height_map : filter_linear, repeat_enable;
uniform vec2 map_size = vec2(192.0, 72.0);
uniform float sub = 3.0;
uniform float sun_progress = 0.5;   // 日の出 0 → 日の入り 1
uniform float daylight = 1.0;       // 太陽の強さ。夜は 0
uniform float noon_tilt = 0.436;    // 赤道の昼の通り道の、真上からの傾き（ラジアン）
uniform float pole_tilt = 0.61;     // 極でさらに傾ける角度
uniform float min_up = 0.249;       // 太陽の高さの下限

// 横 1 マスが、地面の高さの長さでいくつか（影の長さの基準）
const float TILE_LENGTH = 15.0;

vec3 sun_direction(float y) {
	float latitude = clamp(y / map_size.y * 2.0 - 1.0, -1.0, 1.0);
	float tilt = noon_tilt + pole_tilt * abs(latitude);
	// 昼の太陽は赤道の側へ寄る。赤道のすぐ近くでは、向きを滑らかに入れ替える
	float toward_equator = clamp(-latitude * 4.0, -1.0, 1.0);
	float angle = 3.14159265 * clamp(sun_progress, 0.0, 1.0);
	vec3 direction = vec3(cos(angle), sin(angle) * sin(tilt) * toward_equator, sin(angle) * cos(tilt));
	direction.z = max(direction.z, min_up);
	return normalize(direction);
}

// 朝夕ほど大きい（0〜1）
float lowness() {
	float high = sin(3.14159265 * clamp(sun_progress, 0.0, 1.0));
	return (1.0 - high) * (1.0 - high) * daylight;
}
