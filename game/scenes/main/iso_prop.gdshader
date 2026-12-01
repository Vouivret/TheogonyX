shader_type canvas_item;

// 斜め見下ろしの地図の、木や岩。朝夕の赤みと、山や丘の影をかける。CUSTOM0.xy は足元の地図の座標。

#include "res://scenes/main/iso_sun.gdshaderinc"
#include "res://scenes/main/iso_height.gdshaderinc"

varying vec3 light_color;

void vertex() {
	vec3 sun = sun_direction(CUSTOM0.y);
	float shadow = terrain_shadow(height_map, CUSTOM0.xy, height_at(height_map, CUSTOM0.xy), sun) * daylight;
	light_color = mix(vec3(1.0), vec3(1.18, 0.94, 0.74), lowness()) * mix(vec3(1.0), vec3(0.66, 0.70, 0.78), shadow);
}

void fragment() {
	vec4 color = texture(TEXTURE, UV);
	COLOR = vec4(color.rgb * light_color, color.a);
}
