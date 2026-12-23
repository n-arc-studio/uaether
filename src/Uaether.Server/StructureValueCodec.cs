using Uaether.AddressSpace;
using Uaether.Core;

namespace Uaether.Server;

/// <summary>
/// 単一ノードモード A の構造体値Codec：ドライバが返す raw bytes ⇄ <see cref="StructureValue"/>
/// （→ DESIGN.md §4.5.3 A / §4.5.4 / Issue #45）。
/// レイアウトは <see cref="StructureLayoutCompiler"/> で宣言から 1 回解決し、
/// 読み書きの両経路で共有する（デコード失敗は <see cref="StatusCode.BadDecodingError"/>、
/// 前回有効値の保持はバインディング層の既存機構に委ねる）。
/// </summary>
public sealed class StructureValueCodec
{
    private readonly IBinaryLayout _layout;

    /// <summary>レイアウトから作る。</summary>
    /// <param name="layout">共有バイナリレイアウト。</param>
    public StructureValueCodec(IBinaryLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        _layout = layout;
    }

    /// <summary>このCodecのバイナリサイズ（バイト）。</summary>
    public int SizeOf => _layout.SizeOf;

    /// <summary>
    /// 宣言からCodecを解決する。<paramref name="decodeTypeName"/> が構造体型でなければ
    /// <see langword="null"/>（スカラーノード）を返す。
    /// </summary>
    /// <param name="model">型解決に使うアドレス空間モデル。</param>
    /// <param name="decodeTypeName"><c>DriverMapping.Decode</c> ?? <c>NodeEntry.DataType</c>。</param>
    /// <param name="byteOrder"><c>DriverMapping.ByteOrder</c> 文字列。未指定は LittleEndian。</param>
    /// <param name="packing"><c>DriverMapping.Packing</c> 文字列。未指定は None。</param>
    /// <returns>構造体ノードならCodec、スカラーノードなら <see langword="null"/>。</returns>
    /// <exception cref="InvalidOperationException">
    /// 構造体型だがレイアウト解決に失敗した、または属性値が不正（設定ミスは起動時に失敗させる）。
    /// </exception>
    public static StructureValueCodec? TryCreate(
        AddressSpaceModel model,
        string? decodeTypeName,
        string? byteOrder,
        string? packing)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (string.IsNullOrWhiteSpace(decodeTypeName))
        {
            return null;
        }

        var typeName = StripNamespace(decodeTypeName);
        if (model.FindStructureType(typeName) is null)
        {
            return null;
        }

        var order = ByteOrder.LittleEndian;
        if (byteOrder is not null && !StructureLayoutCompiler.TryParseByteOrder(byteOrder, out order))
        {
            throw new InvalidOperationException(
                $"構造体 {typeName} の ByteOrder 属性値が不正です: {byteOrder}");
        }

        var pack = LayoutPacking.None;
        if (packing is not null && !StructureLayoutCompiler.TryParsePacking(packing, out pack))
        {
            throw new InvalidOperationException(
                $"構造体 {typeName} の Packing 属性値が不正です: {packing}");
        }

        var options = new StructureLayoutCompilerOptions { ByteOrder = order, Packing = pack };
        var result = StructureLayoutCompiler.Compile(model, typeName, options);
        if (!result.IsSuccessful)
        {
            throw new InvalidOperationException(
                $"構造体 {typeName} のレイアウト解決に失敗しました: {string.Join("; ", result.Diagnostics)}");
        }

        if (result.ArrayLength >= 0)
        {
            // 具名配列型（可変長ブロック）のモード A は CountAddress 解決が前提。別タスクで明示的に扱う。
            throw new InvalidOperationException(
                $"構造体 {typeName} は具名配列型のため単一ノードモード A では固定サイズに解決できません（→ §4.5.4 CountAddress）。");
        }

        return new StructureValueCodec(BinaryLayout.Create(result.Definition!, options.Limits));
    }

    /// <summary>
    /// ドライバが返した raw bytes（<see cref="Byte"/> 配列）を構造体値へデコードする。
    /// ドライバ側の品質が既に Bad のときはそのまま透過する。
    /// デコード失敗は <see cref="StatusCode.BadDecodingError"/> を返す（前回有効値の保持は呼び出し側の責務）。
    /// </summary>
    /// <param name="rawValue">ドライバ読み取り結果。</param>
    /// <returns>デコード結果。失敗時は値なし + Bad 品質。</returns>
    public DataValue Decode(DataValue rawValue)
    {
        ArgumentNullException.ThrowIfNull(rawValue);
        if (!rawValue.StatusCode.IsUsable)
        {
            return rawValue;
        }

        if (rawValue.Value is not byte[] bytes)
        {
            return new DataValue(
                null,
                StatusCode.BadTypeMismatch,
                rawValue.SourceTimestamp,
                rawValue.ServerTimestamp);
        }

        var result = _layout.Decode(bytes);
        return result.IsSuccessful
            ? new DataValue(result.Value, rawValue.StatusCode, rawValue.SourceTimestamp, rawValue.ServerTimestamp)
            : new DataValue(null, StatusCode.BadDecodingError, rawValue.SourceTimestamp, rawValue.ServerTimestamp);
    }

    /// <summary>
    /// 構造体値をデバイスへ送出する 1 ブロックのバイト列へエンコードする（部分書き込みなし、→ §4.5.3 A）。
    /// </summary>
    /// <param name="value"><see cref="StructureValue"/>。</param>
    /// <returns>エンコード済みバイト列（<see cref="SizeOf"/> バイト）。</returns>
    /// <exception cref="ArgumentException">値がレイアウトと一致しない。</exception>
    public byte[] Encode(object value)
    {
        var buffer = new byte[_layout.SizeOf];
        _layout.Encode(value, buffer);
        return buffer;
    }

    private static string StripNamespace(string typeName)
    {
        var colon = typeName.LastIndexOf(':');
        return colon >= 0 ? typeName[(colon + 1)..] : typeName;
    }
}
