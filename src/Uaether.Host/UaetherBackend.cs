using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Uaether.AddressSpace;
using Uaether.Core;
using Uaether.Drivers.Abstractions;
using Uaether.Drivers.Modbus;
using Uaether.Drivers.Virtual;
using Uaether.Audit;
using Uaether.Server;
using Uaether.Transforms;

namespace Uaether.Host;

/// <summary>ライブ値の 1 更新。</summary>
/// <param name="NodeId">対象ノード。</param>
/// <param name="Value">変換後の値。</param>
public sealed record LiveValueUpdate(NodeId NodeId, DataValue Value);

/// <summary>ライブ値更新イベント。</summary>
public sealed class LiveValueEventArgs(IReadOnlyList<LiveValueUpdate> Updates) : EventArgs
{
    /// <summary>更新された値。</summary>
    public IReadOnlyList<LiveValueUpdate> Updates { get; } = Updates;
}

/// <summary>デバイス状態のスナップショット。</summary>
/// <param name="DeviceId">デバイス ID。</param>
/// <param name="Protocol">ドライバプロトコル。</param>
/// <param name="DisplayName">表示名。</param>
/// <param name="State">接続状態。</param>
/// <param name="NodeCount">割当ノード数。</param>
/// <param name="IsVirtual">仮想設備か（→ Issue #61 / V7、§9.1「UI・監査ログで明示」）。</param>
public sealed record DeviceStatus(
    string DeviceId,
    string Protocol,
    string DisplayName,
    DriverConnectionState State,
    int NodeCount,
    bool IsVirtual);

/// <summary>バックエンドの診断スナップショット。</summary>
public sealed record BackendDiagnostics(
    DateTimeOffset StartTime,
    double WorkingSetMb,
    int DeviceTotal,
    int DeviceOnline,
    int NodeCount,
    int Revision,
    bool UaServerRunning,
    int SessionCount,
    int MonitoredItemCount);

/// <summary>ApplyEdit の操作種別（→ DESIGN.md §5.3.1）。</summary>
public enum EditOperationKind
{
    /// <summary>ノードを追加する。</summary>
    Add,

    /// <summary>既存ノードを置換する。</summary>
    Modify,

    /// <summary>既存ノードの属性のみ部分更新する（子要素は保持、→ Issue #64 / A1）。</summary>
    ModifyAttributes,

    /// <summary>ノードの DriverMapping 子要素を割当 / 更新 / 解除する（→ Issue #65 / A15）。</summary>
    SetDriverMapping,

    /// <summary>ノードを削除する。</summary>
    Remove,

    /// <summary>ノードの親を変更する。</summary>
    Move,
}

/// <summary>ApplyEdit のリクエスト（楽観的ロック付き、→ §5.3.1）。</summary>
/// <param name="Kind">操作種別。</param>
/// <param name="ExpectedRevision">期待する現リビジョン。不一致は REVISION_CONFLICT。</param>
/// <param name="NodeId">対象ノード ID（Add では無視）。</param>
/// <param name="ParentNodeId">Add の親 / Move の新親。</param>
/// <param name="XmlFragment">Add / Modify の糖衣 XML 断片。</param>
/// <param name="Cascade">Remove で子も cascade 削除するか。</param>
/// <param name="Attributes">ModifyAttributes の属性セット（糖衣 XML の属性名 → 値。値が空のキーは属性を削除、→ Issue #64 / A1）。</param>
public sealed record EditRequest(
    EditOperationKind Kind,
    int ExpectedRevision,
    string? NodeId = null,
    string? ParentNodeId = null,
    string? XmlFragment = null,
    bool Cascade = false,
    IReadOnlyDictionary<string, string?>? Attributes = null);

/// <summary>ApplyEdit の結果。</summary>
/// <param name="Revision">適用後のリビジョン（失敗時は現リビジョン）。</param>
/// <param name="Diagnostics">検証・衝突診断。</param>
public sealed record EditResult(int Revision, IReadOnlyList<Diagnostic> Diagnostics);

/// <summary>インポート結果（差分集計付き、→ DESIGN.md §4.4 / Issue #11）。</summary>
/// <param name="Revision">適用後のリビジョン（dry_run 時は現リビジョン）。</param>
/// <param name="Diagnostics">検証・解析診断。</param>
/// <param name="Added">新規追加ノード数。</param>
/// <param name="Modified">既存ノードの置換数。</param>
/// <param name="Skipped">現モデルにあって新モデルにないノード数。</param>
public sealed record ImportResult(
    int Revision,
    IReadOnlyList<Diagnostic> Diagnostics,
    int Added,
    int Modified,
    int Skipped);

/// <summary>
/// アドレス空間・ドライバ・OPC UA サーバーを統括するバックエンド。
/// gRPC API と Web UI の共通状態源である（→ DESIGN.md §5.3 / §2.1「設定の正本はバックエンド」）。
/// </summary>
public sealed class UaetherBackend : IHostedService, IAsyncDisposable
{
    private static readonly Action<ILogger, int, Exception?> BackendStartedLog =
        LoggerMessage.Define<int>(LogLevel.Information, new EventId(10, "BackendStarted"),
            "uaether backend started with {NodeCount} nodes.");
    private static readonly Action<ILogger, int, Exception?> ReloadedLog =
        LoggerMessage.Define<int>(LogLevel.Information, new EventId(11, "BackendReloaded"),
            "Address space reloaded (revision {Revision}).");
    private static readonly Action<ILogger, string, Exception?> UaServerFailedLog =
        LoggerMessage.Define<string>(LogLevel.Warning, new EventId(12, "UaServerFailed"),
            "OPC UA サーバーの起動に失敗しました（UI / gRPC は継続）: {Message}");
    private static readonly Action<ILogger, string, int, string, Exception?> TransformFailedLog =
        LoggerMessage.Define<string, int, string>(LogLevel.Warning, new EventId(13, "TransformFailed"),
            "Transform failed for node {NodeId} at stage {StageIndex} with {StatusCode}");
    private static readonly Action<ILogger, string, string, Exception?> NodeIdMapPersistFailedLog =
        LoggerMessage.Define<string, string>(LogLevel.Warning, new EventId(14, "NodeIdMapPersistFailed"),
            "NodeIdMap の永続化に失敗しました（{Path}）: {Message}");

    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<UaetherBackend> _logger;
    private readonly IConfiguration _configuration;
    private readonly IAuditLogService? _auditLog;
    private readonly string _schemaPath;
    private readonly string? _nodeIdMapPath;
    private readonly SemaphoreSlim _reloadLock = new(1, 1);
    private readonly CancellationTokenSource _cts = new();
    private readonly ConcurrentDictionary<NodeId, DataValue> _liveValues = new();
    private readonly Dictionary<NodeId, CompiledTransformPipeline[]> _inboundPipelines = [];
    private readonly Dictionary<NodeId, CompiledTransformPipeline[]> _outboundPipelines = [];
    private readonly List<IDisposable> _valueSubscriptions = [];
    private readonly DateTimeOffset _startTime = DateTimeOffset.UtcNow;

    // 編集履歴（XML スナップショット、→ Issue #6 / §5.3.1）。_reloadLock で保護する。
    private const int MaxHistoryDepth = 50;
    private readonly List<string> _undoStack = [];
    private readonly List<string> _redoStack = [];

