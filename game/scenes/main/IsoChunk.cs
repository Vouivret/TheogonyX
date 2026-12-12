using System;
using System.Collections.Generic;
using Godot;
using TheogonyX.Core;
using TheogonyX.Data;

namespace TheogonyX.Scenes.Main;

/// <summary>まとまりを描くときに使う、全体で 1 つのシェーダーの素材と絵。</summary>
public sealed record IsoMaterials(ShaderMaterial Ground, ShaderMaterial Prop, ShaderMaterial Shadow, Texture2D Atlas, IReadOnlyDictionary<IsoProp, IReadOnlyList<IsoArt>> Hand);

/// <summary>
/// 斜め見下ろしの地図の、地域 1 つ分（12 × 12 マス）のまとまり。斜めの列（列 + 行）ごとの帯に分けて、地面・影・物を持つ。
/// 奥の帯から順に描くので、手前の丘が奥の物を隠す。星の南北の外（氷の海）のまとまりも、同じ形で作る。
/// </summary>
public sealed class IsoChunk
{
    // 1 つの帯の中で描く順。帯の番号 × この数に足して ZIndex にする
    private const int OrdersPerBand = 3;
    private const int GroundOrder = 0;
    private const int ShadowOrder = 1;
    private const int PropOrder = 2;

    // 手前に倒れる影は、手前の帯の地面に隠れないよう、この数だけ手前の帯の順番で描く
    private const int ForwardShadowBands = 3;

    // 1 マスに木を生やせる場所の数（2 × 2）
    private const int SpotsPerTile = 4;

    private readonly List<(CanvasItem Item, int Band, int Order)> _items = [];
    private int _copy;
    private bool _shadowForward;
    private bool _ordered;

    private IsoChunk(Node2D root)
    {
        Root = root;
    }

    public Node2D Root { get; }

    /// <summary>作ったときの地域の森林量（星の外は 0）。</summary>
    public float BuiltForest { get; private init; }

    /// <summary>地域が変わったので作り直す。作り直すまでは、今の絵を出しておく。</summary>
    public bool Dirty { get; set; }

    /// <summary>まとまりを置く。東西の輪では、カメラに近いほうの 1 周に置き直す。</summary>
    /// <param name="copy">何周ずらすか。</param>
    /// <param name="shadowForward">影が手前（画面の下）へ倒れているか。</param>
    public void Place(IsoProjection projection, int copy, bool shadowForward)
    {
        if (_ordered && copy == _copy && shadowForward == _shadowForward)
        {
            return;
        }
        _ordered = true;
        _copy = copy;
        _shadowForward = shadowForward;
        var (x, y) = projection.ProjectUnwrapped(copy * projection.Circumference, 0, 0);
        Root.Position = new Vector2((float)x, (float)y);
        var shift = copy * projection.Circumference;
        foreach (var (item, band, order) in _items)
        {
            var forward = order == ShadowOrder && shadowForward ? ForwardShadowBands : 0;
            item.ZIndex = ((band + shift + forward) * OrdersPerBand) + order;
        }
    }

    /// <param name="column">地域の格子の列。</param>
    /// <param name="band">地域の格子の段。星の外なら範囲の外の値。</param>
    public static IsoChunk Build(IsoTerrain terrain, IsoSettings settings, IsoMaterials materials, int column, int band)
    {
        var world = terrain.World;
        var inside = band >= 0 && band < world.Grid.Bands;
        var chunk = new IsoChunk(new Node2D { Name = $"Chunk_{column}_{band}" })
        {
            BuiltForest = inside ? world.Values[world.Grid.Index(column, band)].ForestAmount : 0,
        };
        var originX = column * world.RegionSize;
        var originY = band * world.RegionSize;
        // 星の外は平らな海なので、分割を 1 つにする
        // 星の外のまとまりも、星の端に隣り合う段は、張り出した陸の分を細かく作る
        var nearEdge = inside || band == -1 || band == world.Grid.Bands;
        chunk.BuildGround(terrain, materials, originX, originY, world.RegionSize, nearEdge ? IsoTerrain.Sub : 1);
        if (inside)
        {
            chunk.BuildProps(terrain, settings, materials, originX, originY, world.RegionSize);
        }
        return chunk;
    }

