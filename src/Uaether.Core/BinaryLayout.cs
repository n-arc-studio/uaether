using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Uaether.Core;

// CA1720: Byte / SByte / String は BCL の型名と衝突するが、UA Part 6 の標準的な
// 基本データ型名（→ DESIGN.md §4.5.1 の DataType 表記）であり、改名すると
// 糖衣 XML / XSD の DataType 文字列とずれて二重管理になるため抑制する。
#pragma warning disable CA1720

/// <summary>
/// バイナリレイアウトのフィールド型（スカラーのみ、→ DESIGN.md §4.5.1）。
/// 構造体・配列フィールドは T2（→ Issue #43）で追加する。
/// </summary>
public enum LayoutFieldType
{
    /// <summary>1 バイト真偽値（0 以外は <see langword="true"/>）。</summary>
    Boolean,

    /// <summary>符号付き 8bit 整数。</summary>
    SByte,

    /// <summary>符号なし 8bit 整数。</summary>
    Byte,

    /// <summary>符号付き 16bit 整数。</summary>
    Int16,

    /// <summary>符号なし 16bit 整数。</summary>
    UInt16,

    /// <summary>符号付き 32bit 整数。</summary>
    Int32,

    /// <summary>符号なし 32bit 整数。</summary>
    UInt32,

    /// <summary>符号付き 64bit 整数。</summary>
    Int64,

    /// <summary>符号なし 64bit 整数。</summary>
    UInt64,

    /// <summary>32bit 仮数浮動小数。</summary>
    Float,

    /// <summary>64bit 仮数浮動小数。</summary>
    Double,

    /// <summary>日付時刻。Int64 の 100ns tick、基準は <see cref="BinaryLayout.UaEpoch"/>（UA Binary 準拠）。</summary>
    DateTime,

    /// <summary>固定長文字列。NUL パッド、デコード時に NUL 以降を除去（→ §4.5.6）。</summary>
    String,

    /// <summary>固定長バイト列。不足分は 0 パッド。</summary>
    ByteString,
}

#pragma warning restore CA1720

/// <summary>メンバアライメントモード（→ DESIGN.md §4.5.4 <c>Packing</c>）。</summary>
public enum LayoutPacking
{
    /// <summary>パディングなし（詰めて配置）。C の <c>#pragma pack(1)</c> 相当。</summary>
    None,

    /// <summary>自然アライメント。各フィールドを自身サイズ（文字列系は 1）の境界に整列。</summary>
    Natural,
}

/// <summary>バイナリレイアウトの 1 フィールド定義。</summary>
public sealed record LayoutFieldDefinition
{
    /// <summary>フィールド名。</summary>
    public required string Name { get; init; }

    /// <summary>フィールド型。</summary>
    public required LayoutFieldType FieldType { get; init; }

    /// <summary>
    /// <see cref="LayoutFieldType.String"/> / <see cref="LayoutFieldType.ByteString"/> の固定長（バイト）。
    /// この 2 型には必須、他型では不可。
    /// </summary>
    public int? FixedLength { get; init; }
}

/// <summary>
/// 構造体のバイナリレイアウト定義（→ DESIGN.md §4.5.1 / §4.5.4）。
/// <see cref="BinaryLayout.Create"/> でオフセットとサイズを確定するまで検証されない。
/// </summary>
public sealed record StructureLayoutDefinition
{
    /// <summary>レイアウト名（構造体型名）。</summary>
    public required string Name { get; init; }

    /// <summary>エンディアン。</summary>
    public ByteOrder ByteOrder { get; init; } = ByteOrder.LittleEndian;

    /// <summary>メンバアライメント。</summary>
    public LayoutPacking Packing { get; init; } = LayoutPacking.None;

    /// <summary>フィールド列（宣言順）。</summary>
    public IReadOnlyList<LayoutFieldDefinition> Fields { get; init; } = [];
}

