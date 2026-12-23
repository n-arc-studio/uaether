using Uaether.Core;

namespace Uaether.AddressSpace;

/// <summary>
/// <see cref="StructureLayoutCompiler"/> のコンパイル結果。
/// 失敗時は <see cref="Diagnostics"/> にエラーを列挙する（暗黙に黙らない、→ DESIGN.md §4.5.2）。
/// </summary>
public sealed record StructureLayoutCompileResult
{
    /// <summary>コンパイル成功。</summary>
    public required bool IsSuccessful { get; init; }

    /// <summary>
    /// 解決されたレイアウト定義。具名配列型（<c>BaseType</c> + <c>ValueRank</c>、→ §4.5.1）
    /// のときは要素型の定義になる。失敗時は <see langword="null"/>。
    /// </summary>
    public StructureLayoutDefinition? Definition { get; init; }

    /// <summary>
    /// 型自体が配列かの要素数。-1 = 配列でない、0 = 可変長、1 以上 = 固定長。
    /// フィールドの配列長は <see cref="LayoutFieldDefinition.ArrayLength"/> 側にある。
    /// </summary>
    public int ArrayLength { get; init; } = -1;

    /// <summary>診断（失敗時は 1 件以上）。</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; init; } = [];

    internal static StructureLayoutCompileResult Ok(StructureLayoutDefinition definition, int arrayLength) =>
        new() { IsSuccessful = true, Definition = definition, ArrayLength = arrayLength };

    internal static StructureLayoutCompileResult Fail(IReadOnlyList<Diagnostic> diagnostics) =>
        new() { IsSuccessful = false, Diagnostics = diagnostics };
}

/// <summary>
/// コンパイルオプション。デバイス側の設定（<c>DriverMapping</c> の <c>ByteOrder</c> /
/// <c>Packing</c> 属性等）から渡す（→ DESIGN.md §4.5.4）。
/// </summary>
public sealed record StructureLayoutCompilerOptions
{
    /// <summary>エンディアン（デバイスブロック全体に適用）。</summary>
    public ByteOrder ByteOrder { get; init; } = ByteOrder.LittleEndian;

    /// <summary>メンバアライメント。</summary>
    public LayoutPacking Packing { get; init; } = LayoutPacking.None;

    /// <summary>
    /// <c>String</c> / <c>ByteString</c> フィールドの固定長（バイト、既定 1024、→ §4.5.6「文字列長」）。
    /// デバイスレイアウトは固定サイズが必要なため、宣言に長さがない場合はこの値を使う。
    /// </summary>
    public int StringFixedLength { get; init; } = 1024;

    /// <summary>ガードレール（深さ・フィールド数、→ §4.5.2）。</summary>
    public BinaryLayoutLimits Limits { get; init; } = BinaryLayoutLimits.Default;
}

/// <summary>
/// 宣言層（<see cref="StructureTypeDeclaration"/> + <see cref="AddressSpaceModel"/>）を
/// 実行可能な <see cref="StructureLayoutDefinition"/> へ解決するコンパイラ
/// （→ DESIGN.md §4.5.1 / §4.5.4 / Issue #44）。
/// </summary>
public static class StructureLayoutCompiler
{
    // UA 標準型名 → レイアウト型。デバイス固定長レイアウトで表現できるものだけ。
    private static readonly Dictionary<string, LayoutFieldType> ScalarTypeMap = new(StringComparer.Ordinal)
    {
        ["Boolean"] = LayoutFieldType.Boolean,
        ["SByte"] = LayoutFieldType.SByte,
        ["Byte"] = LayoutFieldType.Byte,
        ["Int16"] = LayoutFieldType.Int16,
        ["UInt16"] = LayoutFieldType.UInt16,
        ["Int32"] = LayoutFieldType.Int32,
        ["UInt32"] = LayoutFieldType.UInt32,
        ["Int64"] = LayoutFieldType.Int64,
        ["UInt64"] = LayoutFieldType.UInt64,
        ["Float"] = LayoutFieldType.Float,
        ["Double"] = LayoutFieldType.Double,
        ["DateTime"] = LayoutFieldType.DateTime,
        ["String"] = LayoutFieldType.String,
        ["ByteString"] = LayoutFieldType.ByteString,
        // UA 派生型・型別名（→ UA Part 3 8.2）
        ["TwoByte"] = LayoutFieldType.UInt16,
        ["FourByte"] = LayoutFieldType.UInt32,
        ["EightByte"] = LayoutFieldType.UInt64,
        ["Short"] = LayoutFieldType.Int16,
        ["Long"] = LayoutFieldType.Int64,
        ["Duration"] = LayoutFieldType.Double,
        ["UtcTime"] = LayoutFieldType.DateTime,
    };

