namespace Uaether.Audit;

/// <summary>監査ログの検索条件（→ DESIGN.md §8.4.7 / §9.3）。</summary>
public sealed record AuditQuery
{
    /// <summary>この日時以降。</summary>
    public DateTimeOffset? From { get; init; }

    /// <summary>この日時以前。</summary>
    public DateTimeOffset? To { get; init; }

    /// <summary>実行者の完全一致。</summary>
    public string? Actor { get; init; }

    /// <summary>操作種別。</summary>
    public AuditAction? Action { get; init; }

    /// <summary>対象に部分一致（大文字小文字区別なし）。</summary>
    public string? TargetContains { get; init; }

    /// <summary>成否。</summary>
    public bool? Success { get; init; }

    /// <summary>取得件数上限。</summary>
    public int Limit { get; init; } = 200;

    /// <summary>この ID より古いレコードから取得（ページング用カーソル）。</summary>
    public long? BeforeId { get; init; }
}
