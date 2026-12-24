using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Xml.Linq;
using Uaether.Core;
using Uaether.Transforms;

namespace Uaether.AddressSpace;

/// <summary>
/// <see cref="AddressSpaceModel"/> を NodeSet2 XML にエクスポートする（→ DESIGN.md §4.1）。
/// <para>
/// uaether 固有設定（ドライバ割当・変換・配信など）は、各ノードに <c>ux:Config</c>
/// Property 変数（HasProperty）として添付する（→ §4.1.1「メタデータはノードで表す」）。
/// Property の値は JSON（<c>uaether:ConfigJsonType</c>）で、往復で情報を失わない。
/// </para>
/// </summary>
// Export は状態を持たないが、SugarParser と同様にインスタンス API として提供する
// （将来の出力オプション拡張を見据える）。
#pragma warning disable CA1822
public sealed class NodeSet2Exporter
{
    private static readonly XNamespace Ua = NodeSet2Constants.UaNamespace;
    private static readonly XNamespace Ux = NodeSet2Constants.ConfigNamespace;
    private static readonly XNamespace Types = NodeSet2Constants.TypesNamespace;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(), new NodeIdJsonConverter(), new TransformStageJsonConverter() },
    };

    /// <summary>
    /// モデルを NodeSet2 XML 文字列へ変換する。
    /// </summary>
    /// <param name="model">対象モデル。</param>
    /// <returns>NodeSet2 XML。</returns>
    public string Export(AddressSpaceModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        // ux 名前空間を BrowseName 用に登録（冪等）
        var uxIndex = model.Namespaces.Register(NodeSet2Constants.ConfigNamespace);

        var root = new XElement(Types + "UANodeSet");
        root.Add(new XAttribute(XNamespace.Xmlns + "ua", Ua.NamespaceName));
        root.Add(new XAttribute(XNamespace.Xmlns + "ux", Ux.NamespaceName));
        root.Add(new XAttribute(Ux + "SchemaVersion", model.SchemaVersion));
        if (model.Source is not null)
        {
            root.Add(new XAttribute(Ux + "Source", model.Source));
        }

        root.Add(new XElement(Types + "NamespaceUris",
            model.Namespaces.Uris.Select(uri => new XElement(Types + "Uri", uri))));

        foreach (var structure in model.StructureTypes)
        {
            var (typeEl, configEl) = ExportDataType(structure, uxIndex);
            root.Add(typeEl);
            if (configEl is not null)
            {
                root.Add(configEl);
            }
        }

        foreach (var enumType in model.EnumTypes)
        {
            root.Add(ExportEnumType(enumType, uxIndex));
        }

        foreach (var node in model.Nodes)
        {
            var config = NodeConfig.From(node);
            root.Add(ExportNode(node, model, uxIndex, config is not null));
            if (config is not null)
            {
                root.Add(ConfigPropertyElement(node.NodeId, uxIndex, config));
            }
        }

        var doc = new XDocument(new XDeclaration("1.0", "utf-8", null), root);
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        doc.Save(writer);
        return writer.ToString();
    }

    // ===== ノード =====

    private static XElement ExportNode(NodeEntry node, AddressSpaceModel model, uint uxIndex, bool hasConfig)
    {
        var elementName = node.NodeClass switch
        {
            NodeClass.Object => "UAObject",
            NodeClass.Variable => "UAVariable",
            NodeClass.Method => "UAMethod",
            NodeClass.ObjectType => "UAObjectType",
            NodeClass.VariableType => "UAVariableType",
            NodeClass.DataType => "UADataType",
            NodeClass.ReferenceType => "UAReferenceType",
            _ => throw new AddressSpaceException($"NodeClass {node.NodeClass} は NodeSet2 に書き出せない"),
        };

        var el = new XElement(Types + elementName,
            new XAttribute("NodeId", node.NodeId.ToString()),
            new XAttribute("BrowseName", FormatBrowseName(node.BrowseName, model)),
            ExportLocalizedText("DisplayName", node.DisplayName),
            ExportLocalizedText("Description", node.Description));

        var references = new List<XElement>();
        if (node.ParentNodeId is { } parent)
        {
            // 型ノードの親はスーパータイプ → HasSubtype（→ Issue #1）。インスタンスは HasComponent / HasProperty
            var parentRefType = node.IsTypeNode
                ? "HasSubtype"
                : node.NodeClass == NodeClass.Variable && IsPropertyLike(node) ? "HasProperty" : "HasComponent";
            references.Add(new XElement(Types + "Reference",
                new XAttribute("ReferenceType", parentRefType),
                new XAttribute("IsForward", "false"),
                parent.ToString()));
        }

        if (hasConfig)
        {
            references.Add(new XElement(Types + "Reference",
                new XAttribute("ReferenceType", "HasProperty"),
                ConfigPropertyId(node.NodeId).ToString()));
        }

        if (references.Count > 0)
        {
            el.Add(new XElement(Types + "References", references));
        }

        if (node.NodeClass is NodeClass.Variable or NodeClass.VariableType)
        {
            el.Add(new XAttribute("DataType", ExportDataTypeRef(node.DataType, model)));
            el.Add(new XAttribute("ValueRank", node.ValueRank.ToString(CultureInfo.InvariantCulture)));
            if (node.ArrayDimensions is { Length: > 0 } dims)
            {
                el.Add(new XAttribute("ArrayDimensions", string.Join(",", dims.Select(d => d.ToString(CultureInfo.InvariantCulture)))));
            }

            // AccessLevel は UAVariable 専用（UAVariableType には無い → NodeSet2 スキーマ準拠）
            if (node.NodeClass == NodeClass.Variable)
            {
                el.Add(new XAttribute("AccessLevel", ((byte)node.AccessLevel).ToString(CultureInfo.InvariantCulture)));
                el.Add(new XAttribute("UserAccessLevel", ((byte)node.AccessLevel).ToString(CultureInfo.InvariantCulture)));
            }
        }

        if (node.IsTypeNode && node.IsAbstract)
        {
            el.Add(new XAttribute("IsAbstract", "true"));
        }

        if (node.NodeClass == NodeClass.ReferenceType)
        {
            if (node.Symmetric)
            {
                el.Add(new XAttribute("Symmetric", "true"));
            }

            if (!string.IsNullOrEmpty(node.InverseName.Text))
            {
                el.Add(ExportLocalizedText("InverseName", node.InverseName));
            }
        }

        return el;
    }

    /// <summary>uaether 固有設定を保持する <c>ux:Config</c> Property 変数（ルート直下に出力）。</summary>
    private static XElement ConfigPropertyElement(NodeId owner, uint uxIndex, NodeConfig config) =>
        new(Types + "UAVariable",
            new XAttribute("NodeId", ConfigPropertyId(owner).ToString()),
            new XAttribute("BrowseName", $"{uxIndex.ToString(CultureInfo.InvariantCulture)}:{NodeSet2Constants.ConfigContainerName}"),
            new XAttribute("DataType", "i=13"),
            new XAttribute("ValueRank", "-1"),
            new XElement(Types + "DisplayName", NodeSet2Constants.ConfigContainerName),
            new XElement(Types + "References",
                new XElement(Types + "Reference",
                    new XAttribute("ReferenceType", "HasProperty"),
                    new XAttribute("IsForward", "false"),
                    owner.ToString())),
            new XElement(Types + "Value",
                new XElement(Types + "String", JsonSerializer.Serialize(config, JsonOptions))));

    /// <summary>プロパティ的な Variable（単位・範囲などの標準 Property を持つ）の簡易判定。</summary>
    private static bool IsPropertyLike(NodeEntry node) =>
        node.EngineeringUnits is not null || node.EURange is not null || node.InstrumentRange is not null;

    private static NodeId ConfigPropertyId(NodeId owner) =>
        new($"uaether:cfg:{owner}", 1);

    private static string ExportDataTypeRef(string? dataType, AddressSpaceModel model)
    {
        if (dataType is null)
        {
            return "i=24"; // Variant
        }

        if (NodeSet2Constants.StandardDataTypeIds.TryGetValue(dataType, out var id))
        {
            return $"i={id.ToString(CultureInfo.InvariantCulture)}";
        }

        if (model.IsKnownType(dataType))
        {
            return TypeNodeId(dataType).ToString();
        }

        return "i=24"; // 未マップ（抽象型等）は Variant。原文字列は config に保持
    }

    // 型 NodeId はサーバー側（UaetherNodeManager）と同一規約を共有する（→ Issue #4）
    private static NodeId TypeNodeId(string typeName) => UaetherTypeNodeIds.For(typeName);

    // ===== 構造体型 / 列挙型 =====

    private static (XElement TypeElement, XElement? ConfigElement) ExportDataType(StructureTypeDeclaration type, uint uxIndex)
    {
        var el = new XElement(Types + "UADataType",
            new XAttribute("NodeId", TypeNodeId(type.Name).ToString()),
            new XAttribute("BrowseName", $"1:{type.Name}"),
            new XElement(Types + "DisplayName", type.Name),
            new XElement(Types + "References",
                new XElement(Types + "Reference",
                    new XAttribute("ReferenceType", "HasSuperType"),
                    type.BaseType is { } baseType
                        ? (NodeSet2Constants.StandardDataTypeIds.TryGetValue(baseType, out var b)
                            ? $"i={b.ToString(CultureInfo.InvariantCulture)}"
                            : TypeNodeId(baseType).ToString())
                        : "i=24")));

        var definition = new XElement(Types + "Definition", new XAttribute("Name", type.Name));
        foreach (var field in type.Fields)
        {
            var fieldEl = new XElement(Types + "Field",
                new XAttribute("Name", field.Name),
                new XAttribute("DataType", ExportFieldDataTypeRef(field.DataType)));
            if (field.ValueRank != 0)
            {
                fieldEl.Add(new XAttribute("ValueRank", field.ValueRank.ToString(CultureInfo.InvariantCulture)));
            }

            if (field.ArrayDimensions is { Length: > 0 } dims)
            {
                fieldEl.Add(new XAttribute("ArrayDimensions", string.Join(",", dims.Select(d => d.ToString(CultureInfo.InvariantCulture)))));
            }

            if (field.Description is not null)
            {
                fieldEl.Add(new XElement(Types + "Description", field.Description));
            }

            definition.Add(fieldEl);
        }

        el.Add(definition);

        // 型自体の付随設定（BaseType / ValueRank / ArrayDimensions / DefaultEncoding / Version）は config プロパティへ
        // （公式 NodeSet2 は UADataType の子要素として UAVariable を許さないためルート直下に出力する、→ Issue #13）
        var typeConfig = new TypeConfig(type.BaseType, type.ValueRank, type.ArrayDimensions, type.DefaultEncoding, type.Version);
        if (type.BaseType is not null || type.ValueRank != 0 || type.ArrayDimensions is { Length: > 0 } || type.DefaultEncoding != "Binary" || type.Version is not null)
        {
            var configId = ConfigPropertyId(TypeNodeId(type.Name));
            el.Element(Types + "References")!.Add(
                new XElement(Types + "Reference", new XAttribute("ReferenceType", "HasProperty"), configId.ToString()));
            var configEl = new XElement(Types + "UAVariable",
                new XAttribute("NodeId", configId.ToString()),
                new XAttribute("BrowseName", $"{uxIndex.ToString(CultureInfo.InvariantCulture)}:{NodeSet2Constants.ConfigContainerName}"),
                new XAttribute("DataType", "i=13"),
                new XAttribute("ValueRank", "-1"),
                new XElement(Types + "DisplayName", NodeSet2Constants.ConfigContainerName),
                new XElement(Types + "References",
                    new XElement(Types + "Reference",
                        new XAttribute("ReferenceType", "HasProperty"),
                        new XAttribute("IsForward", "false"),
                        TypeNodeId(type.Name).ToString())),
                new XElement(Types + "Value",
                    new XElement(Types + "String", JsonSerializer.Serialize(typeConfig, JsonOptions))));
            return (el, configEl);
        }

        return (el, null);
    }

    private static string ExportFieldDataTypeRef(string dataType)
    {
        if (NodeSet2Constants.StandardDataTypeIds.TryGetValue(dataType, out var id))
        {
            return $"i={id.ToString(CultureInfo.InvariantCulture)}";
        }

        // 修飾名（uaether:LimitType 等）はそのまま BrowseName 形式で保持（パーサが解決）
        return dataType;
    }

    private static XElement ExportEnumType(EnumTypeDeclaration type, uint uxIndex)
    {
        var el = new XElement(Types + "UADataType",
            new XAttribute("NodeId", TypeNodeId(type.Name).ToString()),
            new XAttribute("BrowseName", $"1:{type.Name}"),
            new XElement(Types + "DisplayName", type.Name),
            new XElement(Types + "References",
                new XElement(Types + "Reference", new XAttribute("ReferenceType", "HasSuperType"), "i=29")));

        // 公式 NodeSet2 の列挙は Definition/Field の Value 属性で表す（→ Issue #13）
        var definition = new XElement(Types + "Definition", new XAttribute("Name", type.Name));
        foreach (var field in type.Fields)
        {
            var fieldEl = new XElement(Types + "Field",
                new XAttribute("Name", field.Name),
                new XAttribute("Value", field.Value.ToString(CultureInfo.InvariantCulture)));
            if (field.DisplayName is not null)
            {
                fieldEl.Add(new XElement(Types + "DisplayName", field.DisplayName));
            }

            definition.Add(fieldEl);
        }

        el.Add(definition);
        return el;
    }

    // ===== LocalizedText =====

    private static XElement ExportLocalizedText(string name, LocalizedText text)
    {
        // 公式 LocalizedText は simpleContent（テキスト + Locale 属性）。子要素 Locale/Text は非準拠（→ Issue #13）
        var el = new XElement(Types + name, text.Text);
        if (!string.IsNullOrEmpty(text.Locale))
        {
            el.Add(new XAttribute("Locale", text.Locale));
        }

        return el;
    }

    private static string FormatBrowseName(QualifiedName name, AddressSpaceModel model)
    {
        var ns = name.NamespaceIndex == 0 ? string.Empty : name.NamespaceIndex.ToString(CultureInfo.InvariantCulture);
        _ = model;
        return string.IsNullOrEmpty(ns) ? name.Name : $"{ns}:{name.Name}";
    }
}

