namespace Uaether.AddressSpace;

/// <summary>
/// 構造体型宣言（→ DESIGN.md §4.5.1 / uaether-sugar.xsd <c>StructureType</c>）。
/// BaseType は継承ではなく要素型参照（配列型に名前を付ける用途）。
/// </summary>
public sealed record StructureTypeDeclaration
{
    /// <summary>型名。</summary>
    public required string Name { get; init; }

    /// <summary>基底型名。</summary>
    public string? BaseType { get; init; }

    /// <summary>ValueRank。</summary>
    public int ValueRank { get; init; }

    /// <summary>配列次元。</summary>
    public uint[]? ArrayDimensions { get; init; }

    /// <summary>既定エンコーディング。</summary>
    public string DefaultEncoding { get; init; } = "Binary";

    /// <summary>バージョン。</summary>
    public string? Version { get; init; }

    /// <summary>フィールド列。</summary>
    public IReadOnlyList<StructureFieldDeclaration> Fields { get; init; } = [];
}

/// <summary>構造体の 1 フィールド（→ uaether-sugar.xsd <c>FieldType</c>）。</summary>
public sealed record StructureFieldDeclaration(
    string Name,
    string DataType,
    int ValueRank = 0,
    uint[]? ArrayDimensions = null,
    string? Description = null);

/// <summary>
/// 列挙型宣言（→ uaether-sugar.xsd <c>EnumType</c>）。
/// </summary>
public sealed record EnumTypeDeclaration
{
    /// <summary>型名。</summary>
    public required string Name { get; init; }

    /// <summary>フィールド列。</summary>
    public IReadOnlyList<EnumFieldDeclaration> Fields { get; init; } = [];
}

/// <summary>列挙型の 1 フィールド。</summary>
/// <param name="Name">フィールド名。</param>
/// <param name="Value">値。</param>
/// <param name="DisplayName">表示名。</param>
public sealed record EnumFieldDeclaration(string Name, long Value, string? DisplayName = null);
