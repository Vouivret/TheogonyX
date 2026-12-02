using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using TheogonyX.Core;

namespace TheogonyX.Scenes.Main;

/// <summary>
/// 予言者の独り言と会話の吹き出し、手記の引き出し、予言者を追いかけるボタン（docs/domain/prophet-voice.md）。
/// 何を言うかはコアの <see cref="ProphetVoice"/> が選び、ここでは 1 行ずつ順に見せる。星の状態は変えない。
/// </summary>
public sealed class ProphetVoiceView
{
    private const float DrawerWidth = 300;
    private const float BubbleWidth = 220;

    private readonly TimeControl _timeControl;
    private readonly ProphetVoice _voice;
    private readonly ProphetVoiceRules _rules;
    private readonly HudLayout _layout;
    private readonly ResidentView _residents;
    private readonly CameraView _camera;
    private readonly Node2D _prophet;
    private readonly PanelContainer _prophetBubble;
    private readonly Label _prophetText;
    private readonly PanelContainer _residentBubble;
    private readonly Label _residentText;
    private readonly Button _followButton;
    private readonly Button _notesButton;
    private readonly PanelContainer _panel;
    private readonly VBoxContainer _rows;

    // 手記の行（古い順）
    private readonly List<string> _notes = [];

    // 今の場面の、これから出す行
    private readonly Queue<(bool FromProphet, string Name, string Text)> _lines = new();
    private int _year;
    private int? _speakerId;
    private int? _partnerId;
    private double _waitSeconds;

