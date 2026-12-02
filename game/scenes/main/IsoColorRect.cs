using Godot;

namespace TheogonyX.Scenes.Main;

/// <summary>
/// 色の四角の写し（建てる演出の足場と丸太。<see cref="IsoActorView"/> が使う）。位置は左上、大きさは <see cref="Size"/>。
/// </summary>
public partial class IsoColorRect : Node2D
{
    private Color _color = Colors.White;

    public Color Color
    {
        get => _color;
        set
        {
            if (_color != value)
            {
                _color = value;
                QueueRedraw();
            }
        }
    }

    public Vector2 Size { get; set; }

    public Vector2 PivotOffset { get; set; }

    public override void _Draw() => DrawRect(new Rect2(Vector2.Zero, Size), _color);
}
