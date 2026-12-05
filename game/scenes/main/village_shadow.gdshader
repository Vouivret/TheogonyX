shader_type canvas_item;

// 村の地図の遠くの草木と岩の影（VillageGround）。VERTEX は足元の画面の位置、CUSTOM0.xy は足元からの横と高さ（画面の長さ）。
// 高さ 1 の点の影が画面の上で動く量（shadow）の向きに、絵を倒して暗く描く。夜は消す。

uniform vec2 shadow = vec2(0.3, -0.2);
uniform float daylight = 1.0;

varying float haze;

void vertex() {
	haze = COLOR.r;
	VERTEX += vec2(CUSTOM0.x, 0.0) + shadow * CUSTOM0.y;
}

void fragment() {
	COLOR = vec4(0.03, 0.05, 0.04, texture(TEXTURE, UV).a * 0.34 * daylight * (1.0 - haze));
}
