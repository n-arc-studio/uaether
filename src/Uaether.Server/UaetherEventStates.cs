using Opc.Ua;

namespace Uaether.Server;

/// <summary>
/// uaether 固有イベント状態の共通基盤（→ DESIGN.md §8.4.3 / Issue #21）。
/// <see cref="BaseEventState"/> に追加プロパティを持たせ、
/// <see cref="EventFilter"/> の SelectClauses / WhereClause が
/// <c>GetAttributeValue</c> で読めるようにする。
/// 追加プロパティは <see cref="GetChildren"/> で列挙し、<see cref="FindChild"/> で解決する
/// （モデルコンパイラが生成する具象イベント状態と同じ形）。
/// </summary>
public abstract class UaetherEventState : BaseEventState
{
    /// <summary>サーバー側のモデル名前空間インデックス。</summary>
    protected ushort NamespaceIndex { get; }

    private readonly string _typeName;

    /// <summary>イベント状態を作成する。</summary>
    /// <param name="parent">親ノード（通常 null、→ イベントインスタンスはアドレス空間に常駐しない）。</param>
    /// <param name="namespaceIndex">サーバー側のモデル名前空間インデックス。</param>
    /// <param name="typeName">uaether イベント型名。</param>
    protected UaetherEventState(NodeState? parent, ushort namespaceIndex, string typeName)
        : base(parent)
    {
        NamespaceIndex = namespaceIndex;
        _typeName = typeName;
    }

    /// <inheritdoc />
    protected override NodeId GetDefaultTypeDefinitionId(NamespaceTable namespaceUris)
        => new(UaetherEventTypes.TypeIdString(_typeName), NamespaceIndex);

    /// <summary>追加プロパティを作る（BrowseName にモデル名前空間を付ける）。</summary>
    /// <typeparam name="T">プロパティの CLR 型。</typeparam>
    /// <param name="name">BrowseName となるプロパティ名。</param>
    /// <param name="dataType">UA データ型の NodeId。</param>
    /// <returns>作成された <see cref="PropertyState{T}"/>。</returns>
    protected PropertyState<T> CreateProperty<T>(string name, NodeId dataType) => new(this)
    {
        BrowseName = new QualifiedName(name, NamespaceIndex),
        DisplayName = new LocalizedText(name),
        SymbolicName = name,
        DataType = dataType,
        ValueRank = ValueRanks.Scalar,
    };

    /// <summary>追加プロパティの列挙（→ <see cref="GetChildren"/>）。</summary>
    protected abstract IEnumerable<BaseInstanceState> CustomChildren { get; }

    /// <summary>BrowseName から追加プロパティを解決する（未対応なら null）。</summary>
    /// <param name="browseName">探す BrowseName。</param>
    /// <returns>一致する追加プロパティ。なければ null。</returns>
    protected abstract BaseInstanceState? FindCustomChild(QualifiedName browseName);

    /// <inheritdoc />
    protected override void InitializeOptionalChildren(ISystemContext context)
    {
        base.InitializeOptionalChildren(context);
        // 追加プロパティを強制的に生成しておく（→ スナップショット / 履歴再構築で必ず列挙される）。
        foreach (var _ in CustomChildren)
        {
        }
    }

    /// <inheritdoc />
    public override void GetChildren(ISystemContext context, IList<BaseInstanceState> children)
    {
        base.GetChildren(context, children);
        foreach (var child in CustomChildren)
        {
            if (child is not null)
            {
                children.Add(child);
            }
        }
    }

    /// <inheritdoc />
    protected override BaseInstanceState FindChild(
        ISystemContext context,
        QualifiedName browseName,
        bool createOrReplace,
        BaseInstanceState replacement)
    {
        var custom = FindCustomChild(browseName);
        if (custom is not null)
        {
            return custom;
        }

        return base.FindChild(context, browseName, createOrReplace, replacement);
    }
}

/// <summary><c>uaether:DeviceAlarmType</c> のイベント状態（→ DESIGN.md §8.4.3）。</summary>
/// <remarks>追加プロパティなし。Severity / Message / Time / SourceNode は <see cref="BaseEventState"/> 標準。</remarks>
public sealed class UaetherDeviceAlarmState : UaetherEventState
{
    /// <summary>デバイスアラーム状態を作成する。</summary>
    /// <param name="namespaceIndex">サーバー側のモデル名前空間インデックス。</param>
    public UaetherDeviceAlarmState(ushort namespaceIndex)
        : base(null, namespaceIndex, UaetherEventTypes.DeviceAlarm)
    {
    }

