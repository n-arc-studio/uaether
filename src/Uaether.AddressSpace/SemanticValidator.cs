using Uaether.Core;
using Uaether.Transforms;

namespace Uaether.AddressSpace;

/// <summary>診断の重大度。</summary>
public enum DiagnosticSeverity
{
    /// <summary>警告（インポートは継続可能）。</summary>
    Warning,

    /// <summary>エラー（インポート不可、→ ADDRESSSPACE.md「暗黙に補わない」）。</summary>
    Error,
}

/// <summary>
/// セマンティック検証の 1 診断（→ ADDRESSSPACE.md「XSD では表現できない制約」）。
/// </summary>
/// <param name="Severity">重大度。</param>
/// <param name="Code">エラーコード。</param>
/// <param name="Message">説明。</param>
/// <param name="NodeId">関連ノード。</param>
public sealed record Diagnostic(DiagnosticSeverity Severity, string Code, string Message, NodeId? NodeId = null);

/// <summary>
/// XSD 1.0 で表現できない制約を強制するセマンティック検証器（→ ADDRESSSPACE.md）。
/// </summary>
public sealed class SemanticValidator
{
    /// <summary>構造体の最大入れ子深さ（→ §4.5.2）。</summary>
    public const int MaxStructureDepth = 8;

    /// <summary>1 構造体の最大フィールド数（→ §4.5.2）。</summary>
    public const int MaxStructureFields = 256;

    /// <summary>1 ノードの最大要素数（→ §4.5.2）。</summary>
    public const long MaxStructureElements = 100_000;

    private static readonly string[] _uaScalarTypes =
    [
        "Boolean", "SByte", "Byte", "Int16", "UInt16", "Int32", "UInt32", "Int64", "UInt64",
        "Float", "Double", "Decimal", "String", "DateTime", "Guid", "NodeId", "StatusCode",
        "QualifiedName", "LocalizedText", "ByteString", "XmlElement", "Duration", "UtcTime",
        "IntegerId", "VersionId", "Counter", "DurationInMinutes",
    ];

    private readonly IReadOnlySet<string>? _knownConnectors;

    /// <summary>
    /// インスタンスを作る。
    /// </summary>
    /// <param name="knownConnectors">既知のコネクタ ID。null で CONNECTOR_NOT_FOUND を省略。</param>
    public SemanticValidator(IReadOnlySet<string>? knownConnectors = null) => _knownConnectors = knownConnectors;

    /// <summary>
    /// モデルを検証する。
    /// </summary>
    /// <param name="model">検証対象。</param>
    /// <returns>診断列（エラーが 1 つでもあればインポート不可）。</returns>
    public IReadOnlyList<Diagnostic> Validate(AddressSpaceModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var diagnostics = new List<Diagnostic>();
        ValidateNodes(model, diagnostics);
        ValidateStructures(model, diagnostics);
        ValidateNamespaces(model, diagnostics);
        return diagnostics;
    }

    private void ValidateNodes(AddressSpaceModel model, List<Diagnostic> diagnostics)
    {
        var browsePaths = new HashSet<(NodeId?, QualifiedName)>(new ParentBrowseComparer());
        foreach (var node in model.Nodes)
        {
            // BrowsePath 重複（→ §4.1.1）
            if (!browsePaths.Add((node.ParentNodeId, node.BrowseName)))
            {
                diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, "DUPLICATE_BROWSE_PATH",
                    $"BrowsePath 重複: {node.BrowseName}（親 {node.ParentNodeId?.ToString() ?? "root"}）", node.NodeId));
            }

