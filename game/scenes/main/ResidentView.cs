using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using TheogonyX.Core;
using TheogonyX.Data;

namespace TheogonyX.Scenes.Main;

/// <summary>
/// 住人と墓を地表の上に描く（docs/domain/agent-needs.md の「画面」）。住人は群衆の点より大きい 7 種類の絵（住人の ID で選ぶ）で、
/// 昼はその年のタスクに合わせて地域の中を歩き、夜は地域の建物のそば（建物が無ければその場）で横になる。
/// 歩き方は描画だけで、シミュレーションの結果に影響しない（乱数はコアの計算と別の <see cref="CrowdHash"/> を使う）。
/// 子供（大人の年齢より若い住人）は小さく描き、つがいは夜に同じ建物のそばで並んで寝る。
/// 住人をクリックすると、名前・パートナー・欲求・体力・SAN 値の欄を出す。
/// </summary>
public sealed class ResidentView
{
    private const int DollWidth = 10;
    private const int DollHeight = 14;
    private const float RampageSpeedFactor = 3f;
    private const float PauseSeconds = 1.5f;
    private const float ArrivedDistance = 0.5f;

    private const int DollKinds = 7;

    /// <summary>住人の絵（ドット絵の地図）。斜め見下ろしの地図は、住人を <see cref="HandArtOf"/> の手描きふうの絵に替える。</summary>
    public static readonly IReadOnlyList<string> DollPaths =
        [.. Enumerable.Range(1, DollKinds).Select(kind => $"res://assets/sprites/resident_{kind}.png")];

    // 斜め見下ろしの地図の住人の手描きふうの絵（assets/iso/ の名前）。子供の絵は、もう背が低く描いてある
    private static readonly int[] ChildArt = [10, 11, 21, 28];

    /// <summary>斜め見下ろしの地図の、子供の住人の絵の名前。</summary>
    public static readonly IReadOnlyList<string> ChildArtNames = [.. ChildArt.Select(ArtName)];

    /// <summary>斜め見下ろしの地図の、大人の住人の絵の名前。</summary>
    public static readonly IReadOnlyList<string> AdultArtNames =
        [.. Enumerable.Range(1, 31).Where(kind => !ChildArt.Contains(kind)).Select(ArtName)];

    private static string ArtName(int kind) => kind == 1 ? "resident" : $"resident_{kind}";
    private const uint LandAttempts = 8; // 陸のマスの上の点を引き直す回数
    private const int IconSize = 12; // 欲求の印の大きさ（px）
    private const float ChildScale = 0.7f;
    private const float CoupleGap = 3f; // 並んで寝るつがいの、建物のそばの点からのずれ（px）
    private const float RingRadius = 18f; // 祭壇を囲む輪の半径（px）
    private const float NightRingGap = 3f; // TODO(AI_UNSURE): 夜に火を囲んで寝る人の、輪の上の隣との最小の間（px）。仮
    private const int HearthSearchSteps = 8; // 集いの火の場所を、地域の真ん中から半マスずつ外へ探す回数
    private const float HearthClearTiles = 0.8f; // 集いの火を、建物と廃墟の中心からこのマス数より離す（村の地図で約 20 m）
    private const float FriendGap = 10f; // 親しい人の近くを歩くときの、その人の足元からの広がり（px）

    // 精神崩壊中の住人は、絵に色を掛けて見分ける（狂乱は赤く、自閉・絶望は灰色に）
    private static readonly Color RampageTint = new(1f, 0.45f, 0.45f);
    private static readonly Color CatatoniaTint = new(0.55f, 0.55f, 0.6f);
    private static readonly Color Outline = GamePalette.Of("ink");
    private static readonly Color Stone = GamePalette.Of("ash");

    private readonly TimeControl _timeControl;
    private readonly CivilizationRules _rules;
    private readonly NeedsRules _needs;
    private readonly AmbienceView _ambience;

    // 地図の 1 px が、村の地図でいくつか（m）。歩く速さを m/s で決めるのに使う
    private readonly float _metresPerPixel;
    private readonly uint _seed;
    private readonly SubViewport _viewport;
    private readonly Node2D _layer;
    private readonly Vector2 _terrainOrigin;
    private readonly Dictionary<int, Walker> _walkers = [];
    private readonly Dictionary<int, Sprite2D> _graves = [];

    // 集いの火（docs/domain/core-loop.md）。住人のいる地域ごとに 1 つ。定義が無ければ出さない
    private readonly GatheringFireRules? _fireRules;
    private readonly Dictionary<int, Sprite2D> _hearths = [];
    private readonly Texture2D _hearthLit;
    private readonly Texture2D _hearthOut;
    private readonly Texture2D[] _dolls;
    private readonly Texture2D _graveTexture;
    private readonly ResidentIconSettings _icons;
    private readonly Texture2D[] _iconTextures;
    private readonly Texture2D _rampageIcon;
    private readonly Texture2D _catatoniaIcon;
    // 暮らしの視点で全住人の頭上に出す、いまの行動の印（交流・祈り・研究）。空腹・住居は欲求の印と同じ絵
    private readonly Texture2D _socialIcon;
    private readonly Texture2D _esteemIcon;
    private readonly Texture2D _actualizationIcon;
    private bool _showTasks;
    private readonly Node2D _iconRow;
    private readonly PanelContainer _infoPanel;
    private readonly Label _infoLabel;
    private readonly Button _watchButton;
    private int? _selectedId;

