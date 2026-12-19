using System.Globalization;

namespace Uaether.Core;

/// <summary>
/// OPC UA QualifiedName（→ UA Part 3 8.3）。
/// <c>ns:BrowseName</c> 形式。名前空間インデックスはサーバーごとに解決される（→ §4.7.3）。
/// </summary>
public readonly struct QualifiedName : IEquatable<QualifiedName>, IComparable<QualifiedName>
{
    /// <summary>名前空間インデックス。</summary>
    public uint NamespaceIndex { get; }

    /// <summary>名前。空文字は不允许（BrowseName は必須、→ §4.1.3）。</summary>
    public string Name { get; }

    /// <summary>QualifiedName を作る。</summary>
    public QualifiedName(string name, uint namespaceIndex = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
        NamespaceIndex = namespaceIndex;
    }

    /// <summary><c>1:Line01</c> / <c>Line01</c>（ns=0）を解析する。</summary>
    public static QualifiedName Parse(string text)
    {
        if (!TryParse(text, out var name))
        {
            throw new FormatException($"QualifiedName として不正な文字列です: '{text}'");
        }

        return name;
    }

    /// <summary><see cref="Parse(string)"/> の非例外版。</summary>
    public static bool TryParse(string? text, out QualifiedName name)
    {
        name = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var span = text.AsSpan().Trim();
        var colon = span.IndexOf(':');
        if (colon < 0)
        {
            name = new QualifiedName(span.ToString());
            return true;
        }

        var nsPart = span[..colon];
        var namePart = span[(colon + 1)..];
        if (namePart.IsEmpty || !uint.TryParse(nsPart, NumberStyles.None, CultureInfo.InvariantCulture, out var ns))
        {
            return false;
        }

        name = new QualifiedName(namePart.ToString(), ns);
        return true;
    }

    /// <summary><c>1:Line01</c> のような標準文字列表現。ns=0 は <c>Line01</c>。</summary>
    public override string ToString() =>
        NamespaceIndex == 0
            ? Name
            : $"{NamespaceIndex.ToString(CultureInfo.InvariantCulture)}:{Name}";

    /// <inheritdoc />
    public bool Equals(QualifiedName other) =>
        NamespaceIndex == other.NamespaceIndex && Name == other.Name;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is QualifiedName other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(NamespaceIndex, Name);

    /// <summary>相等比較。</summary>
    public static bool operator ==(QualifiedName left, QualifiedName right) => left.Equals(right);

    /// <summary>非相等比較。</summary>
    public static bool operator !=(QualifiedName left, QualifiedName right) => !left.Equals(right);

    /// <inheritdoc />
    public int CompareTo(QualifiedName other)
    {
        var result = NamespaceIndex.CompareTo(other.NamespaceIndex);
        return result != 0 ? result : string.CompareOrdinal(Name, other.Name);
    }

    /// <summary>比較演算子。</summary>
    public static bool operator <(QualifiedName left, QualifiedName right) => left.CompareTo(right) < 0;

    /// <summary>比較演算子。</summary>
    public static bool operator <=(QualifiedName left, QualifiedName right) => left.CompareTo(right) <= 0;

    /// <summary>比較演算子。</summary>
    public static bool operator >(QualifiedName left, QualifiedName right) => left.CompareTo(right) > 0;

    /// <summary>比較演算子。</summary>
    public static bool operator >=(QualifiedName left, QualifiedName right) => left.CompareTo(right) >= 0;
}
