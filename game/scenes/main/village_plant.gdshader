shader_type canvas_item;

// 村の地図の遠くの草木と岩（VillageGround）。まとめた絵を貼り、頂点の色の r の濃さで霞ませる。

uniform vec3 fog_color : source_color = vec3(0.68, 0.76, 0.83);

varying float haze;

void vertex() {
	haze = COLOR.r;
}

void fragment() {
	vec4 art = texture(TEXTURE, UV);
	COLOR = vec4(mix(art.rgb, fog_color, haze), art.a);
}
