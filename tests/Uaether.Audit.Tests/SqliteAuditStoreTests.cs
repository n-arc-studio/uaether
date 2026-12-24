using Microsoft.Data.Sqlite;
using Uaether.Audit;

namespace Uaether.Audit.Tests;

/// <summary>
/// <see cref="SqliteAuditStore"/> の永続化・検索・ハッシュチェーン・Purge テスト（→ Issue #3 / §9.3 / §9.7）。
/// </summary>
public sealed class SqliteAuditStoreTests
{
    [Fact]
    public async Task AppendAsync_ReturnsIncrementingIds()
    {
        using var db = new TempAuditDb();
        using var store = db.NewStore(enableHashChain: false);

        var first = await store.AppendAsync(NewRecord(AuditAction.Read));
        var second = await store.AppendAsync(NewRecord(AuditAction.Write));
        var third = await store.AppendAsync(NewRecord(AuditAction.Call));

        Assert.Equal(1, first);
        Assert.Equal(2, second);
        Assert.Equal(3, third);
    }

    [Fact]
    public async Task QueryAsync_FiltersByAction()
    {
        using var db = new TempAuditDb();
        using var store = db.NewStore(enableHashChain: false);
        await store.AppendAsync(NewRecord(AuditAction.Read));
        await store.AppendAsync(NewRecord(AuditAction.Write));
        await store.AppendAsync(NewRecord(AuditAction.Write));

        var writes = await store.QueryAsync(new AuditQuery { Action = AuditAction.Write });

        Assert.Equal(2, writes.Count);
        Assert.All(writes, record => Assert.Equal(AuditAction.Write, record.Action));
    }

    [Fact]
    public async Task QueryAsync_FiltersByTimeRange()
    {
        using var db = new TempAuditDb();
        using var store = db.NewStore(enableHashChain: false);
        var now = DateTimeOffset.UtcNow;
        await store.AppendAsync(NewRecord(AuditAction.Read) with { Timestamp = now.AddHours(-3) });
        await store.AppendAsync(NewRecord(AuditAction.Read) with { Timestamp = now.AddHours(-1) });
        await store.AppendAsync(NewRecord(AuditAction.Read) with { Timestamp = now.AddMinutes(-5) });

        var recent = await store.QueryAsync(new AuditQuery { From = now.AddHours(-2) });

        Assert.Equal(2, recent.Count);
        Assert.All(recent, record => Assert.True(record.Timestamp >= now.AddHours(-2)));
    }

    [Fact]
    public async Task QueryAsync_TargetContains_MatchesSubstringCaseInsensitive()
    {
        using var db = new TempAuditDb();
        using var store = db.NewStore(enableHashChain: false);
        await store.AppendAsync(NewRecord(AuditAction.Write) with { Target = "ns=1;i=1001 (Temperature)" });
        await store.AppendAsync(NewRecord(AuditAction.Write) with { Target = "ns=1;i=1002 (Pressure)" });

        var matches = await store.QueryAsync(new AuditQuery { TargetContains = "temper" });

        Assert.Single(matches);
        Assert.Contains("Temperature", matches[0].Target);
    }

    [Fact]
    public async Task QueryAsync_ReturnsNewestFirst()
    {
        using var db = new TempAuditDb();
        using var store = db.NewStore(enableHashChain: false);
        await store.AppendAsync(NewRecord(AuditAction.Read) with { Target = "first" });
        await store.AppendAsync(NewRecord(AuditAction.Read) with { Target = "second" });
        await store.AppendAsync(NewRecord(AuditAction.Read) with { Target = "third" });

        var records = await store.QueryAsync(new AuditQuery { Limit = 2 });

        Assert.Equal(2, records.Count);
        Assert.Equal("third", records[0].Target);
        Assert.Equal("second", records[1].Target);
    }

