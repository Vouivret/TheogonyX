using System.Linq;
using Godot;
using TheogonyX.Core;

namespace TheogonyX.Scenes.Main;

/// <summary>
/// 新しい星（192 × 72 タイル）の東西のつなぎ目の絵（plan/feat-planet-grid-1b.md）。地表本体（<c>%Terrain</c>）の左と右に、同じ絵をもう 1 枚ずつ並べて、
/// 東西に回し続けたときに絵が途切れないようにする。建物・住人は本体の 1 枚にだけ置く。
/// </summary>
public sealed class PlanetView
{
    private readonly TileMapLayer _terrain;
    private readonly TileMapLayer _west;
    private readonly TileMapLayer _east;
    private readonly PlanetMap _map;
    private readonly TileMapLayer[] _decor;
    private readonly TileMapLayer[] _blend;
    private TileType[,]? _drawn;

    /// <param name="terrain">地表の本体。左右の絵は、これと同じタイルセットで、この両隣に置く。</param>
    /// <param name="tiles">最初のタイルの種別。星の大きさ（列 × 行）を決める。</param>
    /// <param name="world">星の標高と地域の値（星の視点の地図の絵に使う）。</param>
    public PlanetView(TileMapLayer terrain, TileType[,] tiles, RegionalWorld world)
    {
        _terrain = terrain;
        var size = WorldScreen.TileSize;
        var width = tiles.GetLength(0) * size;
        Bounds = new Rect2(terrain.Position, new Vector2(width, tiles.GetLength(1) * size));
        _west = AddCopy(terrain, "PlanetWest", new Vector2(-width, 0));
        _east = AddCopy(terrain, "PlanetEast", new Vector2(width, 0));
        _blend = [AddLayer(terrain, "BlendWest", new Vector2(-width, 0), TerrainBlend.CreateAtlas(size), TerrainBlend.Columns), AddLayer(terrain, "BlendMain", Vector2.Zero, TerrainBlend.CreateAtlas(size), TerrainBlend.Columns), AddLayer(terrain, "BlendEast", new Vector2(width, 0), TerrainBlend.CreateAtlas(size), TerrainBlend.Columns)];
        _decor = [AddDecor(terrain, "DecorWest", new Vector2(-width, 0)), AddDecor(terrain, "DecorMain", Vector2.Zero), AddDecor(terrain, "DecorEast", new Vector2(width, 0))];
        _map = new PlanetMap(terrain.GetParent(), terrain.Position, world);
        Redraw(tiles);
    }

    /// <summary>いちばん引いた段の地球儀を作る（星の地図の絵を球に貼る）。</summary>
    public GlobeView CreateGlobe(Control container) => new(container, _map.Texture, _map.CloudNoise);

    /// <summary>星の視点なら、タイルの絵をやめて星全体の地図の絵を出す（plan/feat-planet-look.md 段 B）。</summary>
    public void SetStarView(bool star)
    {
        _terrain.Visible = !star;
        _west.Visible = !star;
        _east.Visible = !star;
        foreach (var layer in _blend.Concat(_decor))
        {
            layer.Visible = !star;
        }
        _map.SetVisible(star, _drawn!);
    }

    /// <summary>星の地表の範囲（世界の px。本体の 1 枚）。</summary>
    public Rect2 Bounds { get; }

    /// <summary>東西の 1 周の長さ（世界の px）。</summary>
    public float Circumference => Bounds.Size.X;

    /// <summary>左右の絵を描き直す（前に描いたものと違うマスだけ）。</summary>
    public void Redraw(TileType[,] tiles)
    {
        var changed = false;
        for (var x = 0; x < tiles.GetLength(0); x++)
        {
            for (var y = 0; y < tiles.GetLength(1); y++)
            {
                if (_drawn is not null && _drawn[x, y] == tiles[x, y])
                {
                    continue;
                }
                changed = true;
                var cell = new Vector2I(x, y);
                var atlas = new Vector2I(((int)tiles[x, y] * TerrainArt.Variants) + TerrainArt.VariantAt(x, y), 0);
                _west.SetCell(cell, 0, atlas);
                _east.SetCell(cell, 0, atlas);
            }
        }
        _drawn = tiles;
        if (changed)
        {
            RedrawDecor(tiles);
        }
        _map.Invalidate(tiles);
    }

    // 水際・木・岩などの飾りは、隣のマスで決まるので、種別が変わったときに全マスを描き直す
    private void RedrawDecor(TileType[,] tiles)
    {
        for (var x = 0; x < tiles.GetLength(0); x++)
        {
            for (var y = 0; y < tiles.GetLength(1); y++)
            {
                var blend = TerrainBlend.ColumnAt(tiles, x, y);
                foreach (var layer in _blend)
                {
                    if (blend < 0)
                    {
                        layer.EraseCell(new Vector2I(x, y));
                    }
                    else
                    {
                        layer.SetCell(new Vector2I(x, y), 0, new Vector2I(blend, 0));
                    }
                }
                var column = TerrainDecor.ColumnAt(tiles, x, y);
                foreach (var layer in _decor)
                {
                    if (column < 0)
                    {
                        layer.EraseCell(new Vector2I(x, y));
                    }
                    else
                    {
                        layer.SetCell(new Vector2I(x, y), 0, new Vector2I(column, 0));
                    }
                }
            }
        }
    }

    private static TileMapLayer AddDecor(TileMapLayer terrain, string name, Vector2 offset) =>
        AddLayer(terrain, name, offset, TerrainDecor.CreateAtlas(WorldScreen.TileSize), TerrainDecor.Columns);

    private static TileMapLayer AddLayer(TileMapLayer terrain, string name, Vector2 offset, Image atlas, int columns)
    {
        var source = new TileSetAtlasSource
        {
            Texture = ImageTexture.CreateFromImage(atlas),
            TextureRegionSize = new Vector2I(WorldScreen.TileSize, WorldScreen.TileSize),
        };
        var tileSet = new TileSet { TileSize = new Vector2I(WorldScreen.TileSize, WorldScreen.TileSize) };
        tileSet.AddSource(source, 0);
        for (var column = 0; column < columns; column++)
        {
            source.CreateTile(new Vector2I(column, 0));
        }
        var layer = new TileMapLayer
        {
            Name = name,
            TileSet = tileSet,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
            Position = terrain.Position + offset,
        };
        terrain.GetParent().AddChild(layer);
        return layer;
    }

    private static TileMapLayer AddCopy(TileMapLayer terrain, string name, Vector2 offset)
    {
        var layer = new TileMapLayer
        {
            Name = name,
            TileSet = terrain.TileSet,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
            Position = terrain.Position + offset,
        };
        var parent = terrain.GetParent();
        parent.AddChild(layer);
        parent.MoveChild(layer, terrain.GetIndex());
        return layer;
    }
}
