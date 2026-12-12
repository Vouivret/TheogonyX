using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using TheogonyX.Core;
using TheogonyX.Data;

namespace TheogonyX.Scenes.Main;

/// <summary>
/// 村の地図の地面と、草木と岩。地形（<see cref="VillageTerrain"/>）を格子の点で読み、斜めの帯（村の座標の x + y が近いもの）ごとのメッシュにして、
/// 奥の帯から描く（手前の丘が奥の物を隠す）。村の中とすぐ外の草木は、人や建物と前後を比べるので、1 つずつの絵にする。
/// 建物が建つ・崩れるときは、地面の高さが変わる帯だけを作り直す。
/// TODO(AI_UNSURE): 地面の色、格子の細かさ、草木の絵の大きさと影の濃さは、AI が写真を見て仮に決めた。
/// </summary>
public sealed class VillageGround
{
    /// <summary>村の中と同じ前後の決まり（Y ソート）で描く物の ZIndex。地面の帯はこれより小さい。</summary>
    public const int ActorZ = 1000;

    // 格子の間隔（m）。村のまわりは細かく、遠くは粗い
    private const double FineStep = 2.5;
    private const double CoarseStep = 8;

    // 村の外のこの距離までは、格子を細かくし、草木を 1 つずつの絵にする
    private const double NearMargin = 80;

    // 帯の幅（x + y の m）
    private const double BandDepth = 16;

    // 建物が変わったときに、地面の高さや土の色が変わりうる距離
    private const double PadReach = 45;

    private static readonly Color Grass = Color.Color8(104, 124, 62);
    private static readonly Color Dry = Color.Color8(150, 142, 78);
    private static readonly Color ForestFloor = Color.Color8(62, 86, 44);
    private static readonly Color JungleGrass = Color.Color8(74, 108, 52);
    private static readonly Color Sand = Color.Color8(196, 168, 112);
    private static readonly Color Ash = Color.Color8(88, 78, 70);
    private static readonly Color Ice = Color.Color8(224, 233, 238);
    private static readonly Color Rock = Color.Color8(122, 116, 106);
    private static readonly Color Snow = Color.Color8(232, 236, 240);

    private readonly VillageTerrain _terrain;
    private readonly IReadOnlyDictionary<IsoProp, IReadOnlyList<IsoArt>> _hand;
    private readonly Texture2D _atlas;
    private readonly ShaderMaterial _ground;
    private readonly ShaderMaterial _plant;
    private readonly ShaderMaterial _shadow;
    private readonly double[] _axis;
    private readonly float[] _height;
    private readonly float[] _water;
    private readonly float[] _pad;
    private readonly float[] _haze;
    private readonly Color[] _color;
    private readonly SortedDictionary<int, List<(int I, int J)>> _cells = [];
    private readonly Node2D _groundRoot = new() { Name = "Ground" };
    private readonly Node2D _shadowRoot = new() { Name = "FarShadows" };
    private readonly Node2D _plantRoot = new() { Name = "FarPlants" };
    private readonly Dictionary<int, Node2D> _groundBands = [];
    private readonly Dictionary<int, Node2D> _plantBands = [];
    private readonly Dictionary<int, Node2D> _shadowBands = [];
    private readonly List<(Sprite2D Sprite, Sprite2D Shadow, float Metres)> _near = [];
    private List<(double X, double Y)> _pads = [];