    private AddressSpaceModel _model;
    private NodeIdMap _nodeIdMap = new();
    private string _currentXml;
    private DeviceRegistry _registry = new();
    private IReadOnlyList<IDriver> _drivers = [];
    private UaetherServerHost? _serverHost;
    private UaetherNodeManagerFactory? _nodeManagerFactory;
    private SqliteEventHistoryStore? _eventHistoryStore;
    private readonly IResourceGuard? _resourceGuard;
    private readonly Uaether.Security.IAuthorizationService? _authorization;
    private int _revision;

    /// <summary>バックエンドを作成する。</summary>
    /// <param name="configuration">設定。</param>
    /// <param name="loggerFactory">ロガーファクトリ。</param>
    /// <param name="auditLog">監査ログサービス。null の場合監査記録は行わない（→ Issue #3）。</param>
    /// <param name="resourceGuard">リソース保護。null の場合 Backpressure を行わない（→ Issue #28）。</param>
    /// <param name="authorization">認可サービス。null の場合 OPC UA 側で権限チェックを行わない（→ Issue #32）。</param>
    public UaetherBackend(
        IConfiguration configuration,
        ILoggerFactory loggerFactory,
        IAuditLogService? auditLog = null,
        IResourceGuard? resourceGuard = null,
        Uaether.Security.IAuthorizationService? authorization = null)
    {
        _configuration = configuration;
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<UaetherBackend>();
        _auditLog = auditLog;
        _resourceGuard = resourceGuard;
        _authorization = authorization;
        _schemaPath = Path.Combine(AppContext.BaseDirectory, "schemas", "uaether-sugar.xsd");
        // 未設定なら永続化しない（従来どおり）。相対指定は実行ファイル基準に解決する（→ DataPaths）
        var configuredNodeIdMapPath = configuration["Uaether:AddressSpace:NodeIdMapPath"];
        _nodeIdMapPath = string.IsNullOrWhiteSpace(configuredNodeIdMapPath)
            ? null
            : DataPaths.Resolve(configuredNodeIdMapPath, "nodeidmap.json");
        if (!string.IsNullOrWhiteSpace(_nodeIdMapPath))
        {
            // 自動採番の進みを復元し、再起動後の NodeId 巻き戻りを防ぐ（→ Issue #5 / §4.1.3）
            NodeIdMapStore.Load(_nodeIdMapPath, _nodeIdMap);
        }

        _currentXml = configuration["Uaether:AddressSpaceXml"] ?? DemoModel.Xml;
        _model = BuildModel(_currentXml);
    }

    /// <summary>現在のリビジョン。</summary>
    public int Revision => Volatile.Read(ref _revision);

    /// <summary>現在の糖衣 XML（編集対象）。</summary>
    public string CurrentXml => _currentXml;

    /// <summary>現在のアドレス空間モデル。</summary>
    public AddressSpaceModel Model => _model;

    /// <summary>OPC UA サーバーが起動しているか。</summary>
    public bool UaServerRunning => _serverHost is not null;

    /// <summary>取り消し可能な編集があるか。</summary>
    public bool CanUndo => _undoStack.Count > 0;

    /// <summary>やり直し可能な編集があるか。</summary>
    public bool CanRedo => _redoStack.Count > 0;

    /// <summary>アドレス空間が変更された。</summary>
    public event EventHandler<int>? AddressSpaceChanged;

