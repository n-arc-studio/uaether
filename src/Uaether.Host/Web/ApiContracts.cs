using Uaether.AddressSpace;
using Uaether.Core;
using Uaether.Drivers.Abstractions;

namespace Uaether.Host.Web;

/// <summary>REST / SignalR の共通 DTO（→ Issue #54 / UIUX.md B1）。</summary>
/// <remarks>
/// 型は gRPC（<c>uaether/api.proto</c>）と同じ意味を持たせ、クライアント差し替えで意味が変わらないようにする
/// （→ DESIGN.md §12.3「Godot と同一の API を使い機能の正本を分けない」）。
/// </remarks>
public static class ApiContracts
{
    /// <summary>診断 1 件（→ §5.3.1 の Diagnostic）。</summary>
    /// <param name="Severity">重大度（<c>info</c> / <c>warning</c> / <c>error</c>）。</param>
    /// <param name="Code">安定した文字列コード。</param>
    /// <param name="Message">メッセージ（en フォールバック）。</param>
    /// <param name="Path">該当ノード ID（無ければ null、編集画面でジャンプ可能にする）。</param>
    public sealed record DiagnosticDto(string Severity, string Code, string Message, string? Path);

    /// <summary>エラーモデル（→ §5.3.1 の UaetherError と 1:1）。</summary>
    /// <param name="Code">安定した文字列コード（クライアントの分岐に使う）。</param>
    /// <param name="MessageKey">i18n キー（→ §12.7.2）。</param>
    /// <param name="Message">en フォールバックのメッセージ。</param>
    /// <param name="Diagnostics">検証診断（検証系エラーのみ載る）。</param>
    public sealed record ApiErrorDto(string Code, string MessageKey, string Message, IReadOnlyList<DiagnosticDto> Diagnostics);

    /// <summary>ライブ値 1 件。</summary>
    /// <param name="NodeId">ノード ID（<c>ns=1;i=5001</c> 表記）。</param>
    /// <param name="Value">変換後の値（構造体などは JSON に正規化）。</param>
    /// <param name="StatusCode">UA ステータスコードの数値。</param>
    /// <param name="Severity">品質の粒度（<c>good</c> / <c>uncertain</c> / <c>bad</c>、UI の色分け用）。</param>
    /// <param name="SourceTimestamp">ソースタイムスタンプ。</param>
    /// <param name="ServerTimestamp">サーバータイムスタンプ。</param>
    public sealed record LiveValueDto(
        string NodeId,
        object? Value,
        uint StatusCode,
        string Severity,
        DateTimeOffset SourceTimestamp,
        DateTimeOffset ServerTimestamp);

    /// <summary>ノード宣言のスナップショット。</summary>
    /// <param name="NodeId">ノード ID。</param>
    /// <param name="BrowseName">BrowseName。</param>
    /// <param name="DisplayName">表示名。</param>
    /// <param name="NodeClass">ノードクラス（<c>variable</c> 等の小文字）。</param>
    /// <param name="ParentNodeId">親ノード ID（ルートは null）。</param>
    /// <param name="DataType">データ型（Variable のみ）。</param>
    /// <param name="AccessLevel">アクセスレベルのフラグ名（<c>CurrentRead|CurrentWrite</c>）。</param>
    /// <param name="ValueRank">ValueRank（0=配列でない / 1..n=次元数、→ §4.5.1 / Issue #64）。</param>
    /// <param name="DeviceId">割当デバイス ID（未割当は null）。</param>
    /// <param name="Unit">単位記号（EngineeringUnits、未宣言は null → Issue #71）。</param>
    public sealed record NodeDto(
        string NodeId,
        string BrowseName,
        string DisplayName,
        string NodeClass,
        string? ParentNodeId,
        string? DataType,
        string AccessLevel,
        int ValueRank,
        string? DeviceId,
        string? Unit);

    /// <summary>ライブ値表（ノード宣言 + 最新値）。</summary>
    /// <param name="Revision">アドレス空間リビジョン。</param>
    /// <param name="Nodes">ノード一覧。</param>
    public sealed record LiveNodesDto(int Revision, IReadOnlyList<NodeDto> Nodes);

