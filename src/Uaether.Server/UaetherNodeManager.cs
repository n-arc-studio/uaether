using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Opc.Ua;
using Opc.Ua.Server;
using Uaether.AddressSpace;
using Uaether.Core;
using Uaether.Drivers.Abstractions;
using Uaether.Transforms;
using UaNodeId = Opc.Ua.NodeId;
using UaStatusCode = Opc.Ua.StatusCode;
using UaDataValue = Opc.Ua.DataValue;

namespace Uaether.Server;

/// <summary>AddressSpaceModel を OPC UA ノードとして公開する。</summary>
public sealed class UaetherNodeManager : CustomNodeManager2
{
    private const string ConfigurationNamespaceUri = "urn:uaether:config";
    private static readonly Action<ILogger, string, int, string, Exception?> TransformFailedLog =
        LoggerMessage.Define<string, int, string>(
            LogLevel.Warning,
            new EventId(1, "TransformFailed"),
            "Transform failed for node {NodeId} at stage {StageIndex} with {StatusCode}");
    private readonly AddressSpaceModel _model;
    private readonly IDeviceRegistry _devices;
    private readonly ILogger _logger;
    private readonly TimeSpan _samplingInterval;
    private readonly List<IDisposable> _subscriptions = [];

    /// <summary>ノードマネージャーを作成する。</summary>
    /// <param name="server">OPC UA サーバー。</param>
    /// <param name="configuration">サーバー設定。</param>
    /// <param name="model">公開するアドレス空間。</param>
    /// <param name="devices">ドライバレジストリ。</param>
    /// <param name="samplingInterval">既定のサンプリング間隔。</param>
    /// <param name="logger">ロガー。</param>
    public UaetherNodeManager(
        IServerInternal server,
        ApplicationConfiguration configuration,
        AddressSpaceModel model,
        IDeviceRegistry devices,
        TimeSpan samplingInterval,
        ILogger logger)
        : base(server, configuration, GetNamespaceUris(model))
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(devices);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(samplingInterval, TimeSpan.Zero);

