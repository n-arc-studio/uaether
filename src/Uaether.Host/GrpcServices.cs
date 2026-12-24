using System.Diagnostics;
using Grpc.Core;
using Uaether.Api.V1;
using Timestamp = Google.Protobuf.WellKnownTypes.Timestamp;
using ProtoStatusCode = Uaether.Api.V1.StatusCode;
using CoreNodeId = Uaether.Core.NodeId;
using CoreDataValue = Uaether.Core.DataValue;
using CoreStatusCode = Uaether.Core.StatusCode;
using CoreNodeClass = Uaether.Core.NodeClass;
using CoreDiagnostic = Uaether.AddressSpace.Diagnostic;
using ProtoEditRequest = Uaether.Api.V1.EditRequest;

namespace Uaether.Host;

/// <summary>gRPC ⇄ uaether 内部型のマッピング。</summary>
internal static class GrpcMapping
{
    public static CoreNodeId ToCore(string value) => CoreNodeId.Parse(value);

    public static string ToProto(CoreNodeId nodeId) => nodeId.ToString();

    public static NodeClass ToProtoNodeClass(CoreNodeClass nodeClass) => nodeClass switch
    {
        CoreNodeClass.Object => NodeClass.Object,
        CoreNodeClass.Variable => NodeClass.Variable,
        CoreNodeClass.Method => NodeClass.Method,
        CoreNodeClass.ObjectType => NodeClass.ObjectType,
        CoreNodeClass.VariableType => NodeClass.VariableType,
        CoreNodeClass.DataType => NodeClass.DataType,
        CoreNodeClass.ReferenceType => NodeClass.ReferenceType,
        _ => NodeClass.Unspecified,
    };

    public static ProtoStatusCode ToProto(CoreStatusCode statusCode) =>
        statusCode.IsGoodSeverity ? ProtoStatusCode.Good
            : statusCode.IsUncertainSeverity ? ProtoStatusCode.Uncertain
            : ProtoStatusCode.Bad;

    public static DataValue ToProto(CoreNodeId nodeId, CoreDataValue value)
    {
        var message = new DataValue
        {
            NodeId = new NodeId { Value = ToProto(nodeId) },
            Status = ToProto(value.StatusCode),
            SourceTimestamp = Timestamp.FromDateTimeOffset(value.SourceTimestamp),
            ServerTimestamp = Timestamp.FromDateTimeOffset(value.ServerTimestamp),
        };

        switch (value.Value)
        {
            case bool b:
                message.ValueBool = b;
                break;
            case string s:
                message.ValueString = s;
                break;
            case double d:
                message.ValueDouble = d;
                break;
            case float f:
                message.ValueDouble = f;
                break;
            case int i:
                message.ValueInt32 = i;
                break;
            case long l:
                message.ValueInt64 = l;
                break;
            case null:
                break;
            default:
                message.ValueJson = System.Text.Json.JsonSerializer.Serialize(value.Value);
                break;
        }

        return message;
    }

    public static object? FromProto(DataValue message) => message.ValueCase switch
    {
        DataValue.ValueOneofCase.ValueBool => message.ValueBool,
        DataValue.ValueOneofCase.ValueInt32 => message.ValueInt32,
        DataValue.ValueOneofCase.ValueInt64 => message.ValueInt64,
        DataValue.ValueOneofCase.ValueDouble => message.ValueDouble,
        DataValue.ValueOneofCase.ValueString => message.ValueString,
        DataValue.ValueOneofCase.ValueBytes => message.ValueBytes.ToByteArray(),
        DataValue.ValueOneofCase.ValueJson => message.ValueJson,
        _ => null,
    };

    public static Diagnostic ToProto(CoreDiagnostic diagnostic) =>
        new()
        {
            Severity = diagnostic.Severity == Uaether.AddressSpace.DiagnosticSeverity.Error
                ? Severity.Error
                : Severity.Warning,
            Code = diagnostic.Code,
            Message = diagnostic.Message,
            Path = diagnostic.NodeId?.ToString() ?? string.Empty,
        };

    public static Revision ToRevision(int value) => new() { Value = value };
}

/// <summary><see cref="AddressSpaceService"/> の実装。</summary>
public sealed class AddressSpaceGrpcService(UaetherBackend backend) : AddressSpaceService.AddressSpaceServiceBase
{
    private const string AuditActor = "grpc";

