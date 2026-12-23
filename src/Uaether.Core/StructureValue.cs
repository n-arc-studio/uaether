using System.Collections;

namespace Uaether.Core;

/// <summary>
/// 構造体の実行時値（→ DESIGN.md §4.5）。
/// フィールドは宣言順に保持され、名前または添字でアクセスする。
/// <see cref="IBinaryLayout"/> のエンコード / デコードの往復対象になる。
/// </summary>
public sealed class StructureValue : IEnumerable<KeyValuePair<string, object?>>, IEquatable<StructureValue>
{
    private readonly string[] _names;
    private readonly object?[] _values;

    /// <summary>
    /// フィールド名列から値を生成する（全値は <see langword="null"/>）。
    /// </summary>
    /// <param name="fieldNames">宣言順のフィールド名。重複・空は不可。</param>
    /// <exception cref="ArgumentException">フィールド名が空、または重複している。</exception>
    public StructureValue(IReadOnlyList<string> fieldNames)
    {
        ArgumentNullException.ThrowIfNull(fieldNames);

        _names = new string[fieldNames.Count];
        _values = new object?[fieldNames.Count];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < fieldNames.Count; i++)
        {
            var name = fieldNames[i];
            ArgumentException.ThrowIfNullOrEmpty(name);
            if (!seen.Add(name))
            {
                throw new ArgumentException($"フィールド名 '{name}' が重複しています。", nameof(fieldNames));
            }

            _names[i] = name;
        }
    }

    /// <summary>宣言順のフィールド名。</summary>
    public IReadOnlyList<string> FieldNames => _names;

    /// <summary>フィールド数。</summary>
    public int Count => _names.Length;

    /// <summary>指定添字のフィールドの値。</summary>
    /// <param name="index">宣言順の添字。</param>
    /// <exception cref="ArgumentOutOfRangeException">添字が範囲外。</exception>
    public object? this[int index]
    {
        get => _values[index];
        set => _values[index] = value;
    }

    /// <summary>指定名前のフィールドの値。</summary>
    /// <param name="name">フィールド名（大文字小文字区別）。</param>
    /// <exception cref="KeyNotFoundException">指定名前のフィールドがない。</exception>
    public object? this[string name]
    {
        get => _values[IndexOf(name)];
        set => _values[IndexOf(name)] = value;
    }

    /// <summary>指定名前のフィールドの値を取得する。</summary>
    /// <param name="name">フィールド名（大文字小文字区別）。</param>
    /// <param name="value">取得できた値。失敗時は <see langword="null"/>。</param>
    /// <returns>取得できたか。</returns>
    public bool TryGetValue(string name, out object? value)
    {
        var index = TryIndexOf(name);
        if (index < 0)
        {
            value = null;
            return false;
        }

        value = _values[index];
        return true;
    }

    /// <summary>指定名前のフィールドの添字を取得する。</summary>
    /// <param name="name">フィールド名（大文字小文字区別）。</param>
    /// <returns>宣言順の添字。</returns>
    /// <exception cref="KeyNotFoundException">指定名前のフィールドがない。</exception>
    public int IndexOf(string name)
    {
        var index = TryIndexOf(name);
        if (index < 0)
        {
            throw new KeyNotFoundException($"フィールド '{name}' が存在しません。");
        }

        return index;
    }

    /// <inheritdoc />
    public IEnumerator<KeyValuePair<string, object?>> GetEnumerator()
    {
        for (var i = 0; i < _names.Length; i++)
        {
            yield return new KeyValuePair<string, object?>(_names[i], _values[i]);
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <inheritdoc />
    public bool Equals(StructureValue? other)
    {
        if (other is null)
        {
            return false;
        }

        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (_names.Length != other._names.Length)
        {
            return false;
        }

        for (var i = 0; i < _names.Length; i++)
        {
            if (!string.Equals(_names[i], other._names[i], StringComparison.Ordinal)
                || !ValueEquals(_values[i], other._values[i]))
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as StructureValue);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var name in _names)
        {
            hash.Add(name, StringComparer.Ordinal);
        }

        foreach (var value in _values)
        {
            hash.Add(ValueHashCode(value));
        }

        return hash.ToHashCode();
    }

    private int TryIndexOf(string name) => Array.FindIndex(_names, n => string.Equals(n, name, StringComparison.Ordinal));

    private static bool ValueEquals(object? left, object? right)
    {
        if (left is null || right is null)
        {
            return left is null && right is null;
        }

        if (left is StructureValue leftStructure && right is StructureValue rightStructure)
        {
            return leftStructure.Equals(rightStructure);
        }

        if (left is Array leftArray && right is Array rightArray)
        {
            if (leftArray.Length != rightArray.Length)
            {
                return false;
            }

            for (var i = 0; i < leftArray.Length; i++)
            {
                if (!ValueEquals(leftArray.GetValue(i), rightArray.GetValue(i)))
                {
                    return false;
                }
            }

            return true;
        }

        return left.Equals(right);
    }

    private static int ValueHashCode(object? value)
    {
        return value switch
        {
            null => 0,
            StructureValue structure => structure.GetHashCode(),
            Array array => CollectionHashCode(array),
            _ => value.GetHashCode(),
        };
    }

    private static int CollectionHashCode(Array array)
    {
        var hash = new HashCode();
        foreach (var element in array)
        {
            hash.Add(ValueHashCode(element));
        }

        return hash.ToHashCode();
    }
}