    /// <summary>
    /// 型名をレイアウト定義へコンパイルする。
    /// </summary>
    /// <param name="model">型解決に使うアドレス空間モデル。</param>
    /// <param name="typeName">構造体型名（<c>uaether:RecipeType</c> のような名前空間接頭辞は除去する）。</param>
    /// <param name="options">コンパイルオプション。既定は LittleEndian / Packing None / 文字列 1024 バイト。</param>
    /// <returns>
    /// 成功時は定義と配列情報。具名配列型（<c>BaseType</c> + <c>ValueRank≥1</c>、フィールドなし）は
    /// 要素型の定義と配列長を返す。失敗時は診断に理由を列挙する。
    /// </returns>
    public static StructureLayoutCompileResult Compile(
        AddressSpaceModel model,
        string typeName,
        StructureLayoutCompilerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentException.ThrowIfNullOrWhiteSpace(typeName);
        options ??= new StructureLayoutCompilerOptions();

        var diagnostics = new List<Diagnostic>();
        var definition = ResolveType(
            model,
            StripNamespace(typeName),
            options,
            diagnostics,
            new HashSet<string>(StringComparer.Ordinal),
            depth: 1,
            out var arrayLength);

        return definition is null || diagnostics.Count > 0
            ? StructureLayoutCompileResult.Fail(diagnostics)
            : StructureLayoutCompileResult.Ok(definition, arrayLength);
    }

    /// <summary>
    /// <c>DriverMapping</c> の <c>ByteOrder</c> 文字列を <see cref="Uaether.Core.ByteOrder"/> へ対応付ける。
    /// <c>Mixed</c>（三菱 MC の 16bit ペア等）は <see cref="ByteOrder.LittleEndianWordSwapped"/>（→ §4.5.4）。
    /// </summary>
    /// <param name="value">属性値。<see langword="null"/>・未知値は false。</param>
    /// <param name="byteOrder">変換結果。</param>
    /// <returns>変換できたか。</returns>
    public static bool TryParseByteOrder(string? value, out ByteOrder byteOrder)
    {
        switch (value)
        {
            case "LittleEndian":
                byteOrder = ByteOrder.LittleEndian;
                return true;
            case "BigEndian":
                byteOrder = ByteOrder.BigEndian;
                return true;
            case "LittleEndianWordSwapped":
                byteOrder = ByteOrder.LittleEndianWordSwapped;
                return true;
            case "BigEndianWordSwapped":
                byteOrder = ByteOrder.BigEndianWordSwapped;
                return true;
            case "Mixed":
                byteOrder = ByteOrder.LittleEndianWordSwapped;
                return true;
            default:
                byteOrder = default;
                return false;
        }
    }

    /// <summary>
    /// <c>DriverMapping</c> の <c>Packing</c> 文字列を <see cref="LayoutPacking"/> へ対応付ける。
    /// <c>Packed</c> は <see cref="LayoutPacking.None"/> 相当（→ §4.5.4）。
    /// </summary>
    /// <param name="value">属性値。<see langword="null"/>・未知値は false。</param>
    /// <param name="packing">変換結果。</param>
    /// <returns>変換できたか。</returns>
    public static bool TryParsePacking(string? value, out LayoutPacking packing)
    {
        switch (value)
        {
            case "None":
            case "Packed":
                packing = LayoutPacking.None;
                return true;
            case "Natural":
                packing = LayoutPacking.Natural;
                return true;
            default:
                packing = default;
                return false;
        }
    }

    /// <summary>名前空間接頭辞（<c>uaether:</c> 等）を除いた型名へ正規化する。</summary>
    private static string StripNamespace(string typeName)
    {
        var colon = typeName.LastIndexOf(':');
        return colon >= 0 ? typeName[(colon + 1)..] : typeName;
    }

