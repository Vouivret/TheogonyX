using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using TheogonyX.Core;
using TheogonyX.Data;
using TheogonyX.Scenes.Main;

namespace TheogonyX.Scenes.Preview;

/// <summary>
/// 見た目の方向を確かめるための試作（ゲームの画面は置き換えない）。本物の星のデータ（地形の種類と 1 マスごとの高さ）を、
/// 斜め見下ろしで、高低差・影・なめらかな境目・水の深さを付けて描く。起動: <c>-- --iso-preview [--iso-seed=N]</c>。
/// 色はゲームの 32 色のパレットに縛らない。見た目だけで、シミュレーションには関わらない。
/// </summary>
public partial class IsoPreview : Node2D
{
    public const string CommandLineArg = "--iso-preview";

    private const float HalfWidth = 22f;
    private const float HalfHeight = 11f;
    private const int Span = 70; // 描く範囲の一辺（タイル）
    private const int Sub = 3; // タイルを何分割して地形を作るか
    private const int Cells = Span * Sub;
    private const float MaxHill = 112f;

    private static readonly Vector3 Sun = new Vector3(-0.75f, -0.35f, 0.62f).Normalized();

    private RegionalWorld _world = null!;
    private int _originX;
    private int _originY;
    private int _seed;
    private readonly FastNoiseLite _warp = new() { NoiseType = FastNoiseLite.NoiseTypeEnum.Simplex, Frequency = 0.09f };
    private readonly FastNoiseLite _detail = new() { NoiseType = FastNoiseLite.NoiseTypeEnum.Simplex, Frequency = 0.22f };
    private readonly FastNoiseLite _ridge = new() { NoiseType = FastNoiseLite.NoiseTypeEnum.Simplex, Frequency = 0.085f, FractalOctaves = 4, FractalGain = 0.46f };

    // 頂点ごとの値（(Cells+1) の 2 乗）
    private readonly float[,] _height = new float[Cells + 1, Cells + 1];
    private readonly float[,] _water = new float[Cells + 1, Cells + 1]; // 水の深さ（0〜1）。陸は -1
    private readonly float[,] _land = new float[Cells + 1, Cells + 1]; // 陸らしさ。0.5 が海岸線
    private readonly float[,] _forest = new float[Cells + 1, Cells + 1];
    private readonly float[,] _mountain = new float[Cells + 1, Cells + 1];
    private readonly Color[,] _color = new Color[Cells + 1, Cells + 1];

    public override void _Ready()
    {
        var rulesJson = WorldCore.ReadText("res://data/rules.json");
        var planetRules = GameDataLoader.ParsePlanetRules(rulesJson);
        var seedArg = OS.GetCmdlineUserArgs().FirstOrDefault(arg => arg.StartsWith("--iso-seed=", StringComparison.Ordinal));
        _seed = seedArg is null ? 7 : int.Parse(seedArg["--iso-seed=".Length..], System.Globalization.CultureInfo.InvariantCulture);
        _world = PlanetGenerator.Generate(planetRules, GameDataLoader.ParseWorldRules(rulesJson), _seed);
        _warp.Seed = _seed;
        _detail.Seed = _seed + 1;
        _ridge.Seed = _seed + 2;
        PickWindow();
        BuildFields();
        Paint();

        AddChild(new ColorRect { Color = new Color("1c3a4a"), Size = new Vector2(960, 540), ZIndex = -10 });
        var scene = new Node2D { Name = "Scene" };
        // 範囲の真ん中が画面の真ん中に来るように置く
        var middle = Project(Span / 2f, Span / 2f, 0f);
        scene.Position = new Vector2(480, 285) - middle;
        AddChild(scene);
        Draw(scene);
        GD.Print($"event=iso_preview_started seed={_seed}");
    }