            // 予約 NodeId 領域（→ §4.1.1）
            if (node.NodeId.NamespaceIndex == NodeIdRanges.PrimaryNamespaceIndex &&
                node.NodeId.IdType == NodeIdType.Numeric &&
                node.NodeId.NumericId >= NodeIdRanges.ReservedFirst &&
                node.NodeId.NumericId <= NodeIdRanges.ReservedLast)
            {
                diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, "RESERVED_NODE_ID",
                    $"NodeId {node.NodeId} は予約領域（ns=1;i={NodeIdRanges.ReservedFirst}..{NodeIdRanges.ReservedLast}）", node.NodeId));
            }

            // Transform は Variable のみ（→ §4.6.1）
            if (node.Transforms.Count > 0 && !node.IsVariable)
            {
                diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, "TRANSFORM_ON_NON_VARIABLE",
                    $"Transform は NodeClass=Variable のみに付与できる（このノードは {node.NodeClass}）", node.NodeId));
            }

            // Publish は Variable のみ（→ §8.5.4）
            if (node.Publishes.Count > 0 && !node.IsVariable)
            {
                diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, "PUBLISH_ON_NON_VARIABLE",
                    $"Publish は NodeClass=Variable のみに付与できる（このノードは {node.NodeClass}）", node.NodeId));
            }

            // Arguments は Method のみ（→ §8.4.11.1）
            if (node.Arguments.Count > 0 && node.NodeClass != NodeClass.Method)
            {
                diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, "ARGUMENTS_ON_NON_METHOD",
                    $"Arguments は NodeClass=Method のみに付与できる（このノードは {node.NodeClass}）", node.NodeId));
            }

            // Method は親が Object でなければならない（→ §8.4.11.1 MethodsNode）
            if (node.NodeClass == NodeClass.Method)
            {
                var parent = node.ParentNodeId is { } parentId ? model.FindNode(parentId) : null;
                if (parent is null || parent.NodeClass != NodeClass.Object)
                {
                    diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, "METHOD_WITHOUT_OBJECT_PARENT",
                        $"Method の親は Object でなければならない（親: {node.ParentNodeId?.ToString() ?? "none"}）", node.NodeId));
                }
            }

            // 型ノードの親は同一 NodeClass の型ノードか、null / 標準型（ns=0）（→ Issue #1）
            if (node.IsTypeNode && node.ParentNodeId is { } typeParentId)
            {
                var typeParent = model.FindNode(typeParentId);
                if (typeParent is not null && typeParent.NodeClass != node.NodeClass)
                {
                    diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, "TYPE_NODE_INVALID_PARENT",
                        $"{node.NodeClass} の親は同一 NodeClass の型ノードでなければならない（親: {typeParent.NodeClass} {typeParentId}）", node.NodeId));
                }
                else if (typeParent is null && typeParentId.NamespaceIndex != 0)
                {
                    diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, "TYPE_NODE_UNKNOWN_PARENT",
                        $"型ノードの親 {typeParentId} がモデルに存在しない（モデル外を参照できるのは ns=0 の標準型のみ）", node.NodeId));
                }
            }

            // インスタンスノードの親に型ノードは使えない（→ Issue #1）
            if (node.NodeClass is NodeClass.Object or NodeClass.Variable && node.ParentNodeId is { } instanceParentId)
            {
                var instanceParent = model.FindNode(instanceParentId);
                if (instanceParent is not null && instanceParent.IsTypeNode)
                {
                    diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, "INSTANCE_UNDER_TYPE_NODE",
                        $"インスタンスノード（{node.NodeClass}）の親に型ノードは使えない（親: {instanceParent.NodeClass} {instanceParentId}）", node.NodeId));
                }
            }

            // ReferenceType: Symmetric=false なら InverseName 必須、Symmetric=true なら無意味（→ UA Part 3 / Issue #1）
            if (node.NodeClass == NodeClass.ReferenceType)
            {
                if (!node.Symmetric && string.IsNullOrEmpty(node.InverseName.Text))
                {
                    diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, "REFERENCE_TYPE_INVERSE_NAME_MISSING",
                        "Symmetric=false の ReferenceType には InverseName が必要", node.NodeId));
                }

                if (node.Symmetric && !string.IsNullOrEmpty(node.InverseName.Text))
                {
                    diagnostics.Add(new Diagnostic(DiagnosticSeverity.Warning, "INVERSE_NAME_ON_SYMMETRIC_TYPE",
                        "Symmetric=true の ReferenceType に InverseName は無意味", node.NodeId));
                }
            }

            ValidatePublishes(node, diagnostics);
            ValidateTransformTypes(node, diagnostics);
        }
    }

    private void ValidatePublishes(NodeEntry node, List<Diagnostic> diagnostics)
    {
        foreach (var publish in node.Publishes)
        {
            if (_knownConnectors is not null && !_knownConnectors.Contains(publish.Connector))
            {
                diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, "CONNECTOR_NOT_FOUND",
                    $"未定義のコネクタ ID: {publish.Connector}", node.NodeId));
            }

            if (publish.Trigger.Equals("Periodic", StringComparison.OrdinalIgnoreCase) && publish.IntervalMs is null)
            {
                diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, "PUBLISH_INTERVAL_MISSING",
                    $"Trigger=Periodic に IntervalMs が未指定（コネクタ {publish.Connector}）", node.NodeId));
            }

            if (publish.Batch && publish.IntervalMs is { } interval && publish.BatchMaxMs > interval)
            {
                diagnostics.Add(new Diagnostic(DiagnosticSeverity.Warning, "PUBLISH_BATCH_EXCEEDS_INTERVAL",
                    $"BatchMaxMs ({publish.BatchMaxMs}) が IntervalMs ({interval}) より大きい", node.NodeId));
            }
        }
    }

    private static void ValidateTransformTypes(NodeEntry node, List<Diagnostic> diagnostics)
    {
        if (node.DataType is null)
        {
            return;
        }

        foreach (var pipeline in node.Transforms)
        {
            foreach (var stage in pipeline.Stages)
            {
                // Cast ステージの出力型と Variable の DataType の不一致（→ §4.6.9）
                if (stage is CastStageDeclaration cast && !TypeMatches(cast.To, node.DataType))
                {
                    diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, "TRANSFORM_TYPE_MISMATCH",
                        $"Cast 出力型 {cast.To} が Variable の DataType {node.DataType} と不一致", node.NodeId));
                }

                // Map.To に翻訳文字列（非 ASCII）→ 警告（→ §4.6.9）
                if (stage is MapStageDeclaration map)
                {
                    foreach (var entry in map.Entries)
                    {
                        if (entry.To.Any(c => c > 127))
                        {
                            diagnostics.Add(new Diagnostic(DiagnosticSeverity.Warning, "TRANSLATION_IN_TRANSFORM",
                                $"Map.To に翻訳文字列 '{entry.To}'。表示語彙はアドレス空間外で管理すべき", node.NodeId));
                            break;
                        }
                    }
                }
            }
        }
    }

    private static bool TypeMatches(string castTo, string dataType)
    {
        var normalized = castTo.Trim();
        return _uaScalarTypes.Any(t => t.Equals(normalized, StringComparison.OrdinalIgnoreCase))
            ? normalized.Equals(dataType, StringComparison.OrdinalIgnoreCase)
            : true; // 構造体・列挙・未知名は照合不能なので通過させる
    }

    private static void ValidateStructures(AddressSpaceModel model, List<Diagnostic> diagnostics)
    {
        // 循環参照検出（BaseType 連鎖 + フィールドの構造体参照、→ §4.5.2）
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        foreach (var structure in model.StructureTypes)
        {
            CheckCycle(model, structure.Name, visiting, visited, diagnostics);
        }

        // ガードレール（→ §4.5.2）
        foreach (var structure in model.StructureTypes)
        {
            if (structure.Fields.Count > MaxStructureFields)
            {
                diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, "STRUCTURE_LIMIT_EXCEEDED",
                    $"構造体 {structure.Name} のフィールド数 {structure.Fields.Count} が上限 {MaxStructureFields} 超過", null));
            }

            var depth = DepthOf(model, structure.Name);
            if (depth > MaxStructureDepth)
            {
                diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, "STRUCTURE_LIMIT_EXCEEDED",
                    $"構造体 {structure.Name} の入れ子深さ {depth} が上限 {MaxStructureDepth} 超過", null));
            }

            var elements = ElementCount(structure);
            if (elements > MaxStructureElements)
            {
                diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, "STRUCTURE_LIMIT_EXCEEDED",
                    $"構造体 {structure.Name} の要素数 {elements} が上限 {MaxStructureElements} 超過", null));
            }
        }
    }

    private static void CheckCycle(AddressSpaceModel model, string name, HashSet<string> visiting, HashSet<string> visited, List<Diagnostic> diagnostics)
    {
        if (visited.Contains(name))
        {
            return;
        }

        if (!visiting.Add(name))
        {
            diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, "CYCLIC_STRUCTURE_TYPE",
                $"構造体 {name} に循環参照を検出", null));
            return;
        }

        var structure = model.FindStructureType(name);
        if (structure is not null)
        {
            if (structure.BaseType is { } baseType && model.FindStructureType(baseType) is not null)
            {
                CheckCycle(model, baseType, visiting, visited, diagnostics);
            }

            foreach (var field in structure.Fields)
            {
                if (model.FindStructureType(field.DataType) is not null)
                {
                    CheckCycle(model, field.DataType, visiting, visited, diagnostics);
                }
            }
        }

        visiting.Remove(name);
        visited.Add(name);
    }

    private static int DepthOf(AddressSpaceModel model, string name)
    {
        var depth = 0;
        var current = name;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (model.FindStructureType(current) is { } s && seen.Add(current))
        {
            depth++;
            current = s.BaseType ?? string.Empty;
        }

        return depth;
    }

    private static long ElementCount(StructureTypeDeclaration structure)
    {
        long count = 1;
        foreach (var field in structure.Fields)
        {
            var factor = ArrayFactor(field.ValueRank, field.ArrayDimensions);
            if (factor < 0)
            {
                return 0; // 可変長は上限を判定しない
            }

            count *= factor;
            if (count > MaxStructureElements)
            {
                return count;
            }
        }

        return count;
    }

    private static long ArrayFactor(int valueRank, uint[]? dimensions)
    {
        if (valueRank == 0 && dimensions is null)
        {
            return 1;
        }

        if (dimensions is null || dimensions.Length == 0)
        {
            return valueRank == -1 ? -1 : 1; // -1 = 1 次元可変長
        }

        long factor = 1;
        foreach (var dim in dimensions)
        {
            if (dim == 0)
            {
                return -1; // 可変長次元
            }

            factor *= dim;
        }

        return factor;
    }

    private static void ValidateNamespaces(AddressSpaceModel model, List<Diagnostic> diagnostics)
    {
        // アドレス空間に urn:uaether:extensions の型が現れてはいけない（→ §4.1）
        foreach (var node in model.Nodes)
        {
            if (node.BrowseName.Name.Contains("urn:uaether:extensions", StringComparison.Ordinal) ||
                (node.DataType is not null && node.DataType.Contains("urn:uaether:extensions", StringComparison.Ordinal)))
            {
                diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, "EXTENSION_TYPE_LEAK",
                    $"アドレス空間に糖衣型が漏れている: {node.BrowseName}", node.NodeId));
            }
        }
    }

    private sealed class ParentBrowseComparer : IEqualityComparer<(NodeId?, QualifiedName)>
    {
        public bool Equals((NodeId?, QualifiedName) x, (NodeId?, QualifiedName) y) =>
            x.Item1 == y.Item1 && x.Item2 == y.Item2;

        public int GetHashCode((NodeId?, QualifiedName) obj) =>
            HashCode.Combine(obj.Item1, obj.Item2);
    }
}