    /// <summary>「この家族を見守る」で家族を選んだ（セーブに残す）。</summary>
    public event System.Action? FamilyWatched;

    /// <param name="owner">ノードを探すためのシーンの根。</param>
    public ResidentView(
        Node owner, TimeControl timeControl, CivilizationRules rules, NeedsRules needs, AmbienceView ambience, int seed, ResidentIconSettings icons,
        GatheringFireRules? fireRules = null, float tileMeters = 25f)
    {
        _metresPerPixel = tileMeters / WorldScreen.TileSize;
        _timeControl = timeControl;
        _fireRules = fireRules;
        // 集いの火の仮の絵: 燃えている火は今の焚き火の薪に炎を重ね、消えた火は薪だけを灰色にする
        var wood = AmbienceView.CreatePlaceholderWood();
        var lit = AmbienceView.CreatePlaceholderWood();
        var flame = AmbienceView.CreatePlaceholderFlame();
        lit.BlendRect(flame, new Rect2I(0, 0, flame.GetWidth(), flame.GetHeight()), Vector2I.Zero);
        _hearthLit = ImageTexture.CreateFromImage(lit);
        _hearthOut = ImageTexture.CreateFromImage(wood);
        _icons = icons;
        _rules = rules;
        _needs = needs;
        _ambience = ambience;
        _seed = unchecked((uint)seed);
        _viewport = owner.GetNode<SubViewport>("%WorldViewport");
        _terrainOrigin = owner.GetNode<TileMapLayer>("%Terrain").Position;
        // 予言者・建物と同じ Y ソートのレイヤーに置く（地下の表示では、このレイヤーごと隠れる）
        _layer = new Node2D { Name = "Residents", YSortEnabled = true };
        owner.GetNode<Sprite2D>("%Prophet").GetParent().AddChild(_layer);
        _dolls = [.. DollPaths.Select(path => GD.Load<Texture2D>(path))];
        _graveTexture = CreateGrave();
        // 欲求の印（空腹・住居・SAN 値）。絵のファイルがあればそれを使い、無ければ仮の単色の絵
        _iconTextures =
        [
            LoadIcon("hunger", GamePalette.Of("flame")),
            LoadIcon("shelter", GamePalette.Of("clay")),
            LoadIcon("sanity", GamePalette.Of("magic")),
        ];
        _socialIcon = LoadIcon("social", GamePalette.Of("sky"));
        _esteemIcon = LoadIcon("esteem", GamePalette.Of("sun"));
        _actualizationIcon = LoadIcon("actualization", GamePalette.Of("leaf"));
        _rampageIcon = LoadIcon("state_rampage", GamePalette.Of("red"));
        _catatoniaIcon = LoadIcon("state_catatonia", GamePalette.Of("ash"));
        _iconRow = new Node2D { Name = "NeedIcons", Visible = false, ZIndex = 1 };
        _layer.AddChild(_iconRow);

        _infoLabel = new Label { Name = "ResidentInfo" };
        _infoPanel = new PanelContainer
        {
            Name = "ResidentPanel",
            Visible = false,
            // 左上（上の帯の下）
            Position = new Vector2(8, HudLayout.TopBarHeight),
            MouseFilter = Control.MouseFilterEnum.Ignore,
            ThemeTypeVariation = "Bubble",
        };
        // 欄の下に「この家族を見守る」（plan/feat-oracle-ripple.md の段 5）。欄はクリックを通すが、ボタンは受け取る
        _watchButton = new Button { Name = "WatchFamily", Text = Tr("RESIDENT_WATCH_FAMILY") };
        _watchButton.Pressed += () =>
        {
            if (_selectedId is { } id)
            {
                _timeControl.WatchFamilyOf(id);
                ShowInfo();
                FamilyWatched?.Invoke();
            }
        };
        var infoRows = new VBoxContainer { Name = "ResidentRows", MouseFilter = Control.MouseFilterEnum.Ignore };
        infoRows.AddChild(_infoLabel);
        infoRows.AddChild(_watchButton);
        _infoPanel.AddChild(infoRows);
        owner.GetNode<Node>("Hud").AddChild(_infoPanel);
        Refresh();
    }

    /// <summary>地表を描き直した後に呼ぶ（年が進んだ・リセットした・読み込んだ）。住人と墓の一覧に合わせる。</summary>
    public void Refresh(TileType[,] _) => Refresh();

    /// <summary>毎フレーム呼ぶ。住人を歩かせる。星が崩壊していれば止める。</summary>
    public void Process(double delta)
    {
        if (_timeControl.World.IsDestroyed)
        {
            return;
        }
        var night = _ambience.IsNight;
        var buildings = _timeControl.Civilization?.Buildings ?? [];
        foreach (var walker in _walkers.Values)
        {
            walker.Update((float)delta, night, buildings, this);
        }
        // 印は、選んだ住人の頭上について歩く
        if (_iconRow.Visible && _selectedId is { } id && _walkers.TryGetValue(id, out var selected))
        {
            _iconRow.Position = selected.Node.Position + new Vector2(0, -DollHeight * selected.Node.Scale.Y - 1);
        }
    }

    /// <summary>住人の足元（地図の座標）と、頭までの高さ（px）。絵が無ければ null。斜め見下ろしの地図の吹き出しが使う。</summary>
    public (Vector2 Foot, float Height)? BodyOf(int id) =>
        _walkers.TryGetValue(id, out var walker) ? (walker.Node.GlobalPosition, DollHeight * walker.Node.Scale.Y) : null;