    // 海・平地・森・山がそろって映る範囲を選ぶ
    private void PickWindow()
    {
        var best = -1.0;
        for (var y = 0; y <= _world.Height - Span; y += 4)
        {
            for (var x = 0; x < _world.Width; x += 4)
            {
                var counts = new Dictionary<BaseTerrain, int>();
                var sea = 0;
                var total = 0;
                // 画面に映るのは範囲の中ほど
                for (var dy = Span / 5; dy < Span * 4 / 5; dy += 3)
                {
                    for (var dx = Span / 5; dx < Span * 4 / 5; dx += 3)
                    {
                        var tx = (x + dx) % _world.Width;
                        total++;
                        if (!_world.IsLandAt(tx, y + dy))
                        {
                            sea++;
                            continue;
                        }
                        var terrain = _world.Terrain[_world.RegionAt(tx, y + dy)];
                        counts[terrain] = counts.GetValueOrDefault(terrain) + 1;
                    }
                }
                double Share(BaseTerrain terrain) => (double)counts.GetValueOrDefault(terrain) / total;
                var score = Math.Min((double)sea / total, 0.28) * 1.4 + Math.Min(Share(BaseTerrain.Mountain), 0.25) * 2
                    + Math.Min(Share(BaseTerrain.Forest), 0.25) + Math.Min(Share(BaseTerrain.Plain) + Share(BaseTerrain.Coast), 0.35);
                if (score > best)
                {
                    best = score;
                    _originX = x;
                    _originY = y;
                }
            }
        }
    }

    private bool LandTile(int x, int y) => _world.IsLandAt(Wrap(x), Math.Clamp(y, 0, _world.Height - 1));

    private BaseTerrain TerrainTile(int x, int y) => _world.Terrain[_world.RegionAt(Wrap(x), Math.Clamp(y, 0, _world.Height - 1))];

    private int Wrap(int x) => ((x % _world.Width) + _world.Width) % _world.Width;

    // タイルの中心の値を、まわりとなめらかにつないで読む
    private static float Bilinear(float x, float y, Func<int, int, float> at)
    {
        var ix = (int)MathF.Floor(x - 0.5f);
        var iy = (int)MathF.Floor(y - 0.5f);
        var fx = x - 0.5f - ix;
        var fy = y - 0.5f - iy;
        return Mathf.Lerp(Mathf.Lerp(at(ix, iy), at(ix + 1, iy), fx), Mathf.Lerp(at(ix, iy + 1), at(ix + 1, iy + 1), fx), fy);
    }

    // 地域の四角が出ないよう、読む場所をノイズでずらしてから、まわりを平均する
    private float Smooth(float x, float y, float radius, Func<int, int, float> at)
    {
        var wx = x + (_warp.GetNoise2D(x, y) * 4.2f) + (_detail.GetNoise2D(x, y) * 0.9f);
        var wy = y + (_warp.GetNoise2D(x + 311f, y + 97f) * 4.2f) + (_detail.GetNoise2D(x + 53f, y + 211f) * 0.9f);
        var sum = 0f;
        for (var i = -1; i <= 1; i++)
        {
            for (var j = -1; j <= 1; j++)
            {
                sum += Bilinear(wx + (i * radius), wy + (j * radius), at);
            }
        }
        return sum / 9f;
    }

    private void BuildFields()
    {
        for (var i = 0; i <= Cells; i++)
        {
            for (var j = 0; j <= Cells; j++)
            {
                var x = _originX + (i / (float)Sub);
                var y = _originY + (j / (float)Sub);
                var coastX = x + (_detail.GetNoise2D(x * 1.7f, y * 1.7f) * 0.8f);
                var land = Smooth(coastX, y, 0.8f, (tx, ty) => LandTile(tx, ty) ? 1f : 0f);
                _land[i, j] = land;
                var forest = Smooth(x, y, 2.2f, (tx, ty) => TerrainTile(tx, ty) == BaseTerrain.Forest ? 1f : 0f);
                var mountain = Smooth(x, y, 3.2f, (tx, ty) => TerrainTile(tx, ty) == BaseTerrain.Mountain ? 1f : 0f);
                var elevation = Smooth(x, y, 1.4f, (tx, ty) => Math.Max(0, _world.ElevationAt(Wrap(tx), Math.Clamp(ty, 0, _world.Height - 1))));
                _forest[i, j] = forest;
                _mountain[i, j] = mountain;
                if (land < 0.5f)
                {
                    _water[i, j] = Math.Clamp((0.5f - land) * 2.0f, 0f, 1f);
                    _height[i, j] = 0f;
                    continue;
                }
                _water[i, j] = -1f;
                var inland = Math.Clamp((land - 0.5f) * 2.6f, 0f, 1f);
                var hills = ((_detail.GetNoise2D(x * 0.55f, y * 0.55f) + 1f) * 9f) + (MathF.Pow(Math.Clamp(elevation / 4000f, 0f, 1f), 0.8f) * 55f);
                // 山は、とがった尾根を足して持ち上げる
                var crest = 1f - MathF.Abs(_ridge.GetNoise2D(x, y));
                var peaks = MathF.Pow(Math.Clamp((mountain - 0.12f) / 0.7f, 0f, 1f), 1.5f) * (0.35f + (0.65f * MathF.Pow(crest, 1.7f))) * MaxHill;
                // 海ぎわは低くして、短い崖と砂浜を作る
                _height[i, j] = inland * (4f + hills + peaks);
            }
        }
    }

