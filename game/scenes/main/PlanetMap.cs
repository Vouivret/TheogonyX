using System;
using System.Linq;
using Godot;
using TheogonyX.Core;

namespace TheogonyX.Scenes.Main;

/// <summary>
/// 星の視点（倍率 &lt; 1.0）の地図（plan/feat-planet-look.md 段 B）。タイルの絵を縮めるのをやめ、星全体を 1 枚の絵にして出す（衛星写真のように、パレットの縛りの外）。
/// 1 タイル = <see cref="PixelsPerTile"/> 画素。標高をタイルの間で補間して細かい起伏と海岸線を出し、色は標高・気温・森林量から決め、北西からの光で陰影を付ける。
/// 海か陸かは、そのタイルの判定に従う（街の視点で寄ったときに食い違わない）。描画だけで、シミュレーションには影響しない。
/// </summary>
public sealed class PlanetMap
{
    /// <summary>1 タイルの辺の画素数。</summary>
    public const int PixelsPerTile = 8;

    private readonly RegionalWorld _world;
    private readonly Sprite2D[] _sprites = new Sprite2D[3];
    private readonly Sprite2D[] _clouds = new Sprite2D[3];
    private readonly ImageTexture _texture;
    private bool _dirty = true;
    private bool _visible;

    /// <param name="parent">地表と同じ親。絵は地表の左・本体・右の 3 枚。</param>
    public PlanetMap(Node parent, Vector2 origin, RegionalWorld world)
    {
        _world = world;
        var width = world.Width * WorldScreen.TileSize;
        _texture = ImageTexture.CreateFromImage(Image.CreateEmpty(world.Width * PixelsPerTile, world.Height * PixelsPerTile, false, Image.Format.Rgb8));
        for (var i = 0; i < _sprites.Length; i++)
        {
            _sprites[i] = new Sprite2D
            {
                Name = $"PlanetMap{i}",
                Centered = false,
                Texture = _texture,
                TextureFilter = CanvasItem.TextureFilterEnum.Linear,
                Position = origin + new Vector2((i - 1) * width, 0),
                Scale = Vector2.One * (WorldScreen.TileSize / (float)PixelsPerTile),
                Visible = false,
            };
            parent.AddChild(_sprites[i]);
        }

        // 雲: 継ぎ目のないノイズを、地図と同じ大きさの 3 枚に貼り、同じ速さで東へ流す
        var noise = new NoiseTexture2D
        {
            Width = world.Width * PixelsPerTile / 2,
            Height = world.Height * PixelsPerTile / 2,
            Seamless = true,
            Noise = new FastNoiseLite { Seed = 4242, Frequency = 0.012f, FractalType = FastNoiseLite.FractalTypeEnum.Fbm, FractalOctaves = 4 },
        };
        var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://scenes/main/clouds.gdshader") };
        material.SetShaderParameter("cloud_noise", noise);
        CloudNoise = noise;
        for (var i = 0; i < _clouds.Length; i++)
        {
            _clouds[i] = new Sprite2D
            {
                Name = $"PlanetClouds{i}",
                Centered = false,
                Texture = noise,
                Material = material,
                Position = origin + new Vector2((i - 1) * width, 0),
                Scale = new Vector2(width / (float)noise.Width, world.Height * WorldScreen.TileSize / (float)noise.Height),
                Visible = false,
            };
            parent.AddChild(_clouds[i]);
        }
    }

    /// <summary>星全体の地図の絵（地球儀が貼る）。</summary>
    public Texture2D Texture => _texture;

    /// <summary>雲のノイズ（地球儀も使う）。</summary>
    public Texture2D CloudNoise { get; }

    /// <summary>星の視点か（絵を出すか）。出す前に、古ければ描き直す。</summary>
    public void SetVisible(bool visible, TileType[,] tiles)
    {
        _visible = visible;
        if (visible && _dirty)
        {
            Paint(tiles);
        }
        foreach (var sprite in _sprites.Concat(_clouds))
        {
            sprite.Visible = visible;
        }
    }

    /// <summary>地域の値やタイルが変わった。見えていれば描き直し、見えていなければ次に見せるときに描く。</summary>
    public void Invalidate(TileType[,] tiles)
    {
        _dirty = true;
        if (_visible)
        {
            Paint(tiles);
        }
    }

    private void Paint(TileType[,] tiles)
    {
        var tw = _world.Width;
        var th = _world.Height;
        var n = PixelsPerTile;
        var w = tw * n;
        var h = th * n;
        var elevation = new float[w * h];
        for (var py = 0; py < h; py++)
        {
            var fy = ((py + 0.5f) / n) - 0.5f;
            var y0 = (int)MathF.Floor(fy);
            var ty = fy - y0;
            for (var px = 0; px < w; px++)
            {
                var fx = ((px + 0.5f) / n) - 0.5f;
                var x0 = (int)MathF.Floor(fx);
                var tx = fx - x0;
                var e = Bilinear(x0, y0, tx, ty);
                e += (Hash(px, py) - 0.5f) * 14f + (Hash(px / 3, py / 3) - 0.5f) * 40f;
                var land = _world.IsLandAt(Math.Min(tw - 1, px / n), Math.Min(th - 1, py / n));
                elevation[py * w + px] = land ? MathF.Max(2f, e) : MathF.Min(-2f, e);
            }
        }

        var image = Image.CreateEmpty(w, h, false, Image.Format.Rgb8);
        for (var py = 0; py < h; py++)
        {
            for (var px = 0; px < w; px++)
            {
                var index = py * w + px;
                var e = elevation[index];
                var tileX = Math.Min(tw - 1, px / n);
                var tileY = Math.Min(th - 1, py / n);
                var upLeft = elevation[Math.Max(0, py - 1) * w + ((px - 1 + w) % w)];
                var downRight = elevation[Math.Min(h - 1, py + 1) * w + ((px + 1) % w)];
                var slope = Math.Clamp((upLeft - downRight) / 400f, -1f, 1f);
                image.SetPixel(px, py, ColorAt(e, slope, tileX, tileY, tiles[tileX, tileY]));
            }
        }

        _texture.Update(image);
        _dirty = false;
    }