        _model = model;
        _devices = devices;
        _samplingInterval = samplingInterval;
        _logger = logger;
    }

    /// <summary>ドライバ購読を解除する。</summary>
    public void StopSubscriptions()
    {
        foreach (var subscription in _subscriptions)
        {
            subscription.Dispose();
        }

        _subscriptions.Clear();
    }

    /// <inheritdoc />
    public override void CreateAddressSpace(IDictionary<UaNodeId, IList<IReference>> externalReferences)
    {
        var states = new Dictionary<Uaether.Core.NodeId, NodeState>();
        var entries = _model.Nodes.ToDictionary(node => node.NodeId);
        var pending = entries.Values.ToList();

        while (pending.Count > 0)
        {
            var ready = pending.Where(node => node.ParentNodeId is null || states.ContainsKey(node.ParentNodeId.Value)).ToArray();
            if (ready.Length == 0)
            {
                var unresolved = string.Join(", ", pending.Select(node => node.NodeId));
                throw new InvalidOperationException($"アドレス空間に存在しない親ノードまたは循環参照があります: {unresolved}");
            }

            foreach (var entry in ready)
            {
                var parent = entry.ParentNodeId is { } parentId ? states[parentId] : null;
                var state = CreateNodeState(entry, parent);
                states.Add(entry.NodeId, state);

                if (parent is null)
                {
                    AddRootReference(externalReferences, state);
                }
                else
                {
                    parent.AddChild((BaseInstanceState)state);
                }

                AddPredefinedNode(SystemContext, state);
                AddConfigurationProperties(state, entry);
                if (entry.IsVariable && entry.DriverMapping is not null)
                {
                    BindDriver((BaseDataVariableState)state, entry);
                }

                pending.Remove(entry);
            }
        }

        foreach (var state in states.Values)
        {
            state.ClearChangeMasks(SystemContext, true);
        }
    }

    private static string[] GetNamespaceUris(AddressSpaceModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        model.Namespaces.Register(ConfigurationNamespaceUri);
        return Enumerable.Range(1, model.Namespaces.Count - 1)
            .Select(index => model.Namespaces.GetUri((uint)index)!)
            .ToArray();
    }

    private NodeState CreateNodeState(NodeEntry entry, NodeState? parent)
    {
        NodeState state = entry.NodeClass switch
        {
            Uaether.Core.NodeClass.Object => new FolderState(parent),
            Uaether.Core.NodeClass.Variable => new BaseDataVariableState(parent),
            Uaether.Core.NodeClass.Method => new MethodState(parent),
            _ => throw new InvalidOperationException(
                $"OPC UA サーバーでは未対応の NodeClass '{entry.NodeClass}' です: {entry.NodeId}"),
        };

        state.NodeId = ToSdkNodeId(entry.NodeId);
        state.BrowseName = ToSdkQualifiedName(entry.BrowseName);
        state.DisplayName = ToSdkLocalizedText(entry.DisplayName);
        state.Description = ToSdkLocalizedText(entry.Description);
        state.SymbolicName = entry.BrowseName.Name;
        if (state is BaseInstanceState instance)
        {
            instance.ReferenceTypeId = ReferenceTypeIds.HasComponent;
            if (entry.NodeClass == Uaether.Core.NodeClass.Object)
            {
                instance.TypeDefinitionId = ObjectTypeIds.FolderType;
            }
            else if (entry.NodeClass == Uaether.Core.NodeClass.Variable)
            {
                instance.TypeDefinitionId = VariableTypeIds.BaseDataVariableType;
            }
        }

        if (state is BaseDataVariableState variable)
        {
            InitializeVariable(variable, entry);
        }

        if (state is MethodState method)
        {
            InitializeMethod(method, entry);
        }

        return state;
    }

    private void InitializeMethod(MethodState method, NodeEntry entry)
    {
        method.Executable = true;
        method.UserExecutable = true;
        method.InputArguments = CreateArgumentsProperty(method, "InputArguments",
            entry.Arguments.Where(argument => argument.Direction == ArgumentDirection.Input).Select(ToSdkArgument).ToArray());
        method.OutputArguments = CreateArgumentsProperty(method, "OutputArguments",
            entry.Arguments.Where(argument => argument.Direction == ArgumentDirection.Output).Select(ToSdkArgument).ToArray());

        if (entry.DriverMapping is { } declaration)
        {
            if (!_devices.TryGet(declaration.DeviceId, out var registration))
            {
                throw new InvalidOperationException(
                    $"Method {entry.NodeId} が参照するデバイス '{declaration.DeviceId}' は登録されていません。");
            }

            method.Handle = new MethodBinding(
                entry,
                registration.Driver,
                CreateMethodMapping(entry, declaration),
                declaration.WriteValue,
                declaration.DataType);
        }
    }

    private static NodeMapping CreateMethodMapping(NodeEntry entry, DriverMappingDeclaration declaration) => new()
    {
        NodeId = entry.NodeId,
        DeviceId = declaration.DeviceId,
        Address = declaration.WriteTarget ?? declaration.Address
            ?? throw new InvalidOperationException($"Method {entry.NodeId} の DriverMapping に書き込み先がありません。"),
        RegisterType = declaration.RegisterType,
        DataType = declaration.DataType,
        ByteOrder = declaration.ByteOrder,
    };

    private Argument ToSdkArgument(ArgumentDeclaration argument) => new()
    {
        Name = argument.Name,
        DataType = UaetherDataTypeMapper.Map(argument.DataType, _model),
        ValueRank = UaetherDataTypeMapper.MapValueRank(argument.ValueRank),
        Description = new Opc.Ua.LocalizedText(argument.Description ?? argument.Name),
    };

    private static PropertyState<Argument[]> CreateArgumentsProperty(
        MethodState method,
        string name,
        Argument[] arguments)
    {
        var property = new PropertyState<Argument[]>(method)
        {
            NodeId = new Opc.Ua.NodeId($"{method.NodeId}.{name}", method.NodeId.NamespaceIndex),
            BrowseName = new Opc.Ua.QualifiedName(name, method.BrowseName.NamespaceIndex),
            DisplayName = new Opc.Ua.LocalizedText(name),
            TypeDefinitionId = VariableTypeIds.PropertyType,
            ReferenceTypeId = ReferenceTypeIds.HasProperty,
            DataType = DataTypeIds.Argument,
            ValueRank = ValueRanks.OneDimension,
            Value = arguments,
        };
        method.AddChild(property);
        return property;
    }

    private void InitializeVariable(BaseDataVariableState variable, NodeEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.DataType))
        {
            throw new InvalidOperationException($"Variable に DataType がありません: {entry.NodeId}");
        }

        variable.DataType = UaetherDataTypeMapper.Map(entry.DataType, _model);
        variable.ValueRank = UaetherDataTypeMapper.MapValueRank(entry.ValueRank);
        variable.ArrayDimensions = entry.ArrayDimensions is null
            ? null
            : new ReadOnlyList<uint>(entry.ArrayDimensions);
        variable.AccessLevel = UaetherAccessLevelMapper.Map(entry.AccessLevel, hasOutboundPipeline: false, driverWritable: false);
        variable.UserAccessLevel = variable.AccessLevel;
        variable.WriteMask = AttributeWriteMask.None;
        variable.UserWriteMask = AttributeWriteMask.None;
        variable.MinimumSamplingInterval = _samplingInterval.TotalMilliseconds;
        variable.Value = null;
        variable.StatusCode = ToSdkStatusCode(Uaether.Core.StatusCode.UncertainInitialValue);
        variable.Timestamp = DateTime.UtcNow;
        variable.OnReadValue = ReadValue;
        variable.OnSimpleWriteValue = WriteValue;
    }

    private static void AddRootReference(
        IDictionary<UaNodeId, IList<IReference>> externalReferences,
        NodeState state)
    {
        if (!externalReferences.TryGetValue(ObjectIds.ObjectsFolder, out var references))
        {
            references = [];
            externalReferences[ObjectIds.ObjectsFolder] = references;
        }

        references.Add(new NodeStateReference(ReferenceTypeIds.Organizes, false, new ExpandedNodeId(state.NodeId)));
        state.AddReference(ReferenceTypeIds.Organizes, true, ObjectIds.ObjectsFolder);
    }

    private void AddConfigurationProperties(NodeState parent, NodeEntry entry)
    {
        AddConfigurationProperty(parent, entry, "DeviceId", entry.DeviceId);
        if (entry.DriverMapping is not null)
        {
            AddConfigurationProperty(parent, entry, "DriverMapping", JsonSerializer.Serialize(entry.DriverMapping));
        }

        if (entry.Transforms.Count > 0)
        {
            AddConfigurationProperty(parent, entry, "Transforms", JsonSerializer.Serialize(entry.Transforms));
        }

        if (entry.KeepRaw)
        {
            AddConfigurationProperty(parent, entry, "KeepRaw", bool.TrueString);
        }
    }

    private void AddConfigurationProperty(NodeState parent, NodeEntry entry, string name, string? value)
    {
        if (value is null)
        {
            return;
        }

        var property = new PropertyState<string>(parent)
        {
            NodeId = new UaNodeId($"{entry.NodeId}.{name}", GetSdkNamespaceIndex(ConfigurationNamespaceUri)),
            BrowseName = new Opc.Ua.QualifiedName(name, GetSdkNamespaceIndex(ConfigurationNamespaceUri)),
            DisplayName = new Opc.Ua.LocalizedText(name),
            TypeDefinitionId = VariableTypeIds.PropertyType,
            ReferenceTypeId = ReferenceTypeIds.HasProperty,
            DataType = DataTypeIds.String,
            ValueRank = ValueRanks.Scalar,
            AccessLevel = AccessLevels.CurrentRead,
            UserAccessLevel = AccessLevels.CurrentRead,
            WriteMask = AttributeWriteMask.None,
            UserWriteMask = AttributeWriteMask.None,
            Value = value,
            StatusCode = StatusCodes.Good,
            Timestamp = DateTime.UtcNow,
        };
        parent.AddChild(property);
        AddPredefinedNode(SystemContext, property);
    }

    private void BindDriver(BaseDataVariableState variable, NodeEntry entry)
    {
        var declaration = entry.DriverMapping!;
        if (!_devices.TryGet(declaration.DeviceId, out var registration))
        {
            throw new InvalidOperationException(
                $"Variable {entry.NodeId} が参照するデバイス '{declaration.DeviceId}' は登録されていません。");
        }

        if (registration.Driver is not IReadableDriver readableDriver)
        {
            throw new InvalidOperationException($"デバイス '{declaration.DeviceId}' は読み取りをサポートしません。");
        }

        var mapping = new NodeMapping
        {
            NodeId = entry.NodeId,
            DeviceId = declaration.DeviceId,
            Address = string.IsNullOrWhiteSpace(declaration.Address)
                ? throw new InvalidOperationException(
                    $"Variable {entry.NodeId} の DriverMapping に Address がありません。")
                : declaration.Address,
            RegisterType = declaration.RegisterType,
            DataType = declaration.DataType ?? entry.DataType,
            ByteOrder = declaration.ByteOrder,
            ElementStride = declaration.ElementStride,
            CountAddress = declaration.CountAddress,
            WriteAddress = declaration.WriteTarget,
        };
        var inboundPipelines = GetPipelines(entry, TransformDirection.Inbound);
        var outboundPipelines = GetPipelines(entry, TransformDirection.Outbound);
        var binding = new VariableBinding(entry, variable, registration.Driver, mapping, inboundPipelines, outboundPipelines);
        variable.Handle = binding;
        var subscription = readableDriver.Subscribe(
            [mapping],
            _samplingInterval,
            value => ApplyDriverValue(binding, value));
        _subscriptions.Add(subscription);

        variable.AccessLevel = UaetherAccessLevelMapper.Map(
            entry.AccessLevel,
            outboundPipelines.Length > 0,
            registration.Driver is IWritableDriver);
        variable.UserAccessLevel = variable.AccessLevel;
    }

    private ServiceResult ReadValue(
        ISystemContext context,
        NodeState node,
        NumericRange indexRange,
        Opc.Ua.QualifiedName dataEncoding,
        ref object value,
        ref UaStatusCode statusCode,
        ref DateTime timestamp)
    {
        if (node is not BaseVariableState variable)
        {
            statusCode = StatusCodes.BadNodeIdUnknown;
            return StatusCodes.BadNodeIdUnknown;
        }

        if (node.Handle is not VariableBinding binding)
        {
            value = variable.Value!;
            statusCode = variable.StatusCode;
            timestamp = variable.Timestamp;
            return ServiceResult.Good;
        }

        lock (binding.Sync)
        {
            value = binding.CurrentValue.Value!;
            statusCode = ToSdkStatusCode(binding.CurrentValue.StatusCode);
            timestamp = binding.CurrentValue.SourceTimestamp.UtcDateTime;
        }

        return ServiceResult.Good;
    }

    private ServiceResult WriteValue(
        ISystemContext context,
        NodeState node,
        ref object value)
    {
        if (node.Handle is not VariableBinding binding ||
            (binding.Entry.AccessLevel & Uaether.AddressSpace.AccessLevel.CurrentWrite) == 0 ||
            binding.OutboundPipelines.Length == 0 ||
            binding.Driver is not IWritableDriver writableDriver)
        {
            return StatusCodes.BadNotWritable;
        }

        if (value is null)
        {
            return StatusCodes.BadTypeMismatch;
        }

        var transformed = ApplyPipelines(
            binding.Entry,
            binding.OutboundPipelines,
            value,
            Uaether.Core.StatusCode.Good);
        if (!transformed.StatusCode.IsUsable)
        {
            return ToSdkStatusCode(transformed.StatusCode);
        }

        var result = writableDriver.WriteAsync(binding.Mapping, transformed.Value!, CancellationToken.None)
            .GetAwaiter()
            .GetResult();
        if (!result.IsGood)
        {
            return ToSdkStatusCode(result);
        }

        SetVariableValue(binding, new Uaether.Core.DataValue(value));
        return ServiceResult.Good;
    }

    private void ApplyDriverValue(VariableBinding binding, Uaether.Core.DataValue rawValue)
    {
        var transformed = ApplyPipelines(
            binding.Entry,
            binding.InboundPipelines,
            rawValue.Value,
            rawValue.StatusCode,
            rawValue.SourceTimestamp);
        SetVariableValue(binding, transformed);
    }

    private void SetVariableValue(VariableBinding binding, Uaether.Core.DataValue value)
    {
        lock (binding.Sync)
        {
            if (value.StatusCode.IsUsable)
            {
                binding.LastUsableValue = value.Value;
            }
            else
            {
                value = Uaether.Core.DataValue.Bad(binding.LastUsableValue, value.StatusCode);
            }

            binding.CurrentValue = value;
            binding.Variable.Value = value.Value;
            binding.Variable.StatusCode = ToSdkStatusCode(value.StatusCode);
            binding.Variable.Timestamp = value.SourceTimestamp.UtcDateTime;
        }

        if (MonitoredNodes.TryGetValue(binding.Variable.NodeId, out var monitoredNode))
        {
            monitoredNode.OnMonitoredNodeChanged(SystemContext, binding.Variable, NodeStateChangeMasks.Value);
        }
    }

    /// <inheritdoc />
    protected override ServiceResult Call(
        ISystemContext context,
        CallMethodRequest methodToCall,
        MethodState method,
        CallMethodResult result)
    {
        ArgumentNullException.ThrowIfNull(methodToCall);
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(result);

        if (method.Handle is not MethodBinding binding)
        {
            result.StatusCode = StatusCodes.BadNotWritable;
            return StatusCodes.BadNotWritable;
        }

        if (binding.Driver is ICallableDriver callable)
        {
            var args = methodToCall.InputArguments
                .Select(argument => argument.Value)
                .ToArray();
            var callResult = callable.CallAsync(binding.Mapping, args, CancellationToken.None)
                .GetAwaiter()
                .GetResult();
            if (!callResult.StatusCode.IsGood)
            {
                result.StatusCode = ToSdkStatusCode(callResult.StatusCode);
                return ToSdkStatusCode(callResult.StatusCode);
            }

            result.OutputArguments = callResult.Value switch
            {
                null => [],
                IList<object> list => [.. list.Select(value => new Variant(value))],
                var single => [new Variant(single)],
            };
            return ServiceResult.Good;
        }

        // 方式 A: DriverMapping の WriteValue をそのまま書き込む（→ §8.4.11.2）
        if (binding.Driver is IWritableDriver writable && binding.WriteValue is not null)
        {
            var value = ConvertMethodValue(binding.WriteValue, binding.DataType);
            var writeResult = writable.WriteAsync(binding.Mapping, value, CancellationToken.None)
                .GetAwaiter()
                .GetResult();
            if (!writeResult.IsGood)
            {
                result.StatusCode = ToSdkStatusCode(writeResult);
                return ToSdkStatusCode(writeResult);
            }

            return ServiceResult.Good;
        }

        result.StatusCode = StatusCodes.BadNotSupported;
        return StatusCodes.BadNotSupported;
    }

    private static object ConvertMethodValue(string writeValue, string? dataType) => dataType switch
    {
        "Boolean" => bool.Parse(writeValue),
        "Int32" => int.Parse(writeValue, CultureInfo.InvariantCulture),
        "Double" => double.Parse(writeValue, CultureInfo.InvariantCulture),
        "String" or null => writeValue,
        _ => writeValue,
    };

    private Uaether.Core.DataValue ApplyPipelines(
        NodeEntry entry,
        IReadOnlyList<CompiledTransformPipeline> pipelines,
        object? value,
        Uaether.Core.StatusCode quality,
        DateTimeOffset? sourceTimestamp = null)
    {
        var result = new Uaether.Core.DataValue(value, quality, sourceTimestamp);
        foreach (var pipeline in pipelines)
        {
            var transformed = pipeline.Apply(result.Value, result.StatusCode, result.SourceTimestamp);
            if (!transformed.IsSuccess)
            {
                TransformFailedLog(
                    _logger,
                    entry.NodeId.ToString(),
                    transformed.FailedStageIndex,
                    transformed.Value.StatusCode.ToString(),
                    null);
                return Uaether.Core.DataValue.Bad(result.Value, transformed.Value.StatusCode);
            }

            result = transformed.Value;
        }

        return result;
    }

    private static CompiledTransformPipeline[] GetPipelines(NodeEntry entry, TransformDirection direction) =>
        entry.Transforms
            .Where(pipeline => pipeline.Enabled &&
                (pipeline.Direction == direction || pipeline.Direction == TransformDirection.Both))
            .Select(TransformPipelineCompiler.Compile)
            .ToArray();

    private UaNodeId ToSdkNodeId(Uaether.Core.NodeId nodeId)
    {
        var namespaceIndex = nodeId.NamespaceIndex == 0
            ? (ushort)0
            : GetSdkNamespaceIndex(_model.Namespaces.GetUri(nodeId.NamespaceIndex)
                ?? throw new InvalidOperationException($"未登録の名前空間インデックスです: {nodeId.NamespaceIndex}"));

        return nodeId.IdType switch
        {
            NodeIdType.Numeric => new UaNodeId(nodeId.NumericId, namespaceIndex),
            NodeIdType.String => new UaNodeId(nodeId.StringId!, namespaceIndex),
            NodeIdType.Guid => new UaNodeId(nodeId.GuidId, namespaceIndex),
            NodeIdType.Opaque => new UaNodeId(Convert.FromBase64String(nodeId.OpaqueId!), namespaceIndex),
            _ => throw new InvalidOperationException($"未対応の NodeId 形式です: {nodeId.IdType}"),
        };
    }

    private Opc.Ua.QualifiedName ToSdkQualifiedName(Uaether.Core.QualifiedName name)
    {
        var namespaceIndex = name.NamespaceIndex == 0
            ? (ushort)0
            : GetSdkNamespaceIndex(_model.Namespaces.GetUri(name.NamespaceIndex)
                ?? throw new InvalidOperationException($"未登録の名前空間インデックスです: {name.NamespaceIndex}"));
        return new Opc.Ua.QualifiedName(name.Name, namespaceIndex);
    }

    private ushort GetSdkNamespaceIndex(string namespaceUri)
    {
        var index = Server.NamespaceUris.GetIndex(namespaceUri);
        if (index < 0)
        {
            index = Server.NamespaceUris.GetIndexOrAppend(namespaceUri);
        }

        return checked((ushort)index);
    }

    private static Opc.Ua.LocalizedText ToSdkLocalizedText(Uaether.Core.LocalizedText text) =>
        new(text.Text ?? string.Empty, text.Locale);

    private static UaStatusCode ToSdkStatusCode(Uaether.Core.StatusCode statusCode) =>
        unchecked((uint)statusCode.ToRawValue());

    private sealed class VariableBinding(
        NodeEntry entry,
        BaseDataVariableState variable,
        IDriver driver,
        NodeMapping mapping,
        CompiledTransformPipeline[] inboundPipelines,
        CompiledTransformPipeline[] outboundPipelines)
    {
        public readonly object Sync = new();
        public readonly NodeEntry Entry = entry;
        public readonly BaseDataVariableState Variable = variable;
        public readonly IDriver Driver = driver;
        public readonly NodeMapping Mapping = mapping;
        public readonly CompiledTransformPipeline[] InboundPipelines = inboundPipelines;
        public readonly CompiledTransformPipeline[] OutboundPipelines = outboundPipelines;
        public object? LastUsableValue;
        public Uaether.Core.DataValue CurrentValue = new(null, Uaether.Core.StatusCode.UncertainInitialValue);
    }

    private sealed class MethodBinding(
        NodeEntry entry,
        IDriver driver,
        NodeMapping mapping,
        string? writeValue,
        string? dataType)
    {
        public readonly NodeEntry Entry = entry;
        public readonly IDriver Driver = driver;
        public readonly NodeMapping Mapping = mapping;
        public readonly string? WriteValue = writeValue;
        public readonly string? DataType = dataType;
    }
}

