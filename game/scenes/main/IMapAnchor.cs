using Godot;

namespace TheogonyX.Scenes.Main;

/// <summary>今の地図の上に別の地図（斜め見下ろしの地図・村の地図）を出している間の、吹き出しの置き場所を答える。</summary>
public interface IMapAnchor
{
    /// <summary>その地図が出ていて、位置をその座標で求めるか。</summary>
    bool Active { get; }

    /// <summary>今の地図の座標の足元から <paramref name="height"/> px（今の地図の絵の高さ）上の点の、HUD の座標。</summary>
    Vector2 HudPoint(Vector2 foot, float height);
}
