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
        var xml = request.Content.ToStringUtf8();
        var diagnostics = backend.Validate(xml);
        var response = new ImportResponse();
        response.Diagnostics.AddRange(diagnostics.Select(GrpcMapping.ToProto));
        if (request.DryRun)
        {
            return response;
        }

        var revision = await backend.ImportXmlAsync(xml, context.CancellationToken).ConfigureAwait(false);
        response.Revision = GrpcMapping.ToRevision(revision);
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
            context.CancellationToken).ConfigureAwait(false);

        var response = new EditResponse { Revision = GrpcMapping.ToRevision(result.Revision) };
        response.Diagnostics.AddRange(result.Diagnostics.Select(GrpcMapping.ToProto));
        return response;
    }
}

/// <summary><see cref="TelemetryService"/> の実装。</summary>
public sealed class TelemetryGrpcService(UaetherBackend backend) : TelemetryService.TelemetryServiceBase
{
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
                context.CancellationToken).ConfigureAwait(false);
            response.Results.Add(GrpcMapping.ToProto(result));
        }

        return response;
    }
}

/// <summary><see cref="DeviceService"/> の実装。</summary>
public sealed class DeviceGrpcService(UaetherBackend backend) : DeviceService.DeviceServiceBase
{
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
        await backend.ConnectDeviceAsync(request.DeviceId, context.CancellationToken).ConfigureAwait(false);
        return new ConnectResponse { Device = ToProto(backend.GetDevices().First(d => d.DeviceId == request.DeviceId)) };
    }

    /// <inheritdoc />
    public override async Task<Empty> DisconnectDevice(DisconnectRequest request, ServerCallContext context)
    {
        await backend.DisconnectDeviceAsync(request.DeviceId, context.CancellationToken).ConfigureAwait(false);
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
public sealed class MethodGrpcService(UaetherBackend backend) : MethodService.MethodServiceBase
{
    /// <inheritdoc />
    public override async Task<CallMethodResponse> Call(CallMethodRequest request, ServerCallContext context)
    {
        var stopwatch = Stopwatch.StartNew();
        var response = new CallMethodResponse { OutputJson = "[]" };
        try
        {
            var status = await backend.CallMethodAsync(
                GrpcMapping.ToCore(request.MethodNodeId.Value),
                context.CancellationToken).ConfigureAwait(false);
            response.Status = GrpcMapping.ToProto(status);
            response.StatusMessage = status.ToString();
        }
        catch (Exception ex)
        {
            response.Status = ProtoStatusCode.Bad;
            response.StatusMessage = ex.Message;
        }

        stopwatch.Stop();
        response.ElapsedMs = (uint)stopwatch.ElapsedMilliseconds;
        return response;
    }

    /// <inheritdoc />
    public override Task WatchProgress(CallProgressRequest request, IServerStreamWriter<CallProgress> responseStream, ServerCallContext context) =>
        throw new NotImplementedException("長時間メソッドの進捗配信は残課題（→ docs/progress/D4-ua-server.md）");
}

/// <summary><see cref="DiagnosticsService"/> の実装。</summary>
public sealed class DiagnosticsGrpcService(UaetherBackend backend) : DiagnosticsService.DiagnosticsServiceBase
{
    /// <inheritdoc />
    public override Task<DiagnosticsSnapshot> GetSnapshot(Empty request, ServerCallContext context)
    {
        var d = backend.GetDiagnostics();
        return Task.FromResult(new DiagnosticsSnapshot
        {
            ServerVersion = typeof(UaetherBackend).Assembly.GetName().Version?.ToString() ?? "0.0.0",
            StartTime = Timestamp.FromDateTimeOffset(d.StartTime),
            WorkingSetMb = d.WorkingSetMb,
            DeviceTotal = (uint)d.DeviceTotal,
            DeviceOnline = (uint)d.DeviceOnline,
        });
    }
}