/// <summary>UaetherNodeManager を OPC UA サーバーへ登録するファクトリ。</summary>
public sealed class UaetherNodeManagerFactory : INodeManagerFactory
{
    private readonly AddressSpaceModel _model;
    private readonly IDeviceRegistry _devices;
    private readonly TimeSpan _samplingInterval;
    private readonly ILogger _logger;
    private readonly StringCollection _namespaceUris;

    /// <summary>ノードマネージャーファクトリを作成する。</summary>
    public UaetherNodeManagerFactory(
        AddressSpaceModel model,
        IDeviceRegistry devices,
        TimeSpan samplingInterval,
        ILogger logger)
    {
        _model = model;
        _devices = devices;
        _samplingInterval = samplingInterval;
        _logger = logger;
        _model.Namespaces.Register("urn:uaether:config");
        _namespaceUris = [];
        for (uint index = 1; index < _model.Namespaces.Count; index++)
        {
            _namespaceUris.Add(_model.Namespaces.GetUri(index));
        }
    }

    /// <summary>生成されたノードマネージャー。</summary>
    public UaetherNodeManager? NodeManager { get; private set; }

    /// <inheritdoc />
    public StringCollection NamespacesUris => _namespaceUris;

    /// <inheritdoc />
    public INodeManager Create(IServerInternal server, ApplicationConfiguration configuration)
    {
        NodeManager = new UaetherNodeManager(
            server,
            configuration,
            _model,
            _devices,
            _samplingInterval,
            _logger);
        return NodeManager;
    }

    /// <summary>作成済みノードマネージャーのドライバ購読を解除する。</summary>
    public void StopSubscriptions() => NodeManager?.StopSubscriptions();
}