    /// <summary>ライブ値が更新された。</summary>
    public event EventHandler<LiveValueEventArgs>? ValuesChanged;

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await ReloadCoreAsync(_model, _currentXml, cancellationToken).ConfigureAwait(false);
        BackendStartedLog(_logger, _model.NodeCount, null);
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await TeardownAsync().ConfigureAwait(false);
    }

    /// <summary>ライブ値のスナップショット。</summary>
    public IReadOnlyList<LiveNode> GetLiveNodes()
    {
        var result = new List<LiveNode>(_model.NodeCount);
        foreach (var entry in _model.Nodes)
        {
            _liveValues.TryGetValue(entry.NodeId, out var value);
            result.Add(new LiveNode(entry, value));
        }

        return result;
    }

    /// <summary>1 ノードのライブ値。</summary>
    public DataValue? Read(NodeId nodeId) => _liveValues.GetValueOrDefault(nodeId);

    /// <summary>デバイス一覧。</summary>
    public IReadOnlyList<DeviceStatus> GetDevices()
    {
        return _registry.Devices
            .Select(d => new DeviceStatus(
                d.Configuration.DeviceId,
                d.Driver.ProtocolName,
                d.Configuration.DisplayName,
                d.Driver.State,
                _model.Nodes.Count(n => n.DriverMapping?.DeviceId == d.Configuration.DeviceId),
                IsVirtualProtocol(d.Driver.ProtocolName)))
            .OrderBy(d => d.DeviceId, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>診断スナップショット。</summary>
    public BackendDiagnostics GetDiagnostics()
    {
        var devices = GetDevices();
        return new BackendDiagnostics(
            _startTime,
            Environment.WorkingSet / 1024.0 / 1024.0,
            devices.Count,
            devices.Count(d => d.State == DriverConnectionState.Connected),
            _model.NodeCount,
            Revision,
            UaServerRunning,
            _nodeManagerFactory?.ActiveSessionCount ?? 0,
            _nodeManagerFactory?.ActiveMonitoredItemCount ?? 0);
    }

    /// <summary>アクティブな MonitoredItem 数（OPC UA サーバー未起動時は 0、→ Issue #28）。</summary>
    public int MonitoredItemCount => _nodeManagerFactory?.ActiveMonitoredItemCount ?? 0;

    /// <summary>アクティブなセッション数（OPC UA サーバー未起動時は 0、→ Issue #28）。</summary>
    public int SessionCount => _nodeManagerFactory?.ActiveSessionCount ?? 0;

    /// <summary>
    /// レディネス。アドレス空間の読み込みが完了し、少なくとも 1 設備が接続済み（→ DESIGN.md §12.1 / Issue #28）。
    /// </summary>
    public bool IsReady
    {
        get
        {
            var devices = GetDevices();
            return devices.Any(d => d.State == DriverConnectionState.Connected);
        }
    }

    /// <summary>XML を検証する（適用しない）。</summary>
    public IReadOnlyList<Diagnostic> Validate(string xml)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(xml);
        try
        {
            var model = BuildModel(xml);
            return new SemanticValidator().Validate(model).ToArray();
        }
        catch (Exception ex) when (ex is SugarParseException or AddressSpaceException or FormatException)
        {
            return [new Diagnostic(DiagnosticSeverity.Error, "PARSE_ERROR", ex.Message, null)];
        }
    }

    /// <summary>XML を適用してアドレス空間を再読み込みする。</summary>
    /// <returns>新リビジョン。</returns>
    public async Task<int> ImportXmlAsync(string xml, CancellationToken cancellationToken)
    {
        var result = await ImportXmlCoreAsync(xml, dryRun: false, cancellationToken).ConfigureAwait(false);
        var error = result.Diagnostics.FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error);
        if (error is not null)
        {
            throw new AddressSpaceException($"{error.Code}: {error.Message}");
        }

        return result.Revision;
    }

    /// <summary>
    /// 糖衣 XML / NodeSet2 を判別してインポートする（→ §4.4 / Issue #11）。
    /// ルート要素が <c>UANodeSet</c> なら NodeSet2、それ以外は糖衣記法として扱う。
    /// </summary>
    /// <param name="xml">インポートする XML。</param>
    /// <param name="dryRun">true なら検証と差分集計のみで適用しない。</param>
    /// <param name="cancellationToken">取り消し。</param>
    /// <param name="actor">実行者の認証 ID（監査用、→ Issue #3）。</param>
    /// <returns>差分集計付きインポート結果。</returns>
    public async Task<ImportResult> ImportXmlCoreAsync(string xml, bool dryRun, CancellationToken cancellationToken, string? actor = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(xml);
        AddressSpaceModel model;
        try
        {
            model = BuildModel(xml);
        }
        catch (Exception ex) when (ex is SugarParseException or AddressSpaceException or FormatException)
        {
            Audit(AuditAction.ConfigChange, actor: actor, success: false, statusCode: "PARSE_ERROR", details: ex.Message);
            return new ImportResult(Revision, [new Diagnostic(DiagnosticSeverity.Error, "PARSE_ERROR", ex.Message, null)], 0, 0, 0);
        }

        var (added, modified, skipped) = DiffNodes(model);
        if (dryRun)
        {
            return new ImportResult(Revision, [], added, modified, skipped);
        }

        await _reloadLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            PushUndoSnapshot();
            await TeardownAsync().ConfigureAwait(false);
            _currentXml = xml;
            await ReloadCoreAsync(model, xml, cancellationToken).ConfigureAwait(false);
            Audit(AuditAction.ConfigChange,
                actor: actor,
                details: JsonSerializer.Serialize(new { added, modified, skipped, revision = Revision }));
            return new ImportResult(Revision, [], added, modified, skipped);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Audit(AuditAction.ConfigChange, actor: actor, success: false, statusCode: ex.GetType().Name, details: ex.Message);
            throw;
        }
        finally
        {
            _reloadLock.Release();
        }
    }

    /// <summary>
    /// CSV タグリストをインポートする（→ §4.4 / Issue #11）。列マッピングで正規列名 → CSV 列名を解決し、
    /// 現モデル（糖衣 XML）へノードを追加・置換する。
    /// </summary>
    /// <param name="csv">CSV 内容（1 行目ヘッダ）。</param>
    /// <param name="columnMapping">正規列名 → CSV 列名。未指定の列はヘッダ名で自動解決。</param>
    /// <param name="dryRun">true なら検証と差分集計のみで適用しない。</param>
    /// <param name="cancellationToken">取り消し。</param>
    /// <returns>差分集計付きインポート結果。</returns>
    public async Task<ImportResult> ImportCsvCoreAsync(
        string csv,
        IReadOnlyDictionary<string, string> columnMapping,
        bool dryRun,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(csv);
        if (IsNodeSet2(_currentXml))
        {
            return new ImportResult(Revision,
                [new Diagnostic(DiagnosticSeverity.Error, "CSV_REQUIRES_SUGAR",
                    "CSV インポートは糖衣 XML 由来のアドレス空間でのみ利用できます。", null)], 0, 0, 0);
        }

        List<Diagnostic> rowDiagnostics = [];
        string newXml;
        try
        {
            newXml = CsvTagListImporter.BuildSugarXml(_currentXml, csv, columnMapping, _nodeIdMap, rowDiagnostics);
        }
        catch (FormatException ex)
        {
            return new ImportResult(Revision,
                [new Diagnostic(DiagnosticSeverity.Error, "CSV_PARSE_ERROR", ex.Message, null)], 0, 0, 0);
        }

        var result = await ImportXmlCoreAsync(newXml, dryRun, cancellationToken).ConfigureAwait(false);
        return result with { Diagnostics = rowDiagnostics.Concat(result.Diagnostics).ToArray() };
    }

    /// <summary>現モデルとの差分を NodeId 基準で集計する（→ §4.4）。</summary>
    private (int Added, int Modified, int Skipped) DiffNodes(AddressSpaceModel newModel)
    {
        var oldIds = _model.Nodes.Select(n => n.NodeId).ToHashSet();
        var newIds = newModel.Nodes.Select(n => n.NodeId).ToHashSet();
        return (newIds.Except(oldIds).Count(), newIds.Intersect(oldIds).Count(), oldIds.Except(newIds).Count());
    }

    /// <summary>ノード単位の編集を適用する（楽観的ロック、→ DESIGN.md §5.3.1）。</summary>
    /// <param name="request">編集リクエスト。</param>
    /// <param name="cancellationToken">取り消し。</param>
    /// <param name="actor">実行者の認証 ID（監査用、→ Issue #3）。</param>
    public async Task<EditResult> ApplyEditAsync(EditRequest request, CancellationToken cancellationToken, string? actor = null)
    {
        var editDetails = JsonSerializer.Serialize(new { kind = request.Kind.ToString(), nodeId = request.NodeId });
        if (request.ExpectedRevision != Revision)
        {
            Audit(AuditAction.ConfigChange, request.NodeId, actor, success: false, statusCode: "REVISION_CONFLICT", details: editDetails);
            return new EditResult(Revision,
            [
                new Diagnostic(DiagnosticSeverity.Error, "REVISION_CONFLICT",
                    $"期待リビジョン {request.ExpectedRevision} が現リビジョン {Revision} と一致しません。", null),
            ]);
        }

        string newXml;
        try
        {
            newXml = ApplyEditToXml(request);
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or FormatException or InvalidOperationException or KeyNotFoundException)
        {
            Audit(AuditAction.ConfigChange, request.NodeId, actor, success: false, statusCode: "EDIT_ERROR", details: $"{editDetails} / {ex.Message}");
            return new EditResult(Revision,
            [
                new Diagnostic(DiagnosticSeverity.Error, "EDIT_ERROR", ex.Message, null),
            ]);
        }

        // 割当時の DeviceId 存在チェック（→ Issue #65 / A15「不明な DeviceId → UA0012」）
        if (request.Kind == EditOperationKind.SetDriverMapping
            && request.Attributes?.GetValueOrDefault("DeviceId") is { Length: > 0 } targetDevice
            && !ConfiguredDeviceIds().Contains(targetDevice, StringComparer.Ordinal))
        {
            Audit(AuditAction.ConfigChange, request.NodeId, actor, success: false, statusCode: "VALIDATION_ERROR", details: $"{editDetails} / UA0012 {targetDevice}");
            return new EditResult(Revision,
            [
                new Diagnostic(DiagnosticSeverity.Error, "UA0012",
                    $"不明な DeviceId \"{targetDevice}\" — デバイス設定に存在しません。", null),
            ]);
        }

        var diagnostics = Validate(newXml);
        if (diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
        {
            Audit(AuditAction.ConfigChange, request.NodeId, actor, success: false, statusCode: "VALIDATION_ERROR", details: editDetails);
            return new EditResult(Revision, diagnostics);
        }

        var model = BuildModel(newXml);
        await _reloadLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            PushUndoSnapshot();
            await TeardownAsync().ConfigureAwait(false);
            _currentXml = newXml;
            await ReloadCoreAsync(model, newXml, cancellationToken).ConfigureAwait(false);
            Audit(AuditAction.ConfigChange, request.NodeId ?? request.ParentNodeId, actor, details: $"{editDetails} / revision={Revision}");
            return new EditResult(Revision, diagnostics);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Audit(AuditAction.ConfigChange, request.NodeId, actor, success: false, statusCode: ex.GetType().Name, details: editDetails);
            throw;
        }
        finally
        {
            _reloadLock.Release();
        }
    }

    /// <summary>直前の編集を取り消す（→ Issue #6）。成功時は新リビジョンで復元する。</summary>
    /// <param name="cancellationToken">取り消し。</param>
    /// <param name="actor">実行者の認証 ID（監査用、→ Issue #3）。</param>
    public async Task<EditResult> UndoAsync(CancellationToken cancellationToken, string? actor = null)
    {
        await _reloadLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_undoStack.Count == 0)
            {
                Audit(AuditAction.ConfigChange, actor: actor, success: false, statusCode: "UNDO_EMPTY", details: JsonSerializer.Serialize(new { operation = "undo" }));
                return new EditResult(Revision,
                [
                    new Diagnostic(DiagnosticSeverity.Error, "UNDO_EMPTY",
                        "取り消し可能な編集がありません。", null),
                ]);
            }

            var target = _undoStack[^1];
            _undoStack.RemoveAt(_undoStack.Count - 1);
            _redoStack.Add(_currentXml);
            var result = await RestoreSnapshotAsync(target, cancellationToken).ConfigureAwait(false);
            Audit(AuditAction.ConfigChange, actor: actor, details: JsonSerializer.Serialize(new { operation = "undo", revision = result.Revision }));
            return result;
        }
        finally
        {
            _reloadLock.Release();
        }
    }

    /// <summary>取り消した編集をやり直す（→ Issue #6）。成功時は新リビジョンで復元する。</summary>
    /// <param name="cancellationToken">取り消し。</param>
    /// <param name="actor">実行者の認証 ID（監査用、→ Issue #3）。</param>
    public async Task<EditResult> RedoAsync(CancellationToken cancellationToken, string? actor = null)
    {
        await _reloadLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_redoStack.Count == 0)
            {
                Audit(AuditAction.ConfigChange, actor: actor, success: false, statusCode: "REDO_EMPTY", details: JsonSerializer.Serialize(new { operation = "redo" }));
                return new EditResult(Revision,
                [
                    new Diagnostic(DiagnosticSeverity.Error, "REDO_EMPTY",
                        "やり直し可能な編集がありません。", null),
                ]);
            }

            var target = _redoStack[^1];
            _redoStack.RemoveAt(_redoStack.Count - 1);
            _undoStack.Add(_currentXml);
            var result = await RestoreSnapshotAsync(target, cancellationToken).ConfigureAwait(false);
            Audit(AuditAction.ConfigChange, actor: actor, details: JsonSerializer.Serialize(new { operation = "redo", revision = result.Revision }));
            return result;
        }
        finally
        {
            _reloadLock.Release();
        }
    }

    /// <summary>適用前の XML を undo スタックへ push し、redo スタックをクリアする。</summary>
    private void PushUndoSnapshot()
    {
        _undoStack.Add(_currentXml);
        if (_undoStack.Count > MaxHistoryDepth)
        {
            _undoStack.RemoveAt(0);
        }

        _redoStack.Clear();
    }

    private async Task<EditResult> RestoreSnapshotAsync(string xml, CancellationToken cancellationToken)
    {
        var model = BuildModel(xml);
        await TeardownAsync().ConfigureAwait(false);
        _currentXml = xml;
        await ReloadCoreAsync(model, xml, cancellationToken).ConfigureAwait(false);
        return new EditResult(Revision, []);
    }

    private string ApplyEditToXml(EditRequest request)
    {
        if (IsNodeSet2(_currentXml))
        {
            throw new InvalidOperationException(
                "NodeSet2 由来のアドレス空間では ApplyEdit によるノード単位編集は未対応です。ImportXml で全体を差し替えてください（→ Issue #11）。");
        }

        var doc = XDocument.Parse(_currentXml);
        var ns = XNamespace.Get(SugarParser.ExtensionsNamespace);
        var nodes = doc.Root?.Element(ns + "Nodes")
            ?? throw new InvalidOperationException("AddressSpace/Nodes 要素が見つかりません。");

        switch (request.Kind)
        {
            case EditOperationKind.Add:
            {
                if (string.IsNullOrWhiteSpace(request.XmlFragment))
                {
                    throw new InvalidOperationException("Add には XmlFragment が必要です。");
                }

                var fragment = XElement.Parse(request.XmlFragment);
                if (request.ParentNodeId is not null && fragment.Attribute("ParentNodeId") is null)
                {
                    fragment.SetAttributeValue("ParentNodeId", request.ParentNodeId);
                }

                nodes.Add(fragment);
                break;
            }

            case EditOperationKind.Modify:
            {
                var existing = FindNodeElement(nodes, ns, request.NodeId);
                if (string.IsNullOrWhiteSpace(request.XmlFragment))
                {
                    throw new InvalidOperationException("Modify には XmlFragment が必要です。");
                }

                existing.ReplaceWith(XElement.Parse(request.XmlFragment));
                break;
            }

            case EditOperationKind.ModifyAttributes:
            {
                var existing = FindNodeElement(nodes, ns, request.NodeId);
                if (request.Attributes is null or { Count: 0 })
                {
                    throw new InvalidOperationException("ModifyAttributes には Attributes が必要です。");
                }

                foreach (var (name, value) in request.Attributes)
                {
                    if (string.IsNullOrEmpty(value))
                    {
                        existing.Attributes().FirstOrDefault(a => a.Name.LocalName == name)?.Remove();
                    }
                    else
                    {
                        existing.SetAttributeValue(name, value);
                    }
                }

                break;
            }

            case EditOperationKind.SetDriverMapping:
            {
                var existing = FindNodeElement(nodes, ns, request.NodeId);
                var attributes = request.Attributes
                    ?? throw new InvalidOperationException("SetDriverMapping には Attributes が必要です。");

                attributes.TryGetValue("DeviceId", out var deviceId);
                var mapping = existing.Element(ns + "DriverMapping");
                if (string.IsNullOrWhiteSpace(deviceId))
                {
                    // 割当解除（解除後は品質 Bad になる — 影響は UI 側で確認する → Issue #65）
                    mapping?.Remove();
                }
                else
                {
                    if (mapping is null)
                    {
                        mapping = new XElement(ns + "DriverMapping");
                        InsertSugarChild(existing, ns, mapping);
                    }
                    else
                    {
                        mapping.RemoveAttributes();
                    }

                    foreach (var (name, value) in attributes)
                    {
                        if (name is "RangeLow" or "RangeHigh" || string.IsNullOrEmpty(value))
                        {
                            continue;
                        }

                        mapping.SetAttributeValue(name, value);
                    }
                }

                // レンジ（→ <uaether:EURange>。RangeLow / RangeHigh の両方が空なら削除）
                if (attributes.ContainsKey("RangeLow") || attributes.ContainsKey("RangeHigh"))
                {
                    var low = attributes.GetValueOrDefault("RangeLow");
                    var high = attributes.GetValueOrDefault("RangeHigh");
                    var range = existing.Element(ns + "EURange");
                    if (string.IsNullOrWhiteSpace(low) && string.IsNullOrWhiteSpace(high))
                    {
                        range?.Remove();
                    }
                    else
                    {
                        if (range is null)
                        {
                            range = new XElement(ns + "EURange");
                            InsertSugarChild(existing, ns, range);
                        }

                        range.SetAttributeValue("Low", low);
                        range.SetAttributeValue("High", high);
                    }
                }

                break;
            }

            case EditOperationKind.Remove:
            {
                var existing = FindNodeElement(nodes, ns, request.NodeId);
                var children = nodes.Elements(ns + "Node")
                    .Where(e => (string?)e.Attribute("ParentNodeId") == request.NodeId)
                    .ToArray();
                if (children.Length > 0 && !request.Cascade)
                {
                    throw new InvalidOperationException(
                        $"子ノードが {children.Length} 件あるため削除できません。cascade を指定してください。");
                }

                foreach (var child in children)
                {
                    child.Remove();
                }

                existing.Remove();
                break;
            }

            case EditOperationKind.Move:
            {
                var existing = FindNodeElement(nodes, ns, request.NodeId);
                if (request.ParentNodeId is null)
                {
                    throw new InvalidOperationException("Move には ParentNodeId が必要です。");
                }

                if (request.ParentNodeId == request.NodeId)
                {
                    throw new InvalidOperationException("自分自身を親にすることはできません。");
                }

                existing.SetAttributeValue("ParentNodeId", request.ParentNodeId);
                break;
            }
        }

        return doc.ToString();
    }

    /// <summary>NodeType の XSD シーケンス順（→ uaether-sugar.xsd NodeType）。</summary>
    private static readonly string[] SugarChildOrder =
    [
        "DeviceRef", "DriverMapping", "Transform", "EngineeringUnits", "EURange", "InstrumentRange",
        "ValuePrecision", "AlarmLimits", "StateMachine", "SceneObject", "StateMapping", "Arguments",
        "Operation", "Publish",
    ];

    /// <summary>Node 子要素を XSD シーケンス順を保つ位置に挿入する（→ Issue #65）。</summary>
    private static void InsertSugarChild(XElement node, XNamespace ns, XElement child)
    {
        var order = Array.IndexOf(SugarChildOrder, child.Name.LocalName);
        var after = node.Elements()
            .LastOrDefault(e => e.Name.Namespace == ns
                && Array.IndexOf(SugarChildOrder, e.Name.LocalName) is var idx && idx >= 0 && idx < order);
        if (after is not null)
        {
            after.AddAfterSelf(child);
        }
        else if (node.Elements().FirstOrDefault(e => e.Name.Namespace == ns) is { } first)
        {
            first.AddBeforeSelf(child);
        }
        else
        {
            node.Add(child);
        }
    }

    /// <summary>設定済みのデバイス ID 一覧（Uaether:Devices、→ Issue #65 の割当検証）。</summary>
    private IEnumerable<string> ConfiguredDeviceIds() =>
        _configuration.GetSection("Uaether:Devices")
            .GetChildren()
            .Select(section => section["DeviceId"] ?? section.Key)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id!)!;

    private static XElement FindNodeElement(XElement nodes, XNamespace ns, string? nodeId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nodeId);
        return nodes.Elements(ns + "Node").FirstOrDefault(e => (string?)e.Attribute("NodeId") == nodeId)
            ?? throw new KeyNotFoundException($"NodeId {nodeId} のノードが見つかりません。");
    }

    /// <summary>変数に値を書く（Outbound 変換経由、→ §4.6.4）。</summary>
    /// <param name="nodeId">対象ノード。</param>
    /// <param name="value">書く値。</param>
    /// <param name="cancellationToken">取り消し。</param>
    /// <param name="actor">実行者の認証 ID（監査用、→ Issue #3）。</param>
    public async Task<StatusCode> WriteAsync(NodeId nodeId, object value, CancellationToken cancellationToken, string? actor = null)
    {
        var entry = _model.FindNode(nodeId) ?? throw new KeyNotFoundException($"NodeId {nodeId} が見つかりません。");
        var target = AuditTarget(entry);
        var oldValue = _liveValues.GetValueOrDefault(nodeId)?.Value?.ToString();
        if ((entry.AccessLevel & AccessLevel.CurrentWrite) == 0)
        {
            AuditWrite(target, actor, oldValue, value, StatusCode.BadNotWritable);
            return StatusCode.BadNotWritable;
        }

        if (entry.DriverMapping is null)
        {
            AuditWrite(target, actor, oldValue, value, StatusCode.BadWriteNotSupported);
            return StatusCode.BadWriteNotSupported;
        }

        if (!_outboundPipelines.TryGetValue(nodeId, out var outbound) || outbound.Length == 0)
        {
            AuditWrite(target, actor, oldValue, value, StatusCode.BadWriteNotSupported);
            return StatusCode.BadWriteNotSupported;
        }

        if (!_registry.TryGet(entry.DriverMapping.DeviceId, out var registration) ||
            registration.Driver is not IWritableDriver writable)
        {
            AuditWrite(target, actor, oldValue, value, StatusCode.BadNoCommunication);
            return StatusCode.BadNoCommunication;
        }

        var transformed = ApplyPipelines(new DataValue(value), outbound);
        if (!transformed.StatusCode.IsUsable)
        {
            AuditWrite(target, actor, oldValue, value, transformed.StatusCode);
            return transformed.StatusCode;
        }

        var result = await writable.WriteAsync(CreateMapping(entry), transformed.Value!, cancellationToken).ConfigureAwait(false);
        if (result.IsGood)
        {
            _liveValues[nodeId] = new DataValue(value);
            RaiseValues([new LiveValueUpdate(nodeId, _liveValues[nodeId])]);
        }

        AuditWrite(target, actor, oldValue, value, result);
        return result;
    }

    /// <summary>メソッドを呼び出す（方式 A: DriverMapping.WriteValue、→ §8.4.11.2）。</summary>
    /// <param name="methodNodeId">メソッドノード ID。</param>
    /// <param name="cancellationToken">取り消し。</param>
    /// <param name="actor">実行者の認証 ID（監査用、→ Issue #3）。</param>
    public async Task<StatusCode> CallMethodAsync(NodeId methodNodeId, CancellationToken cancellationToken, string? actor = null)
    {
        var entry = _model.FindNode(methodNodeId);
        if (entry is null)
        {
            Audit(AuditAction.Call, methodNodeId.ToString(), actor, success: false, statusCode: "NODE_NOT_FOUND");
            throw new KeyNotFoundException($"NodeId {methodNodeId} が見つかりません。");
        }

        var target = AuditTarget(entry);
        if (entry.NodeClass != NodeClass.Method)
        {
            Audit(AuditAction.Call, target, actor, success: false, statusCode: StatusCode.BadNotSupported.ToString());
            return StatusCode.BadNotSupported;
        }

        if (entry.DriverMapping is null)
        {
            Audit(AuditAction.Call, target, actor, success: false, statusCode: StatusCode.BadNotSupported.ToString());
            return StatusCode.BadNotSupported;
        }

        if (!_registry.TryGet(entry.DriverMapping.DeviceId, out var registration) ||
            registration.Driver is not IWritableDriver writable)
        {
            Audit(AuditAction.Call, target, actor, success: false, statusCode: StatusCode.BadNoCommunication.ToString());
            return StatusCode.BadNoCommunication;
        }

        var writeTarget = entry.DriverMapping.WriteTarget ?? entry.DriverMapping.Address;
        if (writeTarget is null || entry.DriverMapping.WriteValue is null)
        {
            Audit(AuditAction.Call, target, actor, success: false, statusCode: StatusCode.BadNotSupported.ToString());
            return StatusCode.BadNotSupported;
        }

        var value = ConvertMethodValue(entry.DriverMapping.WriteValue, entry.DriverMapping.DataType);
        var mapping = new NodeMapping
        {
            NodeId = entry.NodeId,
            DeviceId = entry.DriverMapping.DeviceId,
            Address = writeTarget,
            RegisterType = entry.DriverMapping.RegisterType,
            DataType = entry.DriverMapping.DataType,
            ByteOrder = entry.DriverMapping.ByteOrder,
        };
        var result = await writable.WriteAsync(mapping, value, cancellationToken).ConfigureAwait(false);
        if (result.IsGood)
        {
            // 書き込み先と同じアドレスを持つ Variable のライブ値を更新する
            foreach (var variable in _model.Nodes
                .Where(n => n.IsVariable && n.DriverMapping?.Address == writeTarget))
            {
                _liveValues[variable.NodeId] = new DataValue(value);
            }

            RaiseValues(_model.Nodes
                .Where(n => n.IsVariable && n.DriverMapping?.Address == writeTarget)
                .Select(n => new LiveValueUpdate(n.NodeId, _liveValues[n.NodeId]))
                .ToArray());
        }

        Audit(AuditAction.Call, target, actor, newValue: value?.ToString(), success: result.IsGood,
            statusCode: result.IsGood ? null : result.ToString());
        return result;
    }

    private static object ConvertMethodValue(string writeValue, string? dataType) => dataType switch
    {
        "Boolean" => bool.Parse(writeValue),
        "Int32" => int.Parse(writeValue, System.Globalization.CultureInfo.InvariantCulture),
        "Double" => double.Parse(writeValue, System.Globalization.CultureInfo.InvariantCulture),
        "String" or null => writeValue,
        _ => writeValue,
    };

    /// <summary>デバイスを接続する。</summary>
    /// <param name="deviceId">デバイス ID。</param>
    /// <param name="cancellationToken">取り消し。</param>
    /// <param name="actor">実行者の認証 ID（監査用、→ Issue #3）。</param>
    public async Task ConnectDeviceAsync(string deviceId, CancellationToken cancellationToken, string? actor = null)
    {
        try
        {
            var registration = GetRegistration(deviceId);
            await registration.Driver.ConnectAsync(cancellationToken).ConfigureAwait(false);
            Audit(AuditAction.Connect, deviceId, actor, isVirtual: IsVirtualProtocol(registration.Driver.ProtocolName));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Audit(AuditAction.Connect, deviceId, actor, success: false, statusCode: ex.GetType().Name, details: ex.Message,
                isVirtual: TryGetIsVirtual(deviceId));
            throw;
        }
    }

    /// <summary>デバイスを今すぐ再接続する（自動バックオフを待たない、→ Issue #61 / V6）。</summary>
    /// <param name="deviceId">デバイス ID。</param>
    /// <param name="cancellationToken">取り消し。</param>
    /// <param name="actor">実行者の認証 ID（監査用、→ Issue #3）。</param>
    public async Task ReconnectDeviceAsync(string deviceId, CancellationToken cancellationToken, string? actor = null)
    {
        try
        {
            var registration = GetRegistration(deviceId);
            await registration.Driver.ReconnectAsync(cancellationToken).ConfigureAwait(false);
            Audit(AuditAction.Reconnect, deviceId, actor, isVirtual: IsVirtualProtocol(registration.Driver.ProtocolName));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Audit(AuditAction.Reconnect, deviceId, actor, success: false, statusCode: ex.GetType().Name, details: ex.Message,
                isVirtual: TryGetIsVirtual(deviceId));
            throw;
        }
    }

    /// <summary>デバイスを切断する。</summary>
    /// <param name="deviceId">デバイス ID。</param>
    /// <param name="cancellationToken">取り消し。</param>
    /// <param name="actor">実行者の認証 ID（監査用、→ Issue #3）。</param>
    public async Task DisconnectDeviceAsync(string deviceId, CancellationToken cancellationToken, string? actor = null)
    {
        try
        {
            var registration = GetRegistration(deviceId);
            await registration.Driver.DisconnectAsync(cancellationToken).ConfigureAwait(false);
            Audit(AuditAction.Disconnect, deviceId, actor, isVirtual: IsVirtualProtocol(registration.Driver.ProtocolName));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Audit(AuditAction.Disconnect, deviceId, actor, success: false, statusCode: ex.GetType().Name, details: ex.Message,
                isVirtual: TryGetIsVirtual(deviceId));
            throw;
        }
    }

    /// <summary>ライブ値更新を購読する。</summary>
    public IDisposable SubscribeValues(EventHandler<LiveValueEventArgs> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        ValuesChanged += handler;
        return new EventSubscription(() => ValuesChanged -= handler);
    }

    /// <summary>アドレス空間変更を購読する。</summary>
    public IDisposable SubscribeAddressSpace(EventHandler<int> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        AddressSpaceChanged += handler;
        return new EventSubscription(() => AddressSpaceChanged -= handler);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await TeardownAsync().ConfigureAwait(false);
        _cts.Dispose();
        _reloadLock.Dispose();
        GC.SuppressFinalize(this);
    }

    private DeviceRegistration GetRegistration(string deviceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        if (!_registry.TryGet(deviceId, out var registration))
        {
            throw new KeyNotFoundException($"デバイス '{deviceId}' は登録されていません。");
        }

        return registration;
    }

    /// <summary>監査ログへ記録する（→ Issue #3 / §9.3）。監査サービス未設定時は no-op。</summary>
    private void Audit(
        AuditAction action,
        string? target = null,
        string? actor = null,
        string? oldValue = null,
        string? newValue = null,
        bool success = true,
        string? statusCode = null,
        string? details = null,
        bool? isVirtual = null)
    {
        _auditLog?.Log(new AuditEntry(action, target, actor, oldValue, newValue, success, statusCode, details, isVirtual));
    }

    /// <summary>プロトコル名から仮想設備かを判定する（→ Issue #61 / V7）。</summary>
    private static bool IsVirtualProtocol(string protocol) =>
        string.Equals(protocol, VirtualDriver.Protocol, StringComparison.Ordinal);

    /// <summary>登録済みデバイスの仮想フラグ（未登録なら null、監査失敗パス用）。</summary>
    private bool? TryGetIsVirtual(string deviceId) =>
        _registry.TryGet(deviceId, out var registration) ? IsVirtualProtocol(registration.Driver.ProtocolName) : null;

    /// <summary>書込み監査を記録する（→ §9.3「書込み監査は無効化できない」）。</summary>
    private void AuditWrite(string target, string? actor, string? oldValue, object newValue, StatusCode statusCode)
    {
        Audit(AuditAction.Write, target, actor,
            oldValue: oldValue,
            newValue: newValue.ToString(),
            success: statusCode.IsGood,
            statusCode: statusCode.IsGood ? null : statusCode.ToString());
    }

    /// <summary>監査ログ用の対象表記（NodeId + 表示名）。</summary>
    private static string AuditTarget(NodeEntry entry) => $"{entry.NodeId} ({entry.DisplayName.Text})";

    /// <summary>ルート要素が <c>UANodeSet</c> なら NodeSet2 と判定する（→ §4.1 / Issue #11）。</summary>
    private static bool IsNodeSet2(string xml)
    {
        try
        {
            return XDocument.Parse(xml).Root?.Name.LocalName == "UANodeSet";
        }
        catch (System.Xml.XmlException)
        {
            return false; // 解析エラーは糖衣パーサ側で報告する
        }
    }

    private AddressSpaceModel BuildModel(string xml)
    {
        if (IsNodeSet2(xml))
        {
            // NodeSet2 は内部表現そのもの（→ §4.1）。変換せずロードする（→ §4.4）
            var nodeSet2Model = new NodeSet2Loader().Load(xml);
            ValidateSemantics(nodeSet2Model);
            return nodeSet2Model;
        }

        var document = new SugarParser().Parse(xml, File.Exists(_schemaPath) ? _schemaPath : null);
        var model = SugarNormalizer.Normalize(document, _nodeIdMap);
        ValidateSemantics(model);
        return model;
    }

    private static void ValidateSemantics(AddressSpaceModel model)
    {
        var diagnostics = new SemanticValidator().Validate(model);
        var errors = diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        if (errors.Length > 0)
        {
            throw new AddressSpaceException(
                $"セマンティック検証で {errors.Length} 件のエラー: {string.Join(" / ", errors.Select(e => $"{e.Code}: {e.Message}"))}");
        }
    }

    private async Task ReloadCoreAsync(AddressSpaceModel model, string xml, CancellationToken cancellationToken)
    {
        _model = model;
        _liveValues.Clear();
        _inboundPipelines.Clear();
        _outboundPipelines.Clear();

        foreach (var entry in model.Nodes.Where(n => n.IsVariable && n.DriverMapping is not null))
        {
            _inboundPipelines[entry.NodeId] = GetPipelines(entry, TransformDirection.Inbound);
            _outboundPipelines[entry.NodeId] = GetPipelines(entry, TransformDirection.Outbound);
        }

        _registry = new DeviceRegistry();
        _drivers = await CreateAndConnectDriversAsync(model, _registry, cancellationToken).ConfigureAwait(false);
        SubscribeLiveValues(model);
        await StartUaServerAsync(model, cancellationToken).ConfigureAwait(false);

        var revision = Interlocked.Increment(ref _revision);
        PersistNodeIdMap();
        AddressSpaceChanged?.Invoke(this, revision);
    }

    private void PersistNodeIdMap()
    {
        if (string.IsNullOrWhiteSpace(_nodeIdMapPath))
        {
            return;
        }

        try
        {
            NodeIdMapStore.Save(_nodeIdMapPath, _nodeIdMap);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AddressSpaceException)
        {
            // 永続化失敗でも稼働は継続する（採番進みは失われるが、現プロセス内の一貫性は保たれる）
            NodeIdMapPersistFailedLog(_logger, _nodeIdMapPath, ex.Message, null);
        }
    }

    private async Task TeardownAsync()
    {
        foreach (var subscription in _valueSubscriptions)
        {
            subscription.Dispose();
        }

        _valueSubscriptions.Clear();

        if (_serverHost is not null)
        {
            await _serverHost.StopAsync().ConfigureAwait(false);
            _serverHost = null;
        }

        _eventHistoryStore?.Dispose();
        _eventHistoryStore = null;

        foreach (var driver in _drivers)
        {
            await driver.DisconnectAsync(CancellationToken.None).ConfigureAwait(false);
            await driver.DisposeAsync().ConfigureAwait(false);
        }

        _drivers = [];
    }

    private async Task StartUaServerAsync(AddressSpaceModel model, CancellationToken cancellationToken)
    {
        var serverSection = _configuration.GetSection("Uaether:Server");
        var serverOptions = new UaetherServerOptions { BaseAddresses = [] };
        serverSection.Bind(serverOptions);
        if (serverOptions.BaseAddresses.Length == 0)
        {
            serverOptions.BaseAddresses = ["opc.tcp://localhost:4840/uaether"];
        }

        // PKI とイベント履歴は未設定時にカレントディレクトリ基準だとサービス起動で別場所に書かれるため、
        // データルート基準で解決する（→ docs/RELEASE.md）
        if (string.IsNullOrWhiteSpace(serverSection["PkiRootPath"]))
        {
            serverOptions.PkiRootPath = Path.Combine(DataPaths.DataRoot, "pki");
        }

        if (serverOptions.EventHistoryPath is { } configuredHistoryPath)
        {
            serverOptions.EventHistoryPath = DataPaths.Resolve(configuredHistoryPath, configuredHistoryPath);
        }

        var eventHistory = serverOptions.EventHistoryPath is { } historyPath
            ? new SqliteEventHistoryStore(historyPath)
            : null;
        _eventHistoryStore = eventHistory;

        var nodeManagerFactory = new UaetherNodeManagerFactory(
            model,
            _registry,
            serverOptions.DefaultSamplingInterval,
            _loggerFactory.CreateLogger<UaetherNodeManager>(),
            _auditLog,
            _resourceGuard,
            _authorization,
            eventHistory,
            serverOptions.EventRetainSize);
        var host = new UaetherServerHost(
            serverOptions,
            nodeManagerFactory,
            _loggerFactory.CreateLogger<UaetherServerHost>(),
            _auditLog);
        try
        {
            await host.StartAsync(cancellationToken).ConfigureAwait(false);
            _serverHost = host;
            _nodeManagerFactory = nodeManagerFactory;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Opc.Ua.ServiceResultException)
        {
            // Method / ObjectType など未対応ノードがあっても UI / gRPC は継続する
            UaServerFailedLog(_logger, $"{ex} / INNER: {ex.InnerException}", null);
            await host.DisposeAsync().ConfigureAwait(false);
        }
    }

    private void SubscribeLiveValues(AddressSpaceModel model)
    {
        foreach (var entry in model.Nodes.Where(n => n.IsVariable && n.DriverMapping is not null))
        {
            if (!_registry.TryGet(entry.DriverMapping!.DeviceId, out var registration) ||
                registration.Driver is not IReadableDriver readable)
            {
                continue;
            }

            var mapping = CreateMapping(entry);
            var nodeId = entry.NodeId;
            var inbound = _inboundPipelines[nodeId];
            var subscription = readable.Subscribe(
                [mapping],
                TimeSpan.FromMilliseconds(250),
                raw => OnDriverValue(nodeId, inbound, raw));
            _valueSubscriptions.Add(subscription);
        }
    }

    private void OnDriverValue(NodeId nodeId, CompiledTransformPipeline[] inbound, DataValue raw)
    {
        var transformed = ApplyPipelines(raw, inbound);
        _liveValues[nodeId] = transformed;
        RaiseValues([new LiveValueUpdate(nodeId, transformed)]);
    }

    private void RaiseValues(IReadOnlyList<LiveValueUpdate> updates)
    {
        try
        {
            ValuesChanged?.Invoke(this, new LiveValueEventArgs(updates));
        }
        catch (Exception ex) when (ex is ObjectDisposedException or OperationCanceledException)
        {
            // 購読者解除中は正常
        }
    }

    private static NodeMapping CreateMapping(NodeEntry entry)
    {
        var declaration = entry.DriverMapping!;
        return new NodeMapping
        {
            NodeId = entry.NodeId,
            DeviceId = declaration.DeviceId,
            Address = declaration.Address!,
            RegisterType = declaration.RegisterType,
            DataType = declaration.DataType ?? entry.DataType,
            ByteOrder = declaration.ByteOrder,
            ElementStride = declaration.ElementStride,
            CountAddress = declaration.CountAddress,
            WriteAddress = declaration.WriteTarget,
        };
    }

    private static DataValue ApplyPipelines(DataValue value, CompiledTransformPipeline[] pipelines)
    {
        var result = value;
        foreach (var pipeline in pipelines)
        {
            var transformed = pipeline.Apply(result.Value, result.StatusCode, result.SourceTimestamp);
            if (!transformed.IsSuccess)
            {
                return new DataValue(result.Value, transformed.Value.StatusCode, result.SourceTimestamp);
            }

            result = transformed.Value;
        }

        return result;
    }

    private static CompiledTransformPipeline[] GetPipelines(NodeEntry entry, TransformDirection direction) =>
        entry.Transforms
            .Where(p => p.Enabled && (p.Direction == direction || p.Direction == TransformDirection.Both))
            .Select(TransformPipelineCompiler.Compile)
            .ToArray();

    private async Task<IReadOnlyList<IDriver>> CreateAndConnectDriversAsync(
        AddressSpaceModel model,
        DeviceRegistry registry,
        CancellationToken cancellationToken)
    {
        var deviceConfigurations = _configuration.GetSection("Uaether:Devices")
            .GetChildren()
            .Where(section => section.GetValue("Enabled", true))
            .Select(ParseDeviceConfiguration)
            .ToDictionary(c => c.DeviceId, StringComparer.Ordinal);
        var requiredDeviceIds = model.Nodes
            .Where(n => n.DriverMapping is not null)
            .Select(n => n.DriverMapping!.DeviceId)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (deviceConfigurations.Count == 0 && requiredDeviceIds.Length == 0)
        {
            return [];
        }

        foreach (var deviceId in requiredDeviceIds)
        {
            if (!deviceConfigurations.ContainsKey(deviceId))
            {
                throw new InvalidOperationException(
                    $"AddressSpace が参照するデバイス '{deviceId}' の設定が Uaether:Devices にありません。");
            }
        }

        var drivers = new List<IDriver>(requiredDeviceIds.Length);
        try
        {
            foreach (var deviceId in requiredDeviceIds)
            {
                var deviceConfiguration = deviceConfigurations[deviceId];
                var factory = CreateDriverFactory(deviceConfiguration.Protocol);
                var driver = factory.Create(
                    deviceId,
                    deviceConfiguration,
                    _loggerFactory.CreateLogger(factory.GetType()));
                if (driver is VirtualDriver virtualDriver)
                {
                    ConfigureVirtualDriver(virtualDriver, model, deviceId);
                }

                registry.Register(deviceConfiguration, driver);
                drivers.Add(driver);
                await driver.ConnectAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch
        {
            foreach (var driver in drivers)
            {
                await driver.DisconnectAsync(CancellationToken.None).ConfigureAwait(false);
                await driver.DisposeAsync().ConfigureAwait(false);
            }

            throw;
        }

        return drivers;
    }

    private static void ConfigureVirtualDriver(VirtualDriver driver, AddressSpaceModel model, string deviceId)
    {
        foreach (var mapping in model.Nodes
            .Where(n => n.DriverMapping?.DeviceId == deviceId)
            .Select(n => n.DriverMapping!))
        {
            var address = mapping.Address;
            if (string.IsNullOrEmpty(address))
            {
                continue;
            }

            switch (address)
            {
                case "Temperature":
                    driver.SetWaveform(address, new Waveform(WaveformKind.Sine, Amplitude: 5, Offset: 20));
                    break;
                case "Pressure":
                    driver.SetWaveform(address, new Waveform(WaveformKind.Ramp, Amplitude: 3, Offset: 1, PeriodSec: 8));
                    break;
                case "Counter":
                    driver.SetWaveform(address, new Waveform(WaveformKind.Ramp, Amplitude: 100, Offset: 0, PeriodSec: 10));
                    break;
                case "Setpoint":
                    driver.SetValue(address, 75.0);
                    break;
                case "RunState":
                    driver.SetValue(address, "RUNNING");
                    break;
                default:
                    driver.SetWaveform(address, new Waveform(WaveformKind.Sine, Amplitude: 1, Offset: 0));
                    break;
            }
        }
    }

    private static DeviceConnectionConfig ParseDeviceConfiguration(IConfigurationSection section)
    {
        var deviceId = section["DeviceId"] ?? section.Key;
        var protocol = section["Protocol"] ?? throw new InvalidOperationException(
            $"Uaether:Devices:{deviceId}:Protocol が必要です。");
        var extra = section.GetSection("Extra")
            .GetChildren()
            .ToDictionary(child => child.Key, child => child.Value ?? string.Empty, StringComparer.OrdinalIgnoreCase);

        return new DeviceConnectionConfig
        {
            DeviceId = deviceId,
            Protocol = protocol,
            DisplayName = section["DisplayName"] ?? deviceId,
            Enabled = section.GetValue("Enabled", true),
            Host = section["Host"],
            Port = section.GetValue<int?>("Port"),
            ConnectTimeout = TimeSpan.FromMilliseconds(section.GetValue("ConnectTimeoutMs", 5000)),
            ReadTimeout = TimeSpan.FromMilliseconds(section.GetValue("ReadTimeoutMs", 2000)),
            Extra = extra,
        };
    }

    private static IDriverFactory CreateDriverFactory(string protocol) =>
        protocol switch
        {
            VirtualDriver.Protocol => new VirtualDriverFactory(),
            ModbusTcpDriver.Protocol => new ModbusDriverFactory(),
            _ => throw new InvalidOperationException($"未対応のドライバプロトコルです: {protocol}"),
        };

    private sealed class EventSubscription(Action unsubscribe) : IDisposable
    {
        private Action? _unsubscribe = unsubscribe;

        public void Dispose()
        {
            var action = Interlocked.Exchange(ref _unsubscribe, null);
            action?.Invoke();
        }
    }
}

/// <summary>ライブ値付きノード。</summary>
/// <param name="Entry">ノード宣言。</param>
/// <param name="Value">最新のライブ値（未受信なら null）。</param>
public sealed record LiveNode(NodeEntry Entry, DataValue? Value);
