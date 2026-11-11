shader_type canvas_item;

// 星の視点の雲（plan/feat-planet-look.md 段 C）。継ぎ目のないノイズを東へゆっくり流し、しきい値より濃いところだけ白く出す。見た目だけで、シミュレーションには関わらない。
uniform sampler2D cloud_noise : repeat_enable, filter_linear;
uniform float speed = 0.004;
uniform float cover : hint_range(0.0, 1.0) = 0.55;

void fragment() {
	vec2 uv = UV + vec2(TIME * speed, 0.0);
	float n = texture(cloud_noise, uv).r;
	float fine = texture(cloud_noise, uv * 2.7 + vec2(0.31, 0.17)).r;
	float c = smoothstep(cover, cover + 0.22, n * 0.75 + fine * 0.25);
	COLOR = vec4(1.0, 1.0, 1.0, c * 0.7);
}