    public VillageGround(VillageTerrain terrain, IReadOnlyDictionary<IsoProp, IReadOnlyList<IsoArt>> hand, Texture2D atlas, Color fog)
    {
        _terrain = terrain;
        _hand = hand;
        _atlas = atlas;
        _ground = NewMaterial("res://scenes/main/village_ground.gdshader");
        _plant = NewMaterial("res://scenes/main/village_plant.gdshader");
        _shadow = NewMaterial("res://scenes/main/village_shadow.gdshader");
        _ground.SetShaderParameter("fog_color", fog);
        _ground.SetShaderParameter("frozen", terrain.Kind == TileType.Glacier ? 1f : 0f);
        _plant.SetShaderParameter("fog_color", fog);

        Root = new Node2D { Name = "VillageScenery" };
        // ZIndex が同じときは木の順に描くので、地面 → 影 → 草木の順に親を分ける（作り直しても順が変わらない）
        foreach (var layer in new[] { _groundRoot, _shadowRoot, _plantRoot })
        {
            Root.AddChild(layer);
        }
        Actors = new Node2D { Name = "VillageActors", YSortEnabled = true, ZIndex = ActorZ };
        Shadows = new Node2D { Name = "VillageShadows", ZIndex = ActorZ - 1 };

        _axis = Axis(terrain);
        var points = _axis.Length * _axis.Length;
        _height = new float[points];
        _water = new float[points];
        _pad = new float[points];
        _haze = new float[points];
        _color = new Color[points];
        for (var i = 0; i < _axis.Length - 1; i++)
        {
            for (var j = 0; j < _axis.Length - 1; j++)
            {
                var band = BandOf((_axis[i] + _axis[i + 1] + _axis[j] + _axis[j + 1]) / 2);
                if (!_cells.TryGetValue(band, out var list))
                {
                    _cells[band] = list = [];
                }
                list.Add((i, j));
            }
        }
        foreach (var list in _cells.Values)
        {
            list.Sort((a, b) => (_axis[a.I] + _axis[a.J]).CompareTo(_axis[b.I] + _axis[b.J]));
        }
    }

    /// <summary>地面と遠くの草木。</summary>
    public Node2D Root { get; }

    /// <summary>建物・人・村の草木を置く、Y ソートする層。</summary>
    public Node2D Actors { get; }

    /// <summary><see cref="Actors"/> に立つ物の影を置く層。</summary>
    public Node2D Shadows { get; }

    /// <summary>
    /// 建物の位置を渡して、地面と草木を作る。2 回目からは、建物が変わったまわりの帯だけを作り直す。
    /// </summary>
    public void Build(IReadOnlyList<(double X, double Y)> pads)
    {
        var first = _groundBands.Count == 0;
        var changed = _terrain.SetPads(pads);
        if (!first && !changed)
        {
            return;
        }
        var moved = pads.Except(_pads).Concat(_pads.Except(pads)).ToList();
        _pads = [.. pads];
        var dirty = new HashSet<int>();
        var samples = new List<(int I, int J)>();
        for (var i = 0; i < _axis.Length; i++)
        {
            for (var j = 0; j < _axis.Length; j++)
            {
                if (first || moved.Any(pad => Reaches(pad, _axis[i], _axis[j])))
                {
                    samples.Add((i, j));
                    var depth = _axis[i] + _axis[j];
                    // 点のまわりの格子が入る帯
                    for (var band = BandOf(depth - (2 * CoarseStep)); band <= BandOf(depth + (2 * CoarseStep)); band++)
                    {
                        dirty.Add(band);
                    }
                }
            }
        }
        // 点ごとの値は互いに寄らないので、分けて求める（地域に入るときの待ち時間を短くする）
        Parallel.ForEach(samples, point => Sample(point.I, point.J));
        // 傾きは隣の点の高さを使うので、高さをすべて読んでから、メッシュを作る
        var plants = _terrain.Plants().Where(plant => !IsNear(plant)).ToLookup(plant => BandOf(plant.X + plant.Y + 3));
        foreach (var band in dirty.Where(_cells.ContainsKey).Order())
        {
            BuildBand(band, plants[band].OrderBy(plant => plant.X + plant.Y).ToList());
        }
        BuildNear();
    }

