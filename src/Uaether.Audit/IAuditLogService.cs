namespace Uaether.Audit;

/// <summary>
/// 監査ログの記録・検索ファサード（→ DESIGN.md §8.4.7 / §9.3）。
/// タイムスタンプ（UTC）付与と秘匿値マスキングを担う。
/// </summary>
public interface IAuditLogService
{
    /// <summary>監査イベントを記録する。</summary>
    /// <param name="entry">記録依頼。</param>
    /// <param name="cancellationToken">取り消し。</param>
    Task LogAsync(AuditEntry entry, CancellationToken cancellationToken = default);

    /// <summary>
    /// 監査イベントを同期的に記録する。
    /// OPC UA SDK の同期コールバック（<c>IAuditEventServer.ReportAuditEvent</c>）専用。
    /// </summary>
    /// <param name="entry">記録依頼。</param>
    void Log(AuditEntry entry);

    /// <summary>監査ログを検索する（新しい順）。</summary>
    /// <param name="query">検索条件。</param>
    /// <param name="cancellationToken">取り消し。</param>
    /// <returns>一致レコード。</returns>
    Task<IReadOnlyList<AuditRecord>> QueryAsync(AuditQuery query, CancellationToken cancellationToken = default);

    /// <summary>ハッシュチェーンを検証する。</summary>
    /// <param name="fromId">検証開始 ID（含む）。</param>
    /// <param name="toId">検証終了 ID（含む）。</param>
    /// <param name="cancellationToken">取り消し。</param>
    /// <returns>検証結果。</returns>
    Task<AuditChainResult> VerifyChainAsync(long fromId, long toId, CancellationToken cancellationToken = default);
}
