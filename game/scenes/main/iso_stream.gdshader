shader_type canvas_item;

// 斜め見下ろしの地図を、スマホへ配る大きさに縮める（IsoMapView.StreamPicture）。1 画素の中を 4 か所で読んで平均する。

uniform vec2 spread; // 読む所の、画素の中心からのずれ（UV）

void fragment() {
	COLOR = 0.25 * (texture(TEXTURE, UV - spread) + texture(TEXTURE, UV + spread)
		+ texture(TEXTURE, UV + vec2(spread.x, -spread.y)) + texture(TEXTURE, UV + vec2(-spread.x, spread.y)));
}
