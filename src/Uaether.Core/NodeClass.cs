namespace Uaether.Core;

// CA1720: Object は BCL の型名と衝突するが、UA Part 3 の標準識別子
// （NodeClass.Object）であり、改名すると §4.1「UA にない属性・概念を発明しない」
// の逆側（標準からの逸脱）になるため抑制する。
#pragma warning disable CA1720

/// <summary>
/// ノードクラス（→ UA Part 3 / DESIGN.md §4.1）。
/// UA 標準の 7 種のみ。uaether 固有のノードクラスは発明しない。
/// </summary>
public enum NodeClass : byte
{
    /// <summary>未指定（抽象ノード）。</summary>
    Unspecified = 0,

    /// <summary>Object。</summary>
    Object = 1,

    /// <summary>Variable。</summary>
    Variable = 2,

    /// <summary>Method。</summary>
    Method = 3,

    /// <summary>ObjectType。</summary>
    ObjectType = 4,

    /// <summary>VariableType。</summary>
    VariableType = 5,

    /// <summary>DataType。</summary>
    DataType = 6,

    /// <summary>ReferenceType。</summary>
    ReferenceType = 7,
}

#pragma warning restore CA1720
