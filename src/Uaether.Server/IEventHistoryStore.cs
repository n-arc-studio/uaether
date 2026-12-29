namespace Uaether.Server;

/// <summary>
/// ヒストリカルイベントの 1 件（→ DESIGN.md §8.4.5 / Issue #21）。
/// <c>Events = true</c> の <c>HistoryRead</c> で再構築し、EventFilter を適用して返すための最小情報を持つ。
/// </summary>
/// <param name="EventId">イベント ID（GUID のバイト列を 16 進文字列で保持）。</param>
/// <param name="Time">イベント時刻（UTC）。</param>
/// <param name="TypeName">uaether イベント型名（→ <see cref="UaetherEventTypes"/>）。</param>
/// <param name="Severity">深刻度（1〜1000）。</param>
/// <param name="Message">メッセージ。</param>
/// <param name="SourceNodeId">発生源ノード ID（文字列）。</param>
/// <param name="User">発行ユーザー。</param>
/// <param name="Properties">追加プロパティの JSON（型ごとに可変、→ 再構築用）。</param>
public sealed record EventHistoryRecord(
    string EventId,
    DateTime Time,
    string TypeName,
    int Severity,
    string? Message,
    string? SourceNodeId,
    string? User,
    string? Properties);

/// <summary>
/// ヒストリカルイベントの永続化ストア（→ DESIGN.md §8.4.5 / Issue #21）。
/// <see cref="UaetherEventService"/> が発行時に追記し、ノードマネージャーの
/// <c>HistoryReadEvents</c> が時間範囲で読み出す。
/// </summary>
public interface IEventHistoryStore
{
    /// <summary>イベント 1 件を追記する。</summary>
    /// <param name="record">追記するレコード。</param>
    /// <param name="cancellationToken">キャンセルトークン。</param>
    /// <returns>完了を表すタスク。</returns>
    Task AppendAsync(EventHistoryRecord record, CancellationToken cancellationToken = default);

    /// <summary>
    /// 時間範囲内のイベントを最大 <paramref name="limit"/> 件、時刻順に読み出す。
    /// </summary>
    /// <param name="startTime">開始時刻（UTC、null で下限なし）。</param>
    /// <param name="endTime">終了時刻（UTC、null で上限なし）。</param>
    /// <param name="limit">最大件数。</param>
    /// <param name="descending">時刻の降順で読むか。</param>
    /// <param name="cancellationToken">キャンセルトークン。</param>
    /// <returns>読み出したレコード。</returns>
    Task<IReadOnlyList<EventHistoryRecord>> QueryAsync(
        DateTime? startTime,
        DateTime? endTime,
        int limit,
        bool descending,
        CancellationToken cancellationToken = default);
}
