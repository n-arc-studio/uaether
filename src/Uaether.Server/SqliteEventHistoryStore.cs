using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Uaether.Server;

/// <summary>
/// SQLite にヒストリカルイベントを追記永続化するストア（→ DESIGN.md §8.4.5 / Issue #21）。
/// <c>Uaether.Audit.SqliteAuditStore</c> と同じ接続・ロック方針（書き込みはセマフォで直列化）。
/// </summary>
public sealed class SqliteEventHistoryStore : IEventHistoryStore, IDisposable
{
    private readonly string _connectionString;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    /// <summary>ストアを作成し、スキーマを初期化する。</summary>
    /// <param name="path">SQLite データベースファイルのパス。</param>
    public SqliteEventHistoryStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        _connectionString = new SqliteConnectionStringBuilder { DataSource = path }.ToString();
        InitializeSchema();
    }

    /// <inheritdoc />
    public async Task AppendAsync(EventHistoryRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO event_history (event_id, time, type_name, severity, message, source_node_id, user_id, properties)
                VALUES ($event_id, $time, $type_name, $severity, $message, $source_node_id, $user_id, $properties)
                """;
            command.Parameters.AddWithValue("$event_id", record.EventId);
            command.Parameters.AddWithValue("$time", record.Time.ToString("O", CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$type_name", record.TypeName);
            command.Parameters.AddWithValue("$severity", record.Severity);
            command.Parameters.AddWithValue("$message", (object?)record.Message ?? DBNull.Value);
            command.Parameters.AddWithValue("$source_node_id", (object?)record.SourceNodeId ?? DBNull.Value);
            command.Parameters.AddWithValue("$user_id", (object?)record.User ?? DBNull.Value);
            command.Parameters.AddWithValue("$properties", (object?)record.Properties ?? DBNull.Value);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<EventHistoryRecord>> QueryAsync(
        DateTime? startTime,
        DateTime? endTime,
        int limit,
        bool descending,
        CancellationToken cancellationToken = default)
    {
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        using var command = connection.CreateCommand();
        var sql = new System.Text.StringBuilder(
            "SELECT event_id, time, type_name, severity, message, source_node_id, user_id, properties FROM event_history WHERE 1=1");

        if (startTime is { } fromTime)
        {
            sql.Append(" AND time >= $from");
            command.Parameters.AddWithValue("$from", fromTime.ToString("O", CultureInfo.InvariantCulture));
        }

        if (endTime is { } toTime)
        {
            sql.Append(" AND time <= $to");
            command.Parameters.AddWithValue("$to", toTime.ToString("O", CultureInfo.InvariantCulture));
        }

        sql.Append(descending ? " ORDER BY time DESC, rowid DESC" : " ORDER BY time ASC, rowid ASC");
        sql.Append(" LIMIT $limit");
        command.Parameters.AddWithValue("$limit", Math.Max(1, limit));
        command.CommandText = sql.ToString();

        var results = new List<EventHistoryRecord>();
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(new EventHistoryRecord(
                reader.GetString(0),
                DateTime.Parse(reader.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                reader.GetString(2),
                reader.GetInt32(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.IsDBNull(7) ? null : reader.GetString(7)));
        }

        return results;
    }

    /// <inheritdoc />
    public void Dispose() => _writeLock.Dispose();

    private void InitializeSchema()
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS event_history (
                id             INTEGER PRIMARY KEY AUTOINCREMENT,
                event_id       TEXT    NOT NULL,
                time           TEXT    NOT NULL,
                type_name      TEXT    NOT NULL,
                severity       INTEGER NOT NULL,
                message        TEXT,
                source_node_id TEXT,
                user_id        TEXT,
                properties     TEXT
            );
            CREATE INDEX IF NOT EXISTS ix_event_history_time ON event_history (time);
            """;
        command.ExecuteNonQuery();
    }
}
