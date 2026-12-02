// 高さのテクスチャを読んで、山や丘が落とす影を求める。iso_sun.gdshaderinc の後に取り込む。

// 星の南北の端の外に張り出した陸の行数（IsoTerrain.PadRows と同じ）
const float PAD_ROWS = 6.0;

float height_at(sampler2D map, vec2 p) {
	if (p.y < -PAD_ROWS || p.y > map_size.y + PAD_ROWS) {
		return 0.0;
	}
	vec2 uv = vec2(p.x * sub + 0.5, (p.y + PAD_ROWS) * sub + 0.5) / vec2(map_size.x * sub, (map_size.y + 2.0 * PAD_ROWS) * sub + 1.0);
	return textureLod(map, uv, 0.0).r;
}

// 太陽の向きに、自分より高い所があれば影（0〜1）。遠いほど刻みを広げる
float terrain_shadow(sampler2D map, vec2 p, float height, vec3 sun) {
	float across = length(sun.xy);
	if (daylight <= 0.0 || across < 0.05) {
		return 0.0;
	}
	vec2 direction = sun.xy / across;
	float rise_per_tile = TILE_LENGTH * sun.z / across;
	float shadow = 0.0;
	float distance_tiles = 0.35;
	for (int i = 0; i < 18; i++) {
		float rise = height_at(map, p + direction * distance_tiles) - height - distance_tiles * rise_per_tile - 1.0;
		shadow = max(shadow, clamp(rise / 10.0, 0.0, 1.0));
		distance_tiles += 0.35 + float(i) * 0.05;
	}
	return shadow;
}
