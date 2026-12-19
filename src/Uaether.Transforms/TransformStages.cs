namespace Uaether.Transforms;

/// <summary>
/// 変換ステージ宣言の基底（→ DESIGN.md §4.6.3 / uaether-sugar.xsd の各 *Stage）。
/// 各派形は XSD の属性セットと 1:1 に対応する。
/// </summary>
/// <param name="Kind">ステージの種類。</param>
public abstract record TransformStageDeclaration(TransformStageKind Kind)
{
    /// <summary>無効化フラグ（XSD <c>@Enabled</c>、既定 true）。</summary>
    public bool Enabled { get; init; } = true;
}

// ===== 数値系 =====

/// <summary><c>&lt;Scale Factor="..."/&gt;</c>。</summary>
public sealed record ScaleStageDeclaration(double Factor) : TransformStageDeclaration(TransformStageKind.Scale);

/// <summary><c>&lt;Offset Value="..."/&gt;</c>。</summary>
public sealed record OffsetStageDeclaration(double Value) : TransformStageDeclaration(TransformStageKind.Offset);

/// <summary><c>&lt;Linear InLow InHigh OutLow OutHigh/&gt;</c>。</summary>
public sealed record LinearStageDeclaration(
    double InLow,
    double InHigh,
    double OutLow,
    double OutHigh) : TransformStageDeclaration(TransformStageKind.Linear);

/// <summary>丸め規則（→ uaether-sugar.xsd <c>RoundStage/@Mode</c>）。</summary>
public enum RoundMode
{
    /// <summary>四捨五入（0.5 は絶対値大へ）。</summary>
    HalfUp,

    /// <summary>五捨六入（0.5 は絶対値小へ）。</summary>
    HalfDown,

    /// <summary>偶数丸め。</summary>
    HalfToEven,

    /// <summary>切り捨て（0 方向）。</summary>
    Truncate,

    /// <summary>正の無限大方向へ切り上げ。</summary>
    Ceiling,

    /// <summary>負の無限大方向へ切り下げ。</summary>
    Floor,
}

/// <summary><c>&lt;Round Decimals Mode/&gt;</c>。</summary>
public sealed record RoundStageDeclaration(uint Decimals = 0, RoundMode Mode = RoundMode.HalfUp)
    : TransformStageDeclaration(TransformStageKind.Round);

/// <summary>範囲超過時の挙動（→ uaether-sugar.xsd <c>ClampStage/@OnViolation</c>）。</summary>
public enum ClampViolationMode
{
    /// <summary>境界にクランプ。</summary>
    Clamp,

    /// <summary>値は保持し品質を <c>BadOutOfRange</c> に（計装の標準挙動）。</summary>
    Quality,

    /// <summary>読み取りを拒否（Bad）。</summary>
    Reject,
}

/// <summary><c>&lt;Clamp Low High OnViolation/&gt;</c>。</summary>
public sealed record ClampStageDeclaration(
    double? Low = null,
    double? High = null,
    ClampViolationMode OnViolation = ClampViolationMode.Clamp)
    : TransformStageDeclaration(TransformStageKind.Clamp);

/// <summary><c>&lt;Deadband Abs Percent/&gt;</c>（状態を持つ → §4.6.6 でパイプライン後適用）。</summary>
public sealed record DeadbandStageDeclaration(double? Abs = null, double? Percent = null)
    : TransformStageDeclaration(TransformStageKind.Deadband);

/// <summary><c>&lt;BitUnpack Bit Mask Shift/&gt;</c>。</summary>
public sealed record BitUnpackStageDeclaration(uint? Bit = null, ulong? Mask = null, uint Shift = 0)
    : TransformStageDeclaration(TransformStageKind.BitUnpack);

/// <summary><c>&lt;BcdDecode Digits/&gt;</c>。</summary>
public sealed record BcdDecodeStageDeclaration(uint Digits) : TransformStageDeclaration(TransformStageKind.BcdDecode);

/// <summary><c>&lt;BcdEncode Digits/&gt;</c>。</summary>
public sealed record BcdEncodeStageDeclaration(uint Digits) : TransformStageDeclaration(TransformStageKind.BcdEncode);

/// <summary><c>&lt;Swap Words Bytes Nibbles/&gt;</c>。</summary>
public sealed record SwapStageDeclaration(bool Words = false, bool Bytes = false, bool Nibbles = false)
    : TransformStageDeclaration(TransformStageKind.Swap);

/// <summary><c>&lt;Abs/&gt;</c>。</summary>
public sealed record AbsStageDeclaration() : TransformStageDeclaration(TransformStageKind.Abs);

