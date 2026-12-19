namespace Uaether.Transforms;

/// <summary>
/// 変換パイプラインの方向（→ DESIGN.md §4.6.1 / uaether-sugar.xsd <c>TransformType/@Direction</c>）。
/// </summary>
public enum TransformDirection
{
    /// <summary>設備 → UA（読み取り時）。</summary>
    Inbound,

    /// <summary>UA → 設備（書き込み時）。宣言がない Variable は書き込み不可（→ §4.6.4）。</summary>
    Outbound,

    /// <summary>両方向。</summary>
    Both,
}
