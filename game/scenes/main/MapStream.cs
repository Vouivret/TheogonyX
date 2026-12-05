using System;
using Godot;

namespace TheogonyX.Scenes.Main;

/// <summary>
/// 窓の解像度で描く地図（斜め見下ろしの地図・村の地図）の、スマホへ配る絵（docs/domain/frame-stream.md）。
/// 地図の真ん中の 16:9 を、指定の大きさに縮める。配っていない間は描かない。
/// </summary>
public sealed class MapStream(Node owner, SubViewport source, string name)
{
    // 最初に配るときに作る
    private SubViewport? _viewport;
    private Sprite2D? _picture;

    /// <summary>毎フレーム呼ぶ。<paramref name="drawing"/> でなければ描くのを止めて null。</summary>
    public Texture2D? Update(bool drawing, Vector2I size)
    {
        if (_viewport is null)
        {
            if (!drawing)
            {
                return null;
            }
            _viewport = new SubViewport { Name = name, Size = size, HandleInputLocally = false };
            _picture = new Sprite2D
            {
                Texture = source.GetTexture(),
                Centered = false,
                RegionEnabled = true,
                TextureFilter = CanvasItem.TextureFilterEnum.Linear,
                Material = new ShaderMaterial { Shader = GD.Load<Shader>("res://scenes/main/iso_stream.gdshader") },
            };
            _viewport.AddChild(_picture);
            owner.AddChild(_viewport);
        }
        _viewport.RenderTargetUpdateMode = drawing ? SubViewport.UpdateMode.Always : SubViewport.UpdateMode.Disabled;
        if (!drawing)
        {
            return null;
        }
        var from = (Vector2)source.Size;
        var width = Math.Min(from.X, from.Y * size.X / size.Y);
        var crop = new Vector2(width, width * size.Y / size.X);
        _picture!.RegionRect = new Rect2((from - crop) / 2f, crop);
        _picture.Scale = (Vector2)size / crop;
        // 縮める 1 画素の中を 4 か所で読み、細い線がちらつかないようにする
        ((ShaderMaterial)_picture.Material).SetShaderParameter("spread", crop / size / 4f / from);
        return _viewport.GetTexture();
    }
}