/// <summary><c>&lt;Negate/&gt;</c>。</summary>
public sealed record NegateStageDeclaration() : TransformStageDeclaration(TransformStageKind.Negate);

/// <summary><c>&lt;Sqrt/&gt;</c>。</summary>
public sealed record SqrtStageDeclaration() : TransformStageDeclaration(TransformStageKind.Sqrt);

/// <summary><c>&lt;Log/&gt;</c>。</summary>
public sealed record LogStageDeclaration() : TransformStageDeclaration(TransformStageKind.Log);

/// <summary><c>&lt;UnitConvert From To/&gt;</c>。</summary>
public sealed record UnitConvertStageDeclaration(string From, string To)
    : TransformStageDeclaration(TransformStageKind.UnitConvert);

/// <summary><c>&lt;EnumMap Default/&gt;</c> ＋ <c>Entry From/To</c>。</summary>
public sealed record EnumMapStageDeclaration(IReadOnlyList<MapEntry> Entries, string? Default = null, bool IgnoreCase = false)
    : TransformStageDeclaration(TransformStageKind.EnumMap);

// ===== 文字列系 =====

/// <summary><c>&lt;Trim Chars/&gt;</c>。</summary>
public sealed record TrimStageDeclaration(string? Chars = null) : TransformStageDeclaration(TransformStageKind.Trim);

/// <summary><c>&lt;Replace Pattern With Regex IgnoreCase Count/&gt;</c>。</summary>
public sealed record ReplaceStageDeclaration(
    string Pattern,
    string With = "",
    bool Regex = false,
    bool IgnoreCase = false,
    int Count = -1) : TransformStageDeclaration(TransformStageKind.Replace);

/// <summary>正規表現不一致時の挙動（→ uaether-sugar.xsd <c>RegexExtractStage/@OnNoMatch</c>）。</summary>
public enum RegexNoMatchMode
{
    /// <summary>原値を保持。</summary>
    Keep,

    /// <summary>空文字にする。</summary>
    Empty,

    /// <summary>品質を下げて原値を保持。</summary>
    Quality,

    /// <summary>拒否（Bad）。</summary>
    Reject,
}

/// <summary><c>&lt;RegexExtract Pattern Group OnNoMatch/&gt;</c>。</summary>
public sealed record RegexExtractStageDeclaration(
    string Pattern,
    int Group = 1,
    RegexNoMatchMode OnNoMatch = RegexNoMatchMode.Keep)
    : TransformStageDeclaration(TransformStageKind.RegexExtract);

/// <summary>大中小モード（→ uaether-sugar.xsd <c>CaseStage/@Mode</c>）。</summary>
public enum CaseMode
{
    /// <summary>大写。</summary>
    Upper,

    /// <summary>小写。</summary>
    Lower,

    /// <summary>語頭大写。</summary>
    Title,
}

/// <summary><c>&lt;Case Mode/&gt;</c>。</summary>
public sealed record CaseStageDeclaration(CaseMode Mode) : TransformStageDeclaration(TransformStageKind.Case);

/// <summary>パディング側（→ uaether-sugar.xsd <c>PadStage/@Side</c>）。</summary>
public enum PadSide
{
    /// <summary>左。</summary>
    Left,

    /// <summary>右。</summary>
    Right,
}

// CA1720: Char は BCL の型名と衝突するが、uaether-sugar.xsd の属性名（PadStage/@Char）と
// 1:1 で対応させるため抑制する。
#pragma warning disable CA1720

/// <summary><c>&lt;Pad Length Char Side/&gt;</c>。</summary>
public sealed record PadStageDeclaration(uint Length, string Char = " ", PadSide Side = PadSide.Left)
    : TransformStageDeclaration(TransformStageKind.Pad);

#pragma warning restore CA1720

/// <summary><c>&lt;Substring Start Length/&gt;</c>。</summary>
public sealed record SubstringStageDeclaration(int Start, int Length = -1)
    : TransformStageDeclaration(TransformStageKind.Substring);

/// <summary><c>&lt;Split Separator Index/&gt;</c>。</summary>
public sealed record SplitStageDeclaration(string Separator, int Index = -1)
    : TransformStageDeclaration(TransformStageKind.Split);

/// <summary><c>&lt;Join Separator/&gt;</c>。</summary>
public sealed record JoinStageDeclaration(string Separator = "") : TransformStageDeclaration(TransformStageKind.Join);

/// <summary>対応表の 1 行（→ uaether-sugar.xsd <c>MapStage/Entry</c>）。</summary>
/// <param name="From">入力キー。</param>
/// <param name="To">出力値。<c>To</c> に翻訳文字列を入れない（→ §4.6.9）。</param>
public sealed record MapEntry(string From, string To);

