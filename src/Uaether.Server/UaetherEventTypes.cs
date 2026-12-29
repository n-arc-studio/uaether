using Opc.Ua;
using Uaether.AddressSpace;

namespace Uaether.Server;

/// <summary>
/// uaether 固有のイベント型宣言（→ DESIGN.md §8.4.3 / Issue #21）。
/// <c>BaseEventType</c> から 4 つの具象型を派生させ、モデル名前空間に
/// <c>uaether:type:{型名}</c> の NodeId で登録する（→ <see cref="UaetherTypeNodeIds"/> と同一規約）。
/// </summary>
public static class UaetherEventTypes
{
    /// <summary>デバイスアラーム型名。</summary>
    public const string DeviceAlarm = "DeviceAlarmType";

    /// <summary>通信エラー型名。</summary>
    public const string CommunicationError = "CommunicationErrorType";

    /// <summary>状態変化型名。</summary>
    public const string StateChange = "StateChangeType";

    /// <summary>設定変更型名。</summary>
    public const string ConfigurationChange = "ConfigurationChangeType";

    /// <summary>全イベント型名（登録順）。</summary>
    public static readonly string[] All =
    [
        DeviceAlarm,
        CommunicationError,
        StateChange,
        ConfigurationChange,
    ];

    /// <summary>イベント型ノードの NodeId 文字列部分を作る。</summary>
    /// <param name="typeName">イベント型名。</param>
    /// <returns>NodeId の識別子文字列。</returns>
    public static string TypeIdString(string typeName) => UaetherTypeNodeIds.TypeIdString(typeName);

    /// <summary>
    /// イベント型ごとの追加プロパティ宣言。
    /// <see cref="BaseEventState"/> 標準の Severity / Message / Time / SourceNode 等は含まない。
    /// </summary>
    public static IReadOnlyList<EventPropertyDescriptor> PropertiesOf(string typeName) => typeName switch
    {
        DeviceAlarm => [],
        CommunicationError =>
        [
            new("DeviceId", DataTypeIds.String),
            new("LastSuccessTime", DataTypeIds.UtcTime),
        ],
        StateChange =>
        [
            new("OldState", DataTypeIds.Int32),
            new("NewState", DataTypeIds.Int32),
        ],
        ConfigurationChange =>
        [
            new("Editor", DataTypeIds.String),
            new("DiffSummary", DataTypeIds.String),
        ],
        _ => [],
    };
}

/// <summary>
/// イベント型の追加プロパティ宣言（→ Issue #21）。
/// </summary>
/// <param name="Name">BrowseName となるプロパティ名。</param>
/// <param name="DataType">UA データ型の NodeId（標準型）。</param>
public readonly record struct EventPropertyDescriptor(string Name, NodeId DataType);