    /// <summary>デバイス状態。</summary>
    /// <param name="DeviceId">デバイス ID。</param>
    /// <param name="Protocol">ドライバプロトコル。</param>
    /// <param name="DisplayName">表示名。</param>
    /// <param name="State">接続状態（<c>connected</c> / <c>connecting</c> / <c>disconnected</c> / <c>error</c> / <c>disabled</c>）。</param>
    /// <param name="NodeCount">割当ノード数。</param>
    /// <param name="IsVirtual">仮想設備か（→ Issue #61 / V7、§9.1「UI・監査ログで明示」）。</param>
    public sealed record DeviceDto(
        string DeviceId,
        string Protocol,
        string DisplayName,
        string State,
        int NodeCount,
        bool IsVirtual);

    /// <summary>診断スナップショット（→ §12.1）。</summary>
    /// <param name="StartTime">起動時刻。</param>
    /// <param name="Uptime">稼働時間。</param>
    /// <param name="WorkingSetMb">ワーキングセット（MB）。</param>
    /// <param name="DeviceTotal">デバイス総数。</param>
    /// <param name="DeviceOnline">接続済みデバイス数。</param>
    /// <param name="NodeCount">ノード数。</param>
    /// <param name="Revision">アドレス空間リビジョン。</param>
    /// <param name="UaServerRunning">OPC UA サーバー起動中か。</param>
    /// <param name="SessionCount">アクティブセッション数。</param>
    /// <param name="MonitoredItemCount">アクティブ MonitoredItem 数。</param>
    /// <param name="IsReady">レディネス（→ §12.1）。</param>
    public sealed record DiagnosticsDto(
        DateTimeOffset StartTime,
        TimeSpan Uptime,
        double WorkingSetMb,
        int DeviceTotal,
        int DeviceOnline,
        int NodeCount,
        int Revision,
        bool UaServerRunning,
        int SessionCount,
        int MonitoredItemCount,
        bool IsReady);

    /// <summary>アドレス空間+xml。</summary>
    /// <param name="Revision">リビジョン（編集時の楽観的ロックに使う）。</param>
    /// <param name="Xml">糖衣 XML（編集対象の正本）。</param>
    /// <param name="Diagnostics">現状の検証診断。</param>
    /// <param name="CanUndo">取り消し可能か（→ Issue #63 / A12 のボタン連動）。</param>
    /// <param name="CanRedo">やり直し可能か（→ Issue #63 / A12 のボタン連動）。</param>
    public sealed record AddressSpaceDto(
        int Revision,
        string Xml,
        IReadOnlyList<DiagnosticDto> Diagnostics,
        bool CanUndo,
        bool CanRedo);

    /// <summary>XML 検証リクエスト。</summary>
    /// <param name="Xml">検証する糖衣 XML。</param>
    public sealed record ValidateRequest(string Xml);

    /// <summary>検証結果。</summary>
    /// <param name="Valid">error 診断が無いか。</param>
    /// <param name="Diagnostics">全診断。</param>
    public sealed record ValidateResponse(bool Valid, IReadOnlyList<DiagnosticDto> Diagnostics);

    /// <summary>適用前プレビュー（差分）結果（→ Issue #63 / UIUX.md §7 A4）。</summary>
    /// <param name="Revision">現リビジョン（適用後は Revision+1）。</param>
    /// <param name="UnifiedDiff">unified diff 本文（変更なしなら空）。</param>
    /// <param name="AddedNodes">追加ノード数。</param>
    /// <param name="ModifiedNodes">変更ノード数。</param>
    /// <param name="RemovedNodes">削除ノード数。</param>
    /// <param name="AffectedNodes">影響ノード数の合計（未保存バッジの N）。</param>
    /// <param name="StagesBefore">現 XML の変換段数。</param>
    /// <param name="StagesAfter">ドラフトの変換段数。</param>
    /// <param name="Diagnostics">検証診断（解析失敗時の PARSE_ERROR を含む）。</param>
    public sealed record AddressSpaceDiffDto(
        int Revision,
        string UnifiedDiff,
        int AddedNodes,
        int ModifiedNodes,
        int RemovedNodes,
        int AffectedNodes,
        int StagesBefore,
        int StagesAfter,
        IReadOnlyList<DiagnosticDto> Diagnostics);

    /// <summary>インポートリクエスト（→ Issue #11）。</summary>
    /// <param name="Content">XML 本文（NodeSet2 はルート要素で自動判別）。</param>
    /// <param name="DryRun">検証のみで適用しないか。</param>
    public sealed record ImportRequest(string Content, bool DryRun);