    private float H(int i, int j) => _height[Math.Clamp(i, 0, Cells), Math.Clamp(j, 0, Cells)];

    // 地面の色と、光の当たり方と、山や丘が落とす影
    private void Paint()
    {
        var cellPixels = HalfHeight * 2f / Sub;
        for (var i = 0; i <= Cells; i++)
        {
            for (var j = 0; j <= Cells; j++)
            {
                var x = _originX + (i / (float)Sub);
                var y = _originY + (j / (float)Sub);
                var height = _height[i, j];
                var dx = (H(i + 1, j) - H(i - 1, j)) / (cellPixels * 2.2f);
                var dy = (H(i, j + 1) - H(i, j - 1)) / (cellPixels * 2.2f);
                var normal = new Vector3(-dx, -dy, 1f).Normalized();
                var slope = 1f - normal.Z;

                var tone = (_detail.GetNoise2D(x * 0.8f, y * 0.8f) + 1f) / 2f;
                var ground = new Color("5f7d33").Lerp(new Color("8e9c45"), tone);
                ground = ground.Lerp(new Color("a08d54"), Math.Clamp((_warp.GetNoise2D(x * 2.3f + 40f, y * 2.3f) - 0.18f) * 2.4f, 0f, 0.85f)); // 土の見える所
                ground = ground.Lerp(new Color("35501f"), Math.Clamp((_forest[i, j] - 0.3f) * 2.2f, 0f, 1f));
                ground = ground.Lerp(new Color("7d7450"), Math.Clamp((_mountain[i, j] - 0.25f) * 1.6f, 0f, 0.8f));
                var rock = Math.Clamp(((slope - 0.2f) * 3.4f) + ((height - 72f) / 34f), 0f, 1f);
                ground = ground.Lerp(new Color("7f776b").Lerp(new Color("9c9486"), tone), rock);
                var snow = Math.Clamp((height - 94f + (_ridge.GetNoise2D(x * 3f, y * 3f) * 16f)) / 11f, 0f, 1f) * Math.Clamp(1.55f - (slope * 1.25f), 0f, 1f);
                ground = ground.Lerp(new Color("e6e9ec"), snow);
                var shore = Math.Clamp((8f - height) / 5f, 0f, 1f);
                ground = ground.Lerp(new Color("cdb980"), shore);

                var light = 0.46f + (0.82f * Math.Max(0f, normal.Dot(Sun)));
                // 太陽の向き（西の少し北）に、自分より高い所があれば影
                var shadow = 0f;
                for (var step = 1; step <= 26; step++)
                {
                    var rise = H(i - step, j - (step / 2)) - height - (step * 4.2f);
                    shadow = Math.Max(shadow, Math.Clamp(rise / 12f, 0f, 1f));
                }
                light *= 1f - (0.34f * shadow);
                var warm = light > 0.95f ? new Color(1.04f, 1.01f, 0.95f) : new Color(0.94f, 0.97f, 1.06f);
                _color[i, j] = new Color(ground.R * light * warm.R, ground.G * light * warm.G, ground.B * light * warm.B, 1f - (rock * (1f - snow)));
            }
        }
    }

    private static Vector2 Project(float x, float y, float height) => new((x - y) * HalfWidth, ((x + y) * HalfHeight) - height);

    private Vector2 VertexAt(int i, int j) => Project(i / (float)Sub, j / (float)Sub, _height[i, j]);

