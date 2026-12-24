namespace Uaether.Audit;

/// <summary>
/// <see cref="IAuditStore"/> に委譲する監査ログサービス。
/// 記録時に UTC タイムスタンプを付与し、秘匿値をマスキングする（→ DESIGN.md §8.4.7）。
/// </summary>
public sealed class AuditLogService : IAuditLogService
{
    /// <summary>監査ログサービスを作成する。</summary>
    /// <param name="store">永続化ストア。</param>
    public AuditLogService(IAuditStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        Store = store;
    }

    /// <summary>委譲先ストア。</summary>
    public IAuditStore Store { get; }

    /// <inheritdoc />
    public async Task LogAsync(AuditEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        await Store.AppendAsync(BuildRecord(entry), cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void Log(AuditEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        Store.AppendAsync(BuildRecord(entry)).GetAwaiter().GetResult();
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<AuditRecord>> QueryAsync(AuditQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        return Store.QueryAsync(query, cancellationToken);
    }

    /// <inheritdoc />
    public Task<AuditChainResult> VerifyChainAsync(long fromId, long toId, CancellationToken cancellationToken = default) =>
        Store.VerifyChainAsync(fromId, toId, cancellationToken);

    private static AuditRecord BuildRecord(AuditEntry entry)
    {
        var sensitive = AuditMasking.IsSensitive(entry.Target);
        return new AuditRecord
        {
            Timestamp = DateTimeOffset.UtcNow,
            Action = entry.Action,
            Actor = entry.Actor,
            Target = entry.Target,
            OldValue = sensitive ? AuditMasking.Mask(entry.OldValue) : entry.OldValue,
            NewValue = sensitive ? AuditMasking.Mask(entry.NewValue) : entry.NewValue,
            Success = entry.Success,
            StatusCode = entry.StatusCode,
            IsVirtualDevice = entry.IsVirtualDevice,
            IpAddress = entry.IpAddress,
            SessionId = entry.SessionId,
            SecurityPolicy = entry.SecurityPolicy,
            Details = AuditMasking.MaskJson(entry.Details),
        };
    }
}
