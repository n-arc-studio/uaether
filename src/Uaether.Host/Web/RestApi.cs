using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Uaether.AddressSpace;
using Uaether.Core;
using CoreDiagnostic = Uaether.AddressSpace.Diagnostic;

namespace Uaether.Host.Web;

/// <summary>
/// <see cref="UaetherBackend"/> を REST/JSON で露出する（→ Issue #54 / UIUX.md B1）。
/// React SPA はこの API と SignalR Hub だけを使う。gRPC と同じ状態源なので機能の正本は分かない
/// （→ DESIGN.md §12.3）。
/// </summary>
public static class RestApi
{
    /// <summary>未認証経路（セットアップ前など）の監査アクター名。</summary>
    private const string AnonymousAuditActor = "web";

    /// <summary>認可済みユーザー名を監査アクターとして解決する（→ Issue #68: Undo/Redo も実行者を記録）。</summary>
    /// <param name="user">要求のプリンシパル。</param>
    /// <returns>認証 ID（未認証時は <see cref="AnonymousAuditActor"/>）。</returns>
    private static string AuditActorFor(System.Security.Claims.ClaimsPrincipal user) =>
        user.Identity?.Name is { Length: > 0 } name ? name : AnonymousAuditActor;

    /// <summary>REST エンドポイントをマッピングする。</summary>
    /// <param name="app">ルーター。</param>
    /// <returns>引き渡し用の <see cref="IEndpointRouteBuilder"/>。</returns>
    public static IEndpointRouteBuilder MapUaetherRestApi(this IEndpointRouteBuilder app)
    {
        // 全エンドポイント認証必須（→ Issue #55 / §5.6.3 ゲートウェイ側再検証）。
        // ユーザー 0 名（初期セットアップ前）はポリシー側で匿名を通す。
        var api = app.MapGroup("/api/v1").WithTags("uaether").RequireAuthorization();

        // ===== 状態系（読み取り） =====
        api.MapGet("/diagnostics", GetDiagnostics)
            .WithName("GetDiagnostics")
            .WithSummary("サーバー自己診断のスナップショット（→ §12.1）")
            .Produces<ApiContracts.DiagnosticsDto>();

        api.MapGet("/address-space", GetAddressSpace)
            .WithName("GetAddressSpace")
            .WithSummary("アドレス空間の糖衣 XML とリビジョン（編集画面の初期値）")
            .Produces<ApiContracts.AddressSpaceDto>();

        api.MapGet("/live-nodes", GetLiveNodes)
            .WithName("GetLiveNodes")
            .WithSummary("ノード宣言と最新ライブ値の一覧")
            .Produces<ApiContracts.LiveNodesDto>();

        api.MapGet("/values", ReadValues)
            .WithName("ReadValues")
            .WithSummary("指定ノードの最新値を読む（逗号区切りの NodeId）")
            .Produces<IReadOnlyList<ApiContracts.LiveValueDto>>();

        api.MapGet("/devices", GetDevices)
            .WithName("GetDevices")
            .WithSummary("デバイス一覧と接続状態")
            .Produces<IReadOnlyList<ApiContracts.DeviceDto>>();

        api.MapGet("/audit", QueryAuditAsync)
            .WithName("QueryAudit")
            .WithSummary("監査ログの検索（新しい順。→ Issue #68 / §9.3）")
            .Produces<IReadOnlyList<ApiContracts.AuditRecordDto>>();

        // ===== 検証・インポート・編集 =====
        api.MapPost("/validate", ValidateAsync)
            .WithName("ValidateAddressSpace")
            .WithSummary("糖衣 XML を検証するだけ（適用しない）")
            .Produces<ApiContracts.ValidateResponse>()
            .ProducesValidationProblem();

        api.MapPost("/address-space/diff", DiffAddressSpace)
            .WithName("PreviewAddressSpaceDiff")
            .WithSummary("ドラフト XML と現リビジョンの適用前プレビュー（unified diff + 影響ノード / 変換段数サマリ、→ Issue #63 / A4）")
            .Produces<ApiContracts.AddressSpaceDiffDto>()
            .ProducesValidationProblem();

        api.MapPost("/import-xml", ImportXmlAsync)
            .WithName("ImportXml")
            .WithSummary("XML をインポートする（dryRun で差分プレビュー可、→ Issue #11）")
            .Produces<ApiContracts.ImportResultDto>()
            .ProducesValidationProblem();

        api.MapPost("/apply-edit", ApplyEditAsync)
            .WithName("ApplyEdit")
            .WithSummary("ノード編集を適用する（revision 必須・楽観的ロック、→ §5.3.1）")
            .Produces<ApiContracts.EditResponse>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status409Conflict);

