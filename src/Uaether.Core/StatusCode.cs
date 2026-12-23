namespace Uaether.Core;

/// <summary>
/// OPC UA ステータスコード（→ UA Part 6 / DESIGN.md §4.6）。
/// <para>
/// ビット構成（UA Part 6 7.1.4）:
/// <c>[severity:2][reserved:1][code:13][subcode:16]</c>。
/// </para>
/// <para>
/// 値は OPC Foundation 公開の <c>Status Codes.csv</c> の code 番号から
/// 算出している（<c>severity &lt;&lt; 30 | code &lt;&lt; 16</c>）。
/// uaether が独自にステータスコードを発明しない（→ §4.1「拡張しない」）。
/// </para>
/// </summary>
public readonly struct StatusCode : IEquatable<StatusCode>
{
    /// <summary>コードなし（Good, code 0）。</summary>
    public static readonly StatusCode Good = new(0x0000_0000);

    // ===== Bad（severity = 0b10）=====

    /// <summary>Bad_InternalError (2)。</summary>
    public static readonly StatusCode BadInternalError = Bad(2);

    /// <summary>Bad_CommunicationError (5)。</summary>
    public static readonly StatusCode BadCommunicationError = Bad(5);

    /// <summary>Bad_Timeout (10)。</summary>
    public static readonly StatusCode BadTimeout = Bad(10);

    /// <summary>Bad_ServerNotConnected (13)。</summary>
    public static readonly StatusCode BadServerNotConnected = Bad(13);

    /// <summary>Bad_TooManyOperations (16)。</summary>
    public static readonly StatusCode BadTooManyOperations = Bad(16);

    /// <summary>Bad_UserAccessDenied (31)。</summary>
    public static readonly StatusCode BadUserAccessDenied = Bad(31);

    /// <summary>Bad_NoCommunication (49)。接続断時の保持値に使う（→ §6.4）。</summary>
    public static readonly StatusCode BadNoCommunication = Bad(49);

    /// <summary>Bad_WaitingForInitialData (50)。</summary>
    public static readonly StatusCode BadWaitingForInitialData = Bad(50);

    /// <summary>Bad_NodeIdUnknown (52)。</summary>
    public static readonly StatusCode BadNodeIdUnknown = Bad(52);

    /// <summary>Bad_NotReadable (58)。</summary>
    public static readonly StatusCode BadNotReadable = Bad(58);

    /// <summary>Bad_NotWritable (59)。書き込み不可の既定（→ §4.6.4）。</summary>
    public static readonly StatusCode BadNotWritable = Bad(59);

    /// <summary>Bad_OutOfRange (60)。<c>Clamp OnViolation=Quality</c> で使う（→ §4.6.3）。</summary>
    public static readonly StatusCode BadOutOfRange = Bad(60);

    /// <summary>Bad_NotSupported (61)。</summary>
    public static readonly StatusCode BadNotSupported = Bad(61);

    /// <summary>Bad_NotFound (62)。</summary>
    public static readonly StatusCode BadNotFound = Bad(62);

    /// <summary>Bad_WriteNotSupported (115)。</summary>
    public static readonly StatusCode BadWriteNotSupported = Bad(115);

    /// <summary>Bad_TypeMismatch (116)。<c>Cast</c> 失敗時に使う（→ §4.6.3）。</summary>
    public static readonly StatusCode BadTypeMismatch = Bad(116);

    /// <summary>Bad_DecodingError (7)。構造体レイアウトのデコード失敗時に使う（→ §4.5.4）。</summary>
    public static readonly StatusCode BadDecodingError = Bad(7);

    /// <summary>Bad_NoData (155)。</summary>
    public static readonly StatusCode BadNoData = Bad(155);

    /// <summary>Bad_DataUnavailable (158)。構造体の部分読み失敗時に使う（→ §4.5.6）。</summary>
    public static readonly StatusCode BadDataUnavailable = Bad(158);

    /// <summary>Bad_InvalidArgument (171)。変換失敗時の既定（→ §4.6.1）。</summary>
    public static readonly StatusCode BadInvalidArgument = Bad(171);

    /// <summary>Bad_NoDataAvailable (177)。</summary>
    public static readonly StatusCode BadNoDataAvailable = Bad(177);

    /// <summary>Bad_NotConnected (138)。</summary>
    public static readonly StatusCode BadNotConnected = Bad(138);

    // ===== Uncertain（severity = 0b01）=====

    /// <summary>Uncertain_NoCommunicationLastUsableValue (143)。</summary>
    public static readonly StatusCode UncertainNoCommunicationLastUsableValue = Uncertain(143);

    /// <summary>Uncertain_LastUsableValue (144)。</summary>
    public static readonly StatusCode UncertainLastUsableValue = Uncertain(144);

    /// <summary>Uncertain_SubstituteValue (145)。値を別値で代替したことを示す。</summary>
    public static readonly StatusCode UncertainSubstituteValue = Uncertain(145);

    /// <summary>Uncertain_InitialValue (146)。初期値（まだ実値を受け取っていない）。</summary>
    public static readonly StatusCode UncertainInitialValue = Uncertain(146);

    /// <summary>Uncertain_SensorNotAccurate (147)。</summary>
    public static readonly StatusCode UncertainSensorNotAccurate = Uncertain(147);

    /// <summary>Uncertain_OverRange (242)。</summary>
    public static readonly StatusCode UncertainOverRange = Uncertain(242);

    /// <summary>Uncertain_UnderRange (243)。</summary>
    public static readonly StatusCode UncertainUnderRange = Uncertain(243);

    /// <summary>31〜30 ビットの重大度。Bad はビット31が立つため符号なしシフトが必須。</summary>
    public StatusCodeSeverity Severity => (StatusCodeSeverity)((uint)value >> 30);

    /// <summary>16〜28 ビットのコード番号。0 の場合は重大度のみ。</summary>
    public int Code => (value >> 16) & 0x1FFF;

    /// <summary>下位 16 ビットのサブコード。</summary>
    public int SubCode => value & 0xFFFF;

    /// <summary>Good かどうか（重大度が Good かつコードが 0）。</summary>
    public bool IsGood => value == 0;

    /// <summary>重大度が Good の状態（Good_* 警告を含む）。</summary>
    public bool IsGoodSeverity => Severity == StatusCodeSeverity.Good;

    /// <summary>重大度が Uncertain の状態。</summary>
    public bool IsUncertainSeverity => Severity == StatusCodeSeverity.Uncertain;

    /// <summary>重大度が Bad の状態。</summary>
    public bool IsBadSeverity => Severity == StatusCodeSeverity.Bad;

    /// <summary>読み取り・配信に使えるか（Bad でないこと）。</summary>
    public bool IsUsable => Severity != StatusCodeSeverity.Bad;

    private readonly int value;

    /// <summary>リニアな 32 ビット値から構築する。</summary>
    public StatusCode(int rawValue) => value = rawValue;

    /// <summary>コード番号とサブコードから構築する。重大度は <paramref name="severity"/>。</summary>
    public StatusCode(StatusCodeSeverity severity, int code, int subCode = 0)
    {
        if (code is < 0 or > 0x1FFF)
        {
            throw new ArgumentOutOfRangeException(nameof(code));
        }

        if (subCode is < 0 or > 0xFFFF)
        {
            throw new ArgumentOutOfRangeException(nameof(subCode));
        }

        value = ((int)severity << 30) | (code << 16) | subCode;
    }

    /// <summary>サブコード付きの Bad を作る（診断用の派生コード）。</summary>
    public static StatusCode Bad(int code, int subCode = 0) =>
        new(StatusCodeSeverity.Bad, code, subCode);

    /// <summary>サブコード付きの Uncertain を作る。</summary>
    public static StatusCode Uncertain(int code, int subCode = 0) =>
        new(StatusCodeSeverity.Uncertain, code, subCode);

    /// <summary>サブコード付きの Good（警告）を作る。</summary>
    public static StatusCode Warning(int code, int subCode = 0) =>
        new(StatusCodeSeverity.Good, code, subCode);

    /// <summary>
    /// 複数段の品質を統合する。uaether の規則は「各段の最悪値」（→ §4.6.6）。
    /// 重大度の順序は Bad &gt; Uncertain &gt; Good。同重大度ならコードが大きい方（警告が強い方）を採用する。
    /// </summary>
    public static StatusCode Worst(StatusCode a, StatusCode b)
    {
        if (a.Severity != b.Severity)
        {
            return a.Severity > b.Severity ? a : b;
        }

        return a.value >= b.value ? a : b;
    }

    /// <summary>シーケンスの最悪品質。</summary>
    public static StatusCode WorstOf(params StatusCode[] codes)
    {
        ArgumentNullException.ThrowIfNull(codes);
        if (codes.Length == 0)
        {
            return Good;
        }

        var worst = codes[0];
        for (var i = 1; i < codes.Length; i++)
        {
            worst = Worst(worst, codes[i]);
        }

        return worst;
    }

    /// <summary>リニアな 32 ビット値。</summary>
    public int ToRawValue() => value;

    /// <inheritdoc />
    public bool Equals(StatusCode other) => value == other.value;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is StatusCode other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => value;

    /// <summary>相等比較。</summary>
    public static bool operator ==(StatusCode left, StatusCode right) => left.Equals(right);

    /// <summary>非相等比較。</summary>
    public static bool operator !=(StatusCode left, StatusCode right) => !left.Equals(right);

    /// <summary>
    /// <c>Bad_DataUnavailable (0x809E0000)</c> のような標準表記。
    /// 未知のコードは <c>0x809E0000</c> のような 16 進表記になる。
    /// </summary>
    public override string ToString()
    {
        var name = WellKnownNames.Find(value);
        return name ?? $"0x{value:X8}";
    }

    /// <summary>
    /// <c>Bad_OutOfRange</c> のような名前を受け取り、対応するステータスコードへ変換する。
    /// 設定ファイル（<c>QualityOverride/@Quality</c> 等）のパースに使う。
    /// </summary>
    public static bool TryParse(string? name, out StatusCode statusCode)
    {
        statusCode = default;
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        var normalized = name.Trim();

        // 0x809E0000 のようなリニア表記も受け付ける
        if (normalized.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(normalized[2..], System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out var raw))
        {
            statusCode = new StatusCode(raw);
            return true;
        }

        // UA 標準名（Bad_OutOfRange）と PascalCase（BadOutOfRange）の両方を受け付ける
        if (!WellKnownNames.TryGetCode(normalized, out var code))
        {
            var withoutUnderscores = normalized.Replace("_", string.Empty, StringComparison.Ordinal);
            if (!WellKnownNames.TryGetCode(withoutUnderscores, out code))
            {
                return false;
            }
        }

        statusCode = new StatusCode(code);
        return true;
    }
}

/// <summary>ステータス重大度（UA Part 6 7.1.4、2 ビット）。</summary>
public enum StatusCodeSeverity
{
    /// <summary>Good（0b00）。</summary>
    Good = 0,

    /// <summary>Uncertain（0b01）。</summary>
    Uncertain = 1,

    /// <summary>Bad（0b10）。</summary>
    Bad = 2,
}
