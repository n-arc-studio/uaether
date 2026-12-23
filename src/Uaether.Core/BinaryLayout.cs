using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Uaether.Core;

// CA1720: Byte / SByte / String は BCL の型名と衝突するが、UA Part 6 の標準的な
// 基本データ型名（→ DESIGN.md §4.5.1 の DataType 表記）であり、改名すると
// 糖衣 XML / XSD の DataType 文字列とずれて二重管理になるため抑制する。
#pragma warning disable CA1720

/// <summary>
/// バイナリレイアウトのフィールド型（→ DESIGN.md §4.5.1 / §4.5.2）。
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

    /// <summary>ネスト構造体。<see cref="LayoutFieldDefinition.Nested"/> に定義を参照する（→ §4.5.2）。</summary>
    Structure,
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

    /// <summary>
    /// 配列の要素数。1 以上で固定長、0 で可変長（→ §4.5.2）。
    /// 可変長は <see cref="BinaryLayout.Create(StructureLayoutDefinition, IReadOnlyDictionary{string, int}, BinaryLayoutLimits?)"/>
    /// で実長を解決するまで生成できない。多次元配列は row-major で平坦化した要素数で表す
    /// （ジャグ配列は非対応）。
    /// </summary>
    public int ArrayLength { get; init; } = 1;

    /// <summary>
    /// <see cref="LayoutFieldType.Structure"/> のとき参照するネスト構造体定義。
    /// この型には必須、他型では不可。
    /// </summary>
    public StructureLayoutDefinition? Nested { get; init; }
}

/// <summary>
/// レイアウト生成時のガードレール（→ DESIGN.md §4.5.2「深さ・サイズのガードレール」）。
/// 超過は暗黙に切り詰めず <see cref="ArgumentException"/> とする。
/// </summary>
public sealed record BinaryLayoutLimits
{
    /// <summary>DESIGN.md §4.5.2 の既定値。</summary>
    public static BinaryLayoutLimits Default { get; } = new();

    /// <summary>構造体ネストの深さ上限（既定 8）。</summary>
    public int MaxDepth { get; init; } = 8;

    /// <summary>1 構造体のフィールド数上限（既定 256）。</summary>
    public int MaxFieldsPerStructure { get; init; } = 256;

    /// <summary>配列の 1 次元の長さ上限（既定 10,000）。</summary>
    public int MaxArrayLength { get; init; } = 10_000;

    /// <summary>1 ノードの総要素数（次元積）上限（既定 100,000）。</summary>
    public int MaxTotalElements { get; init; } = 100_000;

    /// <summary>構造体バイナリサイズ上限（バイト、既定 1 MB）。</summary>
    public int MaxBinarySize { get; init; } = 1_048_576;
}

