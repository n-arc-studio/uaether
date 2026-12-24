using Uaether.Core;
using Uaether.Transforms;

namespace Uaether.AddressSpace;

/// <summary>
/// 糖衣記法ドキュメントのノード宣言（→ uaether-sugar.xsd <c>NodeType</c>）。
/// パース専用。正規化後に <see cref="NodeEntry"/> へ変換される。
/// </summary>
public sealed class SugarNodeDeclaration
{
    /// <summary>宣言された NodeId 文字列。</summary>
    public required string NodeId { get; init; }

    /// <summary>宣言された BrowseName 文字列。</summary>
    public required string BrowseName { get; init; }

    /// <summary>表示名。</summary>
    public string? DisplayName { get; init; }

    /// <summary>説明。</summary>
    public string? Description { get; init; }

    /// <summary>ノードクラス名。</summary>
    public required string NodeClass { get; init; }

    /// <summary>抽象型か（型ノードのみ）。</summary>
    public bool IsAbstract { get; init; }

    /// <summary>反向名（ReferenceType のみ）。</summary>
    public string? InverseName { get; init; }

    /// <summary>対称参照か（ReferenceType のみ）。</summary>
    public bool Symmetric { get; init; }

    /// <summary>親 NodeId 文字列。</summary>
    public string? ParentNodeId { get; init; }

    /// <summary>データ型。</summary>
    public string? DataType { get; init; }

    /// <summary>アクセスレベル文字列。</summary>
    public string? AccessLevel { get; init; }

    /// <summary>ValueRank。</summary>
    public int ValueRank { get; init; }

    /// <summary>配列次元。</summary>
    public uint[]? ArrayDimensions { get; init; }

    /// <summary>生値保存。</summary>
    public bool KeepRaw { get; init; }

    /// <summary>デバイス参照。</summary>
    public string? DeviceId { get; init; }

    /// <summary>ドライバ割当。</summary>
    public DriverMappingDeclaration? DriverMapping { get; init; }

    /// <summary>変換パイプライン。</summary>
    public IReadOnlyList<TransformPipelineDeclaration> Transforms { get; init; } = [];

    /// <summary>単位。</summary>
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

    /// <summary>3D シーン。</summary>
    public SceneObjectDeclaration? SceneObject { get; init; }

    /// <summary>状態マッピング。</summary>
    public StateMappingDeclaration? StateMapping { get; init; }

    /// <summary>メソッド引数宣言（Method のみ、→ §8.4.11.1）。</summary>
    public IReadOnlyList<ArgumentDeclaration> Arguments { get; init; } = [];

    /// <summary>操作ポリシー。</summary>
    public OperationDeclaration? Operation { get; init; }

    /// <summary>外部配信。</summary>
    public IReadOnlyList<PublishDeclaration> Publishes { get; init; } = [];
}

/// <summary>
/// 糖衣記法ドキュメント（→ uaether-sugar.xsd ルート <c>AddressSpace</c>）。
/// </summary>
public sealed class SugarDocument
{
    /// <summary>スキーマバージョン。</summary>
    public required string SchemaVersion { get; init; }

    /// <summary>ソース情報。</summary>
    public string? Source { get; init; }

    /// <summary>名前空間宣言。</summary>
    public IReadOnlyList<(uint Index, string Uri)> Namespaces { get; init; } = [];

    /// <summary>構造体型宣言。</summary>
    public IReadOnlyList<StructureTypeDeclaration> StructureTypes { get; init; } = [];

    /// <summary>列挙型宣言。</summary>
    public IReadOnlyList<EnumTypeDeclaration> EnumTypes { get; init; } = [];

    /// <summary>ノード宣言。</summary>
    public IReadOnlyList<SugarNodeDeclaration> Nodes { get; init; } = [];
}