    // 4 つのタイルの中心の標高の補間（東西は輪、南北は端を延ばす）
    private float Bilinear(int x0, int y0, float tx, float ty)
    {
        var w = _world.Width;
        var h = _world.Height;
        float At(int x, int y) => _world.ElevationAt(((x % w) + w) % w, Math.Clamp(y, 0, h - 1));
        var top = At(x0, y0) + ((At(x0 + 1, y0) - At(x0, y0)) * tx);
        var bottom = At(x0, y0 + 1) + ((At(x0 + 1, y0 + 1) - At(x0, y0 + 1)) * tx);
        return top + ((bottom - top) * ty);
    }

    private Color ColorAt(float e, float slope, int tileX, int tileY, TileType tile)
    {
        var region = _world.RegionAt(tileX, tileY);
        var values = _world.Values[region];
        if (e < 0)
        {
            var depth = Math.Clamp(-e / 2500f, 0f, 1f);
            var sea = Ramp(depth, new Color(0.20f, 0.52f, 0.58f), new Color(0.06f, 0.24f, 0.45f), new Color(0.01f, 0.05f, 0.18f));
            // 極の海は氷が張る
            var ice = Math.Clamp((-values.Temperature - 18f) / 14f, 0f, 1f) * Math.Clamp(1f - depth * 0.3f, 0f, 1f);
            sea = sea.Lerp(new Color(0.88f, 0.93f, 0.97f), ice * 0.85f);
            return Shade(sea, slope * 0.5f);
        }

        var forest = Math.Clamp(values.ForestAmount / 100f, 0f, 1f);
        var color = Ramp(forest, new Color(0.66f, 0.58f, 0.38f), new Color(0.30f, 0.44f, 0.18f), new Color(0.08f, 0.24f, 0.12f));
        var dry = Math.Clamp((values.Temperature - 22f) / 12f, 0f, 1f) * Math.Clamp(1f - (forest * 1.6f), 0f, 1f);
        color = color.Lerp(new Color(0.84f, 0.74f, 0.48f), dry);
        var cold = Math.Clamp((8f - values.Temperature) / 14f, 0f, 1f);
        color = color.Lerp(new Color(0.55f, 0.60f, 0.52f), cold);
        if (e < 40f)
        {
            color = color.Lerp(new Color(0.85f, 0.80f, 0.60f), 0.35f);
        }
        var rock = Math.Clamp((e - 900f) / 1800f, 0f, 1f);
        color = color.Lerp(new Color(0.46f, 0.41f, 0.37f), rock);
        var snow = Math.Max(Math.Clamp((e - 2800f) / 700f, 0f, 1f), Math.Clamp((-values.Temperature - 6f) / 10f, 0f, 1f));
        color = color.Lerp(new Color(0.95f, 0.97f, 1f), snow);
        color = tile switch
        {
            TileType.Glacier => color.Lerp(new Color(0.9f, 0.96f, 1f), 0.9f),
            TileType.Desert when _world.Terrain[region] != BaseTerrain.Mountain && values.Temperature > 0f => color.Lerp(new Color(0.86f, 0.72f, 0.42f), 0.85f),
            TileType.Scorched when _world.Terrain[region] != BaseTerrain.Mountain => color.Lerp(new Color(0.2f, 0.16f, 0.14f), 0.85f),
            TileType.Jungle when _world.Terrain[region] != BaseTerrain.Forest => color.Lerp(new Color(0.06f, 0.30f, 0.12f), 0.7f),
            _ => color,
        };
        return Shade(color, slope);
    }

    private static Color Ramp(float t, Color a, Color b, Color c) => t < 0.5f ? a.Lerp(b, t * 2f) : b.Lerp(c, (t - 0.5f) * 2f);

    private static Color Shade(Color color, float slope) =>
        new(Math.Clamp(color.R * (1f + (slope * 0.55f)), 0f, 1f), Math.Clamp(color.G * (1f + (slope * 0.55f)), 0f, 1f), Math.Clamp(color.B * (1f + (slope * 0.55f)), 0f, 1f));

    // 画素ごとの細かい揺らぎ用の決まった乱れ（描画だけ。シミュレーションには関わらない）
    private static float Hash(int x, int y)
    {
        unchecked
        {
            var h = (uint)((x * 374761393) + (y * 668265263));
            h = (h ^ (h >> 13)) * 1274126177u;
            return ((h ^ (h >> 16)) & 0xFFFF) / 65535f;
        }
    }
}