/// <summary>
/// バイト列 ⇄ <see cref="StructureValue"/> の変換エンジン（→ DESIGN.md §4.5.4）。
/// ドライバの生バイト読み取りと <c>ua.unpack</c> が同じ実装を使う。
/// <see cref="IBinaryLayout.SizeOf"/> が固定のレイアウトのみ扱うため、
/// 文字列系は <see cref="LayoutFieldDefinition.FixedLength"/> による固定長とする
/// （UA Binary の可変長文字列は SDK 側のエンコーディング、→ Issue #4）。
/// </summary>
public sealed class BinaryLayout : IBinaryLayout
{
    /// <summary>UA エポック（1601-01-01T00:00:00Z）。<see cref="LayoutFieldType.DateTime"/> の基準。</summary>
    public static readonly DateTime UaEpoch = new(1601, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly FieldSlot[] _slots;
    private readonly string[] _fieldNames;

    private BinaryLayout(StructureLayoutDefinition definition, FieldSlot[] slots, int sizeOf)
    {
        Definition = definition;
        _slots = slots;
        SizeOf = sizeOf;
        _fieldNames = [.. definition.Fields.Select(field => field.Name)];
    }

    /// <summary>このレイアウトの定義。</summary>
    public StructureLayoutDefinition Definition { get; }

    /// <inheritdoc />
    public ByteOrder ByteOrder => Definition.ByteOrder;

    /// <inheritdoc />
    public int SizeOf { get; }

    /// <summary>
    /// 定義からレイアウトを生成する。オフセットとサイズを確定し、定義の妥当性を検証する。
    /// </summary>
    /// <param name="definition">構造体レイアウト定義。</param>
    /// <returns>変換エンジン。</returns>
    /// <exception cref="ArgumentException">
    /// フィールドがない / 名前が重複 / 文字列系に <see cref="LayoutFieldDefinition.FixedLength"/> がない等。
    /// </exception>
    public static BinaryLayout Create(StructureLayoutDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (definition.Fields.Count == 0)
        {
            throw new ArgumentException($"構造体 '{definition.Name}' にフィールドがありません。", nameof(definition));
        }

        ValidateDefinition(definition);
        var slots = ComputeSlots(definition);
        return new BinaryLayout(definition, slots, ComputeSizeOf(definition, slots));
    }

    /// <inheritdoc />
    /// <remarks>
    /// 1 フィールドでもデコードできない場合は全体を失敗とし、部分値を返さない
    /// （部分品質の伝播はノード層の責務、→ §4.5.6）。
    /// </remarks>
    public LayoutDecodeResult Decode(ReadOnlySpan<byte> buffer, int offset = 0)
    {
        if (offset < 0)
        {
            return LayoutDecodeResult.Fail($"offset が負値です: {offset}");
        }

        if (buffer.Length - offset < SizeOf)
        {
            return LayoutDecodeResult.Fail(
                $"バッファ不足: {SizeOf} バイト必要だが {Math.Max(0, buffer.Length - offset)} バイトのみ（offset={offset}）");
        }

        var result = new StructureValue(_fieldNames);
        foreach (var slot in _slots)
        {
            try
            {
                result[slot.Index] = DecodeField(slot.Field, buffer.Slice(offset + slot.Offset, slot.Length));
            }
            catch (Exception exception) when (
                exception is DecoderFallbackException
                    or ArgumentOutOfRangeException
                    or ArgumentException
                    or FormatException)
            {
                return LayoutDecodeResult.Fail($"フィールド '{slot.Field.Name}' のデコードに失敗しました: {exception.Message}");
            }
        }

        return LayoutDecodeResult.Ok(result);
    }

    /// <inheritdoc />
    /// <remarks>
    /// 値がレイアウトに収まらない場合（文字列長超過・フィールド数不一致・バッファ不足）は
    /// 暗黙に切り詰めず例外とする（→ §4.5.2「暗黙に切り詰めない」）。
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// <paramref name="value"/> が <see cref="StructureValue"/> でない、フィールド不一致、
    /// 文字列が固定長超過、または <paramref name="destination"/> 不足。
    /// </exception>
    public int Encode(object? value, Span<byte> destination)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value is not StructureValue structure)
        {
            throw new ArgumentException(
                $"エンコード対象は {nameof(StructureValue)} である必要があります: {value.GetType().Name}",
                nameof(value));
        }

        if (destination.Length < SizeOf)
        {
            throw new ArgumentException(
                $"書き込み先不足: {SizeOf} バイト必要だが {destination.Length} バイトのみ",
                nameof(destination));
        }

        ValidateStructureValue(structure);
        foreach (var slot in _slots)
        {
            EncodeField(slot.Field, structure[slot.Index], destination.Slice(slot.Offset, slot.Length));
        }