    /// <inheritdoc />
    public override Task<AddressSpaceSnapshot> GetAddressSpace(Empty request, ServerCallContext context)
    {
        var snapshot = new AddressSpaceSnapshot
        {
            Revision = GrpcMapping.ToRevision(backend.Revision),
            Xml = backend.CurrentXml,
        };
        snapshot.Diagnostics.AddRange(backend.Validate(backend.CurrentXml).Select(GrpcMapping.ToProto));
        return Task.FromResult(snapshot);
    }

    /// <inheritdoc />
    public override async Task WatchChanges(Empty request, IServerStreamWriter<AddressSpaceChange> responseStream, ServerCallContext context)
    {
        var tcs = new TaskCompletionSource<int>();
        using var subscription = backend.SubscribeAddressSpace((_, revision) => tcs.TrySetResult(revision));
        using var registration = context.CancellationToken.Register(() => tcs.TrySetCanceled());
        while (!context.CancellationToken.IsCancellationRequested)
        {
            var revision = await tcs.Task.WaitAsync(context.CancellationToken).ConfigureAwait(false);
            await responseStream.WriteAsync(new AddressSpaceChange
            {
                Kind = AddressSpaceChange.Types.ChangeKind.ReloadRequired,
                Revision = GrpcMapping.ToRevision(revision),
            }).ConfigureAwait(false);
            tcs = new TaskCompletionSource<int>();
        }
    }

    /// <inheritdoc />
    public override Task<ValidateResponse> Validate(ValidateRequest request, ServerCallContext context)
    {
        var diagnostics = backend.Validate(request.Xml);
        var response = new ValidateResponse { Valid = !diagnostics.Any(d => d.Severity == Uaether.AddressSpace.DiagnosticSeverity.Error) };
        response.Diagnostics.AddRange(diagnostics.Select(GrpcMapping.ToProto));
        return Task.FromResult(response);
    }

    /// <inheritdoc />
    public override async Task<ImportResponse> ImportXml(ImportRequest request, ServerCallContext context)
    {
        // フォーマット判別（→ §4.4 / Issue #11）。NodeSet2 は BuildModel 側でルート要素により自動判別する
        var content = request.Content.ToStringUtf8();
        ImportResult result = request.Format switch
        {
            ImportRequest.Types.Format.UaetherXml or ImportRequest.Types.Format.Nodeset2
                => await backend.ImportXmlCoreAsync(content, request.DryRun, context.CancellationToken, AuditActor).ConfigureAwait(false),
            ImportRequest.Types.Format.Csv
                => await backend.ImportCsvCoreAsync(
                    content,
                    request.ColumnMapping.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase),
                    request.DryRun,
                    context.CancellationToken).ConfigureAwait(false),
            _ => throw GrpcErrorMapper.ToRpcException("VALIDATION_ERROR", "未対応の format です。"),
        };

        var error = result.Diagnostics.FirstOrDefault(d => d.Severity == Uaether.AddressSpace.DiagnosticSeverity.Error);
        if (error is not null)
        {
            throw GrpcErrorMapper.ToRpcException(error.Code, error.Message, result.Diagnostics);
        }