    /// <param name="owner">ノードを探すためのシーンの根。</param>
    public ProphetVoiceView(
        Node owner, TimeControl timeControl, ProphetVoiceRules rules, int seed, HudLayout layout, ResidentView residents, CameraView camera)
    {
        _timeControl = timeControl;
        _rules = rules;
        _voice = new ProphetVoice(rules, seed, timeControl);
        _layout = layout;
        _residents = residents;
        _camera = camera;
        _prophet = owner.GetNode<Node2D>("%Prophet");
        // 始まりの画面がすぐ吹き出しで埋まらないよう、最初の場面の前にも間を空ける
        _waitSeconds = rules.GapSeconds;

        // 予言者の行は、予言者の頭の上の吹き出しの並びのいちばん下（頭の近く）に積む
        (_prophetBubble, _prophetText) = NewBubble("VoiceBubble");
        _prophetBubble.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
        owner.GetNode<Container>("%ProphetBubbles").AddChild(_prophetBubble);
        var hud = owner.GetNode<Node>("Hud");
        (_residentBubble, _residentText) = NewBubble("ResidentVoiceBubble");
        hud.AddChild(_residentBubble);

        _rows = new VBoxContainer { Name = "NotesList", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        var scroll = new ScrollContainer
        {
            Name = "NotesScroll",
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
        };
        scroll.AddChild(_rows);
        var column = new VBoxContainer { Name = "NotesColumn" };
        column.AddChild(new Label { Name = "NotesTitle", Text = "NOTES_TITLE" });
        column.AddChild(scroll);
        _panel = new PanelContainer { Name = "NotesPanel", Visible = false, ThemeTypeVariation = "Drawer" };
        _panel.AddChild(column);
        hud.AddChild(_panel);
        HudLayout.PlaceDrawer(_panel, right: false, DrawerWidth);

        var historyButton = owner.GetNode<Button>("%HistoryButton");
        var buttons = historyButton.GetParent<Container>();
        _followButton = new Button { Name = "FollowButton", Text = "BUTTON_FOLLOW", ToggleMode = true };
        _notesButton = new Button { Name = "NotesButton", Text = "BUTTON_NOTES", ToggleMode = true };
        buttons.AddChild(_followButton);
        buttons.AddChild(_notesButton);
        buttons.MoveChild(_followButton, 0);
        buttons.MoveChild(_notesButton, 1);

        // 手記と年表は同じ左の引き出しなので、片方だけを開く。どちらかが開いている間は、左下の出来事の行を隠す
        var ticker = owner.GetNode<Control>("%Ticker");
        _notesButton.Toggled += open =>
        {
            if (open)
            {
                historyButton.ButtonPressed = false;
                RefreshNotes();
            }
            _panel.Visible = open;
            ticker.Visible = !(open || historyButton.ButtonPressed);
        };
        historyButton.Toggled += open =>
        {
            if (open)
            {
                _notesButton.ButtonPressed = false;
            }
        };
        camera.MovedByPlayer += () => _followButton.ButtonPressed = false;
    }

    /// <summary>手記の引き出しを閉じる（字を組む板を開いたとき）。</summary>
    public void Close() => _notesButton.ButtonPressed = false;

    /// <summary>神託を下した。</summary>
    public void OnOracleSpoken() => _voice.OracleHeard(_timeControl.World.Year);

    /// <summary>年が進んだ。</summary>
    public void OnTimeAdvanced() => _voice.Observe(_timeControl);

    /// <summary>世界再創生をした。手記と今の場面を捨てる。</summary>
    public void OnWorldReset()
    {
        _voice.Restart(_timeControl);
        _lines.Clear();
        _notes.Clear();
        HideBubbles();
        _waitSeconds = _rules.GapSeconds;
        RefreshNotes();
    }

    /// <summary>毎フレーム呼ぶ。行を順に出し、吹き出しと追いかけるカメラの位置を合わせる。</summary>
    public void Process(double delta)
    {
        if (_followButton.ButtonPressed)
        {
            _camera.Follow(_prophet.GlobalPosition);
        }
        if (_timeControl.World.IsDestroyed)
        {
            _lines.Clear();
            HideBubbles();
            return;
        }
        _waitSeconds -= delta;
        if (_waitSeconds <= 0)
        {
            Advance();
        }
        PlaceResidentBubble();
    }

    // 次の行を出す。場面が終わっていれば、吹き出しを消して間を空ける。間が明けたら次の場面を選ぶ
    private void Advance()
    {
        if (_lines.Count == 0)
        {
            if (_prophetBubble.Visible || _speakerId is not null)
            {
                HideBubbles();
                _waitSeconds = _rules.GapSeconds;
                return;
            }
            if (_voice.Next(_timeControl) is not { } scene)
            {
                _waitSeconds = _rules.GapSeconds;
                return;
            }
            Start(scene);
        }
        var (fromProphet, name, text) = _lines.Dequeue();
        HideBubbles();
        if (fromProphet)
        {
            _prophetText.Text = text;
            _prophetBubble.Visible = true;
        }
        else
        {
            _speakerId = _partnerId;
            _residentText.Text = Format("VOICE_BUBBLE_RESIDENT", name, text);
        }
        AddNote(Format("VOICE_NOTE_LINE", _year, name, text));
        _waitSeconds = _rules.LineSeconds;
    }

    private void Start(VoiceScene scene)
    {
        _year = scene.Year;
        _partnerId = scene.Partner?.Id;
        var partnerName = scene.Partner is { } partner ? ResidentText.NameOf(partner.Name, partner.Epithet) : string.Empty;
        var teaching = scene.SymbolId is null ? string.Empty : ChronicleText.TeachingOf(scene.SymbolId, scene.DogmaType, null);
        var topic = TopicKey(scene.Topic);
        for (var line = 0; line < scene.Speakers.Length; line++)
        {
            var fromProphet = scene.Speakers[line] == 'P';
            var text = Format($"VOICE_{topic}_{scene.Variant + 1}_{line + 1}", teaching);
            _lines.Enqueue((fromProphet, fromProphet ? ChronicleText.Tr("VOICE_PROPHET_NAME") : partnerName, text));
        }
    }

    /// <summary>話題の翻訳キーの部分（例: <c>TalkOtherGod</c> → <c>TALK_OTHER_GOD</c>）。</summary>
    private static string TopicKey(VoiceTopic topic)
    {
        var name = topic.ToString();
        var key = new System.Text.StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i]))
            {
                key.Append('_');
            }
            key.Append(char.ToUpperInvariant(name[i]));
        }
        return key.ToString();
    }

    /// <summary>いま吹き出しで話している住人の ID。</summary>
    public int? SpeakerId => _speakerId;

    // 住人の吹き出しを、話している住人の頭の上に置く。住人がいなくなったか、住人の絵が出ていない視点（星の視点）では出さない。
    // 星の視点では予言者の吹き出しも出さない
    private void PlaceResidentBubble()
    {
        var starView = _camera.Level == CameraViewLevel.Star;
        _prophetBubble.Modulate = new Color(1f, 1f, 1f, starView ? 0f : 1f);
        if (_speakerId is not { } id || starView || _residents.BodyOf(id) is not { } body)
        {
            _residentBubble.Visible = false;
            return;
        }
        _residentBubble.Visible = true;
        _layout.PlaceAbove(_residentBubble, body.Foot, body.Height);
    }

    private void HideBubbles()
    {
        _prophetBubble.Visible = false;
        _residentBubble.Visible = false;
        _speakerId = null;
    }

    private void AddNote(string note)
    {
        _notes.Add(note);
        if (_notes.Count > _rules.MaxNotes)
        {
            _notes.RemoveAt(0);
        }
        if (_panel.Visible)
        {
            RefreshNotes();
        }
    }

    private void RefreshNotes()
    {
        foreach (var child in _rows.GetChildren())
        {
            _rows.RemoveChild(child);
            child.QueueFree();
        }
        if (_notes.Count == 0)
        {
            _rows.AddChild(NewNote(ChronicleText.Tr("NOTES_EMPTY")));
            return;
        }
        for (var i = _notes.Count - 1; i >= 0; i--)
        {
            _rows.AddChild(NewNote(_notes[i]));
        }
    }

    private static string Format(string key, params object[] args) => string.Format(CultureInfo.CurrentCulture, ChronicleText.Tr(key), args);

    private static (PanelContainer Panel, Label Text) NewBubble(string name)
    {
        var label = new Label { Name = $"{name}Text", AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(BubbleWidth, 0) };
        var panel = new PanelContainer { Name = name, Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore, ThemeTypeVariation = "Bubble" };
        panel.AddChild(label);
        return (panel, label);
    }

    private static Label NewNote(string text) => new()
    {
        Text = text,
        AutowrapMode = TextServer.AutowrapMode.WordSmart,
        SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
    };
}
