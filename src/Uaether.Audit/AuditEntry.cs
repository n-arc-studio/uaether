namespace Uaether.Audit;

/// <summary>
/// 監査ログへの記録依頼（→ DESIGN.md §9.3 の項目）。
/// <see cref="AuditLogService"/> がタイムスタンプ（UTC）と秘匿値マスキングを付与する。
/// </summary>
/// <param name="Action">操作種別。</param>
/// <param name="Target">対象（NodeId / DeviceId など）。</param>
/// <param name="Actor">実行者の認証 ID。</param>
/// <param name="OldValue">変更前の値（マスキングされることがある）。</param>
/// <param name="NewValue">変更後の値（マスキングされることがある）。</param>
/// <param name="Success">成否。</param>
/// <param name="StatusCode">失敗時のエラーコード。</param>
/// <param name="Details">追加情報（JSON 文字列。秘匿キーはマスキング）。</param>
/// <param name="IsVirtualDevice">対象が仮想設備か（→ §9.1 区別）。</param>
/// <param name="IpAddress">要求元 IP。</param>
/// <param name="SessionId">セッション ID。</param>
/// <param name="SecurityPolicy">使用セキュリティポリシー。</param>
public sealed record AuditEntry(
    AuditAction Action,
    string? Target = null,
    string? Actor = null,
    string? OldValue = null,
    string? NewValue = null,
    bool Success = true,
    string? StatusCode = null,
    string? Details = null,
    bool? IsVirtualDevice = null,
    string? IpAddress = null,
    string? SessionId = null,
    string? SecurityPolicy = null);
