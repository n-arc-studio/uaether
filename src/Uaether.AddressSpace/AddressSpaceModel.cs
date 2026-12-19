using Uaether.Core;

namespace Uaether.AddressSpace;

/// <summary>
/// アドレス空間モデル（→ DESIGN.md §4.1 / §4.3）。
/// ノード・型・名前空間を保持するメモリ上の正本。
/// 糖衣記法はインポート時にこのモデルへ正規化される（→ §4.1.2）。
/// </summary>
public sealed class AddressSpaceModel
{
    private readonly Dictionary<NodeId, NodeEntry> _nodes = new();
    private readonly Dictionary<string, StructureTypeDeclaration> _structures = new(StringComparer.Ordinal);
    private readonly Dictionary<string, EnumTypeDeclaration> _enums = new(StringComparer.Ordinal);

    /// <summary>スキーマバージョン。</summary>
    public string SchemaVersion { get; init; } = "1.0";

    /// <summary>ソース情報。</summary>
    public string? Source { get; init; }

    /// <summary>名前空間台帳。</summary>
    public NamespaceTable Namespaces { get; } = new();

    /// <summary>ノード数。</summary>
    public int NodeCount => _nodes.Count;

    /// <summary>全ノード。</summary>
    public IEnumerable<NodeEntry> Nodes => _nodes.Values;

    /// <summary>全構造体型。</summary>
    public IEnumerable<StructureTypeDeclaration> StructureTypes => _structures.Values;

    /// <summary>全列挙型。</summary>
    public IEnumerable<EnumTypeDeclaration> EnumTypes => _enums.Values;

    /// <summary>
    /// ノードを追加する。同一 NodeId の既存ノードは上書きしない（→ §4.1.3 不変性）。
    /// </summary>
    /// <param name="node">追加するノード。</param>
    /// <exception cref="AddressSpaceException">同一 NodeId が既に存在する。</exception>
    public void AddNode(NodeEntry node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (_nodes.ContainsKey(node.NodeId))
        {
            throw new AddressSpaceException($"NodeId {node.NodeId} は既に存在する（再インポートで再採番不可、→ §4.1.3）");
        }

        _nodes[node.NodeId] = node;
    }

    /// <summary>
    /// ノードを取得する。
    /// </summary>
    /// <param name="nodeId">NodeId。</param>
    /// <returns>ノード。存在しなければ null。</returns>
    public NodeEntry? FindNode(NodeId nodeId) => _nodes.GetValueOrDefault(nodeId);

    /// <summary>
    /// BrowseName でノードを検索する。
    /// </summary>
    /// <param name="browseName">BrowseName。</param>
    /// <returns>一致するノード列。</returns>
    public IEnumerable<NodeEntry> FindNodesByBrowseName(QualifiedName browseName) =>
        _nodes.Values.Where(n => n.BrowseName == browseName);

    /// <summary>
    /// 構造体型を追加する。
    /// </summary>
    /// <param name="type">構造体型宣言。</param>
    /// <exception cref="AddressSpaceException">同名型が既に存在する。</exception>
    public void AddStructureType(StructureTypeDeclaration type)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (_structures.ContainsKey(type.Name))
        {
            throw new AddressSpaceException($"構造体型 {type.Name} は既に存在する");
        }

        _structures[type.Name] = type;
    }

    /// <summary>
    /// 構造体型を取得する。
    /// </summary>
    /// <param name="name">型名。</param>
    /// <returns>型宣言。存在しなければ null。</returns>
    public StructureTypeDeclaration? FindStructureType(string name) => _structures.GetValueOrDefault(name);

    /// <summary>
    /// 列挙型を追加する。
    /// </summary>
    /// <param name="type">列挙型宣言。</param>
    /// <exception cref="AddressSpaceException">同名型が既に存在する。</exception>
    public void AddEnumType(EnumTypeDeclaration type)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (_enums.ContainsKey(type.Name))
        {
            throw new AddressSpaceException($"列挙型 {type.Name} は既に存在する");
        }

        _enums[type.Name] = type;
    }

    /// <summary>
    /// 列挙型を取得する。
    /// </summary>
    /// <param name="name">型名。</param>
    /// <returns>型宣言。存在しなければ null。</returns>
    public EnumTypeDeclaration? FindEnumType(string name) => _enums.GetValueOrDefault(name);

    /// <summary>
    /// 型名が既知か（構造体・列挙・UA 標準型名）。
    /// </summary>
    /// <param name="typeName">型名。</param>
    /// <returns>既知なら true。</returns>
    public bool IsKnownType(string typeName) =>
        _structures.ContainsKey(typeName) || _enums.ContainsKey(typeName) || UaDataTypeNames.IsKnown(typeName);
}

/// <summary>
/// アドレス空間操作のエラー。
/// </summary>
public class AddressSpaceException : Exception
{
    /// <summary>インスタンスを作る。</summary>
    /// <param name="message">エラーメッセージ。</param>
    public AddressSpaceException(string message) : base(message) { }

    /// <summary>インスタンスを作る。</summary>
    /// <param name="message">エラーメッセージ。</param>
    /// <param name="innerException">内部例外。</param>
    public AddressSpaceException(string message, Exception innerException) : base(message, innerException) { }
}
