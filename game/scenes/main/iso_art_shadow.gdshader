shader_type canvas_item;

// 斜め見下ろしの地図の、手描きふうの絵の影（IsoActorView）。影の絵は、基準点より上を太陽と反対の向きに倒したもの。
// 手前へ倒れる影は、手前の地面に隠れないよう、影を落とす絵より後に描く。そのままだと基準点より下の自分の絵に帯が乗るので、
// 自分の絵と重なる所は、絵の濃さのぶんだけ影を抜く。奥へ倒れる影は絵より先に描くので、抜いても見た目は変わらない。
// 影の倒れ方は、影のノードの変換（横の軸は絵の大きさ、縦の軸は影の向き）から読むので、マテリアルは絵と左右の向きごとに 1 つで足りる。
// 横と縦の拡大率が違う間は、抜く位置が少しずれる。

uniform vec2 anchor;    // 基準点（絵の px）
uniform float mirrored; // 左右を反転していれば -1、していなければ 1

// 基準点から上へ 1 の高さの点が、影で動く量（絵の px。x は画面の右、y は下が正）
varying flat vec2 lean;

void vertex() {
	lean = -MODEL_MATRIX[1].xy / MODEL_MATRIX[0].x;
}

void fragment() {
	vec2 size = 1.0 / TEXTURE_PIXEL_SIZE;
	vec2 point = UV * size - anchor;
	// 同じ画面の点に映る、立っている絵の点
	vec2 own = anchor + vec2(point.x - mirrored * point.y * lean.x, -point.y * lean.y);
	if (all(greaterThanEqual(own, vec2(0.0))) && all(lessThan(own, size))) {
		COLOR.a *= 1.0 - texture(TEXTURE, own * TEXTURE_PIXEL_SIZE).a;
	}
}