/// <summary>
/// 構造体のバイナリレイアウト定義（→ DESIGN.md §4.5.1 / §4.5.4）。
/// <see cref="BinaryLayout.Create(StructureLayoutDefinition, BinaryLayoutLimits?)"/> でオフセットとサイズを確定するまで検証されない。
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

    private BinaryLayout(
        StructureLayoutDefinition definition,
        FieldSlot[] slots,
        int sizeOf,
        int alignment,
        long totalElements)
    {
        Definition = definition;
        _slots = slots;
        SizeOf = sizeOf;
        Alignment = alignment;
        TotalElements = totalElements;
        _fieldNames = [.. definition.Fields.Select(field => field.Name)];
    }

    /// <summary>このレイアウトの定義。</summary>
    public StructureLayoutDefinition Definition { get; }

    /// <inheritdoc />
    public ByteOrder ByteOrder => Definition.ByteOrder;

    /// <inheritdoc />
    public int SizeOf { get; }

    /// <summary>この構造体のアライメント境界（メンバアライメントの最大値）。</summary>
    internal int Alignment { get; }

    /// <summary>ネスト配列を含む総要素数（ガードレール用、→ §4.5.2）。</summary>
    internal long TotalElements { get; }

    /// <summary>
    /// 定義からレイアウトを生成する。オフセットとサイズを確定し、定義の妥当性と
    /// ガードレール（→ §4.5.2）を検証する。
    /// </summary>
    /// <param name="definition">構造体レイアウト定義。</param>
    /// <param name="limits">ガードレール。既定は <see cref="BinaryLayoutLimits.Default"/>。</param>
    /// <returns>変換エンジン。</returns>
    /// <exception cref="ArgumentException">
    /// フィールドがない / 名前が重複 / 文字列系に <see cref="LayoutFieldDefinition.FixedLength"/> がない /
    /// 循環参照 / ガードレール超過 等。可変長配列（<see cref="LayoutFieldDefinition.ArrayLength"/> = 0）は
    /// 実長を解決するオーバーロードが必要。
    /// </exception>
    public static BinaryLayout Create(StructureLayoutDefinition definition, BinaryLayoutLimits? limits = null) =>
        CreateCore(definition, null, 1, [], limits ?? BinaryLayoutLimits.Default);

    /// <summary>
    /// 可変長配列（<see cref="LayoutFieldDefinition.ArrayLength"/> = 0）を実長に解決して
    /// レイアウトを生成する（→ §4.5.2「可変長配列」）。
    /// </summary>
    /// <param name="definition">構造体レイアウト定義。</param>
    /// <param name="arrayLengths">可変長フィールド名 → 実要素数（0 も可）の対応。</param>
    /// <param name="limits">ガードレール。既定は <see cref="BinaryLayoutLimits.Default"/>。</param>
    /// <returns>変換エンジン。</returns>
    /// <exception cref="ArgumentException">解決できない可変長フィールドがある、またはガードレール超過。</exception>
    public static BinaryLayout Create(
        StructureLayoutDefinition definition,
        IReadOnlyDictionary<string, int> arrayLengths,
        BinaryLayoutLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(arrayLengths);
        return CreateCore(definition, arrayLengths, 1, [], limits ?? BinaryLayoutLimits.Default);
    }

    private static BinaryLayout CreateCore(
        StructureLayoutDefinition definition,
        IReadOnlyDictionary<string, int>? arrayLengths,
        int depth,
        HashSet<StructureLayoutDefinition> path,
        BinaryLayoutLimits limits)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (depth > limits.MaxDepth)
        {
            throw new ArgumentException(
                $"構造体のネスト深さが上限 {limits.MaxDepth} を超えています: {definition.Name}",
                nameof(definition));
        }

        if (!path.Add(definition))
        {
            throw new ArgumentException(
                $"構造体レイアウトに循環参照を検出しました: {definition.Name}",
                nameof(definition));
        }

        try
        {
            if (definition.Fields.Count == 0)
            {
                throw new ArgumentException($"構造体 '{definition.Name}' にフィールドがありません。", nameof(definition));
            }

            if (definition.Fields.Count > limits.MaxFieldsPerStructure)
            {
                throw new ArgumentException(
                    $"構造体 '{definition.Name}' のフィールド数 {definition.Fields.Count} が上限 {limits.MaxFieldsPerStructure} を超えています。",
                    nameof(definition));
            }

            ValidateDefinition(definition);

            var slots = new FieldSlot[definition.Fields.Count];
            var offset = 0;
            var alignment = 1;
            var totalElements = 0L;
            for (var i = 0; i < definition.Fields.Count; i++)
            {
                var field = definition.Fields[i];
                var child = field.FieldType == LayoutFieldType.Structure
                    ? CreateCore(field.Nested!, arrayLengths, depth + 1, path, limits)
                    : null;
                var elementCount = ResolveArrayLength(field, arrayLengths, definition.Name);
                var elementSize = child?.SizeOf ?? ElementSize(field);
                var elementAlignment = child?.Alignment ?? ElementAlignment(field);

                if (elementCount > limits.MaxArrayLength)
                {
                    throw new ArgumentException(
                        $"フィールド '{field.Name}'（構造体 '{definition.Name}'）の配列長 {elementCount} が上限 {limits.MaxArrayLength} を超えています。",
                        nameof(definition));
                }

                totalElements += elementCount * (child?.TotalElements ?? 1);
                if (totalElements > limits.MaxTotalElements)
                {
                    throw new ArgumentException(
                        $"構造体 '{definition.Name}' の総要素数が上限 {limits.MaxTotalElements} を超えています。",
                        nameof(definition));
                }

                if (definition.Packing == LayoutPacking.Natural)
                {
                    offset = AlignUp(offset, elementAlignment);
                }

                slots[i] = new FieldSlot(i, field, offset, elementCount * elementSize, elementSize, elementCount, child);
                offset += elementCount * elementSize;
                alignment = Math.Max(alignment, elementAlignment);

                if (offset > limits.MaxBinarySize)
                {
                    throw new ArgumentException(
                        $"構造体 '{definition.Name}' のバイナリサイズが上限 {limits.MaxBinarySize} バイトを超えています。",
                        nameof(definition));
                }
            }

            var sizeOf = definition.Packing == LayoutPacking.Natural ? AlignUp(offset, alignment) : offset;
            return new BinaryLayout(definition, slots, sizeOf, alignment, totalElements);
        }
        finally
        {
            path.Remove(definition);
        }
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
                result[slot.Index] = DecodeField(slot, buffer.Slice(offset + slot.Offset, slot.Length));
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
            EncodeField(slot, structure[slot.Index], destination.Slice(slot.Offset, slot.Length));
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

            if (field.FieldType == LayoutFieldType.Structure && field.Nested is null)
            {
                throw new ArgumentException(
                    $"フィールド '{field.Name}'（Structure）には Nested 定義が必要です。",
                    nameof(definition));
            }

            if (field.FieldType != LayoutFieldType.Structure && field.Nested is not null)
            {
                throw new ArgumentException(
                    $"フィールド '{field.Name}'（{field.FieldType}）に Nested は指定できません。",
                    nameof(definition));
            }

            if (field.ArrayLength < 0)
            {
                throw new ArgumentException(
                    $"フィールド '{field.Name}' の ArrayLength は 0 以上である必要があります: {field.ArrayLength}",
                    nameof(definition));
            }
        }
    }

    private static int ResolveArrayLength(
        LayoutFieldDefinition field,
        IReadOnlyDictionary<string, int>? arrayLengths,
        string structureName)
    {
        if (field.ArrayLength > 0)
        {
            return field.ArrayLength;
        }

        if (arrayLengths is null || !arrayLengths.TryGetValue(field.Name, out var resolved))
        {
            throw new ArgumentException(
                $"可変長配列フィールド '{field.Name}'（構造体 '{structureName}'）は長さの解決が必要です。",
                nameof(field));
        }

        if (resolved < 0)
        {
            throw new ArgumentException(
                $"可変長配列フィールド '{field.Name}' の解決長が負値です: {resolved}",
                nameof(field));
        }

        return resolved;
    }

    private static int AlignUp(int value, int alignment) => (value + alignment - 1) / alignment * alignment;

    private static int ElementSize(LayoutFieldDefinition field) =>
        field.FieldType switch
        {
            LayoutFieldType.Boolean or LayoutFieldType.SByte or LayoutFieldType.Byte => 1,
            LayoutFieldType.Int16 or LayoutFieldType.UInt16 => 2,
            LayoutFieldType.Int32 or LayoutFieldType.UInt32 or LayoutFieldType.Float => 4,
            LayoutFieldType.Int64 or LayoutFieldType.UInt64 or LayoutFieldType.Double or LayoutFieldType.DateTime => 8,
            LayoutFieldType.String or LayoutFieldType.ByteString => field.FixedLength!.Value,
            _ => throw new ArgumentException($"未対応のフィールド型です: {field.FieldType}", nameof(field)),
        };

    private static int ElementAlignment(LayoutFieldDefinition field) =>
        field.FieldType is LayoutFieldType.String or LayoutFieldType.ByteString
            ? 1
            : ElementSize(field);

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

    private object DecodeField(FieldSlot slot, ReadOnlySpan<byte> memory)
    {
        if (slot.ElementCount == 0)
        {
            return Array.Empty<object>();
        }

        if (slot.ElementCount == 1)
        {
            return DecodeElement(slot, memory);
        }

        var items = new object[slot.ElementCount];
        for (var i = 0; i < slot.ElementCount; i++)
        {
            items[i] = DecodeElement(slot, memory.Slice(i * slot.ElementSize, slot.ElementSize));
        }

        return items;
    }

    private object DecodeElement(FieldSlot slot, ReadOnlySpan<byte> memory)
    {
        if (slot.Child is { } child)
        {
            var result = child.Decode(memory);
            if (!result.IsSuccessful)
            {
                throw new FormatException(result.Error ?? "ネスト構造体のデコードに失敗しました");
            }

            return result.Value!;
        }

        var field = slot.Field;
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
            _ => throw new ArgumentException($"未対応のフィールド型です: {field.FieldType}", nameof(memory)),
        };
    }

    private void EncodeField(FieldSlot slot, object? value, Span<byte> memory)
    {
        if (slot.ElementCount == 0)
        {
            if (value is not null and not System.Array { Length: 0 })
            {
                throw new ArgumentException(
                    $"フィールド '{slot.Field.Name}' は長さ 0 の配列のみ受け付けます。",
                    nameof(value));
            }

            return;
        }

        if (slot.ElementCount == 1)
        {
            EncodeElement(slot, value, memory);
            return;
        }

        if (value is not System.Array array || array.Length != slot.ElementCount)
        {
            throw new ArgumentException(
                $"フィールド '{slot.Field.Name}' は長さ {slot.ElementCount} の配列が必要です（実際: {value?.GetType().Name ?? "null"}）。",
                nameof(value));
        }

        // 多次元配列は row-major（行優先）でフラットに並ぶ（foreach の列挙順が row-major）。
        var elementIndex = 0;
        foreach (var item in array)
        {
            EncodeElement(slot, item, memory.Slice(elementIndex * slot.ElementSize, slot.ElementSize));
            elementIndex++;
        }
    }

    private void EncodeElement(FieldSlot slot, object? value, Span<byte> memory)
    {
        if (slot.Child is { } child)
        {
            child.Encode(value, memory);
            return;
        }

        EncodeScalarOrVariable(slot.Field, value, memory);
    }

    private void EncodeScalarOrVariable(LayoutFieldDefinition field, object? value, Span<byte> memory)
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

    private readonly record struct FieldSlot(
        int Index,
        LayoutFieldDefinition Field,
        int Offset,
        int Length,
        int ElementSize,
        int ElementCount,
        BinaryLayout? Child);
}
