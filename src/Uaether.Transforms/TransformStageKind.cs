namespace Uaether.Transforms;

/// <summary>
/// 変換ステージの種類（→ DESIGN.md §4.6.3 / uaether-sugar.xsd の要素名と 1:1）。
/// </summary>
public enum TransformStageKind
{
    /// <summary>恒等（何もしない）。宣言上は使わないがゼロ値として置く。</summary>
    None = 0,

    // ===== 数値系 =====

    /// <summary>スケール（小数点移動）。</summary>
    Scale,

    /// <summary>オフセット加算。</summary>
    Offset,

    /// <summary>線形変換。</summary>
    Linear,

    /// <summary>丸め。</summary>
    Round,

    /// <summary>範囲制限。</summary>
    Clamp,

    /// <summary>変化検出（デッドバンド）。</summary>
    Deadband,

    /// <summary>ビット抽出。</summary>
    BitUnpack,

    /// <summary>BCD 復号。</summary>
    BcdDecode,

    /// <summary>BCD 符号化。</summary>
    BcdEncode,

    /// <summary>エンディアン・語順修正。</summary>
    Swap,

    /// <summary>絶対値。</summary>
    Abs,

    /// <summary>符号反転。</summary>
    Negate,

    /// <summary>平方根。</summary>
    Sqrt,

    /// <summary>自然対数。</summary>
    Log,

    /// <summary>単位換算。</summary>
    UnitConvert,

    /// <summary>数値 ⇔ 数値/文字列の対応表。</summary>
    EnumMap,

    // ===== 文字列系 =====

    /// <summary>前後除去。</summary>
    Trim,

    /// <summary>文字置換。</summary>
    Replace,

    /// <summary>正規表現抽出。</summary>
    RegexExtract,

    /// <summary>大中小変換。</summary>
    Case,

    /// <summary>パディング。</summary>
    Pad,

    /// <summary>部分取得。</summary>
    Substring,

    /// <summary>分割。</summary>
    Split,

    /// <summary>結合。</summary>
    Join,

    /// <summary>文字列対応表。</summary>
    Map,

    /// <summary>Unicode 正規化。</summary>
    Normalize,

    /// <summary>エスケープ解除。</summary>
    Unescape,

    /// <summary>長さ制限。</summary>
    Truncate,

    // ===== 型・品質・時刻系 =====

    /// <summary>型変換。</summary>
    Cast,

    /// <summary>品質上書き。</summary>
    QualityOverride,

    /// <summary>タイムスタンプ補正。</summary>
    TimestampShift,

    /// <summary>条件で更新を破棄。</summary>
    Filter,

    /// <summary>条件まで前回値を保持。</summary>
    Hold,

    /// <summary>窓集約。</summary>
    Aggregate,

    /// <summary>スクリプトステージ。</summary>
    Script,
}