        var response = new ImportResponse
        {
            Revision = GrpcMapping.ToRevision(result.Revision),
            NodesAdded = (uint)result.Added,
            NodesModified = (uint)result.Modified,
            NodesSkipped = (uint)result.Skipped,
        };
        response.Diagnostics.AddRange(result.Diagnostics.Select(GrpcMapping.ToProto));
        return response;
    }

    /// <inheritdoc />
    public override async Task<EditResponse> ApplyEdit(ProtoEditRequest request, ServerCallContext context)
    {
        var (kind, nodeId, parentNodeId, xmlFragment, cascade) = request.OperationCase switch
        {
            ProtoEditRequest.OperationOneofCase.Add => (EditOperationKind.Add, (string?)null, request.Add.ParentNodeId.Value, request.Add.XmlFragment, false),
            ProtoEditRequest.OperationOneofCase.Modify => (EditOperationKind.Modify, request.Modify.NodeId.Value, (string?)null, request.Modify.XmlFragment, false),
            ProtoEditRequest.OperationOneofCase.Remove => (EditOperationKind.Remove, request.Remove.NodeId.Value, (string?)null, (string?)null, request.Remove.Cascade),
            ProtoEditRequest.OperationOneofCase.Move => (EditOperationKind.Move, request.Move.NodeId.Value, request.Move.NewParentNodeId.Value, (string?)null, false),
            _ => throw new InvalidDataException("operation が指定されていません。"),
        };

        var result = await backend.ApplyEditAsync(
            new EditRequest(kind, (int)request.ExpectedRevision.Value, nodeId, parentNodeId, xmlFragment, cascade),
            context.CancellationToken, AuditActor).ConfigureAwait(false);

        // 業務エラーは UaetherError details へ（→ §5.3.1 / Issue #10）
        var conflict = result.Diagnostics.FirstOrDefault(d => d.Code == "REVISION_CONFLICT");
        if (conflict is not null)
        {
            throw GrpcErrorMapper.ToRpcException(conflict.Code, conflict.Message, result.Diagnostics);
        }

        var validationError = result.Diagnostics.FirstOrDefault(d => d.Severity == Uaether.AddressSpace.DiagnosticSeverity.Error);
        if (validationError is not null)
        {
            throw GrpcErrorMapper.ToRpcException(validationError.Code, validationError.Message, result.Diagnostics);
        }

        var response = new EditResponse { Revision = GrpcMapping.ToRevision(result.Revision) };
        response.Diagnostics.AddRange(result.Diagnostics.Select(GrpcMapping.ToProto));
        return response;
    }
}

/// <summary><see cref="TelemetryService"/> の実装。</summary>
public sealed class TelemetryGrpcService(UaetherBackend backend) : TelemetryService.TelemetryServiceBase
{
    private const string AuditActor = "grpc";
    /// <inheritdoc />
    public override async Task Subscribe(SubscribeRequest request, IServerStreamWriter<DataUpdate> responseStream, ServerCallContext context)
    {
        var nodeIds = request.NodeIds.Select(n => GrpcMapping.ToCore(n.Value)).ToHashSet();
        var tcs = new TaskCompletionSource<IReadOnlyList<LiveValueUpdate>>();
        using var subscription = backend.SubscribeValues((_, e) =>
        {
            var updates = e.Updates.Where(u => nodeIds.Count == 0 || nodeIds.Contains(u.NodeId)).ToArray();
            if (updates.Length > 0)
            {
                tcs.TrySetResult(updates);
            }
        });
        using var registration = context.CancellationToken.Register(() => tcs.TrySetCanceled());
        while (!context.CancellationToken.IsCancellationRequested)
        {
            var updates = await tcs.Task.WaitAsync(context.CancellationToken).ConfigureAwait(false);
            var message = new DataUpdate();
            message.Values.AddRange(updates.Select(u => GrpcMapping.ToProto(u.NodeId, u.Value)));
            await responseStream.WriteAsync(message).ConfigureAwait(false);
            tcs = new TaskCompletionSource<IReadOnlyList<LiveValueUpdate>>();
        }
    }

    /// <inheritdoc />
    public override Task<ReadResponse> Read(ReadRequest request, ServerCallContext context)
    {
        var response = new ReadResponse();
        foreach (var id in request.NodeIds)
        {
            var nodeId = GrpcMapping.ToCore(id.Value);
            var value = backend.Read(nodeId);
            if (value is not null)
            {
                response.Values.Add(GrpcMapping.ToProto(nodeId, value));
            }
        }

        return Task.FromResult(response);
    }

    /// <inheritdoc />
    public override async Task<WriteResponse> Write(WriteRequest request, ServerCallContext context)
    {
        var response = new WriteResponse();
        foreach (var value in request.Values)
        {
            var result = await backend.WriteAsync(
                GrpcMapping.ToCore(value.NodeId.Value),
                GrpcMapping.FromProto(value)!,
                context.CancellationToken, AuditActor).ConfigureAwait(false);
            response.Results.Add(GrpcMapping.ToProto(result));
        }

        return response;
    }
}