/// <summary>
/// ノードに添付する uaether 固有設定（JSON 化して <c>ux:Config</c> Property の値にする）。
/// 全フィールドが糖衣記法の設定と 1:1 対応し、往復で情報を失わない。
/// </summary>
internal sealed record NodeConfig
{
    public string? DataTypeName { get; init; }

    public bool KeepRaw { get; init; }

    public string? DeviceId { get; init; }

    public DriverMappingDeclaration? DriverMapping { get; init; }

    public IReadOnlyList<TransformPipelineDeclaration>? Transforms { get; init; }

    public EngineeringUnitsDeclaration? EngineeringUnits { get; init; }

    public RangeDeclaration? EURange { get; init; }

    public RangeDeclaration? InstrumentRange { get; init; }

    public double? ValuePrecision { get; init; }

    public AlarmLimitsDeclaration? AlarmLimits { get; init; }

    public StateMachineDeclaration? StateMachine { get; init; }

    public SceneObjectDeclaration? SceneObject { get; init; }

    public StateMappingDeclaration? StateMapping { get; init; }

    public IReadOnlyList<ArgumentDeclaration>? Arguments { get; init; }

    public OperationDeclaration? Operation { get; init; }

    public IReadOnlyList<PublishDeclaration>? Publishes { get; init; }