    [Fact]
    public async Task VerifyChainAsync_Enabled_AllValid()
    {
        using var db = new TempAuditDb();
        using var store = db.NewStore(enableHashChain: true);
        for (var i = 0; i < 5; i++)
        {
            await store.AppendAsync(NewRecord(AuditAction.Write) with { NewValue = i.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        }

        var result = await store.VerifyChainAsync(1, 5);

        Assert.True(result.IsValid);
        Assert.Null(result.FirstBrokenId);
        Assert.Equal(5, result.CheckedCount);
    }

    [Fact]
    public async Task VerifyChainAsync_TamperedRow_FailsAtThatRow()
    {
        using var db = new TempAuditDb();
        using var store = db.NewStore(enableHashChain: true);
        await store.AppendAsync(NewRecord(AuditAction.Write) with { NewValue = "100" });
        await store.AppendAsync(NewRecord(AuditAction.Write) with { NewValue = "200" });
        await store.AppendAsync(NewRecord(AuditAction.Write) with { NewValue = "300" });

        // 2 行目を直接 UPDATE で改ざん（ストアの UPDATE API は存在しない）
        using (var connection = new SqliteConnection(db.ConnectionString))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE audit_log SET new_value = '999' WHERE id = 2";
            command.ExecuteNonQuery();
        }

        var result = await store.VerifyChainAsync(1, 3);

        Assert.False(result.IsValid);
        Assert.Equal(2, result.FirstBrokenId);
    }

    [Fact]
    public async Task PurgeAsync_RemovesOldNonProtected_KeepsProtected()
    {
        using var db = new TempAuditDb();
        using var store = db.NewStore(enableHashChain: false);
        var old = DateTimeOffset.UtcNow.AddDays(-30);
        await store.AppendAsync(NewRecord(AuditAction.Read) with { Timestamp = old });
        await store.AppendAsync(NewRecord(AuditAction.Event) with { Timestamp = old });
        await store.AppendAsync(NewRecord(AuditAction.Write) with { Timestamp = old });
        await store.AppendAsync(NewRecord(AuditAction.ConfigChange) with { Timestamp = old });

        var removed = await store.PurgeAsync(DateTimeOffset.UtcNow.AddDays(-10));

        // Read / Event は削除、Write / ConfigChange（規制上保護）は残る
        Assert.Equal(2, removed);
        var remaining = await store.QueryAsync(new AuditQuery { Limit = 100 });
        Assert.Equal(2, remaining.Count);
        Assert.Contains(remaining, record => record.Action == AuditAction.Write);
        Assert.Contains(remaining, record => record.Action == AuditAction.ConfigChange);
    }

    private static AuditRecord NewRecord(AuditAction action) => new()
    {
        Action = action,
        Actor = "tester",
        Target = "ns=1;i=1000 (Probe)",
        Success = true,
    };

    /// <summary>テスト用の一時 SQLite DB。破棄時にファイルと接続プールを掃除する。</summary>
    private sealed class TempAuditDb : IDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "uaether-audit-tests", Guid.NewGuid().ToString("N"));
        private readonly string _dbPath;

        /// <summary>この一時 DB の接続文字列（ストアと同じファイルを指す）。</summary>
        public string ConnectionString { get; }

        public TempAuditDb()
        {
            Directory.CreateDirectory(_directory);
            _dbPath = Path.Combine(_directory, "audit.db");
            ConnectionString = new SqliteConnectionStringBuilder { DataSource = _dbPath }.ToString();
        }

        /// <summary>新しいストアを作成する。</summary>
        public SqliteAuditStore NewStore(bool enableHashChain) =>
            new(_dbPath, new SqliteAuditStoreOptions { EnableHashChain = enableHashChain });

        /// <inheritdoc />
        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try
            {
                if (Directory.Exists(_directory))
                {
                    Directory.Delete(_directory, recursive: true);
                }
            }
            catch (IOException)
            {
                // 一時ファイルの掃除に失敗してもテスト結果には影響しない
            }
        }
    }
}
