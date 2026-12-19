namespace Uaether.Core;

/// <summary>
/// OPC UA LocalizedText（→ UA Part 3 8.4 / DESIGN.md §12.7.4）。
/// <para>
/// <c>Text</c> と <c>Locale</c> の組。uaether の規則では、翻訳されていない文字列は
/// <c>Locale</c> を空にして保持する（→ §12.7.2「論理 ID 非翻訳」）。
/// </para>
/// </summary>
public readonly struct LocalizedText : IEquatable<LocalizedText>
{
    /// <summary>言語コード（BCP 47。空文字は「翻訳なし」を意味する）。</summary>
    public string Locale { get; }

    /// <summary>表示テキスト。</summary>
    public string Text { get; }

    /// <summary>LocalizedText を作る。</summary>
    public LocalizedText(string text, string locale = "")
    {
        Text = text ?? throw new ArgumentNullException(nameof(text));
        Locale = locale ?? string.Empty;
    }

    /// <summary>
    /// ロケール解決のフォールバック鎖（→ §12.7.2）。
    /// <c>ja-JP</c> → <c>ja</c> → <c>en-US</c> → <c>en</c> → 空（翻訳なし）の順で探す。
    /// </summary>
    /// <param name="candidates">利用可能な LocalizedText の集合。</param>
    /// <param name="requested">要求ロケール（BCP 47）。</param>
    public static LocalizedText Resolve(IEnumerable<LocalizedText> candidates, string requested)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        requested ??= string.Empty;

        var list = candidates as IReadOnlyList<LocalizedText> ?? candidates.ToList();
        if (list.Count == 0)
        {
            return new LocalizedText(string.Empty);
        }

        // 要求ロケール → 言語のみ → en-US → en → 翻訳なし の順
        var chain = BuildFallbackChain(requested);
        foreach (var locale in chain)
        {
            foreach (var candidate in list)
            {
                if (string.Equals(candidate.Locale, locale, StringComparison.OrdinalIgnoreCase))
                {
                    return candidate;
                }
            }
        }

        // どのロケールにも一致しない場合、翻訳なし（空ロケール）を返す
        foreach (var candidate in list)
        {
            if (candidate.Locale.Length == 0)
            {
                return candidate;
            }
        }

        return list[0];
    }

    private static IEnumerable<string> BuildFallbackChain(string requested)
    {
        yield return requested;

        var dash = requested.IndexOf('-');
        if (dash > 0)
        {
            yield return requested[..dash];
        }

        yield return "en-US";
        yield return "en";
        yield return string.Empty;
    }

    /// <inheritdoc />
    public bool Equals(LocalizedText other) => Locale == other.Locale && Text == other.Text;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is LocalizedText other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Locale, Text);

    /// <summary>相等比較。</summary>
    public static bool operator ==(LocalizedText left, LocalizedText right) => left.Equals(right);

    /// <summary>非相等比較。</summary>
    public static bool operator !=(LocalizedText left, LocalizedText right) => !left.Equals(right);

    /// <inheritdoc />
    public override string ToString() => Locale.Length == 0 ? Text : $"{Text} [{Locale}]";
}