    /// <summary>設定が 1 つでもある場合のみインスタンスを作る（無ければ null）。</summary>
    public static NodeConfig? From(NodeEntry node)
    {
        var unmappedDataType = node.DataType is not null
            && !NodeSet2Constants.StandardDataTypeIds.ContainsKey(node.DataType)
            ? node.DataType
            : null;

        if (unmappedDataType is null
            && !node.KeepRaw
            && node.DeviceId is null
            && node.DriverMapping is null
            && node.Transforms.Count == 0
            && node.EngineeringUnits is null
            && node.EURange is null
            && node.InstrumentRange is null
            && node.ValuePrecision is null
            && node.AlarmLimits is null
            && node.StateMachine is null
            && node.SceneObject is null
            && node.StateMapping is null
            && node.Arguments.Count == 0
            && node.Operation is null
            && node.Publishes.Count == 0)
        {
            return null;
        }

        return new NodeConfig
        {
            DataTypeName = unmappedDataType,
            KeepRaw = node.KeepRaw,
            DeviceId = node.DeviceId,
            DriverMapping = node.DriverMapping,
            Transforms = node.Transforms.Count > 0 ? node.Transforms : null,
            EngineeringUnits = node.EngineeringUnits,
            EURange = node.EURange,
            InstrumentRange = node.InstrumentRange,
            ValuePrecision = node.ValuePrecision,
            AlarmLimits = node.AlarmLimits,
            StateMachine = node.StateMachine,
            SceneObject = node.SceneObject,
            StateMapping = node.StateMapping,
            Arguments = node.Arguments.Count > 0 ? node.Arguments : null,
            Operation = node.Operation,
            Publishes = node.Publishes.Count > 0 ? node.Publishes : null,
        };
    }
}

