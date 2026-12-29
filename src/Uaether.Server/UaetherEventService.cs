using System.Text.Json;
using Microsoft.Extensions.Logging;
using Opc.Ua;

namespace Uaether.Server;

/// <summary>
/// uaether イベントの発行 / Retain / 永続化を担うサービス（→ DESIGN.md §8.4.3 / §8.4.5 / Issue #21）。
/// ノードマネージャーが通知子（root notifier）と <see cref="ISystemContext"/> を用意し、
/// ここで作成したイベント状態を <c>ReportEvent</c> で購読者へ配信する。
/// 発行済みイベントは Retain リングバッファに保持し、後から購読したクライアントへ再配信する。
/// </summary>
public sealed class UaetherEventService
{
    private static readonly Action<ILogger, string, Exception?> PersistFailedLog =
        LoggerMessage.Define<string>(
            LogLevel.Warning,
            new EventId(6, "EventPersistFailed"),
            "ヒストリカルイベントの永続化に失敗しました: {Message}");
    private readonly BaseObjectState _notifier;
    private readonly ISystemContext _context;
    private readonly ushort _namespaceIndex;
    private readonly IEventHistoryStore? _history;
    private readonly ILogger? _logger;
    private readonly int _retainSize;
    private readonly Queue<IFilterTarget> _retained = [];
    private readonly object _sync = new();

    /// <summary>イベントサービスを作成する。</summary>
    /// <param name="notifier">イベントを配信する通知子ノード（root notifier）。</param>
    /// <param name="context">サーバーのシステムコンテキスト。</param>
    /// <param name="namespaceIndex">モデル名前空間のサーバー側インデックス。</param>
    /// <param name="history">履歴ストア。null の場合永続化しない。</param>
    /// <param name="retainSize">Retain に保持する最大件数（→ §8.4.3 既定 1000）。</param>
    /// <param name="logger">ロガー。永続化失敗の記録に使う。</param>
    public UaetherEventService(
        BaseObjectState notifier,
        ISystemContext context,
        ushort namespaceIndex,
        IEventHistoryStore? history,
        int retainSize,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(notifier);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentOutOfRangeException.ThrowIfLessThan(retainSize, 1);
        _notifier = notifier;
        _context = context;
        _namespaceIndex = namespaceIndex;
        _history = history;
        _retainSize = retainSize;
        _logger = logger;
    }

    /// <summary>Retain に保持されているイベント（後から購読したクライアントへの再配信用）。</summary>
    public IReadOnlyList<IFilterTarget> RetainedEvents
    {
        get
        {
            lock (_sync)
            {
                return _retained.ToArray();
            }
        }
    }

    /// <summary>デバイスアラームを発行する（→ DESIGN.md §8.4.3）。</summary>
    /// <param name="source">発生源ノード。</param>
    /// <param name="severity">深刻度。</param>
    /// <param name="message">メッセージ。</param>
    /// <param name="user">発行ユーザー（監査・履歴用）。</param>
    public void RaiseDeviceAlarm(NodeState? source, EventSeverity severity, string message, string? user = null)
    {
        var state = new UaetherDeviceAlarmState(_namespaceIndex);
        state.Initialize(_context, source ?? _notifier, severity, new LocalizedText(message));
        Report(state, user);
    }

    /// <summary>通信エラーを発行する（→ DESIGN.md §8.4.3）。</summary>
    /// <param name="source">発生源ノード。</param>
    /// <param name="severity">深刻度。</param>
    /// <param name="message">メッセージ。</param>
    /// <param name="deviceId">エラーが発生したデバイス ID。</param>
    /// <param name="lastSuccessTime">最後に通信が成功した時刻。</param>
    /// <param name="user">発行ユーザー。</param>
    public void RaiseCommunicationError(
        NodeState? source,
        EventSeverity severity,
        string message,
        string deviceId,
        DateTime lastSuccessTime,
        string? user = null)
    {
        var state = new UaetherCommunicationErrorState(_namespaceIndex);
        state.Initialize(_context, source ?? _notifier, severity, new LocalizedText(message));
        state.DeviceId.Value = deviceId;
        state.LastSuccessTime.Value = lastSuccessTime;
        Report(state, user);
    }