/// <summary><see cref="DeviceService"/> の実装。</summary>
public sealed class DeviceGrpcService(UaetherBackend backend) : DeviceService.DeviceServiceBase
{
    private const string AuditActor = "grpc";
    /// <inheritdoc />
    public override Task<DeviceList> ListDevices(Empty request, ServerCallContext context)
    {
        var list = new DeviceList();
        list.Devices.AddRange(backend.GetDevices().Select(ToProto));
        return Task.FromResult(list);
    }

    /// <inheritdoc />
    public override async Task<ConnectResponse> ConnectDevice(ConnectRequest request, ServerCallContext context)
    {
        await backend.ConnectDeviceAsync(request.DeviceId, context.CancellationToken, AuditActor).ConfigureAwait(false);
        return new ConnectResponse { Device = ToProto(backend.GetDevices().First(d => d.DeviceId == request.DeviceId)) };
    }

    /// <inheritdoc />
    public override async Task<Empty> DisconnectDevice(DisconnectRequest request, ServerCallContext context)
    {
        await backend.DisconnectDeviceAsync(request.DeviceId, context.CancellationToken, AuditActor).ConfigureAwait(false);
        return new Empty();
    }

    private static DeviceInfo ToProto(DeviceStatus status) =>
        new()
        {
            DeviceId = status.DeviceId,
            Driver = status.Protocol,
            State = status.State switch
            {
                Uaether.Drivers.Abstractions.DriverConnectionState.Connected => DeviceInfo.Types.ConnectionState.Connected,
                Uaether.Drivers.Abstractions.DriverConnectionState.Connecting => DeviceInfo.Types.ConnectionState.Connecting,
                Uaether.Drivers.Abstractions.DriverConnectionState.Error => DeviceInfo.Types.ConnectionState.Error,
                Uaether.Drivers.Abstractions.DriverConnectionState.Disabled => DeviceInfo.Types.ConnectionState.Disabled,
                _ => DeviceInfo.Types.ConnectionState.Disconnected,
            },
            NodeCount = (uint)status.NodeCount,
        };
}

/// <summary><see cref="MethodService"/> の実装。</summary>
public sealed class MethodGrpcService(UaetherBackend backend, CallProgressTracker progressTracker) : MethodService.MethodServiceBase
{
    private const string AuditActor = "grpc";
    /// <inheritdoc />
    public override async Task<CallMethodResponse> Call(CallMethodRequest request, ServerCallContext context)
    {
        var stopwatch = Stopwatch.StartNew();
        var response = new CallMethodResponse { OutputJson = "[]" };

        // request_id があれば進捗を記録する（→ §8.4.11 / Issue #9）
        using var progress = string.IsNullOrWhiteSpace(request.RequestId)
            ? null
            : progressTracker.Begin(request.RequestId);

        try
        {
            progress?.Report(50f, "method.call.executing");
            var status = await backend.CallMethodAsync(
                GrpcMapping.ToCore(request.MethodNodeId.Value),
                context.CancellationToken, AuditActor).ConfigureAwait(false);
            response.Status = GrpcMapping.ToProto(status);
            response.StatusMessage = status.ToString();
            progress?.Complete(status.IsGood);
        }
        catch (Exception ex)
        {
            response.Status = ProtoStatusCode.Bad;
            response.StatusMessage = ex.Message;
            progress?.Complete(success: false);
        }

        stopwatch.Stop();
        response.ElapsedMs = (uint)stopwatch.ElapsedMilliseconds;
        return response;
    }

    /// <inheritdoc />
    public override async Task WatchProgress(CallProgressRequest request, IServerStreamWriter<CallProgress> responseStream, ServerCallContext context)
    {
        var found = await progressTracker.WatchAsync(
            request.RequestId,
            info => responseStream.WriteAsync(new CallProgress
            {
                RequestId = info.RequestId,
                Percent = info.Percent,
                MessageKey = info.MessageKey,
            }),
            context.CancellationToken).ConfigureAwait(false);
        if (!found)
        {
            throw GrpcErrorMapper.ToRpcException("REQUEST_NOT_FOUND", $"request_id '{request.RequestId}' の進捗が見つかりません。");
        }
    }
}