/// <summary>型宣言に添付する付随設定（BaseType を含む。往復の正本）。</summary>
internal sealed record TypeConfig(string? BaseType, int ValueRank, uint[]? ArrayDimensions, string DefaultEncoding, string? Version);

/// <summary><see cref="NodeId"/> の JSON コンバータ（標準文字列表現を使用）。</summary>
internal sealed class NodeIdJsonConverter : JsonConverter<NodeId>
{
    /// <inheritdoc />
    public override NodeId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        NodeId.Parse(reader.GetString() ?? throw new JsonException("NodeId 文字列が必要"));

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, NodeId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}

/// <summary>
/// <see cref="TransformStageDeclaration"/> 階層の多態 JSON コンバータ。
/// <c>Kind</c> を判別子に派生型を選択する。
/// </summary>
internal sealed class TransformStageJsonConverter : JsonConverter<TransformStageDeclaration>
{
    /// <inheritdoc />
    public override TransformStageDeclaration? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var node = JsonNode.Parse(ref reader)?.AsObject()
            ?? throw new JsonException("ステージオブジェクトが必要");
        var kind = Enum.Parse<TransformStageKind>(node["Kind"]?.GetValue<string>()
            ?? throw new JsonException("Kind プロパティが必要"));
        var json = node.ToJsonString();
        return kind switch
        {
            TransformStageKind.Scale => JsonSerializer.Deserialize<ScaleStageDeclaration>(json, options),
            TransformStageKind.Offset => JsonSerializer.Deserialize<OffsetStageDeclaration>(json, options),
            TransformStageKind.Linear => JsonSerializer.Deserialize<LinearStageDeclaration>(json, options),
            TransformStageKind.Round => JsonSerializer.Deserialize<RoundStageDeclaration>(json, options),
            TransformStageKind.Clamp => JsonSerializer.Deserialize<ClampStageDeclaration>(json, options),
            TransformStageKind.Deadband => JsonSerializer.Deserialize<DeadbandStageDeclaration>(json, options),
            TransformStageKind.BitUnpack => JsonSerializer.Deserialize<BitUnpackStageDeclaration>(json, options),
            TransformStageKind.BcdDecode => JsonSerializer.Deserialize<BcdDecodeStageDeclaration>(json, options),
            TransformStageKind.BcdEncode => JsonSerializer.Deserialize<BcdEncodeStageDeclaration>(json, options),
            TransformStageKind.Swap => JsonSerializer.Deserialize<SwapStageDeclaration>(json, options),
            TransformStageKind.Abs => JsonSerializer.Deserialize<AbsStageDeclaration>(json, options),
            TransformStageKind.Negate => JsonSerializer.Deserialize<NegateStageDeclaration>(json, options),
            TransformStageKind.Sqrt => JsonSerializer.Deserialize<SqrtStageDeclaration>(json, options),
            TransformStageKind.Log => JsonSerializer.Deserialize<LogStageDeclaration>(json, options),
            TransformStageKind.UnitConvert => JsonSerializer.Deserialize<UnitConvertStageDeclaration>(json, options),
            TransformStageKind.EnumMap => JsonSerializer.Deserialize<EnumMapStageDeclaration>(json, options),
            TransformStageKind.Trim => JsonSerializer.Deserialize<TrimStageDeclaration>(json, options),
            TransformStageKind.Replace => JsonSerializer.Deserialize<ReplaceStageDeclaration>(json, options),
            TransformStageKind.RegexExtract => JsonSerializer.Deserialize<RegexExtractStageDeclaration>(json, options),
            TransformStageKind.Case => JsonSerializer.Deserialize<CaseStageDeclaration>(json, options),
            TransformStageKind.Pad => JsonSerializer.Deserialize<PadStageDeclaration>(json, options),
            TransformStageKind.Substring => JsonSerializer.Deserialize<SubstringStageDeclaration>(json, options),
            TransformStageKind.Split => JsonSerializer.Deserialize<SplitStageDeclaration>(json, options),
            TransformStageKind.Join => JsonSerializer.Deserialize<JoinStageDeclaration>(json, options),
            TransformStageKind.Map => JsonSerializer.Deserialize<MapStageDeclaration>(json, options),
            TransformStageKind.Normalize => JsonSerializer.Deserialize<NormalizeStageDeclaration>(json, options),
            TransformStageKind.Unescape => JsonSerializer.Deserialize<UnescapeStageDeclaration>(json, options),
            TransformStageKind.Truncate => JsonSerializer.Deserialize<TruncateStageDeclaration>(json, options),
            TransformStageKind.Cast => JsonSerializer.Deserialize<CastStageDeclaration>(json, options),
            TransformStageKind.QualityOverride => JsonSerializer.Deserialize<QualityOverrideStageDeclaration>(json, options),
            TransformStageKind.TimestampShift => JsonSerializer.Deserialize<TimestampShiftStageDeclaration>(json, options),
            TransformStageKind.Filter => JsonSerializer.Deserialize<FilterStageDeclaration>(json, options),
            TransformStageKind.Hold => JsonSerializer.Deserialize<HoldStageDeclaration>(json, options),
            TransformStageKind.Aggregate => JsonSerializer.Deserialize<AggregateStageDeclaration>(json, options),
            TransformStageKind.Script => JsonSerializer.Deserialize<ScriptStageDeclaration>(json, options),
            _ => throw new JsonException($"未知のステージ Kind: {kind}"),
        };
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, TransformStageDeclaration value, JsonSerializerOptions options)
    {
        var node = JsonSerializer.SerializeToNode(value, value.GetType(), options)
            ?? throw new JsonException("ステージをシリアライズできない");
        node.WriteTo(writer, options);
    }
}