    /// <summary>状態変化を発行する（→ DESIGN.md §8.4.3）。</summary>
    /// <param name="source">発生源ノード。</param>
    /// <param name="severity">深刻度。</param>
    /// <param name="message">メッセージ。</param>
    /// <param name="oldState">変化前の状態。</param>
    /// <param name="newState">変化後の状態。</param>
    /// <param name="user">発行ユーザー。</param>
    public void RaiseStateChange(
        NodeState? source,
        EventSeverity severity,
        string message,
        int oldState,
        int newState,
        string? user = null)
    {
        var state = new UaetherStateChangeState(_namespaceIndex);
        state.Initialize(_context, source ?? _notifier, severity, new LocalizedText(message));
        state.OldState.Value = oldState;
        state.NewState.Value = newState;
        Report(state, user);
    }

    /// <summary>設定変更を発行する（→ DESIGN.md §8.4.3）。</summary>
    /// <param name="source">発生源ノード。</param>
    /// <param name="severity">深刻度。</param>
    /// <param name="message">メッセージ。</param>
    /// <param name="editor">変更を行った編集者。</param>
    /// <param name="diffSummary">変更内容の要約。</param>
    /// <param name="user">発行ユーザー。</param>
    public void RaiseConfigurationChange(
        NodeState? source,
        EventSeverity severity,
        string message,
        string editor,
        string diffSummary,
        string? user = null)
    {
        var state = new UaetherConfigurationChangeState(_namespaceIndex);
        state.Initialize(_context, source ?? _notifier, severity, new LocalizedText(message));
        state.Editor.Value = editor;
        state.DiffSummary.Value = diffSummary;
        Report(state, user);
    }

    /// <summary>
    /// イベントを購読者へ配信し、Retain に保持し、履歴へ永続化する
    /// （→ OPC Foundation Alarms サンプルの <c>ReportEvent</c> と同一の手順）。
    /// </summary>
    private void Report(UaetherEventState state, string? user)
    {
        state.Time.Value = DateTime.UtcNow;
        state.ReceiveTime.Value = state.Time.Value;
        state.ClearChangeMasks(_context, true);

        // イベント状態は 1 回限り（発行ごとに new するため再配信しても値は不変）。
        // InstanceStateSnapshot は BaseEventState.MemberwiseClone 経由で
        // (NodeState) 引数のみのコンストラクタを要求するため、uaether のイベント状態では
        // 値が転写されない。状態そのものを配信・保持する。
        lock (_sync)
        {
            _retained.Enqueue(state);
            while (_retained.Count > _retainSize)
            {
                _retained.Dequeue();
            }
        }

        _notifier.ReportEvent(_context, state);

        if (_history is not null)
        {
            Persist(state, user);
        }
    }

    private void Persist(UaetherEventState state, string? user)
    {
        try
        {
            var record = new EventHistoryRecord(
                EventId: Convert.ToHexString(state.EventId?.Value ?? []),
                Time: state.Time?.Value ?? DateTime.UtcNow,
                TypeName: GetTypeName(state),
                Severity: state.Severity?.Value ?? 0,
                Message: state.Message?.Value?.Text,
                SourceNodeId: state.SourceNode?.Value?.ToString(),
                User: user,
                Properties: SerializeProperties(state));
            _history!.AppendAsync(record).GetAwaiter().GetResult();
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or ObjectDisposedException)
        {
            if (_logger is not null)
            {
                PersistFailedLog(_logger, exception.Message, exception);
            }
        }
    }

    private static string GetTypeName(UaetherEventState state) => state switch
    {
        UaetherDeviceAlarmState => UaetherEventTypes.DeviceAlarm,
        UaetherCommunicationErrorState => UaetherEventTypes.CommunicationError,
        UaetherStateChangeState => UaetherEventTypes.StateChange,
        UaetherConfigurationChangeState => UaetherEventTypes.ConfigurationChange,
        _ => throw new InvalidOperationException($"未知のイベント状態です: {state.GetType().Name}"),
    };

    private static string? SerializeProperties(UaetherEventState state)
    {
        var props = new Dictionary<string, object?>();
        switch (state)
        {
            case UaetherCommunicationErrorState comm:
                props["DeviceId"] = comm.DeviceId.Value;
                props["LastSuccessTime"] = comm.LastSuccessTime.Value;
                break;
            case UaetherStateChangeState change:
                props["OldState"] = change.OldState.Value;
                props["NewState"] = change.NewState.Value;
                break;
            case UaetherConfigurationChangeState config:
                props["Editor"] = config.Editor.Value;
                props["DiffSummary"] = config.DiffSummary.Value;
                break;
        }

        return props.Count == 0 ? null : JsonSerializer.Serialize(props);
    }
}