    /// <summary>
    /// 斜め見下ろしの地図で、この住人に使う手描きふうの絵の名前と、子供の絵か。子供には子供の絵、大人には大人の絵を、住人の ID で選ぶ
    /// （同じ ID ならいつも同じ絵。続いた ID の人は違う絵になる）。いま描いていない住人なら null。
    /// </summary>
    public (string Name, bool Child)? HandArtOf(int id)
    {
        if (!_walkers.TryGetValue(id, out var walker))
        {
            return null;
        }
        var child = IsChild(walker.Resident);
        var names = child ? ChildArtNames : AdultArtNames;
        return (names[id % names.Count], child);
    }

    /// <summary>住人の今の動き（村の地図の揺れに使う）。動いていない・描いていなければ null。向きは行き先が右（+1）か左（-1）か。</summary>
    public (bool Running, float Direction)? GaitOf(int id) =>
        _walkers.TryGetValue(id, out var walker) && walker.Moving ? (walker.Running, walker.Direction) : null;

    private bool IsChild(Resident person) => person.AgeIn(_timeControl.World.Year) < _needs.AdultAge;

    /// <summary>いま選んでいる住人の ID。</summary>
    public int? SelectedId => _selectedId;

    /// <summary>住人を選ぶ（null なら選びを外す）。斜め見下ろしの地図のクリックが使う。</summary>
    public void Select(int? id)
    {
        _selectedId = id;
        ShowInfo();
    }