    private float HeightAt(float x, float y) => H((int)(x * Sub), (int)(y * Sub));

    // 奥の列から順に、地面の帯と、その上の物を重ねる（手前の丘が、奥の物を隠す）
    private void Draw(Node2D scene)
    {
        var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://scenes/preview/iso_terrain.gdshader") };
        var things = Scatter();
        var next = 0;
        for (var d = 0; d <= (Cells - 1) * 2; d++)
        {
            var vertices = new List<Vector2>();
            var colors = new List<Color>();
            var uvs = new List<Vector2>();
            var lands = new List<float>();
            for (var i = Math.Max(0, d - (Cells - 1)); i <= Math.Min(Cells - 1, d); i++)
            {
                var j = d - i;
                var corners = new[] { (i, j), (i + 1, j), (i + 1, j + 1), (i, j + 1) };
                foreach (var corner in new[] { 0, 1, 2, 0, 2, 3 })
                {
                    var (a, b) = corners[corner];
                    vertices.Add(VertexAt(a, b));
                    colors.Add(_color[a, b]);
                    uvs.Add(new Vector2(_originX + (a / (float)Sub), _originY + (b / (float)Sub)));
                    lands.Add(_land[a, b]);
                }
            }
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = vertices.ToArray();
            arrays[(int)Mesh.ArrayType.Color] = colors.ToArray();
            arrays[(int)Mesh.ArrayType.TexUV] = uvs.ToArray();
            arrays[(int)Mesh.ArrayType.Custom0] = lands.ToArray();
            var mesh = new ArrayMesh();
            var format = (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.RFloat << (int)Mesh.ArrayFormat.FormatCustom0Shift);
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, flags: format);
            scene.AddChild(new MeshInstance2D { Mesh = mesh, Material = material });

            var depthTiles = (d + 2) / (float)Sub;
            while (next < things.Count && things[next].Depth <= depthTiles)
            {
                scene.AddChild(things[next].Node);
                next++;
            }
        }
        while (next < things.Count)
        {
            scene.AddChild(things[next++].Node);
        }
    }

    private List<(float Depth, Node2D Node)> Scatter()
    {
        var random = new Random(_seed);
        var broadleaf = Enumerable.Range(0, 5).Select(k => MakeBroadleaf(new Random(100 + k), k)).ToArray();
        var conifer = Enumerable.Range(0, 4).Select(k => MakeConifer(new Random(200 + k), k)).ToArray();
        var rocks = Enumerable.Range(0, 3).Select(k => MakeRock(new Random(300 + k))).ToArray();
        var things = new List<(float, Node2D)>();

        void Place(Texture2D texture, float x, float y, float scale, Vector2 foot, bool nearest = false)
        {
            var sprite = new Sprite2D
            {
                Texture = texture,
                Centered = false,
                Offset = -foot,
                Position = Project(x, y, HeightAt(x, y)),
                Scale = Vector2.One * scale,
                TextureFilter = nearest ? TextureFilterEnum.Nearest : TextureFilterEnum.LinearWithMipmaps,
            };
            things.Add((x + y, sprite));
        }

        // 村: 画面の中ほどの、平らな草地を探して、家を寄せて建てる
        var village = (X: Span / 2f, Y: Span / 2f);
        var bestScore = float.MaxValue;
        for (var x = Span * 0.3f; x < Span * 0.7f; x += 1f)
        {
            for (var y = Span * 0.3f; y < Span * 0.7f; y += 1f)
            {
                var rough = 0f;
                var bad = 0f;
                for (var ox = -4; ox <= 4; ox += 2)
                {
                    for (var oy = -4; oy <= 4; oy += 2)
                    {
                        var i = (int)((x + ox) * Sub);
                        var j = (int)((y + oy) * Sub);
                        rough += MathF.Abs(H(i, j) - H((int)(x * Sub), (int)(y * Sub)));
                        bad += _water[i, j] >= 0f || _mountain[i, j] > 0.4f ? 40f : _forest[i, j] * 12f;
                    }
                }
                var score = rough + bad + ((MathF.Abs(x - (Span / 2f)) + MathF.Abs(y - (Span / 2f))) * 3f);
                if (score < bestScore)
                {
                    bestScore = score;
                    village = (x, y);
                }
            }
        }
        var houses = new[] { "building_house_medieval", "building_hut", "building_house_medieval", "building_house_brick", "building_hut", "building_shrine", "building_workshop" };
        var spots = new (float, float)[] { (-3.2f, -0.6f), (-0.6f, -3.0f), (2.4f, -2.0f), (3.0f, 1.2f), (-1.8f, 2.6f), (0.2f, 0f), (1.4f, 3.6f) };
        for (var k = 0; k < houses.Length; k++)
        {
            var texture = GD.Load<Texture2D>($"res://assets/sprites/{houses[k]}.png");
            Place(texture, village.X + spots[k].Item1, village.Y + spots[k].Item2, 2f, new Vector2(texture.GetWidth() / 2f, texture.GetHeight() - 3), nearest: true);
        }
        for (var k = 0; k < 14; k++)
        {
            var texture = GD.Load<Texture2D>($"res://assets/sprites/resident_{1 + (k % 7)}.png");
            Place(texture, village.X + (float)((random.NextDouble() * 9) - 4.5), village.Y + (float)((random.NextDouble() * 9) - 4.5), 1.5f,
                new Vector2(texture.GetWidth() / 2f, texture.GetHeight()), nearest: true);
        }

        for (var x = 0.5f; x < Span - 1; x += 0.62f)
        {
            for (var y = 0.5f; y < Span - 1; y += 0.62f)
            {
                var px = x + (float)((random.NextDouble() - 0.5) * 0.55);
                var py = y + (float)((random.NextDouble() - 0.5) * 0.55);
                var roll = random.NextDouble();
                var scale = 0.40f + (float)(random.NextDouble() * 0.16);
                var i = (int)(px * Sub);
                var j = (int)(py * Sub);
                var height = H(i, j);
                if (_water[i, j] >= 0f || height < 9f
                    || (MathF.Abs(px - village.X) < 5.2f && MathF.Abs(py - village.Y) < 5.2f))
                {
                    continue;
                }
                var steep = MathF.Abs(H(i + 1, j) - H(i - 1, j)) + MathF.Abs(H(i, j + 1) - H(i, j - 1));
                var clump = _detail.GetNoise2D((_originX + px) * 1.3f, (_originY + py) * 1.3f);
                var woods = _forest[i, j] > 0.42f && clump > -0.35f;
                var grove = clump > 0.42f;
                var treeLine = _mountain[i, j] > 0.3f && height < 78f && steep < 17f && clump > -0.05f;
                if (treeLine && roll < 0.7)
                {
                    Place(conifer[random.Next(conifer.Length)], px, py, scale, new Vector2(48, 118));
                }
                else if (woods && roll < 0.92 && height < 105f)
                {
                    var set = clump > 0.25f ? conifer : broadleaf;
                    Place(set[random.Next(set.Length)], px, py, scale * 1.05f, new Vector2(48, 118));
                }
                else if (grove && roll < 0.55 && height < 90f)
                {
                    Place(broadleaf[random.Next(broadleaf.Length)], px, py, scale, new Vector2(48, 118));
                }
                else if (roll < 0.012 || (steep > 16f && roll < 0.07) || (height < 14f && roll < 0.05))
                {
                    Place(rocks[random.Next(rocks.Length)], px, py, scale * 0.9f, new Vector2(24, 30));
                }
            }
        }
        return things.OrderBy(thing => thing.Item1).ToList();
    }

    private static void Blob(Image image, float cx, float cy, float rx, float ry, Func<float, float, Color?> shade)
    {
        for (var y = (int)(cy - ry); y <= cy + ry; y++)
        {
            for (var x = (int)(cx - rx); x <= cx + rx; x++)
            {
                var dx = (x - cx) / rx;
                var dy = (y - cy) / ry;
                if (x < 0 || y < 0 || x >= image.GetWidth() || y >= image.GetHeight() || (dx * dx) + (dy * dy) > 1f || shade(dx, dy) is not { } color)
                {
                    continue;
                }
                image.SetPixel(x, y, color.A >= 1f ? color : image.GetPixel(x, y).Blend(color));
            }
        }
    }

    private static Texture2D Finish(Image image)
    {
        image.GenerateMipmaps();
        return ImageTexture.CreateFromImage(image);
    }

    // 広葉樹: 葉の小さなかたまりを重ねて、左上を明るくする
    private static Texture2D MakeBroadleaf(Random random, int kind)
    {
        var image = Image.CreateEmpty(96, 128, false, Image.Format.Rgba8);
        Blob(image, 60, 118, 30, 9, (_, _) => new Color(0.04f, 0.08f, 0.02f, 0.38f));
        Blob(image, 48, 100, 5, 19, (dx, _) => new Color(dx < 0 ? "6b4a2c" : "45301d"));
        var dark = new Color(new[] { "23401c", "2c471d", "1f3b22", "34491c", "27431f" }[kind]);
        var bright = new Color(new[] { "6f9a37", "86a63c", "5a8c42", "9aa63e", "769b3a" }[kind]);
        var clumps = Enumerable.Range(0, 70)
            .Select(_ =>
            {
                var angle = random.NextDouble() * Math.PI * 2;
                var radius = Math.Sqrt(random.NextDouble());
                return (X: 48 + (float)(Math.Cos(angle) * radius * 33), Y: 56 + (float)(Math.Sin(angle) * radius * 38));
            })
            .OrderBy(c => c.Y).ToList();
        foreach (var (cx, cy) in clumps)
        {
            var lit = Math.Clamp(0.62f - ((cx - 48) / 75f) - ((cy - 56) / 66f) + (float)((random.NextDouble() - 0.5) * 0.25), 0f, 1f);
            var color = dark.Lerp(bright, lit);
            Blob(image, cx, cy, 10, 9, (dx, dy) => random.NextDouble() < 0.12 ? null : color.Lightened(Math.Max(0f, (-dx - dy) * 0.16f)).Darkened(Math.Max(0f, (dx + dy) * 0.2f)));
        }
        return Finish(image);
    }

    // 針葉樹: 下ほど広い枝の段を重ねる
    private static Texture2D MakeConifer(Random random, int kind)
    {
        var image = Image.CreateEmpty(96, 128, false, Image.Format.Rgba8);
        Blob(image, 59, 118, 24, 8, (_, _) => new Color(0.03f, 0.07f, 0.03f, 0.40f));
        Blob(image, 48, 108, 4, 11, (dx, _) => new Color(dx < 0 ? "5a3d26" : "3a2818"));
        var dark = new Color(new[] { "14301f", "18331c", "112a22", "1d3519" }[kind]);
        var bright = new Color(new[] { "4f7d3d", "5d8339", "417252", "6b8536" }[kind]);
        var top = 14 + random.Next(0, 16);
        for (var y = top; y < 104; y += 3)
        {
            var progress = (y - top) / (float)(104 - top);
            var half = 3 + (progress * 27) + ((y % 12) * 0.6f);
            for (var k = 0; k < 7; k++)
            {
                var cx = 48 + (float)(((random.NextDouble() * 2) - 1) * half);
                var lit = Math.Clamp(0.55f - ((cx - 48) / 55f) + (float)((random.NextDouble() - 0.5) * 0.3) - (progress * 0.15f), 0f, 1f);
                var color = dark.Lerp(bright, lit);
                Blob(image, cx, y + random.Next(-2, 3), 6, 4, (_, dy) => color.Darkened(Math.Max(0f, dy * 0.3f)));
            }
        }
        return Finish(image);
    }

    private static Texture2D MakeRock(Random random)
    {
        var image = Image.CreateEmpty(48, 40, false, Image.Format.Rgba8);
        Blob(image, 29, 31, 17, 6, (_, _) => new Color(0.05f, 0.05f, 0.03f, 0.35f));
        for (var k = 0; k < 3; k++)
        {
            var cx = 18 + random.Next(0, 13);
            var cy = 21 + random.Next(0, 8);
            Blob(image, cx, cy, 8 + random.Next(0, 6), 6 + random.Next(0, 4), (dx, dy) =>
                new Color("8b867b").Lightened(Math.Max(0f, (-dx - dy) * 0.22f)).Darkened(Math.Max(0f, (dx + dy) * 0.32f)));
        }
        return Finish(image);
    }
}