        return SizeOf;
    }

    private static void ValidateDefinition(StructureLayoutDefinition definition)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in definition.Fields)
        {
            ArgumentException.ThrowIfNullOrEmpty(field.Name);
            if (!seen.Add(field.Name))
            {
                throw new ArgumentException(
                    $"構造体 '{definition.Name}' のフィールド名 '{field.Name}' が重複しています。",
                    nameof(definition));
            }

            var isVariableSized = field.FieldType is LayoutFieldType.String or LayoutFieldType.ByteString;
            if (isVariableSized && field.FixedLength is null)
            {
                throw new ArgumentException(
                    $"フィールド '{field.Name}'（{field.FieldType}）には FixedLength が必要です。",
                    nameof(definition));
            }

            if (isVariableSized && field.FixedLength < 0)
            {
                throw new ArgumentException(
                    $"フィールド '{field.Name}' の FixedLength は 0 以上である必要があります: {field.FixedLength}",
                    nameof(definition));
            }

            if (!isVariableSized && field.FixedLength is not null)
            {
                throw new ArgumentException(
                    $"フィールド '{field.Name}'（{field.FieldType}）に FixedLength は指定できません。",
                    nameof(definition));
            }
        }
    }

    private static FieldSlot[] ComputeSlots(StructureLayoutDefinition definition)
    {
        var slots = new FieldSlot[definition.Fields.Count];
        var offset = 0;
        for (var i = 0; i < definition.Fields.Count; i++)
        {
            var field = definition.Fields[i];
            if (definition.Packing == LayoutPacking.Natural)
            {
                offset = AlignUp(offset, FieldAlignment(field));
            }

            slots[i] = new FieldSlot(i, field, offset, FieldSize(field));
            offset += FieldSize(field);
        }

        return slots;
    }

    private static int ComputeSizeOf(StructureLayoutDefinition definition, FieldSlot[] slots)
    {
        var last = slots[^1];
        var end = last.Offset + last.Length;
        if (definition.Packing == LayoutPacking.Natural)
        {
            var maxAlignment = slots.Max(slot => FieldAlignment(slot.Field));
            end = AlignUp(end, maxAlignment);
        }

        return end;
    }

    private static int AlignUp(int value, int alignment) => (value + alignment - 1) / alignment * alignment;

    private static int FieldSize(LayoutFieldDefinition field) =>
        field.FieldType switch
        {
            LayoutFieldType.Boolean or LayoutFieldType.SByte or LayoutFieldType.Byte => 1,
            LayoutFieldType.Int16 or LayoutFieldType.UInt16 => 2,
            LayoutFieldType.Int32 or LayoutFieldType.UInt32 or LayoutFieldType.Float => 4,
            LayoutFieldType.Int64 or LayoutFieldType.UInt64 or LayoutFieldType.Double or LayoutFieldType.DateTime => 8,
            LayoutFieldType.String or LayoutFieldType.ByteString => field.FixedLength!.Value,
            _ => throw new ArgumentException($"未対応のフィールド型です: {field.FieldType}", nameof(field)),
        };

    private static int FieldAlignment(LayoutFieldDefinition field) =>
        field.FieldType is LayoutFieldType.String or LayoutFieldType.ByteString
            ? 1
            : FieldSize(field);

    private void ValidateStructureValue(StructureValue structure)
    {
        if (structure.Count != _slots.Length)
        {
            throw new ArgumentException(
                $"フィールド数が一致しません: レイアウト {_slots.Length} 個、値 {structure.Count} 個",
                nameof(structure));
        }

        for (var i = 0; i < _slots.Length; i++)
        {
            if (!string.Equals(structure.FieldNames[i], _fieldNames[i], StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    $"フィールド名が一致しません: 位置 {i} は '{_fieldNames[i]}' であるべきですが '{structure.FieldNames[i]}'",
                    nameof(structure));
            }
        }
    }

    private object DecodeField(LayoutFieldDefinition field, ReadOnlySpan<byte> memory)
    {
        if (field.FieldType is LayoutFieldType.String or LayoutFieldType.ByteString)
        {
            return field.FieldType == LayoutFieldType.String
                ? DecodeString(memory)
                : memory.ToArray();
        }

        Span<byte> canonical = stackalloc byte[8];
        ToCanonical(memory, canonical);
        return field.FieldType switch
        {
            LayoutFieldType.Boolean => memory[0] != 0,
            LayoutFieldType.SByte => (sbyte)memory[0],
            LayoutFieldType.Byte => memory[0],
            LayoutFieldType.Int16 => BinaryPrimitives.ReadInt16BigEndian(canonical),
            LayoutFieldType.UInt16 => BinaryPrimitives.ReadUInt16BigEndian(canonical),
            LayoutFieldType.Int32 => BinaryPrimitives.ReadInt32BigEndian(canonical),
            LayoutFieldType.UInt32 => BinaryPrimitives.ReadUInt32BigEndian(canonical),
            LayoutFieldType.Int64 => BinaryPrimitives.ReadInt64BigEndian(canonical),
            LayoutFieldType.UInt64 => BinaryPrimitives.ReadUInt64BigEndian(canonical),
            LayoutFieldType.Float => BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32BigEndian(canonical)),
            LayoutFieldType.Double => BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64BigEndian(canonical)),
            LayoutFieldType.DateTime => DecodeDateTime(BinaryPrimitives.ReadInt64BigEndian(canonical)),
            _ => throw new ArgumentException($"未対応のフィールド型です: {field.FieldType}", nameof(field)),
        };
    }

    private void EncodeField(LayoutFieldDefinition field, object? value, Span<byte> memory)
    {
        var culture = CultureInfo.InvariantCulture;
        switch (field.FieldType)
        {
            case LayoutFieldType.Boolean:
                memory[0] = Convert.ToBoolean(value, culture) ? (byte)1 : (byte)0;
                break;
            case LayoutFieldType.SByte:
                memory[0] = unchecked((byte)Convert.ToSByte(value, culture));
                break;
            case LayoutFieldType.Byte:
                memory[0] = Convert.ToByte(value, culture);
                break;
            case LayoutFieldType.Int16:
            {
                Span<byte> canonical = stackalloc byte[2];
                BinaryPrimitives.WriteInt16BigEndian(canonical, Convert.ToInt16(value, culture));
                WriteCanonical(memory, canonical);
                break;
            }
            case LayoutFieldType.UInt16:
            {
                Span<byte> canonical = stackalloc byte[2];
                BinaryPrimitives.WriteUInt16BigEndian(canonical, Convert.ToUInt16(value, culture));
                WriteCanonical(memory, canonical);
                break;
            }
            case LayoutFieldType.Int32:
            {
                Span<byte> canonical = stackalloc byte[4];
                BinaryPrimitives.WriteInt32BigEndian(canonical, Convert.ToInt32(value, culture));
                WriteCanonical(memory, canonical);
                break;
            }
            case LayoutFieldType.UInt32:
            {
                Span<byte> canonical = stackalloc byte[4];
                BinaryPrimitives.WriteUInt32BigEndian(canonical, Convert.ToUInt32(value, culture));
                WriteCanonical(memory, canonical);
                break;
            }
            case LayoutFieldType.Int64:
            {
                Span<byte> canonical = stackalloc byte[8];
                BinaryPrimitives.WriteInt64BigEndian(canonical, Convert.ToInt64(value, culture));
                WriteCanonical(memory, canonical);
                break;
            }
            case LayoutFieldType.UInt64:
            {
                Span<byte> canonical = stackalloc byte[8];
                BinaryPrimitives.WriteUInt64BigEndian(canonical, Convert.ToUInt64(value, culture));
                WriteCanonical(memory, canonical);
                break;
            }
            case LayoutFieldType.Float:
            {
                Span<byte> canonical = stackalloc byte[4];
                BinaryPrimitives.WriteInt32BigEndian(canonical, BitConverter.SingleToInt32Bits(Convert.ToSingle(value, culture)));
                WriteCanonical(memory, canonical);
                break;
            }
            case LayoutFieldType.Double:
            {
                Span<byte> canonical = stackalloc byte[8];
                BinaryPrimitives.WriteInt64BigEndian(canonical, BitConverter.DoubleToInt64Bits(Convert.ToDouble(value, culture)));
                WriteCanonical(memory, canonical);
                break;
            }
            case LayoutFieldType.DateTime:
            {
                Span<byte> canonical = stackalloc byte[8];
                BinaryPrimitives.WriteInt64BigEndian(canonical, EncodeDateTime(value));
                WriteCanonical(memory, canonical);
                break;
            }
            case LayoutFieldType.String:
                EncodeString(ToStringValue(value), memory);
                break;
            case LayoutFieldType.ByteString:
                EncodeByteString(value, memory);
                break;
            default:
                throw new ArgumentException($"未対応のフィールド型です: {field.FieldType}", nameof(field));
        }
    }

    /// <summary>メモリ上のバイト列を正準のビッグエンディアンへ変換して <paramref name="canonical"/> に書く。</summary>
    private void ToCanonical(ReadOnlySpan<byte> memory, Span<byte> canonical)
    {
        var target = canonical.Slice(0, memory.Length);
        memory.CopyTo(target);
        switch (ByteOrder)
        {
            case ByteOrder.BigEndian:
                break;
            case ByteOrder.LittleEndian:
                target.Reverse();
                break;
            case ByteOrder.LittleEndianWordSwapped:
                ReverseWords(target);
                target.Reverse();
                break;
            case ByteOrder.BigEndianWordSwapped:
                ReverseWords(target);
                break;
            default:
                throw new ArgumentException($"未対応のエンディアンです: {ByteOrder}");
        }
    }

    /// <summary>正準のビッグエンディアンバイト列をメモリ配置へ変換して書き込む。</summary>
    private void WriteCanonical(Span<byte> memory, ReadOnlySpan<byte> canonical)
    {
        canonical.CopyTo(memory);
        var target = memory.Slice(0, canonical.Length);
        switch (ByteOrder)
        {
            case ByteOrder.BigEndian:
                break;
            case ByteOrder.LittleEndian:
                target.Reverse();
                break;
            case ByteOrder.LittleEndianWordSwapped:
                target.Reverse();
                ReverseWords(target);
                break;
            case ByteOrder.BigEndianWordSwapped:
                ReverseWords(target);
                break;
            default:
                throw new ArgumentException($"未対応のエンディアンです: {ByteOrder}");
        }
    }

    /// <summary>16bit 語の順序を反転する（語内のバイト順は保つ）。</summary>
    /// <remarks>
    /// 32bit 値の正準バイト列 A B C D（A=MSB）に対するメモリ配置は
    /// BigEndian=ABCD / LittleEndian=DCBA / LittleEndianWordSwapped=BADC / BigEndianWordSwapped=CDAB。
    /// </remarks>
    private static void ReverseWords(Span<byte> span)
    {
        var wordCount = span.Length / 2;
        for (var i = 0; i < wordCount / 2; i++)
        {
            var a = i * 2;
            var b = (wordCount - 1 - i) * 2;
            (span[a], span[b]) = (span[b], span[a]);
            (span[a + 1], span[b + 1]) = (span[b + 1], span[a + 1]);
        }
    }

    private static DateTime DecodeDateTime(long uaTicks)
    {
        if (uaTicks < 0 || uaTicks > DateTime.MaxValue.Ticks - UaEpoch.Ticks)
        {
            throw new ArgumentOutOfRangeException(nameof(uaTicks), $"DateTime が範囲外です: {uaTicks}");
        }

        return new DateTime(uaTicks + UaEpoch.Ticks, DateTimeKind.Utc);
    }

    private static long EncodeDateTime(object? value)
    {
        if (value is not DateTime dateTime)
        {
            throw new ArgumentException($"DateTime フィールドには DateTime が必要です: {value?.GetType().Name ?? "null"}");
        }

        var ticks = dateTime.Kind == DateTimeKind.Utc
            ? dateTime.Ticks - UaEpoch.Ticks
            : dateTime.ToUniversalTime().Ticks - UaEpoch.Ticks;
        if (ticks < 0)
        {
            throw new ArgumentException($"DateTime が UA エポック（{UaEpoch:O}）より前です: {dateTime:O}");
        }

        return ticks;
    }

    private static string DecodeString(ReadOnlySpan<byte> memory)
    {
        var nul = memory.IndexOf((byte)0);
        if (nul >= 0)
        {
            memory = memory.Slice(0, nul);
        }

        return Encoding.UTF8.GetString(memory);
    }

    private static string ToStringValue(object? value) => value switch
    {
        null => string.Empty,
        string text => text,
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
    };

    private static void EncodeString(string text, Span<byte> memory)
    {
        var byteCount = Encoding.UTF8.GetByteCount(text);
        if (byteCount > memory.Length)
        {
            throw new ArgumentException(
                $"文字列が固定長を超えています: {byteCount} バイト > {memory.Length} バイト（切り詰めません）");
        }

        memory.Clear();
        Encoding.UTF8.GetBytes(text, memory);
    }

    private static void EncodeByteString(object? value, Span<byte> memory)
    {
        if (value is not byte[] bytes)
        {
            throw new ArgumentException(
                $"ByteString フィールドには byte[] が必要です: {value?.GetType().Name ?? "null"}");
        }

        if (bytes.Length > memory.Length)
        {
            throw new ArgumentException(
                $"ByteString が固定長を超えています: {bytes.Length} バイト > {memory.Length} バイト（切り詰めません）");
        }

        memory.Clear();
        bytes.CopyTo(memory);
    }

    private readonly record struct FieldSlot(int Index, LayoutFieldDefinition Field, int Offset, int Length);
}
