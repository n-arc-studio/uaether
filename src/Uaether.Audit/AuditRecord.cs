namespace Uaether.Audit;

/// <summary>
/// 監査ログの 1 レコード（追記のみ。→ DESIGN.md §9.7 改ざん防止）。
/// </summary>
public sealed record AuditRecord
{
    /// <summary>行 ID（自動採番）。</summary>
    public long Id { get; init; }

    /// <summary>発生日時（UTC）。</summary>
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>操作種別。</summary>
    public required AuditAction Action { get; init; }

    /// <summary>実行者の認証 ID。</summary>
    public string? Actor { get; init; }

    /// <summary>対象（NodeId / DeviceId など）。</summary>
    public string? Target { get; init; }

    /// <summary>変更前の値（マスキング済み）。</summary>
    public string? OldValue { get; init; }

    /// <summary>変更後の値（マスキング済み）。</summary>
    public string? NewValue { get; init; }

    /// <summary>成否。</summary>
    public bool Success { get; init; } = true;

    /// <summary>失敗時のエラーコード。</summary>
    public string? StatusCode { get; init; }

    /// <summary>対象が仮想設備か。</summary>
    public bool? IsVirtualDevice { get; init; }

    /// <summary>要求元 IP。</summary>
    public string? IpAddress { get; init; }

    /// <summary>セッション ID。</summary>
    public string? SessionId { get; init; }

    /// <summary>使用セキュリティポリシー。</summary>
    public string? SecurityPolicy { get; init; }

    /// <summary>追加情報（JSON）。</summary>
    public string? Details { get; init; }

    /// <summary>ハッシュチェーンの直前レコードのハッシュ（チェーン無効時は null）。</summary>
    public string? PrevHash { get; init; }

    /// <summary>本レコードのハッシュ（チェーン無効時は null）。</summary>
    public string? Hash { get; init; }
}
