using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Uaether.Audit;

/// <summary><see cref="SqliteAuditStore"/> の設定。</summary>
public sealed class SqliteAuditStoreOptions
{
    /// <summary>ハッシュチェーン（SHA-256、直前レコード連結）を有効にするか（→ DESIGN.md §8.4.7 / §9.7）。</summary>
    public bool EnableHashChain { get; init; }
}

/// <summary>
/// SQLite に監査ログを追記のみで永続化するストア（→ DESIGN.md §8.4.7）。
/// UPDATE API は持たない。ハッシュチェーン有効時は追記ごとに
/// <c>SHA-256(prevHash ⌇ 各列)</c> を計算して保存し、改ざんを検知できる。
/// </summary>
public sealed class SqliteAuditStore : IAuditStore, IDisposable
{
    // 規制上 Purge してはならない種別（→ DESIGN.md §9.7「設定で無効化できない項目」）
    private static readonly AuditAction[] ProtectedActions =
    [
        AuditAction.Write,
        AuditAction.ConfigChange,
        AuditAction.Call,
        AuditAction.Login,
        AuditAction.Logout,
        AuditAction.LoginFailed,
    ];

    private readonly string _connectionString;
    private readonly bool _enableHashChain;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    /// <summary>ストアを作成し、スキーマを初期化する。</summary>
    /// <param name="path">SQLite データベースファイルのパス。</param>
    /// <param name="options">オプション。</param>
    public SqliteAuditStore(string path, SqliteAuditStoreOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        _connectionString = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = path }.ToString();
        _enableHashChain = options?.EnableHashChain ?? false;
        InitializeSchema();
    }

    /// <inheritdoc />
    public async Task<long> AppendAsync(AuditRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var connection = new Microsoft.Data.Sqlite.SqliteConnection(_connectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            using var transaction = connection.BeginTransaction();
            var prevHash = _enableHashChain ? await GetLastHashAsync(connection, transaction, cancellationToken).ConfigureAwait(false) : null;
            var hash = _enableHashChain ? ComputeHash(prevHash, record) : null;

            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO audit_log (timestamp, action, actor, target, old_value, new_value, success,
                                       status_code, is_virtual, ip_address, session_id, security_policy,
                                       details, prev_hash, hash)
                VALUES ($timestamp, $action, $actor, $target, $old_value, $new_value, $success,
                        $status_code, $is_virtual, $ip_address, $session_id, $security_policy,
                        $details, $prev_hash, $hash)
                """;
            AddRecordParameters(command, record, prevHash, hash);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            using var idCommand = connection.CreateCommand();
            idCommand.Transaction = transaction;
            idCommand.CommandText = "SELECT last_insert_rowid()";
            var id = Convert.ToInt64(await idCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return id;
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AuditRecord>> QueryAsync(AuditQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var sql = new StringBuilder("SELECT id, timestamp, action, actor, target, old_value, new_value, success, status_code, is_virtual, ip_address, session_id, security_policy, details, prev_hash, hash FROM audit_log WHERE 1=1");
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        using var command = connection.CreateCommand();

        if (query.From is { } from)
        {
            sql.Append(" AND timestamp >= $from");
            command.Parameters.AddWithValue("$from", from.ToString("O", CultureInfo.InvariantCulture));
        }

        if (query.To is { } to)
        {
            sql.Append(" AND timestamp <= $to");
            command.Parameters.AddWithValue("$to", to.ToString("O", CultureInfo.InvariantCulture));
        }

        if (query.Actor is { } actor)
        {
            sql.Append(" AND actor = $actor");
            command.Parameters.AddWithValue("$actor", actor);
        }

        if (query.Action is { } action)
        {
            sql.Append(" AND action = $action");
            command.Parameters.AddWithValue("$action", action.ToString());
        }

        if (query.TargetContains is { Length: > 0 } target)
        {
            sql.Append(" AND target LIKE $target ESCAPE '\\'");
            command.Parameters.AddWithValue("$target", "%" + EscapeLike(target) + "%");
        }

        if (query.Success is { } success)
        {
            sql.Append(" AND success = $success");
            command.Parameters.AddWithValue("$success", success ? 1 : 0);
        }

        if (query.BeforeId is { } beforeId)
        {
            sql.Append(" AND id < $beforeId");
            command.Parameters.AddWithValue("$beforeId", beforeId);
        }

        sql.Append(" ORDER BY id DESC LIMIT $limit");
        command.Parameters.AddWithValue("$limit", Math.Max(1, query.Limit));
        command.CommandText = sql.ToString();

        var results = new List<AuditRecord>();
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(ReadRecord(reader));
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<AuditChainResult> VerifyChainAsync(long fromId, long toId, CancellationToken cancellationToken = default)
    {
        if (fromId > toId)
        {
            return new AuditChainResult(true, null, 0);
        }

        using var connection = new Microsoft.Data.Sqlite.SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        // チェーンの起点の直前ハッシュを取得する（fromId が最初のレコードなら null）
        string? expectedPrev = await GetHashBeforeAsync(connection, fromId, cancellationToken).ConfigureAwait(false);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, timestamp, action, actor, target, old_value, new_value, success, status_code, is_virtual, ip_address, session_id, security_policy, details, prev_hash, hash FROM audit_log WHERE id >= $from AND id <= $to ORDER BY id";
        command.Parameters.AddWithValue("$from", fromId);
        command.Parameters.AddWithValue("$to", toId);

        var checkedCount = 0L;
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var record = ReadRecord(reader);
            checkedCount++;
            if (record.PrevHash != expectedPrev || ComputeHash(expectedPrev, record) != record.Hash)
            {
                return new AuditChainResult(false, record.Id, checkedCount);
            }

            expectedPrev = record.Hash;
        }

        return new AuditChainResult(true, null, checkedCount);
    }

    /// <inheritdoc />
    public async Task<int> PurgeAsync(DateTimeOffset olderThan, CancellationToken cancellationToken = default)
    {
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        using var command = connection.CreateCommand();
        var protectedList = string.Join(",", ProtectedActions.Select((a, i) => $"$p{i}"));
        command.CommandText = $"DELETE FROM audit_log WHERE timestamp < $olderThan AND action NOT IN ({protectedList})";
        command.Parameters.AddWithValue("$olderThan", olderThan.ToString("O", CultureInfo.InvariantCulture));
        for (var i = 0; i < ProtectedActions.Length; i++)
        {
            command.Parameters.AddWithValue($"$p{i}", ProtectedActions[i].ToString());
        }

        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _writeLock.Dispose();
        GC.SuppressFinalize(this);
    }

    private static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private static void AddRecordParameters(
        Microsoft.Data.Sqlite.SqliteCommand command,
        AuditRecord record,
        string? prevHash,
        string? hash)
    {
        command.Parameters.AddWithValue("$timestamp", record.Timestamp.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$action", record.Action.ToString());
        command.Parameters.AddWithValue("$actor", (object?)record.Actor ?? DBNull.Value);
        command.Parameters.AddWithValue("$target", (object?)record.Target ?? DBNull.Value);
        command.Parameters.AddWithValue("$old_value", (object?)record.OldValue ?? DBNull.Value);
        command.Parameters.AddWithValue("$new_value", (object?)record.NewValue ?? DBNull.Value);
        command.Parameters.AddWithValue("$success", record.Success ? 1 : 0);
        command.Parameters.AddWithValue("$status_code", (object?)record.StatusCode ?? DBNull.Value);
        command.Parameters.AddWithValue("$is_virtual", record.IsVirtualDevice.HasValue ? (record.IsVirtualDevice.Value ? 1 : 0) : DBNull.Value);
        command.Parameters.AddWithValue("$ip_address", (object?)record.IpAddress ?? DBNull.Value);
        command.Parameters.AddWithValue("$session_id", (object?)record.SessionId ?? DBNull.Value);
        command.Parameters.AddWithValue("$security_policy", (object?)record.SecurityPolicy ?? DBNull.Value);
        command.Parameters.AddWithValue("$details", (object?)record.Details ?? DBNull.Value);
        command.Parameters.AddWithValue("$prev_hash", (object?)prevHash ?? DBNull.Value);
        command.Parameters.AddWithValue("$hash", (object?)hash ?? DBNull.Value);
    }

    private static AuditRecord ReadRecord(Microsoft.Data.Sqlite.SqliteDataReader reader) => new()
    {
        Id = reader.GetInt64(0),
        Timestamp = DateTimeOffset.Parse(reader.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
        Action = Enum.Parse<AuditAction>(reader.GetString(2)),
        Actor = reader.IsDBNull(3) ? null : reader.GetString(3),
        Target = reader.IsDBNull(4) ? null : reader.GetString(4),
        OldValue = reader.IsDBNull(5) ? null : reader.GetString(5),
        NewValue = reader.IsDBNull(6) ? null : reader.GetString(6),
        Success = reader.GetInt32(7) != 0,
        StatusCode = reader.IsDBNull(8) ? null : reader.GetString(8),
        IsVirtualDevice = reader.IsDBNull(9) ? null : reader.GetInt32(9) != 0,
        IpAddress = reader.IsDBNull(10) ? null : reader.GetString(10),
        SessionId = reader.IsDBNull(11) ? null : reader.GetString(11),
        SecurityPolicy = reader.IsDBNull(12) ? null : reader.GetString(12),
        Details = reader.IsDBNull(13) ? null : reader.GetString(13),
        PrevHash = reader.IsDBNull(14) ? null : reader.GetString(14),
        Hash = reader.IsDBNull(15) ? null : reader.GetString(15),
    };

    private void InitializeSchema()
    {
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS audit_log (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                timestamp TEXT NOT NULL,
                action TEXT NOT NULL,
                actor TEXT,
                target TEXT,
                old_value TEXT,
                new_value TEXT,
                success INTEGER NOT NULL,
                status_code TEXT,
                is_virtual INTEGER,
                ip_address TEXT,
                session_id TEXT,
                security_policy TEXT,
                details TEXT,
                prev_hash TEXT,
                hash TEXT
            );
            CREATE INDEX IF NOT EXISTS idx_audit_timestamp ON audit_log(timestamp);
            CREATE INDEX IF NOT EXISTS idx_audit_action ON audit_log(action);
            CREATE INDEX IF NOT EXISTS idx_audit_actor ON audit_log(actor);
            """;
        command.ExecuteNonQuery();
    }

    private static async Task<string?> GetLastHashAsync(
        Microsoft.Data.Sqlite.SqliteConnection connection,
        Microsoft.Data.Sqlite.SqliteTransaction transaction,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT hash FROM audit_log ORDER BY id DESC LIMIT 1";
        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return value is string text ? text : null;
    }

    private static async Task<string?> GetHashBeforeAsync(
        Microsoft.Data.Sqlite.SqliteConnection connection,
        long fromId,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT hash FROM audit_log WHERE id < $from ORDER BY id DESC LIMIT 1";
        command.Parameters.AddWithValue("$from", fromId);
        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return value is string text ? text : null;
    }

    private static string ComputeHash(string? prevHash, AuditRecord record)
    {
        var canonical = string.Join('\u001F',
            prevHash ?? string.Empty,
            record.Timestamp.ToString("O", CultureInfo.InvariantCulture),
            record.Action.ToString(),
            record.Actor ?? string.Empty,
            record.Target ?? string.Empty,
            record.OldValue ?? string.Empty,
            record.NewValue ?? string.Empty,
            record.Success ? "1" : "0",
            record.StatusCode ?? string.Empty,
            record.IsVirtualDevice?.ToString() ?? string.Empty,
            record.IpAddress ?? string.Empty,
            record.SessionId ?? string.Empty,
            record.SecurityPolicy ?? string.Empty,
            record.Details ?? string.Empty);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }
}
