using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml.Linq;
using Uaether.Core;
using Uaether.Transforms;

namespace Uaether.AddressSpace;

/// <summary>
/// NodeSet2 XML を <see cref="AddressSpaceModel"/> へロードする（→ DESIGN.md §4.1）。
/// <see cref="NodeSet2Exporter"/> の出力を可逆的に読み戻す。
/// <c>ux:Config</c> Property 変数はノードの uaether 固有設定として復元し、ノード自体は作成しない。
/// </summary>
// Load は状態を持たないが、NodeSet2Exporter と同様にインスタンス API として提供する
// （将来の ImportXml 拡張、→ Issue #11 を見据える）。
#pragma warning disable CA1822
public sealed class NodeSet2Loader
{
    private static readonly XNamespace Ux = NodeSet2Constants.ConfigNamespace;
    private static readonly XNamespace Types = NodeSet2Constants.TypesNamespace;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(), new NodeIdJsonConverter(), new TransformStageJsonConverter() },
    };

    /// <summary>
    /// NodeSet2 XML をパースしてモデルを返す。
    /// </summary>
    /// <param name="xml">NodeSet2 XML。</param>
    /// <returns>ロードされたモデル。</returns>
    /// <exception cref="NodeSet2ParseException">構造エラー。</exception>
    public AddressSpaceModel Load(string xml)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(xml);
        XDocument doc;
        try
        {
            doc = XDocument.Parse(xml);
        }
        catch (Exception ex)
        {
            throw new NodeSet2ParseException("NodeSet2 XML の解析に失敗", ex);
        }

        var root = doc.Root;
        if (root is null || root.Name != Types + "UANodeSet")
        {
            throw new NodeSet2ParseException("ルート要素は UANodeSet でなければならない");
        }

        var model = new AddressSpaceModel
        {
            SchemaVersion = (string?)root.Attribute(Ux + "SchemaVersion") ?? "1.0",
            Source = (string?)root.Attribute(Ux + "Source"),
        };

        foreach (var uri in root.Element(Types + "NamespaceUris")?.Elements(Types + "Uri") ?? [])
        {
            model.Namespaces.Register(uri.Value);
        }

        // 1 パス目：ux:Config プロパティ変数を収集（ノードにはしない）
        var configByOwner = new Dictionary<NodeId, string>();
        var configNodeIds = new HashSet<NodeId>();
        foreach (var el in root.Elements(Types + "UAVariable"))
        {
            if (!IsConfigProperty(el, out var ownerId, out var json))
            {
                continue;
            }

            configByOwner[ownerId] = json;
            if (NodeId.TryParse((string)el.Attribute("NodeId")!, out var cid))
            {
                configNodeIds.Add(cid);
            }
        }

        // 2 パス目：型宣言
        foreach (var el in root.Elements(Types + "UADataType"))
        {
            // 公式 NodeSet2 では構造体・列挙とも Definition/Field。列挙は Field に Value 属性を持つ（→ Issue #13）
            if (IsEnumType(el))
            {
                model.AddEnumType(ParseEnumType(el));
            }
            else
            {
                model.AddStructureType(ParseStructureType(el));
            }
        }

        // 3 パス目：ノード
        foreach (var el in root.Elements())
        {
            var nodeClass = el.Name.LocalName switch
            {
                "UAObject" => NodeClass.Object,
                "UAVariable" => NodeClass.Variable,
                "UAMethod" => NodeClass.Method,
                "UAObjectType" => NodeClass.ObjectType,
                "UAVariableType" => NodeClass.VariableType,
                "UAReferenceType" => NodeClass.ReferenceType,
                _ => (NodeClass?)null,
            };
            if (nodeClass is null)
            {
                continue;
            }

            var nodeId = NodeId.Parse((string)el.Attribute("NodeId")!);
            if (configNodeIds.Contains(nodeId))
            {
                continue; // Config プロパティは設定として復元済み
            }

            model.AddNode(ParseNode(el, nodeClass.Value, model, configByOwner.GetValueOrDefault(nodeId)));
        }

        return model;
    }

    private static bool IsConfigProperty(XElement el, out NodeId ownerId, out string json)
    {
        ownerId = default;
        json = string.Empty;

        var browseName = (string?)el.Attribute("BrowseName");
        if (browseName is null || !browseName.EndsWith($":{NodeSet2Constants.ConfigContainerName}", StringComparison.Ordinal))
        {
            return false;
        }

        var backward = el.Element(Types + "References")?.Elements(Types + "Reference")
            .FirstOrDefault(r => (string?)r.Attribute("ReferenceType") == "HasProperty"
                && (string?)r.Attribute("IsForward") == "false");
        if (backward is null || !NodeId.TryParse(backward.Value.Trim(), out ownerId))
        {
            return false;
        }

        json = el.Element(Types + "Value")?.Element(Types + "String")?.Value ?? "{}";
        return true;
    }

    private static NodeEntry ParseNode(XElement el, NodeClass nodeClass, AddressSpaceModel model, string? configJson)
    {
        var nodeId = NodeId.Parse((string)el.Attribute("NodeId")!);
        var parentNodeId = el.Element(Types + "References")?.Elements(Types + "Reference")
            .Where(r => (string?)r.Attribute("IsForward") == "false"
                && ((string?)r.Attribute("ReferenceType") is "HasComponent" or "HasProperty" or "HasNotifier" or "Organizes" or "HasSubtype"))
            .Select(r => NodeId.TryParse(r.Value.Trim(), out var pid) ? pid : (NodeId?)null)
            .FirstOrDefault(x => x is not null && !x.Value.Equals(nodeId));

        var nodeConfig = configJson is null
            ? null
            : JsonSerializer.Deserialize<NodeConfig>(configJson, JsonOptions);

        var dataType = nodeClass is NodeClass.Variable or NodeClass.VariableType
            ? ParseDataTypeRef((string?)el.Attribute("DataType"), model, nodeConfig)
            : null;

        return new NodeEntry
        {
            NodeId = nodeId,
            BrowseName = ParseBrowseName((string)el.Attribute("BrowseName")!),
            DisplayName = ParseLocalizedText(el.Element(Types + "DisplayName")),
            Description = ParseLocalizedText(el.Element(Types + "Description")),
            NodeClass = nodeClass,
            IsAbstract = (bool?)el.Attribute("IsAbstract") ?? false,
            InverseName = ParseLocalizedText(el.Element(Types + "InverseName")),
            Symmetric = (bool?)el.Attribute("Symmetric") ?? false,
            ParentNodeId = parentNodeId,
            DataType = dataType,
            AccessLevel = ParseAccessLevel((string?)el.Attribute("AccessLevel")),
            ValueRank = (int?)el.Attribute("ValueRank") ?? 0,
            ArrayDimensions = ParseArrayDimensions((string?)el.Attribute("ArrayDimensions")),
            KeepRaw = nodeConfig?.KeepRaw ?? false,
            DeviceId = nodeConfig?.DeviceId,
            DriverMapping = nodeConfig?.DriverMapping,
            Transforms = nodeConfig?.Transforms ?? [],
            EngineeringUnits = nodeConfig?.EngineeringUnits,
            EURange = nodeConfig?.EURange,
            InstrumentRange = nodeConfig?.InstrumentRange,
            ValuePrecision = nodeConfig?.ValuePrecision,
            AlarmLimits = nodeConfig?.AlarmLimits,
            StateMachine = nodeConfig?.StateMachine,
            SceneObject = nodeConfig?.SceneObject,
            StateMapping = nodeConfig?.StateMapping,
            Arguments = nodeConfig?.Arguments ?? [],
            Operation = nodeConfig?.Operation,
            Publishes = nodeConfig?.Publishes ?? [],
        };
    }

    private static string? ParseDataTypeRef(string? dataType, AddressSpaceModel model, NodeConfig? config)
    {
        // config に原文字列がある（抽象型・未マップ型）場合はそれを正とする
        if (config?.DataTypeName is { Length: > 0 } name)
        {
            return name;
        }

        if (dataType is null)
        {
            return null;
        }

        if (dataType.StartsWith("i=", StringComparison.Ordinal)
            && uint.TryParse(dataType[2..], NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            && NodeSet2Constants.StandardDataTypeNames.TryGetValue(id, out var stdName))
        {
            return stdName;
        }

        // uaether:type:<Name> → 型名
        if (NodeId.TryParse(dataType, out var parsed) && parsed.IdType == NodeIdType.String
            && parsed.StringId is { } sid && sid.StartsWith("uaether:type:", StringComparison.Ordinal))
        {
            return sid["uaether:type:".Length..];
        }

        _ = model;
        return dataType;
    }

    private static bool IsEnumType(XElement dataTypeEl)
    {
        var definition = dataTypeEl.Element(Types + "Definition");
        if (definition is null)
        {
            return false;
        }

        // 列挙の Field は Value 属性（数値）を持つ。構造体の Field は持たない（→ 公式 UANodeSet.xsd）
        return definition.Elements(Types + "Field").Any(f => f.Attribute("Value") is not null);
    }

    private static StructureTypeDeclaration ParseStructureType(XElement el)
    {
        var browseName = (string)el.Attribute("BrowseName")!;
        var name = browseName.Contains(':', StringComparison.Ordinal) ? browseName[(browseName.IndexOf(':') + 1)..] : browseName;

        var definition = el.Element(Types + "Definition");
        var fields = definition?.Elements(Types + "Field").Select(f => new StructureFieldDeclaration(
            (string)f.Attribute("Name")!,
            ResolveFieldDataType((string)f.Attribute("DataType")!),
            (int?)f.Attribute("ValueRank") ?? 0,
            ParseArrayDimensions((string?)f.Attribute("ArrayDimensions")),
            f.Element(Types + "Description")?.Value)).ToList() ?? [];

        // BaseType は HasSuperType 参照ではなく config プロパティを正本とする（→ 往復の可逆性）
        var typeConfig = FindTypeConfig(el);

        return new StructureTypeDeclaration
        {
            Name = name,
            BaseType = typeConfig?.BaseType,
            ValueRank = typeConfig?.ValueRank ?? 0,
            ArrayDimensions = typeConfig?.ArrayDimensions,
            DefaultEncoding = typeConfig?.DefaultEncoding ?? "Binary",
            Version = typeConfig?.Version,
            Fields = fields,
        };
    }

    private static EnumTypeDeclaration ParseEnumType(XElement el)
    {
        var browseName = (string)el.Attribute("BrowseName")!;
        var name = browseName.Contains(':', StringComparison.Ordinal) ? browseName[(browseName.IndexOf(':') + 1)..] : browseName;

        // 公式形式: Definition/Field の Value 属性（→ Issue #13）
        var fields = el.Element(Types + "Definition")?.Elements(Types + "Field")
            .Select(f => new EnumFieldDeclaration(
                (string)f.Attribute("Name")!,
                (long)f.Attribute("Value")!,
                f.Element(Types + "DisplayName")?.Value)).ToList() ?? [];

        return new EnumTypeDeclaration { Name = name, Fields = fields };
    }

    private static TypeConfig? FindTypeConfig(XElement dataTypeEl)
    {
        var configRef = dataTypeEl.Element(Types + "References")?.Elements(Types + "Reference")
            .FirstOrDefault(r => (string?)r.Attribute("ReferenceType") == "HasProperty")?.Value.Trim();
        if (configRef is null || !NodeId.TryParse(configRef, out var configId))
        {
            return null;
        }

        // config 変数は公式 NodeSet2 準拠のためルート直下に出力されている（→ Issue #13）
        var configEl = dataTypeEl.Document?.Root?.Elements(Types + "UAVariable")
            .FirstOrDefault(v => (string?)v.Attribute("NodeId") == configId.ToString());
        var json = configEl?.Element(Types + "Value")?.Element(Types + "String")?.Value;
        return json is null ? null : JsonSerializer.Deserialize<TypeConfig>(json, JsonOptions);
    }

    private static string ResolveFieldDataType(string dataType)
    {
        if (dataType.StartsWith("i=", StringComparison.Ordinal)
            && uint.TryParse(dataType[2..], NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            && NodeSet2Constants.StandardDataTypeNames.TryGetValue(id, out var stdName))
        {
            return stdName;
        }

        return dataType;
    }

    private static QualifiedName ParseBrowseName(string browseName)
    {
        var colon = browseName.IndexOf(':', StringComparison.Ordinal);
        return colon < 0
            ? new QualifiedName(browseName)
            : new QualifiedName(browseName[(colon + 1)..], uint.Parse(browseName[..colon], CultureInfo.InvariantCulture));
    }

    private static LocalizedText ParseLocalizedText(XElement? el)
    {
        if (el is null)
        {
            return default;
        }

        // 公式 LocalizedText は simpleContent（テキスト + Locale 属性、→ Issue #13）
        var locale = (string?)el.Attribute("Locale");
        return new LocalizedText(el.Value, locale ?? string.Empty);
    }

    private static AccessLevel ParseAccessLevel(string? raw) =>
        raw is null ? AccessLevel.CurrentRead : (AccessLevel)byte.Parse(raw, CultureInfo.InvariantCulture);

    private static uint[]? ParseArrayDimensions(string? raw) =>
        string.IsNullOrEmpty(raw)
            ? null
            : raw.Split(',').Select(p => uint.Parse(p, CultureInfo.InvariantCulture)).ToArray();
}

/// <summary>
/// NodeSet2 パースエラー。
/// </summary>
public sealed class NodeSet2ParseException : AddressSpaceException
{
    /// <summary>インスタンスを作る。</summary>
    /// <param name="message">エラーメッセージ。</param>
    public NodeSet2ParseException(string message) : base(message) { }

    /// <summary>インスタンスを作る。</summary>
    /// <param name="message">エラーメッセージ。</param>
    /// <param name="innerException">内部例外。</param>
    public NodeSet2ParseException(string message, Exception innerException) : base(message, innerException) { }
}