/// <summary><c>&lt;Map Default IgnoreCase/&gt;</c> ＋ <c>Entry From/To</c>。</summary>
public sealed record MapStageDeclaration(IReadOnlyList<MapEntry> Entries, string? Default = null, bool IgnoreCase = false)
    : TransformStageDeclaration(TransformStageKind.Map);

/// <summary>正規化フォーム（→ uaether-sugar.xsd <c>NormalizeStage/@Form</c>）。</summary>
public enum NormalizeForm
{
    /// <summary>正規合成。</summary>
    NFC,

    /// <summary>正規分解。</summary>
    NFD,

    /// <summary>互換正規合成。</summary>
    NFKC,

    /// <summary>互換正規分解。</summary>
    NFKD,

    /// <summary>全角 → 半角。</summary>
    FullWidthToHalf,
}

/// <summary><c>&lt;Normalize Form/&gt;</c>。</summary>
public sealed record NormalizeStageDeclaration(NormalizeForm Form = NormalizeForm.NFC)
    : TransformStageDeclaration(TransformStageKind.Normalize);

/// <summary>エスケープ形式（→ uaether-sugar.xsd <c>UnescapeStage/@Format</c>）。</summary>
public enum UnescapeFormat
{
    /// <summary>16 進。</summary>
    Hex,

    /// <summary>Base64。</summary>
    Base64,
}

/// <summary><c>&lt;Unescape Format/&gt;</c>。</summary>
public sealed record UnescapeStageDeclaration(UnescapeFormat Format)
    : TransformStageDeclaration(TransformStageKind.Unescape);

/// <summary><c>&lt;Truncate MaxLength Ellipsis/&gt;</c>。</summary>
public sealed record TruncateStageDeclaration(uint MaxLength, string? Ellipsis = null)
    : TransformStageDeclaration(TransformStageKind.Truncate);

// ===== 型・品質・時刻系 =====

/// <summary>キャスト時の丸め規則（→ uaether-sugar.xsd <c>CastStage/@Rounding</c>）。</summary>
public enum CastRounding
{
    /// <summary>四捨五入。</summary>
    HalfUp,

    /// <summary>偶数丸め。</summary>
    HalfToEven,

    /// <summary>切り捨て。</summary>
    Truncate,
}

/// <summary><c>&lt;Cast To Rounding/&gt;</c>。</summary>
public sealed record CastStageDeclaration(string To, CastRounding Rounding = CastRounding.HalfToEven)
    : TransformStageDeclaration(TransformStageKind.Cast);

/// <summary><c>&lt;QualityOverride When Quality/&gt;</c>。</summary>
public sealed record QualityOverrideStageDeclaration(string When, string Quality)
    : TransformStageDeclaration(TransformStageKind.QualityOverride);

/// <summary><c>&lt;TimestampShift OffsetMs/&gt;</c>。</summary>
public sealed record TimestampShiftStageDeclaration(long OffsetMs)
    : TransformStageDeclaration(TransformStageKind.TimestampShift);

/// <summary><c>&lt;Filter When/&gt;</c>（状態を持つ）。</summary>
public sealed record FilterStageDeclaration(string When) : TransformStageDeclaration(TransformStageKind.Filter);

/// <summary><c>&lt;Hold When/&gt;</c>（状態を持つ）。</summary>
public sealed record HoldStageDeclaration(string When) : TransformStageDeclaration(TransformStageKind.Hold);

/// <summary>集約関数（→ uaether-sugar.xsd <c>AggregateStage/@Function</c>）。</summary>
public enum AggregateFunction
{
    /// <summary>平均。</summary>
    Average,

    /// <summary>最大。</summary>
    Max,

    /// <summary>最小。</summary>
    Min,

    /// <summary>個数。</summary>
    Count,

    /// <summary>標準偏差。</summary>
    StdDev,
}

/// <summary><c>&lt;Aggregate Function WindowMs/&gt;</c>（状態を持つ）。</summary>
public sealed record AggregateStageDeclaration(AggregateFunction Function, ulong WindowMs)
    : TransformStageDeclaration(TransformStageKind.Aggregate);

/// <summary><c>&lt;Script Source Timeout LimitStatements/&gt;</c>（→ §4.6.5、純関数でなければならない）。</summary>
public sealed record ScriptStageDeclaration(string? Source = null, string Script = "", uint LimitStatements = 10000)
    : TransformStageDeclaration(TransformStageKind.Script);
