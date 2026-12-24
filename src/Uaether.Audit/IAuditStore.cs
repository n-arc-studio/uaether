namespace Uaether.Audit;

/// <summary>
/// 監査ログの永続化ストア（→ DESIGN.md §8.4.7）。
/// 書き込みは追記のみ。UPDATE に相当する API は持たない。
/// </summary>
public interface IAuditStore
{
    /// <summary>レコードを追記する。</summary>
    /// <param name="record">追記するレコード（<see cref="AuditRecord.Id"/> は無視）。</param>
    /// <param name="cancellationToken">取り消し。</param>
    /// <returns>採番された行 ID。</returns>
    Task<long> AppendAsync(AuditRecord record, CancellationToken cancellationToken = default);

    /// <summary>条件に一致するレコードを新しい順に取得する。</summary>
    /// <param name="query">検索条件。</param>
    /// <param name="cancellationToken">取り消し。</param>
    /// <returns>一致レコード（新しい順）。</returns>
    Task<IReadOnlyList<AuditRecord>> QueryAsync(AuditQuery query, CancellationToken cancellationToken = default);

    /// <summary>ハッシュチェーンを検証する（→ §8.4.7 改ざん検知）。</summary>
    /// <param name="fromId">検証開始 ID（含む）。</param>
    /// <param name="toId">検証終了 ID（含む）。</param>
    /// <param name="cancellationToken">取り消し。</param>
    /// <returns>検証結果。</returns>
    Task<AuditChainResult> VerifyChainAsync(long fromId, long toId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 保持期間超過レコードを削除する（ローテーション用）。
    /// 規制上削除してはならない種別（Write / ConfigChange / Call / Login 系）は対象外（→ §9.7）。
    /// </summary>
    /// <param name="olderThan">この日時より古いレコードを削除。</param>
    /// <param name="cancellationToken">取り消し。</param>
    /// <returns>削除件数。</returns>
    Task<int> PurgeAsync(DateTimeOffset olderThan, CancellationToken cancellationToken = default);
}