    // 建物が変わったとき、作り直す点か。建物の足元のまわりと、建物をよけて曲げた川の前後
    private bool Reaches((double X, double Y) pad, double x, double y)
    {
        var dx = Math.Abs(pad.X - x);
        var dy = Math.Abs(pad.Y - y);
        return (dx < PadReach && dy < PadReach)
            || (dx < _terrain.RiverSpread + CoarseStep && dy < VillageTerrain.RiverReach + CoarseStep);
    }

    /// <summary>(x, y) からいちばん近い木（<paramref name="minimum"/> m より離れた木だけ）の村の座標。木が無ければ null。</summary>
    public (double X, double Y)? NearestPlant(double x, double y, double minimum)
    {
        (double X, double Y)? best = null;
        var bestDistance = double.MaxValue;
        foreach (var plant in _terrain.Plants())
        {
            var distance = ((plant.X - x) * (plant.X - x)) + ((plant.Y - y) * (plant.Y - y));
            if (distance >= minimum * minimum && distance < bestDistance)
            {
                (best, bestDistance) = ((plant.X, plant.Y), distance);
            }
        }
        return best;
    }

    public bool IsWater(double x, double y) => _terrain.WaterEdge(x, y) <= 0;

    /// <summary>格子の点の高さを、まわりとつないで読む（人の足元に毎フレーム使う）。</summary>
    public float HeightAt(double x, double y)
    {
        var (i, fx) = Locate(x);
        var (j, fy) = Locate(y);
        var top = Mathf.Lerp(_height[At(i, j)], _height[At(i + 1, j)], fx);
        var bottom = Mathf.Lerp(_height[At(i, j + 1)], _height[At(i + 1, j + 1)], fx);
        return Mathf.Lerp(top, bottom, fy);
    }

    /// <summary>村の座標の、地面の点の画面の位置。</summary>
    public Vector2 Foot(double x, double y)
    {
        var (screenX, screenY) = VillageProjection.Project(x, y, HeightAt(x, y));
        return new Vector2((float)screenX, (float)screenY);
    }

    /// <summary>太陽の位置と強さを、地面と影に伝える。</summary>
    /// <param name="shadow">高さ 1 の点の影が、画面の上で動く量。</param>
    public void SetSun(IsoSun sun, Vector2 shadow, float villageRow, IsoSunSettings settings, float mapHeight)
    {
        _ground.SetShaderParameter("sun_progress", sun.Progress);
        _ground.SetShaderParameter("daylight", sun.Daylight);
        _ground.SetShaderParameter("village_y", villageRow);
        _ground.SetShaderParameter("map_size", new Vector2(1f, mapHeight));
        _ground.SetShaderParameter("noon_tilt", Mathf.DegToRad(settings.NoonTiltDegrees));
        _ground.SetShaderParameter("pole_tilt", Mathf.DegToRad(settings.PoleTiltDegrees));
        _ground.SetShaderParameter("min_up", MathF.Tan(Mathf.DegToRad(settings.MinElevationDegrees)));
        _shadow.SetShaderParameter("shadow", shadow);
        _shadow.SetShaderParameter("daylight", sun.Daylight);
        var color = new Color(1f, 1f, 1f, 0.34f * sun.Daylight);
        foreach (var (_, drawn, metres) in _near)
        {
            CastShadow(drawn, shadow, metres, color);
        }
    }

    /// <summary>絵を、足元を軸に <paramref name="shadow"/> の向きへ倒して、影にする。絵の拡大の倍率は変えない。</summary>
    public static void CastShadow(Sprite2D drawn, Vector2 shadow, float scale, Color alpha)
    {
        drawn.Transform = new Transform2D(new Vector2(scale, 0f), -shadow * scale, drawn.Position);
        drawn.Modulate = new Color(0.03f, 0.05f, 0.04f, alpha.A);
        drawn.Visible = alpha.A > 0.01f;
    }

    private static ShaderMaterial NewMaterial(string path) => new() { Shader = GD.Load<Shader>(path) };