    private static Vector2 Screen(float x, float y, float height) =>
        new((x - y) * IsoTerrain.HalfWidth, ((x + y - 1f) * IsoTerrain.HalfHeight) - height);

    private void BuildGround(IsoTerrain terrain, IsoMaterials materials, int originX, int originY, int size, int sub)
    {
        var cells = size * sub;
        var step = IsoTerrain.Sub / sub; // 地形の格子で何点ごとか
        var vertices = new Vector2[cells + 1, cells + 1];
        var colors = new Color[cells + 1, cells + 1];
        var points = new Vector2[cells + 1, cells + 1];
        var custom = new Vector4[cells + 1, cells + 1];
        for (var i = 0; i <= cells; i++)
        {
            for (var j = 0; j <= cells; j++)
            {
                var gi = (originX * IsoTerrain.Sub) + (i * step);
                var gj = (originY * IsoTerrain.Sub) + (j * step);
                var x = gi / (float)IsoTerrain.Sub;
                var y = gj / (float)IsoTerrain.Sub;
                var height = terrain.VertexHeight(gi, gj);
                var land = terrain.VertexLand(gi, gj);
                var ground = land > 0.3f ? terrain.GroundAt(x, y) : default;
                vertices[i, j] = Screen(x, y, height);
                points[i, j] = new Vector2(x, y);
                colors[i, j] = land > 0.3f ? Albedo(terrain, ground, gi, gj, x, y, height) : Colors.Black;
                custom[i, j] = new Vector4(land, ground.Desert, ground.Glacier, ground.Scorched);
            }
        }

        var baseBand = originX + originY;
        for (var d = 0; d <= (size - 1) * 2; d++)
        {
            // メモリの確保を減らすため、帯の四角の数を先に求めて、ちょうどの大きさの配列を作る
            var count = (Math.Min(size - 1, d) - Math.Max(0, d - (size - 1)) + 1) * sub * sub * Corners.Length;
            var meshVertices = new Vector2[count];
            var meshColors = new Color[count];
            var meshUvs = new Vector2[count];
            var meshCustom = new float[count * 4];
            var n = 0;
            for (var tx = Math.Max(0, d - (size - 1)); tx <= Math.Min(size - 1, d); tx++)
            {
                var ty = d - tx;
                // 帯の中も、奥の分割から順に並べる
                for (var diagonal = 0; diagonal <= (sub - 1) * 2; diagonal++)
                {
                    for (var si = Math.Max(0, diagonal - (sub - 1)); si <= Math.Min(sub - 1, diagonal); si++)
                    {
                        var i = (tx * sub) + si;
                        var j = (ty * sub) + diagonal - si;
                        foreach (var (a, b) in Corners)
                        {
                            meshVertices[n] = vertices[i + a, j + b];
                            meshColors[n] = colors[i + a, j + b];
                            meshUvs[n] = points[i + a, j + b];
                            var value = custom[i + a, j + b];
                            meshCustom[n * 4] = value.X;
                            meshCustom[(n * 4) + 1] = value.Y;
                            meshCustom[(n * 4) + 2] = value.Z;
                            meshCustom[(n * 4) + 3] = value.W;
                            n++;
                        }
                    }
                }
            }
            Add(materials.Ground, null, CreateMesh(meshVertices, meshColors, meshUvs, meshCustom), baseBand + d, GroundOrder);
        }
    }

    // 四角 1 つを 2 枚の三角にするときの角の順
    private static readonly (int, int)[] Corners = [(0, 0), (1, 0), (1, 1), (0, 0), (1, 1), (0, 1)];