    /// <inheritdoc />
    protected override IEnumerable<BaseInstanceState> CustomChildren => [];

    /// <inheritdoc />
    protected override BaseInstanceState? FindCustomChild(QualifiedName browseName) => null;
}

/// <summary><c>uaether:CommunicationErrorType</c> のイベント状態（→ DESIGN.md §8.4.3）。</summary>
public sealed class UaetherCommunicationErrorState : UaetherEventState
{
    private PropertyState<string>? _deviceId;
    private PropertyState<DateTime>? _lastSuccessTime;

    /// <summary>通信エラー状態を作成する。</summary>
    /// <param name="namespaceIndex">サーバー側のモデル名前空間インデックス。</param>
    public UaetherCommunicationErrorState(ushort namespaceIndex)
        : base(null, namespaceIndex, UaetherEventTypes.CommunicationError)
    {
    }

    /// <summary>エラーが発生したデバイス ID。</summary>
    public PropertyState<string> DeviceId => _deviceId ??= CreateProperty<string>("DeviceId", DataTypeIds.String);

    /// <summary>最後に通信が成功した時刻。</summary>
    public PropertyState<DateTime> LastSuccessTime => _lastSuccessTime ??= CreateProperty<DateTime>("LastSuccessTime", DataTypeIds.UtcTime);

    /// <inheritdoc />
    protected override IEnumerable<BaseInstanceState> CustomChildren => [DeviceId, LastSuccessTime];

    /// <inheritdoc />
    protected override BaseInstanceState? FindCustomChild(QualifiedName browseName) => browseName.Name switch
    {
        "DeviceId" => DeviceId,
        "LastSuccessTime" => LastSuccessTime,
        _ => null,
    };
}

/// <summary><c>uaether:StateChangeType</c> のイベント状態（→ DESIGN.md §8.4.3）。</summary>
public sealed class UaetherStateChangeState : UaetherEventState
{
    private PropertyState<int>? _oldState;
    private PropertyState<int>? _newState;

    /// <summary>状態変化状態を作成する。</summary>
    /// <param name="namespaceIndex">サーバー側のモデル名前空間インデックス。</param>
    public UaetherStateChangeState(ushort namespaceIndex)
        : base(null, namespaceIndex, UaetherEventTypes.StateChange)
    {
    }

    /// <summary>変化前の状態。</summary>
    public PropertyState<int> OldState => _oldState ??= CreateProperty<int>("OldState", DataTypeIds.Int32);

    /// <summary>変化後の状態。</summary>
    public PropertyState<int> NewState => _newState ??= CreateProperty<int>("NewState", DataTypeIds.Int32);

    /// <inheritdoc />
    protected override IEnumerable<BaseInstanceState> CustomChildren => [OldState, NewState];

    /// <inheritdoc />
    protected override BaseInstanceState? FindCustomChild(QualifiedName browseName) => browseName.Name switch
    {
        "OldState" => OldState,
        "NewState" => NewState,
        _ => null,
    };
}

/// <summary><c>uaether:ConfigurationChangeType</c> のイベント状態（→ DESIGN.md §8.4.3）。</summary>
public sealed class UaetherConfigurationChangeState : UaetherEventState
{
    private PropertyState<string>? _editor;
    private PropertyState<string>? _diffSummary;

    /// <summary>設定変更状態を作成する。</summary>
    /// <param name="namespaceIndex">サーバー側のモデル名前空間インデックス。</param>
    public UaetherConfigurationChangeState(ushort namespaceIndex)
        : base(null, namespaceIndex, UaetherEventTypes.ConfigurationChange)
    {
    }

    /// <summary>変更を行った編集者。</summary>
    public PropertyState<string> Editor => _editor ??= CreateProperty<string>("Editor", DataTypeIds.String);

    /// <summary>変更内容の要約。</summary>
    public PropertyState<string> DiffSummary => _diffSummary ??= CreateProperty<string>("DiffSummary", DataTypeIds.String);

    /// <inheritdoc />
    protected override IEnumerable<BaseInstanceState> CustomChildren => [Editor, DiffSummary];

    /// <inheritdoc />
    protected override BaseInstanceState? FindCustomChild(QualifiedName browseName) => browseName.Name switch
    {
        "Editor" => Editor,
        "DiffSummary" => DiffSummary,
        _ => null,
    };
}