    private static double[] Axis(VillageTerrain terrain)
    {
        var (from, to) = terrain.Extent;
        var (fineFrom, fineTo) = (-NearMargin, terrain.Size + NearMargin);
        var axis = new List<double>();
        for (var at = from; at < fineFrom - 0.01; at += CoarseStep)
        {
            axis.Add(at);
        }
        for (var at = fineFrom; at < fineTo - 0.01; at += FineStep)
        {
            axis.Add(at);
        }
        for (var at = fineTo; at < to; at += CoarseStep)
        {
            axis.Add(at);
        }
        axis.Add(to);
        return [.. axis];
    }

    private static int BandOf(double depth) => (int)Math.Floor(depth / BandDepth);

    private int At(int i, int j) => (i * _axis.Length) + j;

    private (int Index, float Share) Locate(double value)
    {
        var found = Array.BinarySearch(_axis, value);
        var index = Math.Clamp(found >= 0 ? found : ~found - 1, 0, _axis.Length - 2);
        return (index, (float)Math.Clamp((value - _axis[index]) / (_axis[index + 1] - _axis[index]), 0, 1));
    }

    private void Sample(int i, int j)
    {
        var (x, y) = (_axis[i], _axis[j]);
        var at = At(i, j);
        _height[at] = (float)_terrain.HeightAt(x, y);
        _water[at] = (float)Math.Clamp(_terrain.WaterEdge(x, y), -20, 40);
        _pad[at] = (float)Math.Min(_terrain.PadDistance(x, y), 40);
        _haze[at] = (float)_terrain.HazeAt(x, y);
        _color[at] = ColorOf(x, y, _height[at]);
    }

    // 地の色。傾きによる岩は、メッシュを作るときに混ぜる
    private Color ColorOf(double x, double y, float height)
    {
        var patch = (float)Mathf.SmoothStep(0.45, 0.7, _terrain.Fbm(x, y, 140, 21));
        var thirst = Math.Clamp((45f - _terrain.WaterAmount) / 45f, 0f, 1f);
        var color = _terrain.Kind switch
        {
            TileType.Desert => Sand.Lerp(Dry, patch * 0.4f),
            TileType.Scorched => Ash.Lerp(Color.Color8(60, 52, 48), patch),
            TileType.Glacier => Ice.Lerp(Color.Color8(190, 205, 216), patch),
            TileType.Jungle => JungleGrass.Lerp(Grass, patch),
            _ => Grass.Lerp(Dry, Math.Clamp(patch + (thirst * 0.8f), 0f, 1f)),
        };
        if (_terrain.Kind is TileType.Grassland or TileType.Jungle)
        {
            color = color.Lerp(ForestFloor, (float)_terrain.ForestAt(x, y) * 0.8f);
        }
        color = color.Lerp(Rock, Mathf.SmoothStep(130f, 220f, height));
        var line = height + ((float)(_terrain.Fbm(x, y, 70, 4) - 0.5) * 80f);
        return color.Lerp(Snow, Mathf.SmoothStep(225f, 255f, line));
    }

