using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Opc.Ua;
using Opc.Ua.Server;
using Uaether.AddressSpace;
using Uaether.Audit;
using Uaether.Core;
using Uaether.Drivers.Abstractions;
using Uaether.Security;
using Uaether.Transforms;
using UaNodeId = Opc.Ua.NodeId;
using UaPermissionType = Uaether.Security.PermissionType;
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
    private static readonly Action<ILogger, string, string, Exception?> DriverReadFailedLog =
        LoggerMessage.Define<string, string>(
            LogLevel.Warning,
            new EventId(4, "DriverReadFailed"),
            "Driver read failed for node {NodeId}: {Message}");
    private static readonly Action<ILogger, string, string, Exception?> MonitoredItemHookLog =
        LoggerMessage.Define<string, string>(
            LogLevel.Debug,
            new EventId(5, "MonitoredItemHook"),
            "MonitoredItem hook {Hook} for node {NodeId}");
    private readonly AddressSpaceModel _model;
    private readonly IDeviceRegistry _devices;
    private readonly ILogger _logger;
    private readonly TimeSpan _samplingInterval;
    private readonly IAuditLogService? _auditLog;
    private readonly IResourceGuard? _resourceGuard;
    private readonly IAuthorizationService? _authorization;
    private readonly IServerInternal _server;
    private readonly ConcurrentDictionary<UaNodeId, VariableBinding> _bindings = [];
    private readonly IEventHistoryStore? _eventHistory;
    private readonly int _eventRetainSize;
    private readonly ConcurrentDictionary<UaNodeId, AlarmMonitor> _alarmMonitors = [];
    private BaseObjectState? _eventNotifier;
    private UaetherEventService? _eventService;

    /// <summary>ノードマネージャーを作成する。</summary>
    /// <param name="server">OPC UA サーバー。</param>
    /// <param name="configuration">サーバー設定。</param>
    /// <param name="model">公開するアドレス空間。</param>
    /// <param name="devices">ドライバレジストリ。</param>
    /// <param name="samplingInterval">既定のサンプリング間隔。</param>
    /// <param name="logger">ロガー。</param>
    /// <param name="auditLog">監査ログサービス。null の場合 DB 記録は行わない（→ Issue #3）。</param>
    /// <param name="resourceGuard">リソース保護。null の場合 Backpressure を行わない（→ Issue #28）。</param>
    /// <param name="authorization">認可サービス。null の場合 権限チェックを行わない（→ Issue #32）。</param>
    /// <param name="eventHistory">ヒストリカルイベントの永続化ストア。null の場合永続化しない（→ Issue #21）。</param>
    /// <param name="eventRetainSize">Retain に保持する最大件数（→ §8.4.3 既定 1000、Issue #21）。</param>
    public UaetherNodeManager(
        IServerInternal server,
        ApplicationConfiguration configuration,
        AddressSpaceModel model,
        IDeviceRegistry devices,
        TimeSpan samplingInterval,
        ILogger logger,
        IAuditLogService? auditLog = null,
        IResourceGuard? resourceGuard = null,
        IAuthorizationService? authorization = null,
        IEventHistoryStore? eventHistory = null,
        int eventRetainSize = 1000)
        : base(server, configuration, GetNamespaceUris(model))
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(devices);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(samplingInterval, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(eventRetainSize, 1);

        _model = model;
        _devices = devices;
        _samplingInterval = samplingInterval;
        _logger = logger;
        _auditLog = auditLog;
        _resourceGuard = resourceGuard;
        _authorization = authorization;
        _server = server;
        _eventHistory = eventHistory;
        _eventRetainSize = eventRetainSize;
    }

    /// <summary>uaether イベントの発行サービス（アドレス空間生成後に利用可能、→ Issue #21）。</summary>
    public UaetherEventService? Events => _eventService;

    /// <summary>アクティブなセッション数（診断用、→ Issue #28）。</summary>
    public int ActiveSessionCount
    {
        get
        {
            try
            {
                return _server.SessionManager.GetSessions().Count;
            }
            catch (Exception ex) when (ex is InvalidOperationException or NullReferenceException)
            {
                return 0;
            }
        }
    }

    /// <summary>アクティブな MonitoredItem 数の合計（診断用、→ Issue #28）。</summary>
    public int ActiveMonitoredItemCount
    {
        get
        {
            var total = 0;
            foreach (var binding in _bindings.Values)
            {
                lock (binding.DriverSync)
                {
                    total += binding.ActiveMonitoredItemCount;
                }
            }

            return total;
        }
    }

    /// <summary>ドライバ購読を解除する。</summary>
    public void StopSubscriptions()
    {
        foreach (var binding in _bindings.Values)
        {
            lock (binding.DriverSync)
            {
                binding.DriverSubscription?.Dispose();
                binding.DriverSubscription = null;
                binding.PushActive = false;
            }
        }

        _bindings.Clear();
    }

    /// <inheritdoc />
    public override void CreateAddressSpace(IDictionary<UaNodeId, IList<IReference>> externalReferences)
    {
        var states = new Dictionary<Uaether.Core.NodeId, NodeState>();
        CreateCustomTypeNodes(externalReferences);
        CreateEventInfrastructure(externalReferences);

        var entries = _model.Nodes.ToDictionary(node => node.NodeId);
        var pending = entries.Values.ToList();

        while (pending.Count > 0)
        {
            // 型ノードの親（スーパータイプ）がモデル外の標準型（ns=0）の場合は待たない（→ Issue #1）
            var ready = pending.Where(node => node.ParentNodeId is null
                || states.ContainsKey(node.ParentNodeId.Value)
                || (node.IsTypeNode && !entries.ContainsKey(node.ParentNodeId.Value))).ToArray();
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

                if (entry.IsTypeNode)
                {
                    // 型ノードは HasSubtype でスーパータイプに接続（ObjectsFolder には付けない → Issue #1）
                    WireSupertype((BaseTypeState)state, entry, states, externalReferences);
                }
                else if (parent is null)
                {
                    AddRootReference(externalReferences, state);
                }
                else
                {
                    parent.AddChild((BaseInstanceState)state);
                }

                AddPredefinedNode(SystemContext, state);
                if (!entry.IsTypeNode)
                {
                    AddConfigurationProperties(state, entry);
                }

                if (entry.IsVariable && entry.DriverMapping is not null)
                {
                    BindDriver((BaseDataVariableState)state, entry);
                }

                pending.Remove(entry);
            }
        }

        CreateAlarmMonitors(states);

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
            Uaether.Core.NodeClass.ObjectType => new BaseObjectTypeState(),
            Uaether.Core.NodeClass.VariableType => new UaetherVariableTypeState(),
            Uaether.Core.NodeClass.ReferenceType => new ReferenceTypeState(),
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

        if (state is BaseTypeState typeState)
        {
            InitializeType(typeState, entry);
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

    /// <summary>
    /// 型ノードの属性（IsAbstract / SuperTypeId / VariableType の DataType / ReferenceType の対称性）を初期化する（→ Issue #1）。
    /// </summary>
    private void InitializeType(BaseTypeState typeState, NodeEntry entry)
    {
        typeState.IsAbstract = entry.IsAbstract;

        // スーパータイプ未指定はそのクラスの標準ルートに付く（→ Issue #1）
        typeState.SuperTypeId = entry.ParentNodeId is { } parentId
            ? ToSdkNodeId(parentId)
            : DefaultSuperTypeId(entry.NodeClass);

        if (typeState is BaseVariableTypeState variableType && !string.IsNullOrWhiteSpace(entry.DataType))
        {
            variableType.DataType = MapDataType(entry.DataType);
            variableType.ValueRank = UaetherDataTypeMapper.MapValueRank(entry.ValueRank);
        }

        if (typeState is ReferenceTypeState referenceType)
        {
            referenceType.Symmetric = entry.Symmetric;
            if (!string.IsNullOrEmpty(entry.InverseName.Text))
            {
                referenceType.InverseName = ToSdkLocalizedText(entry.InverseName);
            }
        }
    }

    private static UaNodeId DefaultSuperTypeId(Uaether.Core.NodeClass nodeClass) => nodeClass switch
    {
        Uaether.Core.NodeClass.ObjectType => ObjectTypeIds.BaseObjectType,
        Uaether.Core.NodeClass.VariableType => VariableTypeIds.BaseVariableType,
        // 全 ReferenceType のルート i=31 ReferenceType（SDK に定数なし → UA Part 5 附表 A）
        Uaether.Core.NodeClass.ReferenceType => new UaNodeId(31),
        _ => throw new InvalidOperationException($"NodeClass '{nodeClass}' の既定スーパータイプは未定義です"),
    };

    /// <summary>
    /// 型ノードを HasSubtype でスーパータイプに接続する。親がモデル内なら親側にも正向参照、
    /// 標準型（ns=0）または既定ルートなら外部参照として接続する（→ Issue #1、スパイクで実証済み）。
    /// </summary>
    private void WireSupertype(
        BaseTypeState state,
        NodeEntry entry,
        Dictionary<Uaether.Core.NodeId, NodeState> states,
        IDictionary<UaNodeId, IList<IReference>> externalReferences)
    {
        state.AddReference(ReferenceTypeIds.HasSubtype, true, new ExpandedNodeId(state.SuperTypeId));
        if (entry.ParentNodeId is { } parentId && states.TryGetValue(parentId, out var parentState))
        {
            parentState.AddReference(ReferenceTypeIds.HasSubtype, false, new ExpandedNodeId(state.NodeId));
        }
        else
        {
            AddExternalReference(state.SuperTypeId, ReferenceTypeIds.HasSubtype, false, state.NodeId, externalReferences);
        }
    }

    /// <summary>
    /// カスタム Structure / Enumeration の宣言から、閲覧可能な DataType ノードと
    /// 既定バイナリエンコーディングノードを生成する（→ Issue #4）。
    /// 変数の DataType がこれらの NodeId を参照するため、変数より先に作成する。
    /// </summary>
    private void CreateCustomTypeNodes(IDictionary<UaNodeId, IList<IReference>> externalReferences)
    {
        var ns = GetSdkNamespaceIndex(_model.Namespaces.GetUri(UaetherTypeNodeIds.ModelNamespaceIndex)
            ?? throw new InvalidOperationException("型宣言の名前空間が未登録です"));

        foreach (var structure in _model.StructureTypes)
        {
            var typeId = new UaNodeId(UaetherTypeNodeIds.TypeIdString(structure.Name), ns);
            var encodingId = new UaNodeId(UaetherTypeNodeIds.EncodingIdString(structure.Name, UaetherTypeNodeIds.DefaultBinaryBrowseName), ns);
            var superType = structure.BaseType is { } baseName && _model.FindStructureType(baseName) is not null
                ? new UaNodeId(UaetherTypeNodeIds.TypeIdString(baseName), ns)
                : new UaNodeId(DataTypeIds.Structure);

            // TypeId / BinaryEncodingId は SDK 側で読み取り専用（ComplexTypeSystem が読込時に設定）。既定エンコーディングは
            // DefaultEncodingId と HasEncoding 子ノードで表現する（→ Issue #4）。
            var definition = new StructureDefinition
            {
                DefaultEncodingId = encodingId,
                BaseDataType = superType,
                StructureType = StructureType.Structure,
            };
            foreach (var field in structure.Fields)
            {
                definition.Fields.Add(new StructureField
                {
                    Name = field.Name,
                    Description = string.IsNullOrEmpty(field.Description)
                        ? null
                        : new Opc.Ua.LocalizedText(field.Description),
                    DataType = UaetherDataTypeMapper.Map(field.DataType, _model, ns),
                    ValueRank = UaetherDataTypeMapper.MapValueRank(field.ValueRank),
                    ArrayDimensions = field.ArrayDimensions is { Length: > 0 } dims
                        ? new UInt32Collection(dims)
                        : null,
                });
            }

            var typeState = new DataTypeState
            {
                NodeId = typeId,
                BrowseName = new Opc.Ua.QualifiedName(structure.Name, ns),
                DisplayName = new Opc.Ua.LocalizedText(structure.Name),
                SymbolicName = structure.Name,
                SuperTypeId = superType,
                DataTypeDefinition = new ExtensionObject(definition),
            };
            WireCustomSupertype(typeState, externalReferences);
            AddEncodingNode(typeState, encodingId, ns);
            AddPredefinedNode(SystemContext, typeState);
            AddTypesToTypeTree(typeState);
            // サーバーの型テーブルに既定バイナリエンコーディングを登録し、
            // ExtensionObject 値の検証が通るようにする（→ Issue #4）。
            Server.TypeTree.AddEncoding(typeId, new ExpandedNodeId(encodingId));
        }

        foreach (var enumType in _model.EnumTypes)
        {
            var typeId = new UaNodeId(UaetherTypeNodeIds.TypeIdString(enumType.Name), ns);
            var definition = new EnumDefinition();
            foreach (var field in enumType.Fields)
            {
                definition.Fields.Add(new EnumField
                {
                    Name = field.Name,
                    Value = field.Value,
                    DisplayName = string.IsNullOrEmpty(field.DisplayName)
                        ? null
                        : new Opc.Ua.LocalizedText(field.DisplayName),
                });
            }

            var typeState = new DataTypeState
            {
                NodeId = typeId,
                BrowseName = new Opc.Ua.QualifiedName(enumType.Name, ns),
                DisplayName = new Opc.Ua.LocalizedText(enumType.Name),
                SymbolicName = enumType.Name,
                SuperTypeId = new UaNodeId(DataTypeIds.Enumeration),
                DataTypeDefinition = new ExtensionObject(definition),
            };
            WireCustomSupertype(typeState, externalReferences);
            AddPredefinedNode(SystemContext, typeState);
            AddTypesToTypeTree(typeState);
        }
    }

    /// <summary>カスタム型を HasSubtype でスーパータイプ（標準型またはモデル内型）に接続する。</summary>
    private void WireCustomSupertype(
        BaseTypeState state,
        IDictionary<UaNodeId, IList<IReference>> externalReferences)
    {
        state.AddReference(ReferenceTypeIds.HasSubtype, true, new ExpandedNodeId(state.SuperTypeId));
        AddExternalReference(state.SuperTypeId, ReferenceTypeIds.HasSubtype, false, state.NodeId, externalReferences);
    }

    /// <summary>
    /// 構造体の既定バイナリエンコーディングノード（NodeClass=Variable, TypeDefinition=DataTypeEncodingType）を
    /// HasEncoding で型ノードに接続する（→ Issue #4）。型ノードの子として追加し、
    /// 双向の HasEncoding 参照を明示する。Browse の NodeClass フィルタが解決できるよう
    /// ノードマネージャーにも明示登録する。
    /// </summary>
    private void AddEncodingNode(BaseTypeState typeState, UaNodeId encodingId, ushort ns)
    {
        // DataTypeEncodingType は VariableType i=58（SDK に定数なし → UA Part 5 附表 A）
        var encoding = new BaseDataVariableState(typeState)
        {
            NodeId = encodingId,
            BrowseName = new Opc.Ua.QualifiedName(UaetherTypeNodeIds.DefaultBinaryBrowseName, ns),
            DisplayName = new Opc.Ua.LocalizedText(UaetherTypeNodeIds.DefaultBinaryBrowseName),
            SymbolicName = UaetherTypeNodeIds.DefaultBinaryBrowseName,
            TypeDefinitionId = new UaNodeId(58),
            DataType = DataTypeIds.Structure,
            ValueRank = ValueRanks.Scalar,
            ReferenceTypeId = ReferenceTypeIds.HasEncoding,
        };
        typeState.AddReference(ReferenceTypeIds.HasEncoding, true, new ExpandedNodeId(encodingId));
        encoding.AddReference(ReferenceTypeIds.HasEncoding, false, new ExpandedNodeId(typeState.NodeId));
        typeState.AddChild(encoding);
        AddPredefinedNode(SystemContext, encoding);
    }

    /// <summary>
    /// <see cref="BaseVariableTypeState"/> の具象サブクラス。SDK のクラスは abstract のため
    /// NodeSet2 の UAVariableType を作るには具象化が必要（→ Issue #1、スパイクで実証済み）。
    /// </summary>
    private sealed class UaetherVariableTypeState : BaseVariableTypeState;

    /// <summary>
    /// uaether イベント型ノード（<c>BaseEventType</c> のサブタイプ）とイベント通知子、
    /// <see cref="UaetherEventService"/> をアドレス空間へ登録する（→ DESIGN.md §8.4.3 / Issue #21）。
    /// </summary>
    private void CreateEventInfrastructure(IDictionary<UaNodeId, IList<IReference>> externalReferences)
    {
        var ns = GetSdkNamespaceIndex(_model.Namespaces.GetUri(UaetherTypeNodeIds.ModelNamespaceIndex)
            ?? throw new InvalidOperationException("型宣言の名前空間が未登録です"));

        // イベント型ノードを型テーブルに登録（→ EventFilter の IsTypeOf / OfTypeId が解決できる）。
        foreach (var typeName in UaetherEventTypes.All)
        {
            var typeState = new BaseObjectTypeState
            {
                NodeId = new UaNodeId(UaetherEventTypes.TypeIdString(typeName), ns),
                BrowseName = new Opc.Ua.QualifiedName(typeName, ns),
                DisplayName = new Opc.Ua.LocalizedText(typeName),
                SymbolicName = typeName,
                SuperTypeId = ObjectTypeIds.BaseEventType,
            };
            WireCustomSupertype(typeState, externalReferences);
            AddPredefinedNode(SystemContext, typeState);
            AddTypesToTypeTree(typeState);
        }

        // イベント通知子。クライアントはここ（または Server）を購読してイベントを受け取る（→ §8.4.3）。
        var notifier = new FolderState(null)
        {
            NodeId = new UaNodeId("uaether:Events", ns),
            BrowseName = new Opc.Ua.QualifiedName("Events", ns),
            DisplayName = new Opc.Ua.LocalizedText("Events"),
            SymbolicName = "Events",
            TypeDefinitionId = ObjectTypeIds.FolderType,
            // HistoryRead も併記することで、SDK がヒストリカルイベント読み取りの対象ノードとして認識する
            // （→ CustomNodeManager2.HistoryRead は EventNotifier & HistoryRead のノードのみ nodesToProcess へ入れる）
            EventNotifier = EventNotifiers.SubscribeToEvents | EventNotifiers.HistoryRead,
        };
        AddRootReference(externalReferences, notifier);
        AddPredefinedNode(SystemContext, notifier);
        AddRootNotifier(notifier);
        _eventNotifier = notifier;

        _eventService = new UaetherEventService(notifier, SystemContext, ns, _eventHistory, _eventRetainSize, _logger);
    }

    /// <summary>
    /// <see cref="NodeEntry.AlarmLimits"/> を持つ Variable に対して <see cref="NonExclusiveLevelAlarmState"/> を
    /// 生成し、通知子に接続する（→ DESIGN.md §8.4.4 / Issue #21）。値変化は <see cref="EvaluateAlarms"/> で評価する。
    /// </summary>
    private void CreateAlarmMonitors(Dictionary<Uaether.Core.NodeId, NodeState> states)
    {
        if (_eventNotifier is null)
        {
            return;
        }

        var ns = GetSdkNamespaceIndex(_model.Namespaces.GetUri(UaetherTypeNodeIds.ModelNamespaceIndex)
            ?? throw new InvalidOperationException("型宣言の名前空間が未登録です"));

        foreach (var entry in _model.Nodes)
        {
            if (!entry.IsVariable || entry.AlarmLimits is null)
            {
                continue;
            }

            if (!states.TryGetValue(entry.NodeId, out var state) || state is not BaseDataVariableState variable)
            {
                continue;
            }

            var alarm = new NonExclusiveLevelAlarmState(_eventNotifier);
            var alarmNodeId = new UaNodeId($"{variable.NodeId}.Alarm", ns);
            alarm.Create(SystemContext, alarmNodeId, new Opc.Ua.QualifiedName("Alarm", ns), new Opc.Ua.LocalizedText("Alarm"), true);
            alarm.AutoReportStateChanges = false;
            ApplyAlarmLimits(alarm, entry.AlarmLimits);

            _eventNotifier.AddChild(alarm);
            variable.AddReference(ReferenceTypeIds.HasCondition, false, new ExpandedNodeId(alarmNodeId));
            AddPredefinedNode(SystemContext, alarm);

            _alarmMonitors[variable.NodeId] = new AlarmMonitor(variable, alarm, entry.AlarmLimits);

            // アラーム限界を持つ Variable は、MonitoredItem が無くても値を追う必要がある
            // （→ 限界逸脱はサーバー側で常時検知する。§8.4.4）。
            if (_bindings.TryGetValue(variable.NodeId, out var alarmBinding))
            {
                EnsureDriverSubscription(alarmBinding);
            }
        }
    }

    /// <summary>宣言されたアラーム限界を条件状態の限界プロパティへ反映する。</summary>
    private static void ApplyAlarmLimits(NonExclusiveLevelAlarmState alarm, AlarmLimitsDeclaration limits)
    {
        if (limits.CriticalLow is { } lowLow)
        {
            alarm.LowLowLimit ??= new PropertyState<double>(alarm);
            alarm.LowLowLimit.Value = lowLow;
        }

        if (limits.Low is { } low)
        {
            alarm.LowLimit ??= new PropertyState<double>(alarm);
            alarm.LowLimit.Value = low;
        }

        if (limits.High is { } high)
        {
            alarm.HighLimit ??= new PropertyState<double>(alarm);
            alarm.HighLimit.Value = high;
        }

        if (limits.CriticalHigh is { } criticalHigh)
        {
            alarm.HighHighLimit ??= new PropertyState<double>(alarm);
            alarm.HighHighLimit.Value = criticalHigh;
        }
    }

    /// <summary>
    /// Variable の値変化を受けてアラーム限界を評価し、状態が変化した条件を購読者へ報告する（→ Issue #21）。
    /// </summary>
    private void EvaluateAlarms(BaseDataVariableState variable)
    {
        if (!_alarmMonitors.TryGetValue(variable.NodeId, out var monitor) ||
            _eventNotifier is null ||
            variable.Value is not double value)
        {
            return;
        }

        var limits = monitor.Limits;
        var active = (limits.CriticalLow.HasValue && value < limits.CriticalLow.Value) ||
            (limits.Low.HasValue && value < limits.Low.Value) ||
            (limits.High.HasValue && value > limits.High.Value) ||
            (limits.CriticalHigh.HasValue && value > limits.CriticalHigh.Value);
        var severity = (limits.CriticalHigh.HasValue && value > limits.CriticalHigh.Value) ||
            (limits.CriticalLow.HasValue && value < limits.CriticalLow.Value)
            ? EventSeverity.High
            : EventSeverity.Medium;
        var message = active
            ? $"{variable.BrowseName.Name} がアラーム限界を逸脱しました (value={value})"
            : $"{variable.BrowseName.Name} は正常範囲に戻りました (value={value})";

        if (active == monitor.IsActive && severity == monitor.LastSeverity)
        {
            return;
        }

        monitor.IsActive = active;
        monitor.LastSeverity = severity;

        var alarm = monitor.Alarm;
        alarm.SetActiveState(SystemContext, active);
        alarm.SetSeverity(SystemContext, severity);
        alarm.Message.Value = new Opc.Ua.LocalizedText(message);
        alarm.Time.Value = DateTime.UtcNow;
        alarm.ReceiveTime.Value = alarm.Time.Value;
        alarm.ClearChangeMasks(SystemContext, true);

        // 条件状態は再利用するインスタンスのため Retain には入れず、購読者へ直接報告する
        // （InstanceStateSnapshot は BaseEventState.MemberwiseClone 経由で値が転写されない）。
        _eventNotifier.ReportEvent(SystemContext, alarm);
    }

    /// <inheritdoc />
    /// <remarks>
    /// <c>Events = true</c> の履歴読み取り。永続化ストアから時間範囲内のイベントを読み出し、
    /// EventFilter の WhereClause を適用して SelectClauses に従いフィールド化して返す（→ DESIGN.md §8.4.5 / Issue #21）。
    /// </remarks>
    protected override void HistoryReadEvents(
        ServerSystemContext context,
        ReadEventDetails details,
        TimestampsToReturn timestampsToReturn,
        IList<HistoryReadValueId> nodesToRead,
        IList<HistoryReadResult> results,
        IList<ServiceResult> errors,
        List<NodeHandle> nodesToProcess,
        IDictionary<UaNodeId, NodeState> cache)
    {
        if (_eventHistory is null)
        {
            foreach (var handle in nodesToProcess)
            {
                errors[handle.Index] = StatusCodes.BadHistoryOperationUnsupported;
            }

            return;
        }

        var filterContext = new FilterContext(Server.NamespaceUris, Server.TypeTree, context, Server.Telemetry);
        var from = details.StartTime == DateTime.MinValue ? (DateTime?)null : details.StartTime;
        var to = details.EndTime == DateTime.MinValue ? (DateTime?)null : details.EndTime;
        var limit = details.NumValuesPerNode == 0 ? int.MaxValue : (int)details.NumValuesPerNode;

        IReadOnlyList<EventHistoryRecord> records;
        try
        {
            records = _eventHistory.QueryAsync(from, to, limit, descending: false, CancellationToken.None)
                .GetAwaiter()
                .GetResult();
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or ObjectDisposedException)
        {
            foreach (var handle in nodesToProcess)
            {
                errors[handle.Index] = new ServiceResult(exception);
            }

            return;
        }

        var whereClause = details.Filter.WhereClause;
        foreach (var handle in nodesToProcess)
        {
            var fieldLists = new List<HistoryEventFieldList>();
            foreach (var record in records)
            {
                var state = ReconstructEventState(record);
                if (whereClause is not null && !whereClause.Evaluate(filterContext, state))
                {
                    continue;
                }

                var fieldList = new HistoryEventFieldList();
                foreach (var clause in details.Filter.SelectClauses)
                {
                    var value = state.GetAttributeValue(
                        filterContext,
                        clause.TypeDefinitionId,
                        clause.BrowsePath,
                        clause.AttributeId,
                        clause.ParsedIndexRange);
                    fieldList.EventFields.Add(new Variant(value));
                }

                fieldLists.Add(fieldList);
            }

            // 単一ノードの履歴として全フィールドリストを 1 つの ExtensionObject にまとめる。
            // 複数イベントは 1 レコードにまとめられないため、ContinuationPoint なしでは先頭のみ返す
            // （→ MVP 範囲。詳細ページングは Issue #21 の既知の簡略化）。
            if (fieldLists.Count > 0)
            {
                results[handle.Index].HistoryData = new ExtensionObject(fieldLists[0]);
            }

            errors[handle.Index] = ServiceResult.Good;
        }
    }

    /// <summary>永続化レコードからイベント状態を再構築する（→ 履歴読み取り用、Issue #21）。</summary>
    private UaetherEventState ReconstructEventState(EventHistoryRecord record)
    {
        var ns = GetSdkNamespaceIndex(_model.Namespaces.GetUri(UaetherTypeNodeIds.ModelNamespaceIndex)
            ?? throw new InvalidOperationException("型宣言の名前空間が未登録です"));
        var eventId = Convert.FromHexString(record.EventId);

        UaetherEventState state = record.TypeName switch
        {
            UaetherEventTypes.DeviceAlarm => new UaetherDeviceAlarmState(ns),
            UaetherEventTypes.CommunicationError => new UaetherCommunicationErrorState(ns),
            UaetherEventTypes.StateChange => new UaetherStateChangeState(ns),
            UaetherEventTypes.ConfigurationChange => new UaetherConfigurationChangeState(ns),
            _ => throw new InvalidOperationException($"未知のイベント型です: {record.TypeName}"),
        };

        // BaseEventState の標準プロパティ（EventId / Severity / Message 等）は
        // Initialize で生成されるため、先に初期化してから永続化値で上書きする。
        state.Initialize(
            SystemContext,
            _eventNotifier!,
            (EventSeverity)Math.Clamp(record.Severity, 1, 1000),
            new Opc.Ua.LocalizedText(record.Message ?? string.Empty));

        state.EventId.Value = eventId;
        state.Time.Value = record.Time;
        state.ReceiveTime.Value = record.Time;
        if (record.SourceNodeId is not null && UaNodeId.TryParse(record.SourceNodeId, out var sourceNodeId))
        {
            state.SourceNode.Value = sourceNodeId;
        }

        if (record.Properties is { Length: > 0 } json)
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            switch (state)
            {
                case UaetherCommunicationErrorState comm:
                    comm.DeviceId.Value = GetString(root, "DeviceId");
                    if (root.TryGetProperty("LastSuccessTime", out var lst))
                    {
                        comm.LastSuccessTime.Value = lst.GetDateTime();
                    }

                    break;
                case UaetherStateChangeState change:
                    change.OldState.Value = GetInt32(root, "OldState");
                    change.NewState.Value = GetInt32(root, "NewState");
                    break;
                case UaetherConfigurationChangeState config:
                    config.Editor.Value = GetString(root, "Editor");
                    config.DiffSummary.Value = GetString(root, "DiffSummary");
                    break;
            }
        }

        return state;
    }

    private static string GetString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) ? value.GetString() ?? string.Empty : string.Empty;

    private static int GetInt32(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.TryGetInt32(out var result) ? result : 0;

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
        DataType = MapDataType(argument.DataType),
        ValueRank = UaetherDataTypeMapper.MapValueRank(argument.ValueRank),
        Description = new Opc.Ua.LocalizedText(argument.Description ?? argument.Name),
    };

    /// <summary>
    /// uaether のデータ型名をサーバー側 NodeId へ変換する。
    /// カスタム Structure / Enumeration は実体型ノードへ対応付ける（→ Issue #4）。
    /// </summary>
    private UaNodeId MapDataType(string dataType)
    {
        var isCustom = _model.FindStructureType(dataType) is not null || _model.FindEnumType(dataType) is not null;
        var ns = isCustom
            ? GetSdkNamespaceIndex(_model.Namespaces.GetUri(UaetherTypeNodeIds.ModelNamespaceIndex)
                ?? throw new InvalidOperationException("型宣言の名前空間が未登録です"))
            : (ushort)0;
        return UaetherDataTypeMapper.Map(dataType, _model, ns);
    }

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

        variable.DataType = MapDataType(entry.DataType);
        variable.ValueRank = UaetherDataTypeMapper.MapValueRank(entry.ValueRank);
        variable.ArrayDimensions = entry.ArrayDimensions is null
            ? null
            : new ReadOnlyList<uint>(entry.ArrayDimensions);
        variable.AccessLevel = UaetherAccessLevelMapper.Map(entry.AccessLevel, hasOutboundPipeline: false, driverWritable: false);
        variable.UserAccessLevel = variable.AccessLevel;
        variable.WriteMask = AttributeWriteMask.None;
        variable.UserWriteMask = AttributeWriteMask.None;
        // ドライバ未割当の Variable はサーバー既定間隔。割当時はドライバの
        // Capabilities.MinSamplingInterval との大きい方に引き上げる（→ §8.4.2）。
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
        // 単一ノードモード A: ドライバの raw bytes ⇄ 構造体値の Codec を宣言から解決する（→ Issue #45）。
        // 読み時はデコード、書き時はエンコードしてデバイスへ 1 ブロック送出する。
        var decodeTypeName = StripNamespace(declaration.Decode ?? entry.DataType);
        var structureCodec = StructureValueCodec.TryCreate(_model, decodeTypeName, declaration.ByteOrder, declaration.Packing);
        var binding = new VariableBinding(entry, variable, registration.Driver, mapping, inboundPipelines, outboundPipelines)
        {
            StructureCodec = structureCodec,
            StructureTypeName = structureCodec is null ? null : decodeTypeName,
        };
        variable.Handle = binding;
        _bindings[variable.NodeId] = binding;

        // サンプリング間隔のネゴシエーション（→ §8.4.2）:
        // 実効最小間隔はサーバー既定とドライバ宣言値の大きい方。SDK が
        // MonitoredItem 作成時にこの値へ RevisedSamplingInterval を引き上げる。
        variable.MinimumSamplingInterval = Math.Max(
            _samplingInterval.TotalMilliseconds,
            registration.Driver.Capabilities.MinSamplingInterval.TotalMilliseconds);
        binding.PullTtl = TimeSpan.FromMilliseconds(variable.MinimumSamplingInterval);

        // 構造体ノード（単一ノードモード A）は Outbound パイプライン未宣言でもデバイスへ書き込める（→ Issue #4 / §4.5.3 A）。
        variable.AccessLevel = UaetherAccessLevelMapper.Map(
            entry.AccessLevel,
            outboundPipelines.Length > 0 || structureCodec is not null,
            registration.Driver is IWritableDriver);
        variable.UserAccessLevel = variable.AccessLevel;
    }

    /// <inheritdoc />
    /// <remarks>
    /// 作成された要求ごとにドライバ購読を開始し、同一ノードへの重複購読を避ける。
    /// </remarks>
    public override void CreateMonitoredItems(
        OperationContext context,
        uint subscriptionId,
        double publishingInterval,
        TimestampsToReturn timestampsToReturn,
        IList<MonitoredItemCreateRequest> itemsToCreate,
        IList<ServiceResult> errors,
        IList<MonitoringFilterResult> filterErrors,
        IList<IMonitoredItem> monitoredItems,
        bool createDurable,
        MonitoredItemIdFactory monitoredItemIdFactory)
    {
        // 警告水位では Sampling 間隔を間引く（→ §12.1）。SDK のネゴシエーション前に要求値を拡大する
        var multiplier = _resourceGuard?.SamplingIntervalMultiplier ?? 1.0;
        if (multiplier > 1.0)
        {
            foreach (var item in itemsToCreate)
            {
                item.RequestedParameters.SamplingInterval *= multiplier;
            }

            publishingInterval *= multiplier;
        }

        base.CreateMonitoredItems(
            context,
            subscriptionId,
            publishingInterval,
            timestampsToReturn,
            itemsToCreate,
            errors,
            filterErrors,
            monitoredItems,
            createDurable,
            monitoredItemIdFactory);

        for (var i = 0; i < itemsToCreate.Count; i++)
        {
            var nodeId = itemsToCreate[i].ItemToMonitor.NodeId;
            var error = i < errors.Count ? errors[i] : null;
            if (ServiceResult.IsBad(error) || !_bindings.TryGetValue(nodeId, out var binding))
            {
                continue;
            }

            lock (binding.DriverSync)
            {
                binding.ActiveMonitoredItemCount++;
                EnsureDriverSubscription(binding);
            }
        }

        // Retain キャッシュの再配信（→ DESIGN.md §8.4.3「後から購読したクライアントへ直近のイベントを届ける」）。
        // QueueEvent は各項目の EventFilter を適用するため、未一致のイベントは配信されない。
        if (_eventService is { } eventService)
        {
            var retained = eventService.RetainedEvents;
            if (retained.Count > 0)
            {
                foreach (var item in monitoredItems)
                {
                    if (item is IEventMonitoredItem eventItem)
                    {
                        foreach (var e in retained)
                        {
                            eventItem.QueueEvent(e);
                        }
                    }
                }
            }
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// 危険水位では新規 MonitoredItem を拒否する（→ Issue #28 / §12.1）。
    /// バッチ側 <see cref="CreateMonitoredItems"/> で errors を代入しても、項目が生成されない場合
    /// SDK が Bad_NodeIdUnknown で上書きするため、SDK 自身の拒否経路である本フックで返す。
    /// SDK 1.5.378 に Bad_ServerLimitExceeded の既定定数がないため Bad_ServerTooBusy を使う。
    /// </remarks>
    protected override ServiceResult CreateMonitoredItem(
        ServerSystemContext context,
        NodeHandle handle,
        uint subscriptionId,
        double publishingInterval,
        DiagnosticsMasks diagnosticsMasks,
        TimestampsToReturn timestampsToReturn,
        MonitoredItemCreateRequest itemToCreate,
        bool createDurable,
        MonitoredItemIdFactory monitoredItemId,
        out MonitoringFilterResult filterResult,
        out IMonitoredItem monitoredItem)
    {
        if (_resourceGuard?.RejectNewMonitoredItems == true)
        {
            filterResult = null!;
            monitoredItem = null!;
            MonitoredItemHookLog(_logger, "RejectedByBackpressure", subscriptionId.ToString(CultureInfo.InvariantCulture), null);
            return (ServiceResult)StatusCodes.BadServerTooBusy;
        }

        return base.CreateMonitoredItem(
            context,
            handle,
            subscriptionId,
            publishingInterval,
            diagnosticsMasks,
            timestampsToReturn,
            itemToCreate,
            createDurable,
            monitoredItemId,
            out filterResult,
            out monitoredItem);
    }

    /// <inheritdoc />
    protected override void OnMonitoredItemDeleted(
        ServerSystemContext context,
        NodeHandle handle,
        ISampledDataChangeMonitoredItem monitoredItem)
    {
        base.OnMonitoredItemDeleted(context, handle, monitoredItem);

        if (handle.NodeId is not { } nodeId ||
            !_bindings.TryGetValue(nodeId, out var binding))
        {
            return;
        }

        lock (binding.DriverSync)
        {
            binding.ActiveMonitoredItemCount = Math.Max(0, binding.ActiveMonitoredItemCount - 1);
            if (binding.ActiveMonitoredItemCount == 0)
            {
                binding.DriverSubscription?.Dispose();
                binding.DriverSubscription = null;
                binding.PushActive = false;
            }
        }
    }

    /// <inheritdoc />
    protected override void OnDeleteMonitoredItemsComplete(
        ServerSystemContext context,
        IList<IMonitoredItem> monitoredItems)
    {
        base.OnDeleteMonitoredItemsComplete(context, monitoredItems);

        foreach (var item in monitoredItems)
        {
            if (item is null || !_bindings.TryGetValue(item.NodeId, out var binding))
            {
                continue;
            }

            lock (binding.DriverSync)
            {
                binding.ActiveMonitoredItemCount = Math.Max(0, binding.ActiveMonitoredItemCount - 1);
                if (binding.ActiveMonitoredItemCount == 0)
                {
                    binding.DriverSubscription?.Dispose();
                    binding.DriverSubscription = null;
                    binding.PushActive = false;
                }
            }
        }
    }

    /// <inheritdoc />
    public override void DeleteMonitoredItems(
        OperationContext context,
        IList<IMonitoredItem> monitoredItems,
        IList<bool> processedItems,
        IList<ServiceResult> errors)
    {
        base.DeleteMonitoredItems(context, monitoredItems, processedItems, errors);

        for (var i = 0; i < monitoredItems.Count; i++)
        {
            var item = monitoredItems[i];
            if (item is null || i >= processedItems.Count || !processedItems[i])
            {
                continue;
            }

            if (!_bindings.TryGetValue(item.NodeId, out var binding))
            {
                continue;
            }

            lock (binding.DriverSync)
            {
                binding.ActiveMonitoredItemCount = Math.Max(0, binding.ActiveMonitoredItemCount - 1);
                if (binding.ActiveMonitoredItemCount == 0)
                {
                    binding.DriverSubscription?.Dispose();
                    binding.DriverSubscription = null;
                    binding.PushActive = false;
                }
            }
        }
    }

    /// <summary>
    /// このノードにアクティブな MonitoredItem が存在する場合のみ、
    /// ドライバ購読を開始する（→ §8.4.2 「購読がない Variable はポーリングしない」）。
    /// ネイティブの自発購読を持たないドライバは Subscribe 内部でポーリングするため、
    /// SupportsSubscribe の値に関係なく Subscribe を使う。
    /// </summary>
    private void EnsureDriverSubscription(VariableBinding binding)
    {
        if (binding.PushActive ||
            binding.Driver is not IReadableDriver readable)
        {
            return;
        }

        binding.DriverSubscription = readable.Subscribe(
            [binding.Mapping],
            binding.PullTtl,
            value => ApplyDriverValue(binding, value));
        binding.PushActive = true;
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

        // ドライバ購読（push）が有効な間は購読が更新したキャッシュを返す。
        // 無効な場合（購読開始直後・非対応ドライバ）は TTL キャッシュを使い、
        // 期限切れのときだけドライバへ 1 回読む（→ §8.4.2 読みキャッシュ）。
        if (TryGetCachedValue(binding, out value, out statusCode, out timestamp))
        {
            value = ToUaValue(binding, value);
            return ServiceResult.Good;
        }

        lock (binding.ReadSync)
        {
            if (TryGetCachedValue(binding, out value, out statusCode, out timestamp))
            {
                value = ToUaValue(binding, value);
                return ServiceResult.Good;
            }

            var readable = (IReadableDriver)binding.Driver;
            Uaether.Core.DataValue read;
            try
            {
                read = readable.ReadAsync(binding.Mapping, CancellationToken.None)
                    .GetAwaiter()
                    .GetResult();
            }
            catch (Exception exception)
            {
                DriverReadFailedLog(_logger, binding.Entry.NodeId.ToString(), exception.Message, exception);
                read = Uaether.Core.DataValue.Bad(null, Uaether.Core.StatusCode.BadCommunicationError);
            }

            ApplyDriverValue(binding, read, notify: false);
            TryGetCachedValue(binding, out value, out statusCode, out timestamp);
            value = ToUaValue(binding, value);
            return ServiceResult.Good;
        }
    }

    /// <summary>
    /// 構造体ノードの読み取り値を OPC UA の ExtensionObject（Binary）へ変換する（→ Issue #4）。
    /// スカラーノードや既に ExtensionObject の値はそのまま返す。
    /// </summary>
    private object ToUaValue(VariableBinding binding, object? value)
    {
        if (binding.StructureCodec is null || value is not StructureValue structureValue)
        {
            return value!;
        }

        var ns = GetSdkNamespaceIndex(_model.Namespaces.GetUri(UaetherTypeNodeIds.ModelNamespaceIndex)
            ?? throw new InvalidOperationException("型宣言の名前空間が未登録です"));
        return StructureUaCodec.ToExtensionObject(_model, binding.StructureTypeName!, structureValue, Server.MessageContext, ns);
    }

    private static bool TryGetCachedValue(
        VariableBinding binding,
        out object value,
        out UaStatusCode statusCode,
        out DateTime timestamp)
    {
        lock (binding.Sync)
        {
            // push 中はドライバがキャッシュを更新し続けるため TTL を無視する。
            // push 無効時（非対応ドライバ・購読前）だけ TTL で再読み込みする。
            if (!binding.CacheValid ||
                (!binding.PushActive && DateTimeOffset.UtcNow >= binding.CacheExpiresAt))
            {
                value = binding.Variable.Value!;
                statusCode = binding.Variable.StatusCode;
                timestamp = binding.Variable.Timestamp;
                return false;
            }

            value = binding.CurrentValue.Value!;
            statusCode = ToSdkStatusCode(binding.CurrentValue.StatusCode);
            timestamp = binding.CurrentValue.SourceTimestamp.UtcDateTime;
            return true;
        }
    }

    private ServiceResult WriteValue(
        ISystemContext context,
        NodeState node,
        ref object value)
    {
        // 権限チェック（→ Issue #32 / §9.2）: Write 権限のないユーザーの書き込みを拒否する。
        // ゲートウェイ側で再検証する（多層防御、→ §5.6.3）。
        if (_authorization is not null && !_authorization.HasPermission(ResolveUserId(context), UaPermissionType.Write))
        {
            return StatusCodes.BadUserAccessDenied;
        }

        var oldValue = node.Handle is VariableBinding oldBinding ? oldBinding.Variable.Value : null;
        var result = WriteValueCore(context, node, ref value);

        // uaether 監査ログへの記録（→ Issue #3 / §9.3「書込み監査は無効化できない」）。
        // OPC UA 標準の AuditWriteUpdateEvent は SDK が CustomNodeManager2.Write で発行する。
        if (_auditLog is not null)
        {
            var success = ServiceResult.IsGood(result);
            _auditLog.Log(new AuditEntry(
                AuditAction.Write,
                Target: $"{node.NodeId} ({node.BrowseName.Name})",
                Actor: context.UserId,
                OldValue: oldValue?.ToString(),
                NewValue: value?.ToString(),
                Success: success,
                StatusCode: success ? null : result.ToString(),
                SessionId: (context as ServerSystemContext)?.SessionId?.ToString()));
        }

        return result;
    }

    private ServiceResult WriteValueCore(
        ISystemContext context,
        NodeState node,
        ref object value)
    {
        if (node.Handle is not VariableBinding binding ||
            (binding.Entry.AccessLevel & Uaether.AddressSpace.AccessLevel.CurrentWrite) == 0 ||
            binding.Driver is not IWritableDriver writableDriver)
        {
            return StatusCodes.BadNotWritable;
        }

        // 構造体ノード: ExtensionObject ⇄ raw bytes 変換後にデバイスへ 1 ブロック書き込む（→ Issue #4 / §4.5.3 A）。
        // Outbound パイプライン未宣言でも書き込み可能（スカラーは従来どおり Outbound 必須、→ §4.6.4）。
        if (binding.StructureCodec is { } codec)
        {
            if (value is not ExtensionObject extension || extension.Body is not byte[] body)
            {
                return StatusCodes.BadTypeMismatch;
            }

            var decoded = StructureUaCodec.Decode(_model, binding.StructureTypeName!, body, Server.MessageContext);
            var transformedStructure = ApplyPipelines(
                binding.Entry,
                binding.OutboundPipelines,
                decoded,
                Uaether.Core.StatusCode.Good);
            if (!transformedStructure.StatusCode.IsUsable)
            {
                return ToSdkStatusCode(transformedStructure.StatusCode);
            }

            if (transformedStructure.Value is not StructureValue structureValue)
            {
                return StatusCodes.BadTypeMismatch;
            }

            var structureResult = writableDriver.WriteAsync(binding.Mapping, codec.Encode(structureValue), CancellationToken.None)
                .GetAwaiter()
                .GetResult();
            if (!structureResult.IsGood)
            {
                return ToSdkStatusCode(structureResult);
            }

            SetVariableValue(binding, new Uaether.Core.DataValue(structureValue));
            return ServiceResult.Good;
        }

        if (binding.OutboundPipelines.Length == 0)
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

    private void ApplyDriverValue(
        VariableBinding binding,
        Uaether.Core.DataValue rawValue,
        bool notify = true)
    {
        // 構造体ノードはドライバの raw bytes を先に構造体値へデコードする（→ §4.5.3 A）。
        // デコード失敗は BadDecodingError（前回有効値の保持は SetVariableValue 側）。
        if (binding.StructureCodec is { } codec)
        {
            rawValue = codec.Decode(rawValue);
        }

        var transformed = ApplyPipelines(
            binding.Entry,
            binding.InboundPipelines,
            rawValue.Value,
            rawValue.StatusCode,
            rawValue.SourceTimestamp);
        SetVariableValue(binding, transformed, notify);
    }

    private void SetVariableValue(VariableBinding binding, Uaether.Core.DataValue value, bool notify = true)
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
            binding.CacheValid = true;
            binding.CacheExpiresAt = DateTimeOffset.UtcNow + binding.PullTtl;
            binding.Variable.Value = value.Value;
            binding.Variable.StatusCode = ToSdkStatusCode(value.StatusCode);
            binding.Variable.Timestamp = value.SourceTimestamp.UtcDateTime;
        }

        // ReadValue 内から呼ばれた場合は SDK が既にサンプリング中なので
        // 再帰通知しない。ドライバ push 経由の更新のみ MonitoredItem に伝える。
        if (notify && MonitoredNodes.TryGetValue(binding.Variable.NodeId, out var monitoredNode))
        {
            monitoredNode.OnMonitoredNodeChanged(SystemContext, binding.Variable, NodeStateChangeMasks.Value);
        }

        // アラーム限界の評価（→ Issue #21）。値が変わったたびに条件状態を更新し、状態変化を購読者へ報告する。
        EvaluateAlarms(binding.Variable);
    }

    /// <inheritdoc />
    protected override ServiceResult Call(
        ISystemContext context,
        CallMethodRequest methodToCall,
        MethodState method,
        CallMethodResult result)
    {
        // 権限チェック（→ Issue #32 / §9.2）: Call 権限のないユーザーのメソッド呼び出しを拒否する。
        if (_authorization is not null && !_authorization.HasPermission(ResolveUserId(context), UaPermissionType.Call))
        {
            var denied = (ServiceResult)StatusCodes.BadUserAccessDenied;
            result.StatusCode = StatusCodes.BadUserAccessDenied;
            ReportMethodAudit(context, methodToCall, method, denied);
            return denied;
        }

        var serviceResult = CallCore(context, methodToCall, method, result);
        ReportMethodAudit(context, methodToCall, method, serviceResult);
        return serviceResult;
    }

    /// <summary>
    /// OPC UA の <see cref="ISystemContext"/> から uaether のユーザー ID を解決する。
    /// SDK の匿名識別子（空 / <c>"Anonymous"</c>）は null（匿名ロール）に正規化する（→ §9.2）。
    /// </summary>
    private static string? ResolveUserId(ISystemContext context)
    {
        var userId = context.UserId;
        if (string.IsNullOrEmpty(userId) || string.Equals(userId, "Anonymous", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return userId;
    }

    /// <summary>
    /// メソッド呼び出しの監査を行う（→ Issue #3 / §8.4.7）。
    /// uaether 監査ログへの記録と、OPC UA 標準の AuditUpdateMethodEvent 発行を行う。
    /// 標準イベントはサーバーの Auditing が無効な場合は発行されない。
    /// </summary>
    private void ReportMethodAudit(
        ISystemContext context,
        CallMethodRequest methodToCall,
        MethodState method,
        ServiceResult serviceResult)
    {
        var inputArgs = methodToCall.InputArguments
            .Select(argument => argument.Value)
            .ToArray();
        var success = ServiceResult.IsGood(serviceResult);
        var browseName = method.BrowseName.Name;

        if (_auditLog is not null)
        {
            var details = new Dictionary<string, object?>
            {
                ["objectId"] = methodToCall.ObjectId.ToString(),
                ["methodId"] = methodToCall.MethodId.ToString(),
                ["browseName"] = browseName,
                ["inputArguments"] = inputArgs.Select(argument => argument?.ToString()).ToArray(),
            };
            _auditLog.Log(new AuditEntry(
                AuditAction.Call,
                Target: $"{methodToCall.MethodId} ({browseName})",
                Actor: context.UserId,
                Success: success,
                StatusCode: success ? null : serviceResult.ToString(),
                Details: JsonSerializer.Serialize(details),
                SessionId: (context as ServerSystemContext)?.SessionId?.ToString()));
        }

        // OPC UA 標準監査イベントの発行（→ Issue #3 完了条件「監査イベントが発行される」）
        Server.ReportAuditUpdateMethodEvent(
            context,
            methodToCall.ObjectId,
            methodToCall.MethodId,
            inputArgs,
            $"BrowseName={browseName}",
            serviceResult.StatusCode,
            _logger);
    }

    private static ServiceResult CallCore(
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

    private static string StripNamespace(string? typeName)
    {
        if (string.IsNullOrWhiteSpace(typeName))
        {
            return string.Empty;
        }

        var colon = typeName.LastIndexOf(':');
        return colon >= 0 ? typeName[(colon + 1)..] : typeName;
    }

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
        // SDK の 2 引数コンストラクタは (locale, text) 順で Uaether.Core と逆（リフレクションで検証済み → Issue #1）
        new(text.Locale, text.Text ?? string.Empty);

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
        public readonly object ReadSync = new();
        public readonly object DriverSync = new();
        public object? LastUsableValue;
        public Uaether.Core.DataValue CurrentValue = new(null, Uaether.Core.StatusCode.UncertainInitialValue);
        public TimeSpan PullTtl;
        public bool CacheValid;
        public DateTimeOffset CacheExpiresAt;
        public IDisposable? DriverSubscription;
        public bool PushActive;
        public int ActiveMonitoredItemCount;

        /// <summary>構造体ノードの raw bytes ⇄ 構造体値 Codec。スカラーノードは null（→ Issue #45）。</summary>
        public StructureValueCodec? StructureCodec;

        /// <summary>構造体ノードの型名（UA エンコーディング変換用）。Codec が null なら null。</summary>
        public string? StructureTypeName;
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

    /// <summary>
    /// Variable のアラーム限界と対応する条件状態を束ねる（→ Issue #21）。
    /// 前回評価時のアクティブ状態 / 深刻度を保持し、状態変化時のみ報告する。
    /// </summary>
    private sealed class AlarmMonitor(
        BaseDataVariableState variable,
        NonExclusiveLevelAlarmState alarm,
        AlarmLimitsDeclaration limits)
    {
        public readonly BaseDataVariableState Variable = variable;
        public readonly NonExclusiveLevelAlarmState Alarm = alarm;
        public readonly AlarmLimitsDeclaration Limits = limits;
        public bool IsActive;
        public EventSeverity LastSeverity;
    }
}

/// <summary>UaetherNodeManager を OPC UA サーバーへ登録するファクトリ。</summary>
public sealed class UaetherNodeManagerFactory : INodeManagerFactory
{
    private readonly AddressSpaceModel _model;
    private readonly IDeviceRegistry _devices;
    private readonly TimeSpan _samplingInterval;
    private readonly ILogger _logger;
    private readonly IAuditLogService? _auditLog;
    private readonly IResourceGuard? _resourceGuard;
    private readonly IAuthorizationService? _authorization;
    private readonly IEventHistoryStore? _eventHistory;
    private readonly int _eventRetainSize;
    private readonly StringCollection _namespaceUris;

    /// <summary>ノードマネージャーファクトリを作成する。</summary>
    /// <param name="model">公開するアドレス空間。</param>
    /// <param name="devices">ドライバレジストリ。</param>
    /// <param name="samplingInterval">既定のサンプリング間隔。</param>
    /// <param name="logger">ロガー。</param>
    /// <param name="auditLog">監査ログサービス。null の場合 DB 記録は行わない（→ Issue #3）。</param>
    /// <param name="resourceGuard">リソース保護。null の場合 Backpressure を行わない（→ Issue #28）。</param>
    /// <param name="authorization">認可サービス。null の場合 権限チェックを行わない（→ Issue #32）。</param>
    /// <param name="eventHistory">ヒストリカルイベントの永続化ストア。null の場合永続化しない（→ Issue #21）。</param>
    /// <param name="eventRetainSize">Retain に保持する最大件数（→ §8.4.3 既定 1000、Issue #21）。</param>
    public UaetherNodeManagerFactory(
        AddressSpaceModel model,
        IDeviceRegistry devices,
        TimeSpan samplingInterval,
        ILogger logger,
        IAuditLogService? auditLog = null,
        IResourceGuard? resourceGuard = null,
        IAuthorizationService? authorization = null,
        IEventHistoryStore? eventHistory = null,
        int eventRetainSize = 1000)
    {
        _model = model;
        _devices = devices;
        _samplingInterval = samplingInterval;
        _logger = logger;
        _auditLog = auditLog;
        _resourceGuard = resourceGuard;
        _authorization = authorization;
        _eventHistory = eventHistory;
        _eventRetainSize = eventRetainSize;
        _model.Namespaces.Register("urn:uaether:config");
        _namespaceUris = [];
        for (uint index = 1; index < _model.Namespaces.Count; index++)
        {
            _namespaceUris.Add(_model.Namespaces.GetUri(index));
        }
    }

    /// <summary>生成されたノードマネージャー。</summary>
    public UaetherNodeManager? NodeManager { get; private set; }

    /// <summary>アクティブな MonitoredItem 数の合計（診断用、ノードマネージャー未生成時は 0、→ Issue #28）。</summary>
    public int ActiveMonitoredItemCount => NodeManager?.ActiveMonitoredItemCount ?? 0;

    /// <summary>アクティブなセッション数（診断用、ノードマネージャー未生成時は 0、→ Issue #28）。</summary>
    public int ActiveSessionCount => NodeManager?.ActiveSessionCount ?? 0;

    /// <summary>uaether イベントの発行サービス（ノードマネージャー生成後、→ Issue #21）。</summary>
    public UaetherEventService? Events => NodeManager?.Events;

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
            _logger,
            _auditLog,
            _resourceGuard,
            _authorization,
            _eventHistory,
            _eventRetainSize);
        return NodeManager;
    }

    /// <summary>作成済みノードマネージャーのドライバ購読を解除する。</summary>
    public void StopSubscriptions() => NodeManager?.StopSubscriptions();
}