    /// <summary>編集リクエスト（楽観的ロック必須、→ §5.3.1）。</summary>
    /// <param name="Operation"><c>add</c> / <c>modify</c> / <c>remove</c> / <c>move</c>。</param>
    /// <param name="ExpectedRevision">期待する現リビジョン。不一致は <c>409 REVISION_CONFLICT</c>。</param>
    /// <param name="NodeId">対象ノード ID（add では不要）。</param>
    /// <param name="ParentNodeId">add の親 / move の新親。</param>
    /// <param name="XmlFragment">add / modify の糖衣 XML 断片。</param>
    /// <param name="Cascade">remove で子を cascade 削除するか。</param>
    public sealed record EditRequestBody(
        string Operation,
        int ExpectedRevision,
        string? NodeId,
        string? ParentNodeId,
        string? XmlFragment,
        bool Cascade);

    /// <summary>編集系エンドポイントの結果（ApplyEdit / Undo / Redo）。</summary>
    /// <param name="Revision">適用後のリビジョン。</param>
    /// <param name="CanUndo">取り消し可能か。</param>
    /// <param name="CanRedo">やり直し可能か。</param>
    /// <param name="Diagnostics">警告診断（error はエラーレスポンスになるためここには来ない）。</param>
    public sealed record EditResponse(
        int Revision,
        bool CanUndo,
        bool CanRedo,
        IReadOnlyList<DiagnosticDto> Diagnostics);

    /// <summary>ノード属性の部分更新リクエスト（→ Issue #64 / UIUX.md §7 A1）。</summary>
    /// <remarks>null のフィールドは変更なし。ValueRank は 0 で「配列でない」を明示（子要素＝DriverMapping は保持される）。</remarks>
    /// <param name="ExpectedRevision">期待する現リビジョン。不一致は <c>409 REVISION_CONFLICT</c>。</param>
    /// <param name="BrowseName">BrowseName（変更時のみ）。</param>
    /// <param name="DisplayName">DisplayName（変更時のみ）。</param>
    /// <param name="NodeClass">NodeClass（変更時のみ）。</param>
    /// <param name="DataType">Variable の DataType（変更時のみ）。</param>
    /// <param name="AccessLevel">Variable の AccessLevel（<c>CurrentRead|CurrentWrite</c>、変更時のみ）。</param>
    /// <param name="ValueRank">ValueRank（0=配列でない / 1..n=次元数、変更時のみ）。</param>
    public sealed record NodeAttributesRequest(
        int ExpectedRevision,
        string? BrowseName,
        string? DisplayName,
        string? NodeClass,
        string? DataType,
        string? AccessLevel,
        int? ValueRank);

    /// <summary>ノードのドライバ割当（→ Issue #65 / UIUX.md §7 A15。未割当は DeviceId=null）。</summary>
    /// <param name="NodeId">対象ノード ID。</param>
    /// <param name="DeviceId">割当デバイス ID（未割当は null）。</param>
    /// <param name="RegisterType">レジスタ種別（Modbus: Holding / Coil / Input）。</param>
    /// <param name="Address">アドレス。</param>
    /// <param name="SrcType">設備側のデータ型（DriverMapping の DataType 属性）。</param>
    /// <param name="Scale">スケール（未設定は "1"）。</param>
    /// <param name="Offset">オフセット（未設定は "0"）。</param>
    /// <param name="Unit">単位。</param>
    /// <param name="WriteTarget">Method の書き込み先。</param>
    /// <param name="WriteValue">Method の書き込み値。</param>
    /// <param name="RangeLow">レンジ下限（EURange、未設定は null）。</param>
    /// <param name="RangeHigh">レンジ上限（EURange、未設定は null）。</param>
    public sealed record DriverMappingDto(
        string NodeId,
        string? DeviceId,
        string? RegisterType,
        string? Address,
        string? SrcType,
        string Scale,
        string Offset,
        string? Unit,
        string? WriteTarget,
        string? WriteValue,
        string? RangeLow,
        string? RangeHigh);

    /// <summary>ドライバ割当の割当 / 更新 / 解除リクエスト（→ Issue #65 / A15。DeviceId が空なら解除）。</summary>
    /// <param name="ExpectedRevision">期待リビジョン（不一致は REVISION_CONFLICT）。</param>
    /// <param name="DeviceId">割当先デバイス ID（空 = 割当解除）。</param>
    /// <param name="RegisterType">レジスタ種別。</param>
    /// <param name="Address">アドレス（Method ではラベル切替で WriteTarget に使う）。</param>
    /// <param name="SrcType">設備側のデータ型。</param>
    /// <param name="Scale">スケール（空 = 1 に戻す）。</param>
    /// <param name="Offset">オフセット（空 = 0 に戻す）。</param>
    /// <param name="Unit">単位。</param>
    /// <param name="WriteTarget">Method の書き込み先。</param>
    /// <param name="WriteValue">Method の書き込み値。</param>
    /// <param name="RangeLow">レンジ下限（空 = EURange 削除）。</param>
    /// <param name="RangeHigh">レンジ上限（空 = EURange 削除）。</param>
    public sealed record SetDriverMappingRequest(
        int ExpectedRevision,
        string? DeviceId,
        string? RegisterType,
        string? Address,
        string? SrcType,
        string? Scale,
        string? Offset,
        string? Unit,
        string? WriteTarget,
        string? WriteValue,
        string? RangeLow,
        string? RangeHigh);