        api.MapPatch("/nodes/{nodeId}/attributes", UpdateNodeAttributesAsync)
            .WithName("UpdateNodeAttributes")
            .WithSummary("ノード属性を部分更新する（DriverMapping など子要素は保持・楽観的ロック、→ Issue #64 / A1）")
            .Produces<ApiContracts.EditResponse>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status409Conflict);

        api.MapGet("/nodes/{nodeId}/driver-mapping", GetDriverMapping)
            .WithName("GetDriverMapping")
            .WithSummary("ノードのドライバ割当を返す（未割当は deviceId=null、→ Issue #65 / A15）")
            .Produces<ApiContracts.DriverMappingDto>();

        api.MapPut("/nodes/{nodeId}/driver-mapping", SetDriverMappingAsync)
            .WithName("SetDriverMapping")
            .WithSummary("ドライバ割当を割当 / 更新 / 解除する（deviceId 空 = 解除・rev +1・Undo 可、→ Issue #65 / A15）")
            .Produces<ApiContracts.EditResponse>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status409Conflict);

        api.MapPost("/undo", UndoAsync)
            .WithName("UndoEdit")
            .WithSummary("直前の編集を取り消す（→ Issue #6）")
            .Produces<ApiContracts.EditResponse>();

        api.MapPost("/redo", RedoAsync)
            .WithName("RedoEdit")
            .WithSummary("取り消した編集をやり直す（→ Issue #6）")
            .Produces<ApiContracts.EditResponse>();

        // ===== テレメトリ操作 =====
        api.MapPost("/write", WriteAsync)
            .WithName("WriteValue")
            .WithSummary("値を書込む（権限・AccessLevel・Outbound 変換を検証、→ §9.1）")
            .Produces<ApiContracts.WriteResultDto>()
            .Produces(StatusCodes.Status403Forbidden);

        api.MapPost("/call-method", CallMethodAsync)
            .WithName("CallMethod")
            .WithSummary("Method ノードを実行する（→ §8.4.11）")
            .Produces<ApiContracts.CallResultDto>()
            .Produces(StatusCodes.Status403Forbidden);

        // ===== デバイス操作 =====
        api.MapPost("/devices/{deviceId}/connect", ConnectDeviceAsync)
            .WithName("ConnectDevice")
            .WithSummary("デバイスに接続する")
            .Produces<IReadOnlyList<ApiContracts.DeviceDto>>();

        api.MapPost("/devices/{deviceId}/reconnect", ReconnectDeviceAsync)
            .WithName("ReconnectDevice")
            .WithSummary("デバイスを今すぐ再接続する（自動バックオフを待たない、→ Issue #61 / V6）")
            .Produces<IReadOnlyList<ApiContracts.DeviceDto>>();

        api.MapPost("/devices/{deviceId}/disconnect", DisconnectDeviceAsync)
            .WithName("DisconnectDevice")
            .WithSummary("デバイスを切断する")
            .Produces<IReadOnlyList<ApiContracts.DeviceDto>>();

        return app;
    }

    private static IResult GetDiagnostics(UaetherBackend backend) =>
        Results.Ok(backend.GetDiagnostics().ToDto(backend.IsReady));

    private static IResult GetAddressSpace(UaetherBackend backend) =>
        Results.Ok(new ApiContracts.AddressSpaceDto(
            backend.Revision,
            backend.CurrentXml,
            backend.Validate(backend.CurrentXml).Select(d => d.ToDto()).ToArray(),
            backend.CanUndo,
            backend.CanRedo));

    /// <summary>ドラフト XML と現リビジョンの適用前プレビュー（unified diff + サマリ、→ Issue #63 / A4）。</summary>
    private static IResult DiffAddressSpace(UaetherBackend backend, ApiContracts.ValidateRequest body)
    {
        if (string.IsNullOrWhiteSpace(body.Xml))
        {
            return ApiError.ToProblem("VALIDATION_ERROR", "xml が空です。");
        }

        var preview = SugarDiff.Compute(backend.CurrentXml, body.Xml);
        var diagnostics = backend.Validate(body.Xml).Select(d => d.ToDto()).ToArray();
        return Results.Ok(new ApiContracts.AddressSpaceDiffDto(
            backend.Revision,
            preview.UnifiedDiff,
            preview.AddedNodes,
            preview.ModifiedNodes,
            preview.RemovedNodes,
            preview.AffectedNodes,
            preview.StagesBefore,
            preview.StagesAfter,
            preview.Diagnostics.Count > 0
                ? preview.Diagnostics.Select(d => d.ToDto()).ToArray()
                : diagnostics));
    }

    private static IResult GetLiveNodes(UaetherBackend backend) =>
        Results.Ok(new ApiContracts.LiveNodesDto(
            backend.Revision,
            backend.GetLiveNodes().Select(n => n.Entry.ToDto()).ToArray()));

    private static IResult ReadValues(UaetherBackend backend, HttpRequest request)
    {
        if (!TryParseNodeIds(request.Query["nodeIds"], out var nodeIds, out var parseError))
        {
            return ApiError.ToProblem("VALIDATION_ERROR", parseError!);
        }

        var values = new List<ApiContracts.LiveValueDto>(nodeIds.Count);
        foreach (var nodeId in nodeIds)
        {
            if (backend.Read(nodeId) is { } value)
            {
                values.Add(nodeId.ToDto(value));
            }
        }

        return Results.Ok(values);
    }

    private static IResult GetDevices(UaetherBackend backend) =>
        Results.Ok(backend.GetDevices().Select(d => d.ToDto()).ToArray());

    /// <summary>監査ログを検索する（→ Issue #68。UIUX.md §4 AC1/AC3）。</summary>
    /// <param name="auditLog">監査ログサービス。</param>
    /// <param name="request">要求（クエリパラメータの供給元）。</param>
    /// <param name="cancellationToken">取り消し。</param>
    /// <returns>監査レコード（新しい順）。</returns>
    private static async Task<IResult> QueryAuditAsync(
        Uaether.Audit.IAuditLogService auditLog,
        HttpRequest request,
        CancellationToken cancellationToken)
    {
        var query = request.Query;
        var auditQuery = new Uaether.Audit.AuditQuery
        {
            From = TryDate(query["from"], out var from) ? from : null,
            To = TryDate(query["to"], out var to) ? to : null,
            Actor = NullIfBlank(query["actor"]),
            Action = Enum.TryParse<Uaether.Audit.AuditAction>(query["action"], ignoreCase: true, out var action)
                ? action : null,
            TargetContains = NullIfBlank(query["target"]),
            Success = bool.TryParse(query["success"], out var success) ? success : null,
            Limit = int.TryParse(query["limit"], out var limit) ? Math.Clamp(limit, 1, 1000) : 200,
            BeforeId = long.TryParse(query["beforeId"], out var beforeId) ? beforeId : null,
        };

        var records = await auditLog.QueryAsync(auditQuery, cancellationToken).ConfigureAwait(false);
        return Results.Ok(records.Select(r => new ApiContracts.AuditRecordDto(
            r.Id, r.Timestamp, r.Action.ToString(), r.Actor, r.Target, r.OldValue, r.NewValue,
            r.Success, r.StatusCode, r.IpAddress, r.SessionId)));
    }

    private static string? NullIfBlank(Microsoft.Extensions.Primitives.StringValues value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.ToString();

    private static bool TryDate(Microsoft.Extensions.Primitives.StringValues value, out DateTimeOffset date) =>
        DateTimeOffset.TryParse(value.ToString(), System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.RoundtripKind, out date);

    private static Task<IResult> ValidateAsync(UaetherBackend backend, ApiContracts.ValidateRequest body)
    {
        if (string.IsNullOrWhiteSpace(body.Xml))
        {
            return Task.FromResult(ApiError.ToProblem("VALIDATION_ERROR", "xml が空です。"));
        }

        var diagnostics = backend.Validate(body.Xml).Select(d => d.ToDto()).ToArray();
        return Task.FromResult<IResult>(Results.Ok(new ApiContracts.ValidateResponse(
            !diagnostics.Any(d => d.Severity == "error"),
            diagnostics)));
    }

    private static async Task<IResult> ImportXmlAsync(
        UaetherBackend backend,
        ApiContracts.ImportRequest body,
        System.Security.Claims.ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(body.Content))
        {
            return ApiError.ToProblem("VALIDATION_ERROR", "content が空です。");
        }

        var result = await backend.ImportXmlCoreAsync(
            body.Content, body.DryRun, cancellationToken, AuditActorFor(user)).ConfigureAwait(false);

        return ApiError.FromEditLike(result, diagnostics => Results.Ok(new ApiContracts.ImportResultDto(
            result.Revision,
            result.Added,
            result.Modified,
            result.Skipped,
            diagnostics)));
    }

    private static async Task<IResult> ApplyEditAsync(
        UaetherBackend backend,
        ApiContracts.EditRequestBody body,
        System.Security.Claims.ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        if (!TryParseOperationKind(body.Operation, out var kind))
        {
            return ApiError.ToProblem("VALIDATION_ERROR", $"operation が不正です: {body.Operation}");
        }

        if (kind is EditOperationKind.Modify or EditOperationKind.Remove or EditOperationKind.Move
            && string.IsNullOrWhiteSpace(body.NodeId))
        {
            return ApiError.ToProblem("VALIDATION_ERROR", "nodeId は必須です。");
        }

        var result = await backend.ApplyEditAsync(
            new EditRequest(kind, body.ExpectedRevision, body.NodeId, body.ParentNodeId, body.XmlFragment, body.Cascade),
            cancellationToken, AuditActorFor(user)).ConfigureAwait(false);

        return ApiError.FromEditLike(result, diagnostics => Results.Ok(new ApiContracts.EditResponse(
            result.Revision, backend.CanUndo, backend.CanRedo, diagnostics)));
    }

    /// <summary>ノード属性を部分更新する（DriverMapping / Transform など子要素は保持、→ Issue #64 / A1）。</summary>
    private static async Task<IResult> UpdateNodeAttributesAsync(
        UaetherBackend backend,
        string nodeId,
        ApiContracts.NodeAttributesRequest body,
        System.Security.Claims.ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(nodeId))
        {
            return ApiError.ToProblem("VALIDATION_ERROR", "nodeId は必須です。");
        }

        var attributes = new Dictionary<string, string?>();
        if (body.BrowseName is not null)
        {
            attributes["BrowseName"] = body.BrowseName;
        }

        if (body.DisplayName is not null)
        {
            attributes["DisplayName"] = body.DisplayName;
        }

        if (body.NodeClass is not null)
        {
            attributes["NodeClass"] = body.NodeClass;
        }

        if (body.DataType is not null)
        {
            attributes["DataType"] = body.DataType;
        }

        if (body.AccessLevel is not null)
        {
            attributes["AccessLevel"] = body.AccessLevel;
        }

        if (body.ValueRank is not null)
        {
            attributes["ValueRank"] = body.ValueRank.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        if (attributes.Count == 0)
        {
            return ApiError.ToProblem("VALIDATION_ERROR", "更新する属性がありません。");
        }

        var result = await backend.ApplyEditAsync(
            new EditRequest(EditOperationKind.ModifyAttributes, body.ExpectedRevision, nodeId, Attributes: attributes),
            cancellationToken, AuditActorFor(user)).ConfigureAwait(false);

        return ApiError.FromEditLike(result, diagnostics => Results.Ok(new ApiContracts.EditResponse(
            result.Revision, backend.CanUndo, backend.CanRedo, diagnostics)));
    }

    /// <summary>ノードのドライバ割当を返す（→ Issue #65 / A15）。</summary>
    private static IResult GetDriverMapping(UaetherBackend backend, string nodeId)
    {
        var entry = backend.GetLiveNodes().FirstOrDefault(n =>
            string.Equals(n.Entry.NodeId.ToString(), nodeId, StringComparison.Ordinal))?.Entry;
        if (entry is null)
        {
            return ApiError.ToProblem("NODE_NOT_FOUND", $"NodeId {nodeId} のノードが見つかりません。");
        }

        var mapping = entry.DriverMapping;
        return Results.Ok(new ApiContracts.DriverMappingDto(
            nodeId,
            mapping?.DeviceId,
            mapping?.RegisterType,
            mapping?.Address,
            mapping?.DataType,
            mapping is null ? "1" : mapping.Scale.ToString(System.Globalization.CultureInfo.InvariantCulture),
            mapping is null ? "0" : mapping.Offset.ToString(System.Globalization.CultureInfo.InvariantCulture),
            mapping?.Unit,
            mapping?.WriteTarget,
            mapping?.WriteValue,
            entry.EURange is null ? null : entry.EURange.Low.ToString(System.Globalization.CultureInfo.InvariantCulture),
            entry.EURange is null ? null : entry.EURange.High.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }

    /// <summary>ドライバ割当を割当 / 更新 / 解除する（deviceId 空 = 解除、→ Issue #65 / A15）。</summary>
    private static async Task<IResult> SetDriverMappingAsync(
        UaetherBackend backend,
        string nodeId,
        ApiContracts.SetDriverMappingRequest body,
        System.Security.Claims.ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(nodeId))
        {
            return ApiError.ToProblem("VALIDATION_ERROR", "nodeId は必須です。");
        }

        if (!string.IsNullOrWhiteSpace(body.Scale) && !double.TryParse(body.Scale, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _))
        {
            return ApiError.ToProblem("VALIDATION_ERROR", "Scale は数値で指定してください。");
        }

        if (!string.IsNullOrWhiteSpace(body.Offset) && !double.TryParse(body.Offset, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _))
        {
            return ApiError.ToProblem("VALIDATION_ERROR", "Offset は数値で指定してください。");
        }

        var attributes = new Dictionary<string, string?>
        {
            ["DeviceId"] = body.DeviceId,
            ["RegisterType"] = body.RegisterType,
            ["Address"] = body.Address,
            ["DataType"] = body.SrcType,
            ["Scale"] = body.Scale,
            ["Offset"] = body.Offset,
            ["Unit"] = body.Unit,
            ["WriteTarget"] = body.WriteTarget,
            ["WriteValue"] = body.WriteValue,
            ["RangeLow"] = body.RangeLow,
            ["RangeHigh"] = body.RangeHigh,
        };

        var result = await backend.ApplyEditAsync(
            new EditRequest(EditOperationKind.SetDriverMapping, body.ExpectedRevision, nodeId, Attributes: attributes),
            cancellationToken, AuditActorFor(user)).ConfigureAwait(false);

        return ApiError.FromEditLike(result, diagnostics => Results.Ok(new ApiContracts.EditResponse(
            result.Revision, backend.CanUndo, backend.CanRedo, diagnostics)));
    }

    private static async Task<IResult> UndoAsync(UaetherBackend backend, System.Security.Claims.ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        if (!backend.CanUndo)
        {
            return ApiError.ToProblem("EDIT_NOT_SUPPORTED", "取り消し可能な編集がありません。");
        }

        var result = await backend.UndoAsync(cancellationToken, AuditActorFor(user)).ConfigureAwait(false);
        return ApiError.FromEditLike(result, diagnostics => Results.Ok(new ApiContracts.EditResponse(
            result.Revision, backend.CanUndo, backend.CanRedo, diagnostics)));
    }

    private static async Task<IResult> RedoAsync(UaetherBackend backend, System.Security.Claims.ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        if (!backend.CanRedo)
        {
            return ApiError.ToProblem("EDIT_NOT_SUPPORTED", "やり直し可能な編集がありません。");
        }

        var result = await backend.RedoAsync(cancellationToken, AuditActorFor(user)).ConfigureAwait(false);
        return ApiError.FromEditLike(result, diagnostics => Results.Ok(new ApiContracts.EditResponse(
            result.Revision, backend.CanUndo, backend.CanRedo, diagnostics)));
    }

    private static async Task<IResult> WriteAsync(
        UaetherBackend backend,
        ApiContracts.WriteRequestBody body,
        System.Security.Claims.ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        if (!NodeId.TryParse(body.NodeId, out var nodeId))
        {
            return ApiError.ToProblem("NODE_NOT_FOUND", $"NodeId を解釈できません: {body.NodeId}");
        }

        if (body.Value is null)
        {
            return ApiError.ToProblem("VALIDATION_ERROR", "value は必須です。");
        }

        var statusCode = await backend.WriteAsync(
            nodeId, CoerceValue(body.Value), cancellationToken, AuditActorFor(user)).ConfigureAwait(false);

        // UA の Bad は業務結果であって HTTP の失敗ではない（gRPC も status を返すだけ）。
        // UI 側は severity で色分けする（→ §9.1「書き込みは確認付き」）。
        return Results.Ok(new ApiContracts.WriteResultDto(
            nodeId.ToString(), (uint)statusCode.Code, ApiContracts.SeverityOf(statusCode)));
    }

    private static async Task<IResult> CallMethodAsync(
        UaetherBackend backend,
        ApiContracts.WriteRequestBody body,
        System.Security.Claims.ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        if (!NodeId.TryParse(body.NodeId, out var nodeId))
        {
            return ApiError.ToProblem("NODE_NOT_FOUND", $"NodeId を解釈できません: {body.NodeId}");
        }

        var statusCode = await backend.CallMethodAsync(nodeId, cancellationToken, AuditActorFor(user)).ConfigureAwait(false);
        return Results.Ok(new ApiContracts.CallResultDto(
            nodeId.ToString(), (uint)statusCode.Code, ApiContracts.SeverityOf(statusCode)));
    }

    private static async Task<IResult> ConnectDeviceAsync(
        UaetherBackend backend,
        string deviceId,
        System.Security.Claims.ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        try
        {
            await backend.ConnectDeviceAsync(deviceId, cancellationToken, AuditActorFor(user)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ApiError.ToProblem("UNAVAILABLE", ex.Message);
        }

        return Results.Ok(backend.GetDevices().Select(d => d.ToDto()).ToArray());
    }

    private static async Task<IResult> ReconnectDeviceAsync(
        UaetherBackend backend,
        string deviceId,
        System.Security.Claims.ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        try
        {
            await backend.ReconnectDeviceAsync(deviceId, cancellationToken, AuditActorFor(user)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ApiError.ToProblem("UNAVAILABLE", ex.Message);
        }

        return Results.Ok(backend.GetDevices().Select(d => d.ToDto()).ToArray());
    }

    private static async Task<IResult> DisconnectDeviceAsync(
        UaetherBackend backend,
        string deviceId,
        System.Security.Claims.ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        try
        {
            await backend.DisconnectDeviceAsync(deviceId, cancellationToken, AuditActorFor(user)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ApiError.ToProblem("UNAVAILABLE", ex.Message);
        }

        return Results.Ok(backend.GetDevices().Select(d => d.ToDto()).ToArray());
    }

    private static bool TryParseNodeIds(string? raw, out IReadOnlyList<NodeId> nodeIds, out string? error)
    {
        nodeIds = [];
        error = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            error = "nodeIds が空です。";
            return false;
        }

        var parsed = new List<NodeId>();
        foreach (var token in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!NodeId.TryParse(token, out var nodeId))
            {
                error = $"NodeId を解釈できません: {token}";
                return false;
            }

            parsed.Add(nodeId);
        }

        if (parsed.Count == 0)
        {
            error = "nodeIds が空です。";
            return false;
        }

        nodeIds = parsed;
        return true;
    }

    private static bool TryParseOperationKind(string? operation, out EditOperationKind kind)
    {
        kind = operation?.Trim().ToLowerInvariant() switch
        {
            "add" => EditOperationKind.Add,
            "modify" => EditOperationKind.Modify,
            "remove" => EditOperationKind.Remove,
            "move" => EditOperationKind.Move,
            _ => (EditOperationKind)(-1),
        };
        return kind != (EditOperationKind)(-1);
    }

    /// <summary>JSON で受け取った値を UA 側が期待する CLR 型へ寄せる（数値は double、真偽は bool）。</summary>
    /// <param name="value">リクエストボディの値。</param>
    /// <returns>書き込み用的な値。</returns>
    private static object CoerceValue(object value) => value switch
    {
        System.Text.Json.JsonElement json when json.ValueKind == System.Text.Json.JsonValueKind.Number
            => json.TryGetInt64(out var l) ? (object)(int)l : json.GetDouble(),
        System.Text.Json.JsonElement json when json.ValueKind == System.Text.Json.JsonValueKind.True => true,
        System.Text.Json.JsonElement json when json.ValueKind == System.Text.Json.JsonValueKind.False => false,
        System.Text.Json.JsonElement json when json.ValueKind == System.Text.Json.JsonValueKind.String => json.GetString() ?? string.Empty,
        _ => value,
    };
}
