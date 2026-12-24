using Uaether.Core;
using Uaether.Transforms;

namespace Uaether.AddressSpace;

/// <summary>
/// 糖衣ドキュメントを <see cref="AddressSpaceModel"/> へ正規化する（→ DESIGN.md §4.1.2）。
/// NodeId は <see cref="NodeIdMap"/> 経由で割り当て、再インポートで再採番しない（→ §4.1.3）。
/// </summary>
public sealed class SugarNormalizer
{
    /// <summary>
    /// 正規化する。
    /// </summary>
    /// <param name="document">糖衣ドキュメント。</param>
    /// <param name="nodeIdMap">永続化された NodeId 対応表。</param>
    /// <returns>正規化されたモデル。</returns>
    public static AddressSpaceModel Normalize(SugarDocument document, NodeIdMap nodeIdMap)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(nodeIdMap);
        var model = new AddressSpaceModel
        {
            SchemaVersion = document.SchemaVersion,
            Source = document.Source,
        };

        foreach (var (index, uri) in document.Namespaces)
        {
            _ = index; // 宣言値は参考。台帳は URI 基準で採番する（→ §4.1.3）。
            model.Namespaces.Register(uri);
        }

        foreach (var structure in document.StructureTypes)
        {
            model.AddStructureType(structure);
        }

        foreach (var enumType in document.EnumTypes)
        {
            model.AddEnumType(enumType);
        }

        foreach (var node in document.Nodes)
        {
            model.AddNode(ToEntry(node, model, nodeIdMap));
        }

        return model;
    }

    private static NodeEntry ToEntry(SugarNodeDeclaration node, AddressSpaceModel model, NodeIdMap nodeIdMap)
    {
        var browseName = QualifiedName.Parse(node.BrowseName);
        var browsePath = BuildBrowsePath(node);
        var nodeId = nodeIdMap.Allocate(browsePath, ParseOptionalNodeId(node.NodeId));

        return new NodeEntry
        {
            NodeId = nodeId,
            BrowseName = browseName,
            DisplayName = new LocalizedText(node.DisplayName ?? node.BrowseName, "en-US"),
            Description = new LocalizedText(node.Description ?? string.Empty, "en-US"),
            NodeClass = ParseNodeClass(node.NodeClass),
            IsAbstract = node.IsAbstract,
            InverseName = node.InverseName is { } inverse ? new LocalizedText(inverse, "en-US") : default,
            Symmetric = node.Symmetric,
            ParentNodeId = ParseOptionalNodeId(node.ParentNodeId),
            DataType = node.DataType,
            AccessLevel = ParseAccessLevel(node.AccessLevel),
            ValueRank = node.ValueRank,
            ArrayDimensions = node.ArrayDimensions,
            KeepRaw = node.KeepRaw,
            DeviceId = node.DeviceId,
            DriverMapping = node.DriverMapping,
            Transforms = NormalizeTransforms(node),
            EngineeringUnits = node.EngineeringUnits,
            EURange = node.EURange,
            InstrumentRange = node.InstrumentRange,
            ValuePrecision = node.ValuePrecision,
            AlarmLimits = node.AlarmLimits,
            StateMachine = node.StateMachine,
            SceneObject = node.SceneObject,
            StateMapping = node.StateMapping,
            Arguments = node.Arguments,
            Operation = node.Operation,
            Publishes = node.Publishes,
        };
    }

    /// <summary>
    /// DriverMapping の Scale/Offset 糖衣をパイプライン先頭の Scale/Offset ステージへ正規化する（→ §4.6.8）。
    /// </summary>
    private static List<TransformPipelineDeclaration> NormalizeTransforms(SugarNodeDeclaration node)
    {
        var pipelines = node.Transforms.ToList();
        var mapping = node.DriverMapping;
        if (mapping is null || !mapping.HasScaleOrOffset)
        {
            return pipelines;
        }

        var stages = new List<TransformStageDeclaration>();
        if (mapping.Scale != 1.0)
        {
            stages.Add(new ScaleStageDeclaration(mapping.Scale));
        }

        if (mapping.Offset != 0.0)
        {
            stages.Add(new OffsetStageDeclaration(mapping.Offset));
        }

        if (mapping.Deadband is { } deadband)
        {
            stages.Add(new DeadbandStageDeclaration(Abs: deadband));
        }

        // 既存 Inbound パイプラインの先頭に挿入。無ければ新規作成。
        var inboundIndex = pipelines.FindIndex(p => p.Direction is TransformDirection.Inbound or TransformDirection.Both);
        if (inboundIndex >= 0)
        {
            var existing = pipelines[inboundIndex];
            pipelines[inboundIndex] = existing with { Stages = [.. stages, .. existing.Stages] };
        }
        else
        {
            pipelines.Add(new TransformPipelineDeclaration(TransformDirection.Inbound, stages));
        }

        return pipelines;
    }

    private static string BuildBrowsePath(SugarNodeDeclaration node) =>
        $"{node.ParentNodeId ?? "/"}|{node.BrowseName}";

    private static NodeId? ParseOptionalNodeId(string? s) =>
        string.IsNullOrEmpty(s) ? null : NodeId.Parse(s);

    private static NodeClass ParseNodeClass(string s) => s switch
    {
        "Object" => NodeClass.Object,
        "Variable" => NodeClass.Variable,
        "Method" => NodeClass.Method,
        "ObjectType" => NodeClass.ObjectType,
        "VariableType" => NodeClass.VariableType,
        "DataType" => NodeClass.DataType,
        "ReferenceType" => NodeClass.ReferenceType,
        _ => throw new SugarParseException($"未知の NodeClass: {s}"),
    };

    private static AccessLevel ParseAccessLevel(string? s)
    {
        if (string.IsNullOrEmpty(s))
        {
            return AccessLevel.CurrentRead;
        }

        return s.Split('|').Aggregate(AccessLevel.None, (current, part) =>
            current | part.Trim() switch
            {
                "CurrentRead" => AccessLevel.CurrentRead,
                "CurrentWrite" => AccessLevel.CurrentWrite,
                "HistoryRead" => AccessLevel.HistoryRead,
                "HistoryWrite" => AccessLevel.HistoryWrite,
                "SemanticChange" => AccessLevel.SemanticChange,
                "StatusWrite" => AccessLevel.StatusWrite,
                "TimestampWrite" => AccessLevel.TimestampWrite,
                _ => throw new SugarParseException($"未知の AccessLevel: {part}"),
            });
    }
}