    /// <summary>書き込みリクエスト。</summary>
    /// <param name="NodeId">対象ノード ID。</param>
    /// <param name="Value">書込む値（JSON。スキーマ・レンジ検証は Issue #59 で UI 側と共通化する）。</param>
    public sealed record WriteRequestBody(string NodeId, object? Value);

    /// <summary>書き込み結果。</summary>
    /// <param name="NodeId">対象ノード ID。</param>
    /// <param name="StatusCode">UA ステータスコードの数値（<c>0</c> で Good）。</param>
    /// <param name="Severity">品質の粒度。</param>
    public sealed record WriteResultDto(string NodeId, uint StatusCode, string Severity);

    /// <summary>メソッド実行結果。</summary>
    /// <param name="NodeId">Method ノード ID。</param>
    /// <param name="StatusCode">UA ステータスコードの数値。</param>
    /// <param name="Severity">品質の粒度。</param>
    public sealed record CallResultDto(string NodeId, uint StatusCode, string Severity);

    /// <summary>インポート結果（→ Issue #11 の差分集計）。</summary>
    /// <param name="Revision">適用後のリビジョン（dryRun では現リビジョン）。</param>
    /// <param name="Added">新規追加ノード数。</param>
    /// <param name="Modified">置換ノード数。</param>
    /// <param name="Skipped">現モデルにあって新モデルにないノード数。</param>
    /// <param name="Diagnostics">検証診断。</param>
    public sealed record ImportResultDto(
        int Revision,
        int Added,
        int Modified,
        int Skipped,
        IReadOnlyList<DiagnosticDto> Diagnostics);

    /// <summary>ライブ値プッシュ（SignalR <c>ValuesChanged</c>）。</summary>
    /// <param name="Values">更新された値。</param>
    public sealed record ValuesChangedEvent(IReadOnlyList<LiveValueDto> Values);

    /// <summary>ログインリクエスト（→ Issue #55 / AU1）。</summary>
    /// <param name="Username">ユーザー ID。</param>
    /// <param name="Password">平文パスワード（HTTPS 前提、サーバー側でハッシュ検証）。</param>
    public sealed record LoginRequest(string? Username, string? Password);

    /// <summary>ログイン中のユーザー情報（→ AU6 のロール別表示制御）。</summary>
    /// <param name="UserId">ユーザー ID。</param>
    /// <param name="DisplayName">表示名。</param>
    /// <param name="Permissions">権限型名（<c>Read</c> / <c>Write</c> / <c>Admin</c> 等）。</param>
    public sealed record CurrentUserDto(string UserId, string DisplayName, IReadOnlyList<string> Permissions);

    /// <summary>認証状態（→ Issue #56 の初回セットアップ判定）。</summary>
    /// <param name="AuthRequired">認証が強制されているか（ユーザー 1 名以上）。</param>
    /// <param name="NeedsSetup">初期管理者の作成が必要か（ユーザー 0 名）。</param>
    public sealed record AuthStatusDto(bool AuthRequired, bool NeedsSetup);

    /// <summary>初期管理者作成リクエスト（→ Issue #56 / AU5）。</summary>
    /// <param name="Username">ユーザー ID（3 文字以上）。</param>
    /// <param name="Password">平文パスワード（10 文字以上、サーバー側でハッシュ保存）。</param>
    /// <param name="DisplayName">表示名（省略時はユーザー ID）。</param>
    public sealed record SetupRequest(string? Username, string? Password, string? DisplayName);

    /// <summary>監査ログの 1 レコード（→ Issue #68 / §9.3 の表示項目）。</summary>
    public sealed record AuditRecordDto(
        long Id,
        DateTimeOffset Timestamp,
        string Action,
        string? Actor,
        string? Target,
        string? OldValue,
        string? NewValue,
        bool Success,
        string? StatusCode,
        string? IpAddress,
        string? SessionId);