    private void BuildBand(int band, List<VillagePlant> plants)
    {
        var cells = _cells[band];
        var vertices = new Vector2[cells.Count * 6];
        var colors = new Color[vertices.Length];
        var uvs = new Vector2[vertices.Length];
        var custom = new float[vertices.Length * 4];
        var pads = new float[vertices.Length * 4];
        var n = 0;
        foreach (var (i, j) in cells)
        {
            foreach (var (a, b) in new[] { (0, 0), (1, 0), (1, 1), (0, 0), (1, 1), (0, 1) })
            {
                var (pi, pj) = (i + a, j + b);
                var at = At(pi, pj);
                var (x, y) = (_axis[pi], _axis[pj]);
                var (screenX, screenY) = VillageProjection.Project(x, y, _height[at]);
                var (west, east) = (Math.Max(pi - 1, 0), Math.Min(pi + 1, _axis.Length - 1));
                var (north, south) = (Math.Max(pj - 1, 0), Math.Min(pj + 1, _axis.Length - 1));
                var dx = (_height[At(east, pj)] - _height[At(west, pj)]) / (float)(_axis[east] - _axis[west]);
                var dy = (_height[At(pi, south)] - _height[At(pi, north)]) / (float)(_axis[south] - _axis[north]);
                var slope = MathF.Sqrt((dx * dx) + (dy * dy));
                vertices[n] = new Vector2((float)screenX, (float)screenY);
                colors[n] = _color[at].Lerp(Rock, Mathf.SmoothStep(0.55f, 1.05f, slope));
                uvs[n] = new Vector2((float)x, (float)y);
                custom[n * 4] = dx;
                custom[(n * 4) + 1] = dy;
                custom[(n * 4) + 2] = _water[at];
                custom[(n * 4) + 3] = _haze[at];
                pads[n * 4] = _pad[at];
                n++;
            }
        }
        // 地面の帯 → 影の帯（2 つ手前の帯の地面の後）→ 草木の帯、の順になる ZIndex
        Replace(_groundRoot, _groundBands, band, Mesh(vertices, colors, uvs, custom, pads), _ground, null, band * 3);
        var (art, shadow) = PlantMeshes(plants);
        Replace(_shadowRoot, _shadowBands, band, shadow, _shadow, _atlas, (band + 2) * 3);
        Replace(_plantRoot, _plantBands, band, art, _plant, _atlas, (band * 3) + 1);
    }

    private static void Replace(Node2D parent, Dictionary<int, Node2D> bands, int band, ArrayMesh? mesh, Material material, Texture2D? texture, int z)
    {
        if (bands.Remove(band, out var old))
        {
            old.QueueFree();
        }
        if (mesh is null)
        {
            return;
        }
        var item = new MeshInstance2D
        {
            Mesh = mesh,
            Material = material,
            Texture = texture,
            TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps,
            ZAsRelative = false,
            ZIndex = z,
        };
        parent.AddChild(item);
        bands[band] = item;
    }

