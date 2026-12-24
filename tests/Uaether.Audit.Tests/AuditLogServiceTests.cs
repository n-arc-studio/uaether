using Uaether.Audit;

namespace Uaether.Audit.Tests;

/// <summary>
/// <see cref="AuditLogService"/> と <see cref="AuditMasking"/> の秘匿値マスキングテスト（→ Issue #3 / §8.4.7）。
/// </summary>
public sealed class AuditLogServiceTests
{
    [Fact]
    public async Task LogAsync_SensitiveTarget_MasksOldAndNewValue()
    {
        var store = new FakeAuditStore();
        var service = new AuditLogService(store);

        await service.LogAsync(new AuditEntry(
            AuditAction.ConfigChange,
            Target: "Uaether:Server:Password",
            Actor: "admin",
            OldValue: "hunter2",
            NewValue: "s3cr3t"));

        var record = Assert.Single(store.Appended);
        Assert.Equal(AuditMasking.Masked, record.OldValue);
        Assert.Equal(AuditMasking.Masked, record.NewValue);
        // Target 自体は秘匿キーワードを含むが、対象識別のため保持する
        Assert.Equal("Uaether:Server:Password", record.Target);
    }

    [Fact]
    public async Task LogAsync_NonSensitiveTarget_KeepsValues()
    {
        var store = new FakeAuditStore();
        var service = new AuditLogService(store);

        await service.LogAsync(new AuditEntry(
            AuditAction.Write,
            Target: "ns=1;i=1001 (Temperature)",
            Actor: "ui",
            OldValue: "20.5",
            NewValue: "21.0"));

        var record = Assert.Single(store.Appended);
        Assert.Equal("20.5", record.OldValue);
        Assert.Equal("21.0", record.NewValue);
    }

    [Fact]
    public async Task LogAsync_DetailsJson_MasksSensitiveKeys()
    {
        var store = new FakeAuditStore();
        var service = new AuditLogService(store);

        await service.LogAsync(new AuditEntry(
            AuditAction.ConfigChange,
            Target: "device:plc1",
            Actor: "grpc",
            Details: """{"host":"10.0.0.1","password":"p@ss","nested":{"token":"abc"}}"""));

        var record = Assert.Single(store.Appended);
        Assert.NotNull(record.Details);
        Assert.Contains(AuditMasking.Masked, record.Details);
        Assert.DoesNotContain("p@ss", record.Details);
        Assert.DoesNotContain("\"abc\"", record.Details);
        // 非秘匿キーは保持
        Assert.Contains("10.0.0.1", record.Details);
    }

    [Fact]
    public void Log_Synchronous_AppendsRecord()
    {
        var store = new FakeAuditStore();
        var service = new AuditLogService(store);

        service.Log(new AuditEntry(AuditAction.Call, Target: "ns=1;i=5100 (Start)", Actor: "opc"));

        var record = Assert.Single(store.Appended);
        Assert.Equal(AuditAction.Call, record.Action);
        Assert.Equal("opc", record.Actor);
    }

    [Fact]
    public void IsSensitive_MatchesKeywordsCaseInsensitive()
    {
        Assert.True(AuditMasking.IsSensitive("MyPassword"));
        Assert.True(AuditMasking.IsSensitive("API_KEY"));
        Assert.True(AuditMasking.IsSensitive("client_secret"));
        Assert.False(AuditMasking.IsSensitive("Temperature"));
        Assert.False(AuditMasking.IsSensitive(null));
    }

    [Fact]
    public void MaskJson_UnparseableJson_ReturnsOriginal()
    {
        const string notJson = "not json at all";
        Assert.Equal(notJson, AuditMasking.MaskJson(notJson));
    }

    /// <summary>追記レコードを保持するのみテスト用ストア。</summary>
    private sealed class FakeAuditStore : IAuditStore
    {
        /// <summary>追記されたレコード。</summary>
        public List<AuditRecord> Appended { get; } = [];

        /// <inheritdoc />
        public Task<long> AppendAsync(AuditRecord record, CancellationToken cancellationToken = default)
        {
            Appended.Add(record);
            return Task.FromResult((long)Appended.Count);
        }

        /// <inheritdoc />
        public Task<IReadOnlyList<AuditRecord>> QueryAsync(AuditQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AuditRecord>>(Appended.AsEnumerable().Reverse().ToList());

        /// <inheritdoc />
        public Task<AuditChainResult> VerifyChainAsync(long fromId, long toId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AuditChainResult(true, null, 0));

        /// <inheritdoc />
        public Task<int> PurgeAsync(DateTimeOffset olderThan, CancellationToken cancellationToken = default) =>
            Task.FromResult(0);
    }
}