    /// <summary>HUD が受け取らなかった入力。住人をクリックしたら欄を出して true を返す（カメラのドラッグに渡さない）。</summary>
    public bool HandleInput(InputEvent inputEvent)
    {
        if (inputEvent is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } button || !_layer.IsVisibleInTree())
        {
            return false;
        }
        var point = _viewport.GetCanvasTransform().AffineInverse() * button.Position;
        var hit = _walkers.Values
            .Where(walker =>
            {
                var size = new Vector2(DollWidth, DollHeight) * walker.Node.Scale;
                return new Rect2(walker.Node.Position - new Vector2(size.X / 2f, size.Y), size).HasPoint(point);
            })
            .OrderBy(walker => walker.Node.Position.DistanceSquaredTo(point))
            .FirstOrDefault();
        _selectedId = hit?.Resident.Id;
        ShowInfo();
        return hit is not null;
    }

    private void Refresh()
    {
        var residents = _timeControl.Residents;
        var people = residents?.People ?? [];
        var alive = people.Select(person => person.Id).ToHashSet();
        foreach (var id in _walkers.Keys.Where(id => !alive.Contains(id)).ToList())
        {
            _walkers[id].Node.QueueFree();
            _walkers.Remove(id);
        }
        foreach (var person in people)
        {
            if (!_walkers.TryGetValue(person.Id, out var walker))
            {
                var sprite = new Sprite2D
                {
                    Name = $"Resident{person.Id}",
                    Centered = false,
                    Offset = new Vector2(-DollWidth / 2, -DollHeight),
                    Position = RandomPointIn(person.Region, (uint)person.Id, 0),
                };
                _layer.AddChild(sprite);
                walker = new Walker(sprite, person);
                _walkers[person.Id] = walker;
            }
            walker.Resident = person;
            walker.Node.Texture = _dolls[person.Id % DollKinds];
            walker.Node.Scale = Vector2.One * (IsChild(person) ? ChildScale : 1f);
            walker.SetTaskIcon(_showTasks ? TaskIconOf(person) : null);
            walker.Node.Modulate = person.Breakdown switch
            {
                BreakdownKind.Rampage => RampageTint,
                BreakdownKind.Catatonia => CatatoniaTint,
                _ => Colors.White,
            };
        }

        SyncHearths(people);

        var graves = residents?.Graves ?? [];
        var shownGraves = graves.Select(grave => grave.ResidentId).ToHashSet();
        foreach (var id in _graves.Keys.Where(id => !shownGraves.Contains(id)).ToList())
        {
            _graves[id].QueueFree();
            _graves.Remove(id);
        }
        foreach (var grave in graves.Where(grave => !_graves.ContainsKey(grave.ResidentId)))
        {
            var sprite = new Sprite2D
            {
                Name = $"Grave{grave.ResidentId}",
                Texture = _graveTexture,
                Centered = false,
                Offset = new Vector2(-_graveTexture.GetWidth() / 2, -_graveTexture.GetHeight()),
                Position = RandomPointIn(grave.Region, (uint)grave.ResidentId, uint.MaxValue),
            };
            _layer.AddChild(sprite);
            _graves[grave.ResidentId] = sprite;
        }

        if (_selectedId is { } selected && !alive.Contains(selected))
        {
            _selectedId = null;
        }
        ShowInfo();
    }

    /// <summary>暮らしの視点かどうか。暮らしの視点では、全住人の頭上に、いまの行動の印を出す（docs/domain/camera-views.md）。</summary>
    public void SetLifeView(bool life)
    {
        _showTasks = life;
        foreach (var walker in _walkers.Values)
        {
            walker.SetTaskIcon(life ? TaskIconOf(walker.Resident) : null);
        }
    }

    // 住人の行動の印。何もしない日は無し。精神崩壊中は状態の印
    private Texture2D? TaskIconOf(Resident person) => person.Breakdown switch
    {
        BreakdownKind.Rampage => _rampageIcon,
        BreakdownKind.Catatonia => _catatoniaIcon,
        _ => person.Task switch
        {
            ResidentTask.SeekFood => _iconTextures[0],
            ResidentTask.SeekShelter => _iconTextures[1],
            ResidentTask.Gather => _socialIcon,
            ResidentTask.Pray => _esteemIcon,
            ResidentTask.Research => _actualizationIcon,
            _ => null,
        },
    };

    /// <summary>住人の絵の濃さ（0〜1。視点で切り替える）。0 なら隠し、情報の枠も閉じる。</summary>
    public void SetOpacity(float opacity)
    {
        _layer.Visible = opacity > 0f;
        _layer.Modulate = new Color(1f, 1f, 1f, opacity);
        if (opacity <= 0f)
        {
            _infoPanel.Visible = false;
        }
    }

    // 選んだ住人の頭上に、切実な欲求の印（空腹・住居・SAN 値）を横一列に並べる。何も無ければ隠す
    private void ShowNeedIcons(Resident person)
    {
        foreach (var child in _iconRow.GetChildren())
        {
            _iconRow.RemoveChild(child);
            child.QueueFree();
        }
        var urgent = new List<Texture2D>();
        // 精神崩壊中は、状態の印を先頭に出す
        switch (person.Breakdown)
        {
            case BreakdownKind.Rampage:
                urgent.Add(_rampageIcon);
                break;
            case BreakdownKind.Catatonia:
                urgent.Add(_catatoniaIcon);
                break;
        }
        if (person.Hunger >= _icons.Hunger)
        {
            urgent.Add(_iconTextures[0]);
        }
        if (person.Shelter >= _icons.Shelter)
        {
            urgent.Add(_iconTextures[1]);
        }
        if (person.Sanity <= _icons.SanityBelow)
        {
            urgent.Add(_iconTextures[2]);
        }
        for (var i = 0; i < urgent.Count; i++)
        {
            _iconRow.AddChild(new Sprite2D
            {
                Texture = urgent[i],
                Centered = false,
                Position = new Vector2((i - (urgent.Count - 1) / 2f) * (IconSize + 1) - IconSize / 2f, -IconSize),
            });
        }
        _iconRow.Visible = urgent.Count > 0;
    }

    private void ShowInfo()
    {
        if (_selectedId is not { } id || !_walkers.TryGetValue(id, out var walker))
        {
            _infoPanel.Visible = false;
            _iconRow.Visible = false;
            return;
        }
        var person = walker.Resident;
        ShowNeedIcons(person);
        var culture = CultureInfo.CurrentCulture;
        var partner = person.PartnerId is { } partnerId && _walkers.TryGetValue(partnerId, out var other)
            ? string.Format(culture, Tr("RESIDENT_INFO_PARTNER"), ResidentText.NameOf(other.Resident.Name, other.Resident.Epithet))
            : Tr("RESIDENT_INFO_SINGLE");
        // 好感度の数は出さず、いちばん親しい人の名前だけを出す（docs/domain/agent-needs.md の「好感度」）
        var friend = FriendOf(person) is { } friendId && friendId != person.PartnerId && _walkers.TryGetValue(friendId, out var close)
            ? string.Format(culture, Tr("RESIDENT_INFO_FRIEND"), ResidentText.NameOf(close.Resident.Name, close.Resident.Epithet))
            : null;
        var family = FamilyName.Of(person.Name);
        var watched = WatchedFamily.Resolve(_timeControl.ChosenFamily, _timeControl.Residents, _timeControl.Prophet?.Region) == family;
        _watchButton.Visible = _timeControl.ChosenFamily != family;
        _infoLabel.Text = string.Join('\n', new[]
        {
            ResidentText.NameOf(person.Name, person.Epithet),
            watched ? Tr("RESIDENT_INFO_WATCHED") : null,
            partner,
            friend,
            string.Format(culture, Tr("RESIDENT_INFO_LOWER_NEEDS"), person.Hunger, person.Shelter),
            string.Format(culture, Tr("RESIDENT_INFO_UPPER_NEEDS"), person.Social, person.Esteem, person.Actualization),
            string.Format(culture, Tr("RESIDENT_INFO_BODY"), person.Health, person.Sanity),
        }.OfType<string>());
        _infoPanel.Visible = true;
        // 年表の引き出しを開いていても見えるように、引き出しより手前に出す
        _infoPanel.MoveToFront();
    }

    // 住人が信じる読みの教えの印で、同じ地域にあるもの。2 つ以上なら、教えの一覧で先にある教えの印
    private Mark? MarkOf(Resident person)
    {
        var marks = _timeControl.Civilization?.Marks ?? [];
        var dogmas = _timeControl.Dogmas;
        int Order(Mark mark)
        {
            var index = dogmas.ToList().FindIndex(dogma => dogma.TargetSymbolId == mark.SymbolId && dogma.Reading == mark.Reading);
            return index < 0 ? int.MaxValue : index;
        }
        return marks
            .Where(mark => mark.Region == person.Region
                && person.Beliefs.Any(belief => belief.Reading == mark.Reading && belief.SymbolId == mark.SymbolId))
            .OrderBy(Order)
            .FirstOrDefault();
    }

    // 祭壇を囲む輪の中の順番（ID の順）と、輪の人数。同じ地域で、その印の教えを信じる人で数える
    private (int Rank, int Count) RingSlot(Resident person, Mark mark)
    {
        var ring = (_timeControl.Residents?.People ?? [])
            .Where(other => other.Region == mark.Region
                && other.Beliefs.Any(belief => belief.Reading == mark.Reading && belief.SymbolId == mark.SymbolId))
            .Select(other => other.Id)
            .Order()
            .ToList();
        return (Mathf.Max(0, ring.IndexOf(person.Id)), Mathf.Max(1, ring.Count));
    }

    // いちばん親しい人の ID（好感度が「親しい人」の区切りに届く相手がいなければ null）
    private int? FriendOf(Resident person) => _timeControl.Residents?.ClosestOf(person.Id, _needs.Affinity.FriendAtOrAbove);

    // 地域の中の点（足元）。列は地域の幅、行は地表の高さの中から、ハッシュで選ぶ
    // 陸のマスの上の点が出るまで、ハッシュを替えて引き直す（海のマスに立たない。見た目だけ）。引き直しても出なければ、いちばん近い陸のマスの中心
    private Vector2 RandomPointIn(int region, uint index, uint step)
    {
        var size = WorldScreen.TileSize;
        var rect = _rules.Layout.TileRect(region, _rules.Rows);
        var left = rect.Column * size;
        var width = rect.Width * size;
        var world = _timeControl.Planet;
        var point = Vector2.Zero;
        for (uint attempt = 0; attempt < LandAttempts; attempt++)
        {
            var channel = (step * 2) + (attempt * 0x10000);
            var x = left + (2 + (CrowdHash.Next01(_seed, index, channel) * (width - 4)));
            var y = (rect.Row * size) + DollHeight + (CrowdHash.Next01(_seed, index, channel + 1) * ((rect.Height * size) - DollHeight));
            point = new Vector2(Mathf.Floor(x), Mathf.Floor(y));
            var (column, row) = ((int)Mathf.Floor(point.X / size), (int)Mathf.Floor(point.Y / size));
            // 最初のうちは海岸でない陸のマスだけ（海岸線の描き方のずれで海に見えない）、引き直しが続けば海岸の陸のマスも使う
            if (world is null || (attempt < LandAttempts / 2 ? LandSpot.IsInland(world, column, row) : LandSpot.IsLand(world, column, row)))
            {
                return _terrainOrigin + point;
            }
        }
        var nearest = LandSpot.Nearest(world, rect, point / size);
        return _terrainOrigin + (nearest is { } center ? new Vector2(Mathf.Floor(center.X * size), Mathf.Floor(center.Y * size)) : point);
    }

    /// <summary>集いの火の定義（無ければ集いの火を出さない）。村の地図が手描きふうの絵に替えるときに使う。</summary>
    public GatheringFireRules? FireRules => _fireRules;

    /// <summary>夜の焚き火の明るさ（昼は 0、夜は 1 まで）。村の地図が、集いの火の光の輪の強さに使う。</summary>
    public float FireBrightness => _ambience.FireBrightness;

    /// <summary>燃えている集いの火の仮の絵。村の地図が、光の輪を出すかを見分けるのに使う。</summary>
    public Texture2D LitHearthTexture => _hearthLit;

    // 地域の火の具合（まだ求めていなければふつう）
    private SupplyLevel FireOf(int region) =>
        _timeControl.Supplies is { } supplies && region >= 0 && region < supplies.Count ? supplies[region].Fire : SupplyLevel.Normal;

    // 住人のいる地域ごとに集いの火を置き、時代と火の具合で姿を替える。住人がいなくなった地域の火は消す
    private void SyncHearths(IReadOnlyList<Resident> people)
    {
        if (_fireRules is not { } rules)
        {
            return;
        }
        var regions = people.Select(person => person.Region).ToHashSet();
        foreach (var region in _hearths.Keys.Where(region => !regions.Contains(region)).ToList())
        {
            _hearths[region].QueueFree();
            _hearths.Remove(region);
        }
        foreach (var region in regions)
        {
            if (!_hearths.TryGetValue(region, out var sprite))
            {
                sprite = new Sprite2D
                {
                    Name = $"Hearth{region}",
                    Centered = false,
                    Offset = new Vector2(-WorldScreen.TileSize / 2f, -WorldScreen.TileSize),
                    Position = HearthFoot(region),
                };
                _layer.AddChild(sprite);
                _hearths[region] = sprite;
            }
            var fire = FireOf(region);
            sprite.Position = HearthFoot(region);
            sprite.Texture = GatheringFire.IsLit(fire) ? _hearthLit : _hearthOut;
            sprite.Modulate = GatheringFire.IsLit(fire) ? Colors.White : Stone;
            // 仮の絵は 1 枚なので、時代と火の具合の高さの違いは大きさで出す（石器のふつうの火が 1 倍）
            sprite.Scale = Vector2.One * (GatheringFire.MetresOf(_timeControl.RegionEra(region), fire, rules) / rules.Metres[0]);
        }
    }

    /// <summary>地域の集いの火の足元（星のマスの座標）。集いの火が無い地域なら null。村の地図が、火のまわりの地面を平らにするのに使う。</summary>
    public Vector2? HearthTile(int region) =>
        _fireRules is not null && _timeControl.Residents?.People.Any(person => person.Region == region) == true
            ? (HearthFoot(region) - _terrainOrigin) / WorldScreen.TileSize
            : null;

    /// <summary>
    /// 地域の集いの火の足元（地図の座標）。地域の真ん中から半マスずつ外へ探し、海岸でない陸で、建物と廃墟の中心から離れた最初の点。
    /// 見つからなければ、地域の真ん中（海なら地域の中のいちばん近い陸のマスの中心）。
    /// </summary>
    public Vector2 HearthFoot(int region)
    {
        var size = WorldScreen.TileSize;
        var rect = _rules.Layout.TileRect(region, _rules.Rows);
        var center = new Vector2(rect.Column + (rect.Width / 2f), rect.Row + (rect.Height / 2f));
        var world = _timeControl.Planet;
        var civilization = _timeControl.Civilization;
        var taken = (civilization?.Buildings ?? []).Where(building => building.Region == region)
            .Select(building => new Vector2(building.Column + 1, building.Row + 1))
            .Concat((civilization?.Ruins ?? []).Where(ruin => ruin.Region == region).Select(ruin => new Vector2(ruin.Column + 1, ruin.Row + 1)))
            .ToList();
        for (var ring = 0; ring <= HearthSearchSteps; ring++)
        {
            for (var dy = -ring; dy <= ring; dy++)
            {
                for (var dx = -ring; dx <= ring; dx++)
                {
                    if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != ring)
                    {
                        continue;
                    }
                    var point = center + (new Vector2(dx, dy) * 0.5f);
                    if (point.X < rect.Column || point.X >= rect.Column + rect.Width || point.Y < rect.Row || point.Y >= rect.Row + rect.Height
                        || (world is not null && !LandSpot.IsInland(world, (int)Mathf.Floor(point.X), (int)Mathf.Floor(point.Y)))
                        || taken.Any(spot => spot.DistanceTo(point) < HearthClearTiles))
                    {
                        continue;
                    }
                    return _terrainOrigin + new Vector2(Mathf.Floor(point.X * size), Mathf.Floor(point.Y * size));
                }
            }
        }
        var middle = _terrainOrigin + (center * size);
        return world is not null && LandSpot.Nearest(world, rect, center) is { } land
            ? _terrainOrigin + new Vector2(Mathf.Floor(land.X * size), Mathf.Floor(land.Y * size))
            : middle;
    }

    // 集いの火を囲む輪の中の順番（ID の順）と、輪の人数。同じ地域で、その年に集まる日の、読みの印の無い人で数える
    private (int Rank, int Count) HearthSlot(Resident person)
    {
        var ring = (_timeControl.Residents?.People ?? [])
            .Where(other => other.Region == person.Region && other.Task == ResidentTask.Gather && MarkOf(other) is null)
            .Select(other => other.Id)
            .Order()
            .ToList();
        return (Mathf.Max(0, ring.IndexOf(person.Id)), Mathf.Max(1, ring.Count));
    }

    // 夜に集いの火を囲んで寝る輪の中の順番（ID の順）と人数。同じ地域の住人みんなで数える
    private (int Rank, int Count) NightRingSlot(Resident person)
    {
        var ring = (_timeControl.Residents?.People ?? [])
            .Where(other => other.Region == person.Region)
            .Select(other => other.Id)
            .Order()
            .ToList();
        return (Mathf.Max(0, ring.IndexOf(person.Id)), Mathf.Max(1, ring.Count));
    }

    // 集いの火を囲む輪の上の点。人が多ければ、隣との間が NightRingGap より詰まらないよう輪を広げる
    private Vector2 HearthRingPoint(int region, int rank, int count, float minGap)
    {
        var radius = Mathf.Max(_fireRules!.RingRadius, count * minGap / Mathf.Tau);
        var angle = (rank + 0.25f) / count * Mathf.Tau;
        return HearthFoot(region) + new Vector2(Mathf.Floor(Mathf.Cos(angle) * radius), Mathf.Floor(Mathf.Sin(angle) * radius * 0.6f) + 2f);
    }

    private Vector2 CenterOf(int region)
    {
        var size = WorldScreen.TileSize;
        var rect = _rules.Layout.TileRect(region, _rules.Rows);
        var x = (rect.Column + (rect.Width / 2f)) * size;
        return _terrainOrigin + new Vector2(x, (rect.Row + (rect.Height / 2f)) * size);
    }

    // 建物の足元の少し手前（建物の絵と重ならないよう下にずらす）
    private Vector2 BesideBuilding(Building building, uint index, uint step) =>
        BuildingView.FootPosition(_terrainOrigin, building.Column, building.Row)
        + new Vector2(Mathf.Floor((CrowdHash.Next01(_seed, index, step) - 0.5f) * 24f), 3f);

    private static string Tr(string key) => TranslationServer.Translate(key).ToString();

    private static Texture2D LoadIcon(string name, Color color)
    {
        var path = $"res://assets/sprites/icon_{(name.StartsWith("state_", System.StringComparison.Ordinal) ? name : "need_" + name)}.png";
        if (ResourceLoader.Exists(path))
        {
            return GD.Load<Texture2D>(path);
        }
        var image = Image.CreateEmpty(IconSize, IconSize, false, Image.Format.Rgba8);
        image.FillRect(new Rect2I(0, 0, IconSize, IconSize), Outline);
        image.FillRect(new Rect2I(1, 1, IconSize - 2, IconSize - 2), color);
        return ImageTexture.CreateFromImage(image);
    }

    private static Texture2D CreateGrave()
    {
        var image = Image.CreateEmpty(6, 8, false, Image.Format.Rgba8);
        image.FillRect(new Rect2I(0, 1, 6, 7), Outline);
        image.FillRect(new Rect2I(1, 0, 4, 1), Outline);
        image.FillRect(new Rect2I(1, 1, 4, 6), Stone);
        image.FillRect(new Rect2I(2, 2, 2, 1), Outline); // 十字の横棒
        image.FillRect(new Rect2I(2, 2, 1, 3), Outline);
        return ImageTexture.CreateFromImage(image);
    }

    // 1 人の住人の歩き方。昼は目的地へ歩いては立ち止まり、夜は建物のそばへ行って横になる
    private sealed class Walker(Sprite2D node, Resident resident)
    {
        private Vector2? _target;
        private float _speed;
        private float _pause;
        private uint _step;
        private bool _wasNight;

        private Sprite2D? _taskIcon;

        public Sprite2D Node { get; } = node;

        /// <summary>今のフレームで歩いているか。</summary>
        public bool Moving { get; private set; }

        /// <summary>走っているか。</summary>
        public bool Running { get; private set; }

        /// <summary>行き先が右（+1）か左（-1）か。</summary>
        public float Direction { get; private set; } = 1f;

        /// <summary>頭上の行動の印を替える（null なら消す）。夜に横になっている間は出さない。</summary>
        public void SetTaskIcon(Texture2D? texture)
        {
            if (texture is null)
            {
                _taskIcon?.QueueFree();
                _taskIcon = null;
                return;
            }
            if (_taskIcon is null)
            {
                // 住人の足元が原点。頭の上に、住人の絵の幅の中央で置く（拡大の倍率は住人と同じに縮む）
                _taskIcon = new Sprite2D { Name = "TaskIcon", Centered = false, ZIndex = 1, Position = new Vector2(-IconSize / 2f, -DollHeight - IconSize) };
                Node.AddChild(_taskIcon);
            }
            _taskIcon.Texture = texture;
        }

        private Sprite2D? _log;

        // 丸太を担いだ絵（小さな茶色の四角）を出す・消す
        private void SetCarrying(bool carrying)
        {
            if (!carrying)
            {
                _log?.QueueFree();
                _log = null;
                return;
            }
            if (_log is null)
            {
                var image = Image.CreateEmpty(7, 3, false, Image.Format.Rgba8);
                image.Fill(new Color(0.4f, 0.26f, 0.13f));
                _log = new Sprite2D { Name = "Log", Texture = ImageTexture.CreateFromImage(image), Centered = false, ZIndex = 1, Position = new Vector2(-3f, -DollHeight * 0.6f) };
                Node.AddChild(_log);
            }
        }

        public Resident Resident { get; set; } = resident;

        public void Update(float delta, bool night, IReadOnlyList<Building> buildings, ResidentView view)
        {
            // 夜に横になっている間は、行動の印も一緒に倒れるので出さない
            _taskIcon?.Visible = Node.Rotation == 0f;
            Moving = false;
            if (night != _wasNight)
            {
                _wasNight = night;
                _target = null;
                _pause = 0f;
                Node.Rotation = 0f;
            }
            if (Resident.Breakdown == BreakdownKind.Catatonia && !night)
            {
                return; // 自閉・絶望の住人は昼もその場から動かない
            }
            if (_pause > 0f)
            {
                _pause -= delta;
                return;
            }

            if (night)
            {
                SetCarrying(false);
            }
            if (_target is null)
            {
                _target = night ? NightSpot(buildings, view) : DaySpot(buildings, view);
                Plan(view, night);
            }
            var speed = _speed * (Resident.Breakdown == BreakdownKind.Rampage ? RampageSpeedFactor : 1f);
            Direction = _target.Value.X >= Node.Position.X ? 1f : -1f;
            Moving = Node.Position.DistanceTo(_target.Value) > ArrivedDistance;
            Node.Position = Node.Position.MoveToward(_target.Value, speed * delta);
            if (Node.Position.DistanceTo(_target.Value) > ArrivedDistance)
            {
                return;
            }
            if (night)
            {
                Node.Rotation = Mathf.Pi / 2f; // 横になる。夜が明けるまでこのまま
                _pause = float.MaxValue;
                return;
            }
            _target = null;
            _step++;
            _pause = PauseSeconds * (0.5f + CrowdHash.Next01(view._seed, (uint)Resident.Id, _step + 0x8000));
        }

        // 行き先を選んだとき、歩くか走るかと速さを決める。昼の行き先へは歩き、夜に寝る場所へは距離と夜の残り時間から決める（見た目だけ。docs/domain/camera-views.md の「住人の歩き方」）
        private void Plan(ResidentView view, bool night)
        {
            var meters = Node.Position.DistanceTo(_target!.Value) * view._metresPerPixel;
            var individual = ResidentPace.Individual((int)view._seed, Resident.Id);
            var (metresPerSecond, running) = ResidentPace.Choose(
                meters, night ? view._ambience.SecondsUntilChange : null, Resident.AgeIn(view._timeControl.World.Year), individual);
            _speed = metresPerSecond / view._metresPerPixel;
            Running = running || Resident.Breakdown == BreakdownKind.Rampage;
        }

        // その年のタスクの場所。祠・工房のタスクはその建物、集まるなら地域の真ん中、ほかは地域の中のどこか
        private Vector2 DaySpot(IReadOnlyList<Building> buildings, ResidentView view)
        {
            var id = (uint)Resident.Id;
            // 運び手の往復（plan/feat-population-3a.md 段 3a-3b）。偶数の回は森（地域の中のどこか）へ、奇数の回は丸太を担いで建物のそばへ
            if (Resident.Task == ResidentTask.Haul)
            {
                var regionBuildings = buildings.Where(building => building.Region == Resident.Region).ToList();
                var toBuilding = (_step & 1) == 1 && regionBuildings.Count > 0;
                SetCarrying(toBuilding);
                return toBuilding
                    ? view.BesideBuilding(regionBuildings[(int)(CrowdHash.Hash(view._seed, id, _step) % (uint)regionBuildings.Count)], id, _step + 1)
                    : view.RandomPointIn(Resident.Region, id, _step + 1);
            }
            SetCarrying(false);
            var type = Resident.Task switch
            {
                ResidentTask.Pray => BuildingType.Shrine,
                ResidentTask.Research => BuildingType.Workshop,
                _ => (BuildingType?)null,
            };
            var places = type is null ? [] : buildings.Where(building => building.Region == Resident.Region && building.Type == type).ToList();
            if (places.Count > 0)
            {
                return view.BesideBuilding(places[(int)(CrowdHash.Hash(view._seed, id, _step) % (uint)places.Count)], id, _step + 1);
            }
            // 集まる・何もしない日は、自分の読みの印へ行く（祀る人は祭壇を囲んで輪になる）
            if (Resident.Task is ResidentTask.Gather or ResidentTask.Idle && view.MarkOf(Resident) is { } mark)
            {
                var foot = MarkView.FootPosition(view._terrainOrigin, mark);
                if (mark.Reading == OracleReading.Revere)
                {
                    var (rank, count) = view.RingSlot(Resident, mark);
                    var angle = (rank + 0.25f) / count * Mathf.Tau; // 祀る人の中の順番で、輪に均等に並ぶ
                    return foot + new Vector2(Mathf.Floor(Mathf.Cos(angle) * RingRadius), Mathf.Floor(Mathf.Sin(angle) * RingRadius * 0.6f) - 2f);
                }
                return foot + new Vector2(Mathf.Floor((CrowdHash.Next01(view._seed, id, _step) - 0.5f) * 24f), 3f);
            }
            if (Resident.Task == ResidentTask.Gather)
            {
                // 集いの火があれば、火の具合で行き先を替える（豊かなら輪、乏しければ地域の中に散らばる）
                var fire = view._fireRules is null ? SupplyLevel.Normal : view.FireOf(Resident.Region);
                var hearth = view._fireRules is null ? view.CenterOf(Resident.Region) : view.HearthFoot(Resident.Region);
                switch (GatheringFire.SpotOf(fire))
                {
                    case GatherSpot.Ring:
                        var (rank, count) = view.HearthSlot(Resident);
                        return view.HearthRingPoint(Resident.Region, rank, count, 0f);
                    case GatherSpot.Scattered:
                        return view.RandomPointIn(Resident.Region, id, _step + 1);
                    default:
                        // 火のまわり（輪の 2 倍の広さ）に散らばる。集いの火の定義が無ければ、今までどおり地域の真ん中の 16 px の中
                        var spread = view._fireRules is { } rules ? rules.RingRadius * 4f : 16f;
                        return hearth + new Vector2((CrowdHash.Next01(view._seed, id, _step) - 0.5f) * spread, (CrowdHash.Next01(view._seed, id, _step + 1) - 0.5f) * spread);
                }
            }
            // 親しい人がいれば、その人の近くを歩く（見た目だけ）
            if (view.FriendOf(Resident) is { } friendId && view._walkers.TryGetValue(friendId, out var friend) && friend.Resident.Region == Resident.Region)
            {
                return friend.Node.Position + new Vector2((CrowdHash.Next01(view._seed, id, _step) - 0.5f) * FriendGap, (CrowdHash.Next01(view._seed, id, _step + 1) - 0.5f) * FriendGap);
            }
            return view.RandomPointIn(Resident.Region, id, _step + 1);
        }

        // 地域の建物のうち近いもののそば。建物が無ければその場。
        // つがいは、ID の小さいほうで決めた同じ建物のそばに、左右に並んで寝る（建物が無ければ、ID の小さいほうの寝る点の左右）
        private Vector2 NightSpot(IReadOnlyList<Building> buildings, ResidentView view)
        {
            // 火が豊かな地域では、住人みんなが集いの火を囲んで寝る（docs/domain/core-loop.md の「集いの火」）
            if (view._fireRules is not null && GatheringFire.SleepsByFire(view.FireOf(Resident.Region)))
            {
                var (rank, count) = view.NightRingSlot(Resident);
                return view.HearthRingPoint(Resident.Region, rank, count, NightRingGap);
            }
            if (Resident.PartnerId is { } partnerId && view._walkers.TryGetValue(partnerId, out var partner))
            {
                var anchor = Resident.Id < partnerId ? this : partner;
                var side = new Vector2(Resident.Id < partnerId ? -CoupleGap : CoupleGap, 0f);
                var regionBuildings = buildings.Where(building => building.Region == Resident.Region).OrderBy(building => building.Id).ToList();
                var anchorId = (uint)anchor.Resident.Id;
                return regionBuildings.Count == 0
                    ? anchor.Node.Position + side
                    : view.BesideBuilding(regionBuildings[(int)(CrowdHash.Hash(view._seed, anchorId, 0x4000) % (uint)regionBuildings.Count)], anchorId, 0x4000) + side;
            }
            var here = Node.Position;
            var nearest = buildings
                .Where(building => building.Region == Resident.Region)
                .OrderBy(building => BuildingView.FootPosition(view._terrainOrigin, building.Column, building.Row).DistanceSquaredTo(here))
                .FirstOrDefault();
            return nearest is null ? here : view.BesideBuilding(nearest, (uint)Resident.Id, 0x4000);
        }
    }
}