/// <summary>
/// <see cref="FleetService"/> の最小実装（→ Issue #9）。単台ゲートウェイとして自分自身だけを報告し、
/// ロールアウト系は Phase 9（→ Issue #36）まで <c>FLEET_NOT_SUPPORTED</c> を返す。
/// </summary>
public sealed class FleetGrpcService(UaetherBackend backend, IConfiguration configuration) : FleetService.FleetServiceBase
{
    /// <inheritdoc />
    public override Task<FleetStatusResponse> ListGateways(Empty request, ServerCallContext context)
    {
        var response = new FleetStatusResponse();
        response.Gateways.Add(ToGatewayInfo());
        return Task.FromResult(response);
    }

    /// <inheritdoc />
    public override async Task WatchGateways(Empty request, IServerStreamWriter<GatewayInfo> responseStream, ServerCallContext context)
    {
        await responseStream.WriteAsync(ToGatewayInfo()).ConfigureAwait(false);
        var tcs = new TaskCompletionSource<int>();
        using var subscription = backend.SubscribeAddressSpace((_, revision) => tcs.TrySetResult(revision));
        using var registration = context.CancellationToken.Register(() => tcs.TrySetCanceled());
        while (!context.CancellationToken.IsCancellationRequested)
        {
            _ = await tcs.Task.WaitAsync(context.CancellationToken).ConfigureAwait(false);
            await responseStream.WriteAsync(ToGatewayInfo()).ConfigureAwait(false);
            tcs = new TaskCompletionSource<int>();
        }
    }

    /// <inheritdoc />
    public override Task<RolloutStatus> PlanRollout(RolloutPlan request, ServerCallContext context) =>
        throw NotSupported();

    /// <inheritdoc />
    public override Task<RolloutStatus> StartRollout(StartRolloutRequest request, ServerCallContext context) =>
        throw NotSupported();

    /// <inheritdoc />
    public override Task<RolloutStatus> PauseRollout(PauseRolloutRequest request, ServerCallContext context) =>
        throw NotSupported();

    /// <inheritdoc />
    public override Task<RolloutStatus> AbortRollout(AbortRolloutRequest request, ServerCallContext context) =>
        throw NotSupported();

    /// <inheritdoc />
    public override Task<RolloutStatus> RollbackGateway(RollbackRequest request, ServerCallContext context) =>
        throw NotSupported();

    private GatewayInfo ToGatewayInfo()
    {
        var diagnostics = backend.GetDiagnostics();
        return new GatewayInfo
        {
            GatewayId = configuration["Uaether:GatewayId"] ?? "local",
            DisplayName = configuration["Uaether:DisplayName"] ?? "uaether",
            Endpoint = configuration["Uaether:Server:BaseAddresses:0"] ?? string.Empty,
            CurrentVersion = typeof(UaetherBackend).Assembly.GetName().Version?.ToString() ?? "0.0.0",
            State = GatewayInfo.Types.HealthState.Online,
            LastSeen = Timestamp.FromDateTimeOffset(diagnostics.StartTime),
            StartTime = Timestamp.FromDateTimeOffset(diagnostics.StartTime),
        };
    }

    private static RpcException NotSupported() =>
        GrpcErrorMapper.ToRpcException("FLEET_NOT_SUPPORTED", "Fleet ロールアウトは Phase 9 のため未対応です（→ Issue #36）。");
}

/// <summary><see cref="DiagnosticsService"/> の実装。</summary>
public sealed class DiagnosticsGrpcService(UaetherBackend backend, ResourceMonitor monitor) : DiagnosticsService.DiagnosticsServiceBase
{
    /// <inheritdoc />
    public override Task<DiagnosticsSnapshot> GetSnapshot(Empty request, ServerCallContext context)
    {
        var d = backend.GetDiagnostics();
        var sample = monitor.LatestSample;
        return Task.FromResult(new DiagnosticsSnapshot
        {
            ServerVersion = typeof(UaetherBackend).Assembly.GetName().Version?.ToString() ?? "0.0.0",
            StartTime = Timestamp.FromDateTimeOffset(d.StartTime),
            WorkingSetMb = d.WorkingSetMb,
            CpuPercent = sample?.CpuPercent ?? 0.0,
            SessionCount = (ulong)d.SessionCount,
            MonitoredItemCount = (ulong)d.MonitoredItemCount,
            DeviceTotal = (uint)d.DeviceTotal,
            DeviceOnline = (uint)d.DeviceOnline,
            BackpressureLevel = (uint)monitor.Level,
        });
    }
}