    private static StructureLayoutDefinition? ResolveType(
        AddressSpaceModel model,
        string name,
        StructureLayoutCompilerOptions options,
        List<Diagnostic> diagnostics,
        HashSet<string> visiting,
        int depth,
        out int arrayLength)
    {
        arrayLength = -1;
        if (depth > options.Limits.MaxDepth)
        {
            AddError(diagnostics, "STRUCTURE_DEPTH_EXCEEDED",
                $"構造体 {name} の入れ子深さが上限 {options.Limits.MaxDepth} を超過");
            return null;
        }

        if (!visiting.Add(name))
        {
            AddError(diagnostics, "CYCLIC_STRUCTURE_TYPE", $"構造体 {name} に循環参照を検出");
            return null;
        }

        try
        {
            var structure = model.FindStructureType(name);
            if (structure is null)
            {
                AddError(diagnostics, "UNKNOWN_STRUCTURE_TYPE", $"構造体型 {name} が見つからない");
                return null;
            }

            // 具名配列型: フィールドなし + BaseType（要素型参照）+ ValueRank≥1（→ §4.5.1）
            if (structure.Fields.Count == 0)
            {
                if (structure.BaseType is null || structure.ValueRank < 1)
                {
                    AddError(diagnostics, "EMPTY_STRUCTURE_TYPE",
                        $"構造体 {name} はフィールドがなく、具名配列型（BaseType + ValueRank≥1）でもない");
                    return null;
                }

                arrayLength = RankToArrayLength(structure.ValueRank, structure.ArrayDimensions, name, diagnostics);
                if (arrayLength < 0)
                {
                    return null;
                }

                return ResolveType(
                    model, StripNamespace(structure.BaseType), options, diagnostics, visiting, depth + 1, out _);
            }

            if (structure.Fields.Count > options.Limits.MaxFieldsPerStructure)
            {
                AddError(diagnostics, "STRUCTURE_FIELD_COUNT_EXCEEDED",
                    $"構造体 {name} のフィールド数 {structure.Fields.Count} が上限 {options.Limits.MaxFieldsPerStructure} を超過");
                return null;
            }

            var fields = new List<LayoutFieldDefinition>(structure.Fields.Count);
            foreach (var field in structure.Fields)
            {
                var compiled = ResolveField(model, field, options, diagnostics, visiting, depth);
                if (compiled is null)
                {
                    return null;
                }

                fields.Add(compiled);
            }

            return new StructureLayoutDefinition
            {
                Name = name,
                ByteOrder = options.ByteOrder,
                Packing = options.Packing,
                Fields = fields,
            };
        }
        finally
        {
            visiting.Remove(name);
        }
    }

    private static LayoutFieldDefinition? ResolveField(
        AddressSpaceModel model,
        StructureFieldDeclaration field,
        StructureLayoutCompilerOptions options,
        List<Diagnostic> diagnostics,
        HashSet<string> visiting,
        int depth)
    {
        var typeName = StripNamespace(field.DataType);
        StructureLayoutDefinition? nested = null;
        LayoutFieldType fieldType;
        int? fixedLength = null;

        if (model.FindStructureType(typeName) is not null)
        {
            fieldType = LayoutFieldType.Structure;
            nested = ResolveType(model, typeName, options, diagnostics, visiting, depth + 1, out _);
            if (nested is null)
            {
                return null;
            }
        }
        else if (model.FindEnumType(typeName) is not null)
        {
            // UA Binary の列挙ワイヤ形式は Int32（→ UA Part 6）。
            fieldType = LayoutFieldType.Int32;
        }
        else if (ScalarTypeMap.TryGetValue(typeName, out fieldType))
        {
            if (fieldType is LayoutFieldType.String or LayoutFieldType.ByteString)
            {
                fixedLength = options.StringFixedLength;
            }
        }
        else if (UaDataTypeNames.IsKnown(typeName))
        {
            AddError(diagnostics, "UNSUPPORTED_DATA_TYPE",
                $"フィールド {field.Name} の型 {field.DataType} はデバイス固定長レイアウトで表現できない");
            return null;
        }
        else
        {
            AddError(diagnostics, "UNKNOWN_DATA_TYPE",
                $"フィールド {field.Name} の型 {field.DataType} が解決できない");
            return null;
        }

        var arrayLength = RankToArrayLength(field.ValueRank, field.ArrayDimensions, field.Name, diagnostics);
        if (arrayLength < 0)
        {
            return null;
        }

        return new LayoutFieldDefinition
        {
            Name = field.Name,
            FieldType = fieldType,
            FixedLength = fixedLength,
            ArrayLength = arrayLength,
            Nested = nested,
        };
    }

    /// <summary>
    /// <c>ValueRank</c> / <c>ArrayDimensions</c> を配列要素数へ変換する。
    /// 0 = 配列でない、多次元は row-major の次元積、いずれかの次元が 0（または未指定）は可変長 0。
    /// </summary>
    private static int RankToArrayLength(int valueRank, uint[]? arrayDimensions, string target, List<Diagnostic> diagnostics)
    {
        if (valueRank == -2)
        {
            AddError(diagnostics, "VARIANT_RANK_NOT_ALLOWED",
                $"{target} の ValueRank=-2（Variant）はレイアウト解決できない（スクリプト専用、→ §4.5.2）");
            return -1;
        }

        if (valueRank == 0)
        {
            return 1;
        }

        // ValueRank ≥ 1 または -1（不明）。次元未指定は可変長として扱う。
        if (arrayDimensions is null || arrayDimensions.Length == 0)
        {
            return 0;
        }

        long product = 1;
        foreach (var dimension in arrayDimensions)
        {
            if (dimension == 0)
            {
                return 0;
            }

            product *= dimension;
            if (product > int.MaxValue)
            {
                AddError(diagnostics, "ARRAY_DIMENSIONS_OVERFLOW",
                    $"{target} の次元積 {product} が int を超過");
                return -1;
            }
        }

        return (int)product;
    }

    private static void AddError(List<Diagnostic> diagnostics, string code, string message) =>
        diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, code, message, null));
}