    // 地面の地の色（光と影はシェーダーで掛ける）。a は 1 から岩の多さを引いた値
    private static Color Albedo(IsoTerrain terrain, IsoGround kinds, int gi, int gj, float x, float y, float height)
    {
        var tone = (terrain.Detail(x, y, 0.8f) + 1f) / 2f;
        var soil = Math.Clamp((terrain.Patch(x, y, 2.3f) - 0.18f) * 2.4f, 0f, 0.85f);
        var grass = new Color("5f7d33").Lerp(new Color("8e9c45"), tone).Lerp(new Color("a08d54"), soil);

        var ground = grass.Lerp(new Color("2c4a1c").Lerp(new Color("3c5c22"), tone), kinds.Jungle);
        ground = ground.Lerp(new Color("c9a45a").Lerp(new Color("e0c27c"), tone), Sharpen(kinds.Desert));
        ground = ground.Lerp(new Color("b9d6e6").Lerp(new Color("e2f0f7"), tone), Sharpen(kinds.Glacier));
        ground = ground.Lerp(new Color("26211f").Lerp(new Color("5a5450"), Math.Clamp((terrain.Patch(x, y, 3.1f) * 1.4f) + 0.4f, 0f, 1f)), Sharpen(kinds.Scorched));

        // 傾きと高さから、岩と雪を出す
        var cell = IsoTerrain.HalfHeight * 2f / IsoTerrain.Sub * 2.2f;
        var dx = (terrain.VertexHeight(gi + 1, gj) - terrain.VertexHeight(gi - 1, gj)) / cell;
        var dy = (terrain.VertexHeight(gi, gj + 1) - terrain.VertexHeight(gi, gj - 1)) / cell;
        var slope = 1f - (1f / MathF.Sqrt((dx * dx) + (dy * dy) + 1f));
        var rock = Math.Clamp(((slope - 0.2f) * 3.4f) + ((height - 72f) / 34f), 0f, 1f);
        var stone = new Color("7f776b").Lerp(new Color("9c9486"), tone)
            .Lerp(new Color("a5825a"), kinds.Desert * 0.7f)
            .Lerp(new Color("8fa6b5"), kinds.Glacier * 0.7f)
            .Lerp(new Color("3a3432"), kinds.Scorched * 0.75f);
        ground = ground.Lerp(stone, rock);
        var snow = Math.Clamp((height - 94f + (terrain.Ridge(x, y, 3f) * 16f)) / 11f, 0f, 1f) * Math.Clamp(1.55f - (slope * 1.25f), 0f, 1f)
            * (1f - kinds.Scorched);
        ground = ground.Lerp(new Color("e6e9ec"), snow);
        var shore = Math.Clamp((8f - height) / 5f, 0f, 1f);
        var sand = new Color("cdb980").Lerp(new Color("dbeaf2"), kinds.Glacier).Lerp(new Color("5d5551"), kinds.Scorched);
        ground = ground.Lerp(sand, shore);
        return new Color(ground.R, ground.G, ground.B, 1f - (rock * (1f - snow)));
    }

    // 色は境目を少し締める（混ざった中間の色が広く出ないように）
    private static float Sharpen(float weight) => Mathf.SmoothStep(0.12f, 0.88f, weight);

