using System;
using Godot;

namespace TheogonyX.Scenes.Main;

/// <summary>
/// いちばん引いた段の地球儀（plan/feat-planet-look.md 段 C）。画面いっぱいの 1 枚の矩形に、星の地図を球に貼るシェーダーを掛ける。
/// 東西の向きはカメラの中心の経度に合わせ、ゆっくり自転する。描画だけで、シミュレーションには関わらない。
/// </summary>
public sealed class GlobeView
{
    private readonly ColorRect _rect;
    private readonly ShaderMaterial _material;

    /// <param name="container">地表を映すコンテナ。この上に重ねる。</param>
    /// <param name="map">星の地図の絵。</param>
    /// <param name="clouds">雲のノイズ。</param>
    public GlobeView(Control container, Texture2D map, Texture2D clouds)
    {
        _material = new ShaderMaterial { Shader = GD.Load<Shader>("res://scenes/main/globe.gdshader") };
        _material.SetShaderParameter("planet_map", map);
        _material.SetShaderParameter("cloud_noise", clouds);
        _rect = new ColorRect
        {
            Name = "Globe",
            Material = _material,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
        };
        _rect.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _rect.Resized += () => _material.SetShaderParameter("aspect", _rect.Size.X / Math.Max(1f, _rect.Size.Y));
        container.AddChild(_rect);
    }

    /// <summary>地球儀を出すか。</summary>
    public void SetActive(bool active) => _rect.Visible = active;

    /// <summary>見ている経度（0〜1 で 1 周）。ゆっくりした自転はシェーダーの時刻で足す。</summary>
    public void SetLongitude(double turns) =>
        _material.SetShaderParameter("longitude", (float)(turns * 0.25 * Mathf.Tau));
}