    private static ArrayMesh Mesh(Vector2[] vertices, Color[] colors, Vector2[] uvs, float[] custom0, float[]? custom1)
    {
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Godot.Mesh.ArrayType.Max);
        arrays[(int)Godot.Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Godot.Mesh.ArrayType.Color] = colors;
        arrays[(int)Godot.Mesh.ArrayType.TexUV] = uvs;
        arrays[(int)Godot.Mesh.ArrayType.Custom0] = custom0;
        var format = (long)Godot.Mesh.ArrayCustomFormat.RgbaFloat << (int)Godot.Mesh.ArrayFormat.FormatCustom0Shift;
        if (custom1 is not null)
        {
            arrays[(int)Godot.Mesh.ArrayType.Custom1] = custom1;
            format |= (long)Godot.Mesh.ArrayCustomFormat.RgbaFloat << (int)Godot.Mesh.ArrayFormat.FormatCustom1Shift;
        }
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Godot.Mesh.PrimitiveType.Triangles, arrays, flags: (Godot.Mesh.ArrayFormat)format);
        return mesh;
    }

    // 草木の絵の、まとめた絵の中の範囲、その中の足元、地面から上の絵の高さ（px）
    private (Rect2 Region, Vector2 Foot, float Tall) ArtOf(VillagePlant plant)
    {
        var prop = plant.Kind switch
        {
            VillagePlantKind.Broadleaf => IsoProp.Broadleaf,
            VillagePlantKind.Conifer => IsoProp.Conifer,
            VillagePlantKind.Rock => IsoProp.Rock,
            VillagePlantKind.Stump => IsoProp.Stump,
            VillagePlantKind.IceShard => IsoProp.IceShard,
            _ => IsoProp.DryGrass,
        };
        if (!_hand.TryGetValue(prop, out var arts))
        {
            var variant = (int)(Math.Abs(plant.X * 7) % 2);
            return (IsoPropArt.RegionOf(prop, variant), IsoPropArt.Foot, 30f);
        }
        // 描き分けの絵は、場所から決まった 1 枚を選ぶ（いつ描いても同じ絵）
        var picked = (int)(Math.Abs((plant.X * 12.9898f) + (plant.Y * 78.233f)) * 7f) % arts.Count;
        var art = arts[picked];
        return (IsoPropArt.HandRegion(_hand, prop, picked), art.Anchor, art.Anchor.Y - art.Used.Position.Y);
    }

    private (ArrayMesh? Art, ArrayMesh? Shadow) PlantMeshes(List<VillagePlant> plants)
    {
        if (plants.Count == 0)
        {
            return (null, null);
        }
        var size = _atlas.GetSize();
        var corners = new[] { (0, 0), (1, 0), (1, 1), (0, 0), (1, 1), (0, 1) };
        var vertices = new Vector2[plants.Count * 6];
        var shadowVertices = new Vector2[vertices.Length];
        var colors = new Color[vertices.Length];
        var uvs = new Vector2[vertices.Length];
        var shadowUvs = new Vector2[vertices.Length];
        var custom = new float[vertices.Length * 4];
        var shadowCustom = new float[vertices.Length * 4];
        var n = 0;
        foreach (var plant in plants)
        {
            var (region, footInArt, tall) = ArtOf(plant);
            var scale = plant.Height / tall;
            var foot = Foot(plant.X, plant.Y);
            var haze = (float)_terrain.HazeAt(plant.X, plant.Y);
            foreach (var (a, b) in corners)
            {
                var px = a * region.Size.X;
                var py = b * region.Size.Y;
                var dx = (px - footInArt.X) * scale * (plant.Flipped ? -1f : 1f);
                vertices[n] = foot + new Vector2(dx, (py - footInArt.Y) * scale);
                uvs[n] = (region.Position + new Vector2(px, py)) / size;
                // 影は足元より上だけを倒す
                var shadowY = b * footInArt.Y;
                shadowVertices[n] = foot;
                shadowUvs[n] = (region.Position + new Vector2(px, shadowY)) / size;
                shadowCustom[n * 4] = dx;
                shadowCustom[(n * 4) + 1] = (footInArt.Y - shadowY) * scale;
                colors[n] = new Color(haze, 0f, 0f);
                n++;
            }
        }
        return (Mesh(vertices, colors, uvs, custom, null), Mesh(shadowVertices, colors, shadowUvs, shadowCustom, null));
    }

    private bool IsNear(VillagePlant plant) =>
        plant.X > -NearMargin && plant.X < _terrain.Size + NearMargin && plant.Y > -NearMargin && plant.Y < _terrain.Size + NearMargin;

    private void BuildNear()
    {
        foreach (var (sprite, shadow, _) in _near)
        {
            sprite.QueueFree();
            shadow.QueueFree();
        }
        _near.Clear();
        foreach (var plant in _terrain.Plants().Where(IsNear))
        {
            var (region, footInArt, tall) = ArtOf(plant);
            var scale = plant.Height / tall;
            Sprite2D Picture(string name) => new()
            {
                Name = name,
                Texture = _atlas,
                RegionEnabled = true,
                RegionRect = region,
                Centered = false,
                FlipH = plant.Flipped,
                Offset = new Vector2(-(plant.Flipped ? region.Size.X - footInArt.X : footInArt.X), -footInArt.Y),
                Position = Foot(plant.X, plant.Y),
                Scale = Vector2.One * scale,
                TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps,
            };
            var sprite = Picture("Plant");
            var shadow = Picture("PlantShadow");
            Actors.AddChild(sprite);
            Shadows.AddChild(shadow);
            _near.Add((sprite, shadow, scale));
        }
    }
}