    private void BuildProps(IsoTerrain terrain, IsoSettings settings, IsoMaterials materials, int originX, int originY, int size)
    {
        var bands = new SortedDictionary<int, List<PropItem>>();
        var atlasSize = materials.Atlas.GetSize();
        var world = terrain.World;
        var seed = unchecked((uint)terrain.Seed);
        for (var tx = originX; tx < originX + size; tx++)
        {
            for (var ty = originY; ty < originY + size; ty++)
            {
                for (var spot = 0; spot < SpotsPerTile; spot++)
                {
                    // 場所と引く値は (シード, マス, 場所の番号) だけで決める。森林量が増えると、今ある木はそのままで増える
                    var id = (uint)((((ty * world.Width) + tx) * SpotsPerTile) + spot);
                    float Draw(uint channel) => CrowdHash.Next01(seed, id, channel);
                    var x = tx + (((spot & 1) + 0.5f + ((Draw(0) - 0.5f) * 0.9f)) / 2f);
                    var y = ty + (((spot >> 1) + 0.5f + ((Draw(1) - 0.5f) * 0.9f)) / 2f);
                    var gi = (int)(x * IsoTerrain.Sub);
                    var gj = (int)(y * IsoTerrain.Sub);
                    var height = terrain.HeightAt(x, y);
                    if (terrain.VertexLand(gi, gj) < 0.55f || height < 8f || terrain.IsPad(x, y))
                    {
                        continue;
                    }
                    var steep = MathF.Abs(terrain.VertexHeight(gi + 1, gj) - terrain.VertexHeight(gi - 1, gj))
                        + MathF.Abs(terrain.VertexHeight(gi, gj + 1) - terrain.VertexHeight(gi, gj - 1));
                    var forest = Math.Clamp(world.Values[world.RegionAt(tx, ty)].ForestAmount / 100f, 0f, 1f);
                    if (Choose(terrain, settings, x, y, height, steep, forest, Draw(2), Draw(3), Draw(4)) is not var (prop, scale))
                    {
                        continue;
                    }
                    var depth = x + y - originX - originY;
                    // 足元より手前の端がある、いちばん奥の帯の上に描く
                    var band = Math.Max(0, (int)MathF.Ceiling(depth - ((IsoTerrain.Sub + 1f) / IsoTerrain.Sub)));
                    if (!bands.TryGetValue(band, out var list))
                    {
                        bands[band] = list = [];
                    }
                    // 描き分けの絵があれば、場所ごとに 1 枚を選ぶ
                    var arts = materials.Hand.GetValueOrDefault(prop);
                    var variant = arts is null ? 0 : Math.Min((int)(Draw(5) * arts.Count), arts.Count - 1);
                    var art = arts?[variant];
                    var region = art is not null ? IsoPropArt.HandRegion(materials.Hand, prop, variant) : IsoPropArt.RegionOf(prop, (int)(Draw(5) * 60));
                    var foot = art?.Anchor ?? IsoPropArt.Foot;
                    var perPixel = (art?.MapPerPixel ?? scale) * (0.9f + (Draw(6) * 0.25f));
                    // 広葉樹のほかは、半分を左右反転して変化を付ける
                    var flipped = art is not null && prop != IsoProp.Broadleaf && Draw(7) < 0.5f;
                    list.Add(new PropItem(depth, Screen(x, y, height), new Vector2(x, y), region, foot, perPixel, flipped));
                }
            }
        }

        foreach (var (band, list) in bands)
        {
            list.Sort((a, b) => a.Depth.CompareTo(b.Depth));
            Add(materials.Shadow, materials.Atlas, PropMesh(list, atlasSize, shadow: true), originX + originY + band, ShadowOrder);
            Add(materials.Prop, materials.Atlas, PropMesh(list, atlasSize, shadow: false), originX + originY + band, PropOrder);
        }
    }

    // その場所に生える物と大きさ。何も無ければ null
    private static (IsoProp Prop, float Scale)? Choose(
        IsoTerrain terrain, IsoSettings settings, float x, float y, float height, float steep, float forest, float roll, float pick, float tree)
    {
        var kinds = terrain.GroundAt(x, y);
        var density = settings.TreeDensity;
        var woods = density.AtZeroForest + ((1f - density.AtZeroForest) * forest);
        var clump = terrain.Detail(x, y, 1.3f);
        var mountain = terrain.World.ElevationAt((int)x, (int)y) > 900;
        // 高い所と急な斜面は、岩と雪にして木を生やさない
        if (height > 76f || steep > 26f)
        {
            return height < 100f && roll < 0.05f ? (IsoProp.Rock, 0.4f) : null;
        }

        // 混ざり具合の割合で、この場所をどの地面として扱うかを引く（境目では両方の物が混ざる）
        if ((pick -= kinds.Desert) < 0)
        {
            return roll < 0.03f ? (IsoProp.Rock, 0.45f) : roll < 0.11f ? (IsoProp.DryGrass, 0.42f) : null;
        }
        if ((pick -= kinds.Glacier) < 0)
        {
            return roll < 0.03f ? (IsoProp.IceShard, 0.46f) : null;
        }
        if ((pick -= kinds.Scorched) < 0)
        {
            return roll < 0.13f ? (IsoProp.Stump, 0.46f) : roll < 0.16f ? (IsoProp.Rock, 0.38f) : null;
        }
        // 山の中腹には、針葉樹が帯になって生える
        if (mountain && height > 34f && steep < 20f && clump > -0.1f && tree < woods)
        {
            return roll < 0.6f ? (IsoProp.Conifer, 0.44f) : null;
        }
        if ((pick -= kinds.Jungle) < 0)
        {
            return roll < density.Jungle * woods ? (clump > 0.45f ? IsoProp.Conifer : IsoProp.Broadleaf, 0.5f) : null;
        }
        // 草地はまばら。ところどころに小さな林を作る
        var chance = density.Grassland * woods * (clump > 0.4f ? 6f : 0.5f);
        if (roll < chance)
        {
            return (IsoProp.Broadleaf, 0.46f);
        }
        return tree < 0.008f || (steep > 16f && tree < 0.06f) || (height < 14f && tree < 0.035f) ? (IsoProp.Rock, 0.36f) : null;
    }

