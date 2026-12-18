namespace Uaether.Core;

/// <summary>
/// バイナリレイアウト（→ DESIGN.md §4.5）。
/// ドライバのバイト列 ⇄ 構造体変換と <c>ua.pack/unpack</c> が**同じ実装**を使う。
/// </summary>
public interface IBinaryLayout
{
    /// <summary>エンディアン。</summary>
    ByteOrder ByteOrder { get; }

    /// <summary>構造体のサイズ（バイト）。</summary>
    int SizeOf { get; }

    /// <summary>バイト列から構造体へデコードする。</summary>
    /// <param name="buffer">読み取り元。SizeOf 以上の長さが必要。</param>
    /// <param name="offset">読み取り開始位置。</param>
    /// <returns>デコード結果。失敗時は <see cref="LayoutDecodeResult.IsSuccessful"/> が false。</returns>
    LayoutDecodeResult Decode(ReadOnlySpan<byte> buffer, int offset = 0);

    /// <summary>値をバイト列へエンコードする。</summary>
    /// <param name="value">エンコード対象。</param>
    /// <param name="destination">書き込み先。SizeOf 以上の長さが必要。</param>
    /// <returns>書き込んだバイト数。</returns>
    int Encode(object? value, Span<byte> destination);
}

/// <summary>バイト順。</summary>
public enum ByteOrder
{
    LittleEndian,
    BigEndian,
    /// <summary>Word-swap（リトルエンディアン内で 16 ビット単位を入れ替え）。一部の PLC に存在。</summary>
    LittleEndianWordSwapped,
    /// <summary>Byte-swap（ビッグエンディアン内で 16 ビット単位を入れ替え）。</summary>
    BigEndianWordSwapped,
}

/// <summary>デコード結果。</summary>
public readonly record struct LayoutDecodeResult
{
    public required bool IsSuccessful { get; init; }
    public object? Value { get; init; }
    public string? Error { get; init; }

    public static LayoutDecodeResult Ok(object? value) => new() { IsSuccessful = true, Value = value };
    public static LayoutDecodeResult Fail(string error) => new() { IsSuccessful = false, Error = error };
}