    /// <summary>アドレス空間変更プッシュ（SignalR <c>AddressSpaceChanged</c>）。</summary>
    /// <param name="Revision">新リビジョン。</param>
    public sealed record AddressSpaceChangedEvent(int Revision);

    /// <summary>デバイス状態プッシュ（SignalR <c>DevicesChanged</c>、→ UIUX.md V2）。</summary>
    /// <param name="Devices">全デバイスの最新状態。</param>
    public sealed record DevicesChangedEvent(IReadOnlyList<DeviceDto> Devices);

    /// <summary>内部診断 → DTO。</summary>
    /// <param name="diagnostic">内部診断。</param>
    /// <returns>DTO。</returns>
    public static DiagnosticDto ToDto(this Diagnostic diagnostic) => new(
        diagnostic.Severity switch
        {
            DiagnosticSeverity.Error => "error",
            DiagnosticSeverity.Warning => "warning",
            _ => "info",
        },
        diagnostic.Code,
        diagnostic.Message,
        diagnostic.NodeId?.ToString());

    /// <summary>内部ライブ値 → DTO。</summary>
    /// <param name="nodeId">ノード ID。</param>
    /// <param name="value">内部の値。</param>
    /// <returns>DTO。</returns>
    public static LiveValueDto ToDto(this NodeId nodeId, DataValue value) => new(
        nodeId.ToString(),
        NormalizeValue(value.Value),
        (uint)value.StatusCode.Code,
        SeverityOf(value.StatusCode),
        value.SourceTimestamp,
        value.ServerTimestamp);

    /// <summary>ノード宣言 → DTO。</summary>
    /// <param name="entry">ノード宣言。</param>
    /// <returns>DTO。</returns>
    public static NodeDto ToDto(this NodeEntry entry) => new(
        entry.NodeId.ToString(),
        entry.BrowseName.ToString(),
        entry.DisplayName.Text,
        entry.NodeClass.ToString().ToLowerInvariant(),
        entry.ParentNodeId?.ToString(),
        entry.DataType,
        entry.AccessLevel.ToString(),
        entry.ValueRank,
        entry.DriverMapping?.DeviceId ?? entry.DeviceId,
        entry.EngineeringUnits?.Symbol);

    /// <summary>デバイス状態 → DTO。</summary>
    /// <param name="status">内部のデバイス状態。</param>
    /// <returns>DTO。</returns>
    public static DeviceDto ToDto(this DeviceStatus status) => new(
        status.DeviceId,
        status.Protocol,
        status.DisplayName,
        status.State.ToString().ToLowerInvariant(),
        status.NodeCount,
        status.IsVirtual);

    /// <summary>バックエンド診断 → DTO。</summary>
    /// <param name="diagnostics">内部の診断スナップショット。</param>
    /// <param name="isReady">レディネス。</param>
    /// <returns>DTO。</returns>
    public static DiagnosticsDto ToDto(this BackendDiagnostics diagnostics, bool isReady) => new(
        diagnostics.StartTime,
        DateTimeOffset.UtcNow - diagnostics.StartTime,
        Math.Round(diagnostics.WorkingSetMb, 1),
        diagnostics.DeviceTotal,
        diagnostics.DeviceOnline,
        diagnostics.NodeCount,
        diagnostics.Revision,
        diagnostics.UaServerRunning,
        diagnostics.SessionCount,
        diagnostics.MonitoredItemCount,
        isReady);

    /// <summary>UA ステータスコードを UI が扱いやすい 3 段階にする。</summary>
    /// <param name="statusCode">UA ステータスコード。</param>
    /// <returns><c>good</c> / <c>uncertain</c> / <c>bad</c>。</returns>
    public static string SeverityOf(StatusCode statusCode) =>
        statusCode.IsGoodSeverity ? "good" : statusCode.IsUncertainSeverity ? "uncertain" : "bad";

    /// <summary>
    /// 構造体・配列など JSON シリアライズで型情報が飛ぶ値を、UI で扱える JSON に正規化する。
    /// gRPC 側の <c>value_json</c> フォールバックと同じ思想（→ GrpcMapping.ToProto）。
    /// </summary>
    /// <param name="value">内部の値。</param>
    /// <returns>System.Text.Json でそのまま出せる値。</returns>
    private static object? NormalizeValue(object? value) => value switch
    {
        null => null,
        bool or string or byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal => value,
        DateTimeOffset or DateTime => value.ToString(),
        Enum e => e.ToString(),
        _ => System.Text.Json.JsonSerializer.SerializeToNode(value),
    };
}