    // 帯に並べる物 1 つ。Region はまとめた絵の中の範囲（px）、FootInArt はその中の足元
    private sealed record PropItem(float Depth, Vector2 Foot, Vector2 Map, Rect2 Region, Vector2 FootInArt, float Scale, bool Flipped);

    // 影の面は、足元の位置と、足元からの横と高さを持ち、シェーダーが太陽と反対の向きに倒す
    private static ArrayMesh PropMesh(List<PropItem> list, Vector2 atlasSize, bool shadow)
    {
        var vertices = new Vector2[list.Count * Corners.Length];
        var uvs = new Vector2[vertices.Length];
        var custom = new float[vertices.Length * 4];
        var n = 0;
        foreach (var item in list)
        {
            // 影は足元より上だけを倒す
            var bottom = shadow ? item.FootInArt.Y : item.Region.Size.Y;
            foreach (var (a, b) in Corners)
            {
                var px = a * item.Region.Size.X;
                var py = b * bottom;
                // 左右反転は、絵の中の読む位置はそのままで、置く側を足元の反対にする
                var dx = (px - item.FootInArt.X) * item.Scale * (item.Flipped ? -1f : 1f);
                var above = (item.FootInArt.Y - py) * item.Scale;
                vertices[n] = shadow ? item.Foot : item.Foot + new Vector2(dx, -above);
                uvs[n] = (item.Region.Position + new Vector2(px, py)) / atlasSize;
                var values = shadow ? new Vector4(dx, above, item.Map.Y, item.Map.X) : new Vector4(item.Map.X, item.Map.Y, 0, 0);
                custom[n * 4] = values.X;
                custom[(n * 4) + 1] = values.Y;
                custom[(n * 4) + 2] = values.Z;
                custom[(n * 4) + 3] = values.W;
                n++;
            }
        }
        return CreateMesh(vertices, null, uvs, custom);
    }

    private static ArrayMesh CreateMesh(Vector2[] vertices, Color[]? colors, Vector2[] uvs, float[] custom)
    {
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        if (colors is not null)
        {
            arrays[(int)Mesh.ArrayType.Color] = colors;
        }
        arrays[(int)Mesh.ArrayType.TexUV] = uvs;
        arrays[(int)Mesh.ArrayType.Custom0] = custom;
        var mesh = new ArrayMesh();
        var format = (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.RgbaFloat << (int)Mesh.ArrayFormat.FormatCustom0Shift);
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, flags: format);
        return mesh;
    }

    private void Add(Material material, Texture2D? texture, ArrayMesh mesh, int band, int order)
    {
        var item = new MeshInstance2D
        {
            Mesh = mesh,
            Material = material,
            Texture = texture,
            TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps,
            ZAsRelative = false,
        };
        Root.AddChild(item);
        _items.Add((item, band, order));
    }
}
