using Uaether.Core;
using Uaether.Transforms;

namespace Uaether.AddressSpace;

/// <summary>
/// アドレス空間の 1 ノード（→ DESIGN.md §4.1 / §4.3）。
/// 内部表現は NodeSet2 だが、メモリ上ではこのエントリで保持する。
/// </summary>
public sealed class NodeEntry
{
    /// <summary>NodeId（一度払い出したら不変、→ §4.1.3）。</summary>
    public required NodeId NodeId { get; init; }

    /// <summary>BrowseName。</summary>
    public required QualifiedName BrowseName { get; init; }

    /// <summary>表示名。</summary>
    public LocalizedText DisplayName { get; init; }

    /// <summary>説明。</summary>
    public LocalizedText Description { get; init; }

    /// <summary>ノードクラス。</summary>
    public required NodeClass NodeClass { get; init; }

    /// <summary>抽象型か（型ノードのみ、→ UA IsAbstract）。</summary>
    public bool IsAbstract { get; init; }

    /// <summary>反向名（ReferenceType のみ、→ UA InverseName）。</summary>
    public LocalizedText InverseName { get; init; }

    /// <summary>対称参照か（ReferenceType のみ、→ UA Symmetric）。</summary>
    public bool Symmetric { get; init; }

    /// <summary>親ノードの NodeId（ルートは null）。</summary>
    public NodeId? ParentNodeId { get; init; }

    /// <summary>データ型（Variable のみ）。</summary>
    public string? DataType { get; init; }

    /// <summary>アクセスレベル。</summary>
    public AccessLevel AccessLevel { get; init; } = AccessLevel.CurrentRead;

    /// <summary>ValueRank。</summary>
    public int ValueRank { get; init; }

    /// <summary>配列次元。</summary>
    public uint[]? ArrayDimensions { get; init; }

    /// <summary>生値を保存するか（→ §4.6.7）。</summary>
    public bool KeepRaw { get; init; }

    // ===== uaether 固有設定（urn:uaether:config の Property として正規化される） =====

    /// <summary>ドライバ割当（→ §4.1.1）。</summary>
    public DriverMappingDeclaration? DriverMapping { get; init; }

    /// <summary>変換パイプライン（→ §4.6）。</summary>
    public IReadOnlyList<TransformPipelineDeclaration> Transforms { get; init; } = [];

    /// <summary>単位（→ UA EngineeringUnits）。</summary>
    public EngineeringUnitsDeclaration? EngineeringUnits { get; init; }

    /// <summary>EU 範囲。</summary>
    public RangeDeclaration? EURange { get; init; }

    /// <summary>計器範囲。</summary>
    public RangeDeclaration? InstrumentRange { get; init; }

    /// <summary>値精度。</summary>
    public double? ValuePrecision { get; init; }

    /// <summary>アラーム限界。</summary>
    public AlarmLimitsDeclaration? AlarmLimits { get; init; }

    /// <summary>状態機械。</summary>
    public StateMachineDeclaration? StateMachine { get; init; }

    /// <summary>3D シーンオブジェクト。</summary>
    public SceneObjectDeclaration? SceneObject { get; init; }

    /// <summary>状態マッピング。</summary>
    public StateMappingDeclaration? StateMapping { get; init; }

    /// <summary>メソッド引数宣言（Method のみ、→ §8.4.11.1）。</summary>
    public IReadOnlyList<ArgumentDeclaration> Arguments { get; init; } = [];

    /// <summary>操作ポリシー。</summary>
    public OperationDeclaration? Operation { get; init; }

    /// <summary>外部配信（→ §8.5.4）。</summary>
    public IReadOnlyList<PublishDeclaration> Publishes { get; init; } = [];

    /// <summary>デバイス参照。</summary>
    public string? DeviceId { get; init; }

    /// <summary>このノードが Variable かどうか。</summary>
    public bool IsVariable => NodeClass == NodeClass.Variable;

    /// <summary>このノードが型ノード（ObjectType / VariableType / ReferenceType / DataType）かどうか。</summary>
    public bool IsTypeNode => NodeClass is NodeClass.ObjectType or NodeClass.VariableType
        or NodeClass.ReferenceType or NodeClass.DataType;
}

/// <summary>UA AccessLevel（→ UA Part 3 8.7.2）。</summary>
[Flags]
public enum AccessLevel
{
    /// <summary>なし。</summary>
    None = 0,

    /// <summary>現在値の読み取り。</summary>
    CurrentRead = 1,

    /// <summary>現在値の書き込み。</summary>
    CurrentWrite = 2,

    /// <summary>履歴読み取り。</summary>
    HistoryRead = 4,

    /// <summary>履歴書き込み。</summary>
    HistoryWrite = 8,

    /// <summary>セマンティック変更。</summary>
    SemanticChange = 16,

    /// <summary>ステータス書き込み。</summary>
    StatusWrite = 32,

    /// <summary>タイムスタンプ書き込み。</summary>
    TimestampWrite = 64,
}
