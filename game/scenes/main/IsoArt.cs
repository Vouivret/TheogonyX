using System;
using Godot;

namespace TheogonyX.Scenes.Main;

/// <summary>
/// 斜め見下ろしの地図の、納品した手描きふうの絵 1 枚（<c>assets/iso/&lt;名前&gt;.png</c> と、基準点を書いた <c>.asset.json</c>）。
/// 絵はゲームのマスより大きく作ってあり、<see cref="MapPerPixel"/> の縮尺で、<see cref="Anchor"/> を足元に合わせて置く。
/// </summary>
/// <param name="Anchor">足元の基準点（絵の左上が原点の px）。</param>
/// <param name="MapPerPixel">絵の 1 px が、地図の中の長さでいくつか。</param>
/// <param name="Used">絵の中の、透明でない範囲（px）。クリックと、隠しているかの判定に使う。</param>
public sealed record IsoArt(Texture2D Texture, Vector2 Anchor, float MapPerPixel, Rect2 Used)
{
    private const string Folder = "res://assets/iso/";

    /// <summary>絵と基準点の JSON がそろっているか。まだ納品していない絵を飛ばすために使う。</summary>
    public static bool Exists(string name) =>
        Godot.FileAccess.FileExists($"{Folder}{name}.asset.json") && ResourceLoader.Exists($"{Folder}{name}.png");

    /// <exception cref="InvalidOperationException">絵か、基準点の JSON が読めない。</exception>
    public static IsoArt Load(string name)
    {
        var path = $"{Folder}{name}.asset.json";
        var text = Godot.FileAccess.GetFileAsString(path);
        if (Json.ParseString(text) is not { VariantType: Variant.Type.Dictionary } parsed)
        {
            throw new InvalidOperationException($"絵の基準点が読めない: {path}");
        }
        var asset = parsed.AsGodotDictionary();
        var anchor = asset["anchor"].AsGodotArray();
        var tile = asset["tile"].AsGodotArray();
        var texture = GD.Load<Texture2D>($"{Folder}{name}.png")
            ?? throw new InvalidOperationException($"絵が読めない: {Folder}{name}.png");
        var used = texture.GetImage().GetUsedRect();
        return new IsoArt(
            texture,
            new Vector2(anchor[0].AsSingle(), anchor[1].AsSingle()),
            IsoTerrain.HalfWidth * 2f / tile[0].AsSingle(),
            new Rect2(used.Position, used.Size));
    }
}
