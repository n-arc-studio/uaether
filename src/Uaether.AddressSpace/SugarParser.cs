using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using Uaether.Transforms;

namespace Uaether.AddressSpace;

/// <summary>
/// 糖衣記法（urn:uaether:extensions）のパーサ（→ DESIGN.md §4.1.2）。
/// XSD 検証 → <see cref="SugarDocument"/> へ変換する。正規化は <see cref="SugarNormalizer"/> が担う。
/// </summary>
public sealed class SugarParser
{
    /// <summary>糖衣スキーマの名前空間（→ schemas/uaether-sugar.xsd）。</summary>
    public const string ExtensionsNamespace = "urn:uaether:extensions";

    private readonly XNamespace _ns = ExtensionsNamespace;

    /// <summary>
    /// 糖衣 XML をパースする。
    /// </summary>
    /// <param name="xml">XML 内容。</param>
    /// <param name="xsdPath">検証用 XSD のパス。null で検証しない。</param>
    /// <returns>パース結果。</returns>
    /// <exception cref="SugarParseException">XSD 検証失敗または構造エラー。</exception>
    public SugarDocument Parse(string xml, string? xsdPath = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(xml);
        var doc = XDocument.Parse(xml);
        if (xsdPath is not null)
        {
            Validate(doc, xsdPath);
        }

        var root = doc.Root;
        if (root is null || root.Name != _ns + "AddressSpace")
        {
            throw new SugarParseException("ルート要素は uaether:AddressSpace でなければならない");
        }

        return new SugarDocument
        {
            SchemaVersion = (string?)root.Attribute("SchemaVersion") ?? throw new SugarParseException("SchemaVersion 属性が必要"),
            Source = (string?)root.Attribute("Source"),
            Namespaces = ParseNamespaces(root),
            StructureTypes = ParseTypes(root).OfType<StructureTypeDeclaration>().ToList(),
            EnumTypes = ParseTypes(root).OfType<EnumTypeDeclaration>().ToList(),
            Nodes = root.Element(_ns + "Nodes")?.Elements(_ns + "Node").Select(ParseNode).ToList() ?? [],
        };
    }

    private static void Validate(XDocument doc, string xsdPath)
    {
        var schemas = new XmlSchemaSet();
        schemas.Add(ExtensionsNamespace, xsdPath);
        var errors = new List<string>();
        doc.Validate(schemas, (_, e) => errors.Add(e.Message));
        if (errors.Count > 0)
        {
            throw new SugarParseException("XSD 検証失敗:\n" + string.Join("\n", errors));
        }
    }

    private List<(uint Index, string Uri)> ParseNamespaces(XElement root)
    {
        return root.Element(_ns + "Namespaces")?.Elements(_ns + "Namespace")
            .Select(e => ((uint)(int?)e.Attribute("Index")!, (string)e.Attribute("Uri")!))
            .ToList() ?? [];
    }

    private IEnumerable<object> ParseTypes(XElement root)
    {
        var types = root.Element(_ns + "Types");
        if (types is null)
        {
            return [];
        }

        return types.Elements().Select(e => e.Name.LocalName switch
        {
            "StructureType" => (object)ParseStructureType(e),
            "EnumType" => ParseEnumType(e),
            _ => throw new SugarParseException($"未知の型宣言 {e.Name.LocalName}"),
        });
    }

    private StructureTypeDeclaration ParseStructureType(XElement e) => new()
    {
        Name = (string)e.Attribute("Name")!,
        BaseType = (string?)e.Attribute("BaseType"),
        ValueRank = ParseValueRank(e),
        ArrayDimensions = ParseArrayDimensions(e),
        DefaultEncoding = (string?)e.Attribute("DefaultEncoding") ?? "Binary",
        Version = (string?)e.Attribute("Version"),
        Fields = e.Elements(_ns + "Field").Select(f => new StructureFieldDeclaration(
            (string)f.Attribute("Name")!,
            (string)f.Attribute("DataType")!,
            ParseValueRank(f),
            ParseArrayDimensions(f),
            (string?)f.Attribute("Description"))).ToList(),
    };

    private EnumTypeDeclaration ParseEnumType(XElement e) => new()
    {
        Name = (string)e.Attribute("Name")!,
        Fields = e.Elements(_ns + "EnumField").Select(f => new EnumFieldDeclaration(
            (string)f.Attribute("Name")!,
            (long)f.Attribute("Value")!,
            (string?)f.Attribute("DisplayName"))).ToList(),
    };

    private SugarNodeDeclaration ParseNode(XElement e) => new()
    {
        NodeId = (string)e.Attribute("NodeId")!,
        BrowseName = (string)e.Attribute("BrowseName")!,
        DisplayName = (string?)e.Attribute("DisplayName"),
        Description = (string?)e.Attribute("Description"),
        NodeClass = (string)e.Attribute("NodeClass")!,
        IsAbstract = (bool?)e.Attribute("IsAbstract") ?? false,
        InverseName = (string?)e.Attribute("InverseName"),
        Symmetric = (bool?)e.Attribute("Symmetric") ?? false,
        ParentNodeId = (string?)e.Attribute("ParentNodeId"),
        DataType = (string?)e.Attribute("DataType"),
        AccessLevel = (string?)e.Attribute("AccessLevel"),
        ValueRank = ParseValueRank(e),
        ArrayDimensions = ParseArrayDimensions(e),
        KeepRaw = (bool?)e.Attribute("KeepRaw") ?? false,
        DeviceId = e.Element(_ns + "DeviceRef") is { } dr ? (string)dr.Attribute("DeviceId")! : null,
        DriverMapping = e.Element(_ns + "DriverMapping") is { } dm ? ParseDriverMapping(dm) : null,
        Transforms = e.Elements(_ns + "Transform").Select(ParseTransform).ToList(),
        EngineeringUnits = e.Element(_ns + "EngineeringUnits") is { } eu ? new EngineeringUnitsDeclaration(
            (string)eu.Attribute("Symbol")!,
            (uint?)eu.Attribute("NamespaceIndex") ?? 0,
            (int?)eu.Attribute("UnitId")) : null,
        EURange = e.Element(_ns + "EURange") is { } r ? ParseRange(r) : null,
        InstrumentRange = e.Element(_ns + "InstrumentRange") is { } ir ? ParseRange(ir) : null,
        ValuePrecision = e.Element(_ns + "ValuePrecision") is { } vp ? (double)vp : null,
        AlarmLimits = e.Element(_ns + "AlarmLimits") is { } al ? new AlarmLimitsDeclaration(
            (double?)al.Attribute("Low"), (double?)al.Attribute("High"),
            (double?)al.Attribute("CriticalLow"), (double?)al.Attribute("CriticalHigh")) : null,
        StateMachine = e.Element(_ns + "StateMachine") is { } sm ? new StateMachineDeclaration(
            sm.Elements("State").Select(s => new StateMachineState(
                (uint)s.Attribute("Id")!, (string)s.Attribute("Name")!, (string?)s.Attribute("Transition"))).ToList()) : null,
        SceneObject = e.Element(_ns + "SceneObject") is { } so ? new SceneObjectDeclaration(
            (string)so.Attribute("Model")!,
            (string?)so.Attribute("NodeName"),
            (string?)so.Attribute("Position") ?? "0,0,0",
            (string?)so.Attribute("Rotation") ?? "0,0,0",
            (string?)so.Attribute("Scale") ?? "1,1,1") : null,
        StateMapping = e.Element(_ns + "StateMapping") is { } stm ? new StateMappingDeclaration(
            Uaether.Core.NodeId.Parse((string)stm.Attribute("Variable")!),
            stm.Elements("State").Select(s => new StateMappingEntry(
                (string)s.Attribute("Value")!,
                (string?)s.Attribute("Label"),
                (string?)s.Attribute("Color"),
                (string?)s.Attribute("Animation"))).ToList()) : null,
        Arguments = e.Element(_ns + "Arguments") is { } args
            ? args.Elements("Argument").Select(ParseArgument).ToList()
            : [],
        Operation = e.Element(_ns + "Operation") is { } op ? new OperationDeclaration(
            (bool?)op.Attribute("RequiresConfirmation") ?? false,
            (string?)op.Attribute("Permission"),
            (bool?)op.Attribute("RequiresSecondApproval") ?? false) : null,
        Publishes = e.Elements(_ns + "Publish").Select(ParsePublish).ToList(),
    };

    private static ArgumentDeclaration ParseArgument(XElement e) => new(
        (string)e.Attribute("Name")!,
        (string)e.Attribute("DataType")!,
        (string)e.Attribute("Direction")! switch
        {
            "Input" => ArgumentDirection.Input,
            "Output" => ArgumentDirection.Output,
            var other => throw new SugarParseException($"未知の Argument Direction: {other}"),
        },
        ParseValueRank(e),
        (string?)e.Attribute("Description"));

    private static DriverMappingDeclaration ParseDriverMapping(XElement e) => new()
    {
        DeviceId = (string)e.Attribute("DeviceId")!,
        RegisterType = (string?)e.Attribute("RegisterType"),
        Address = (string?)e.Attribute("Address"),
        DataType = (string?)e.Attribute("DataType"),
        Scale = (double?)e.Attribute("Scale") ?? 1.0,
        Offset = (double?)e.Attribute("Offset") ?? 0.0,
        Unit = (string?)e.Attribute("Unit"),
        Deadband = (double?)e.Attribute("Deadband"),
        Layout = (string?)e.Attribute("Layout"),
        Decode = (string?)e.Attribute("Decode"),
        ByteOrder = (string?)e.Attribute("ByteOrder"),
        Packing = (string?)e.Attribute("Packing"),
        ElementStride = (uint?)e.Attribute("ElementStride"),
        CountAddress = (string?)e.Attribute("CountAddress"),
        WriteTarget = (string?)e.Attribute("WriteTarget"),
        WriteValue = (string?)e.Attribute("WriteValue"),
    };

    private static RangeDeclaration ParseRange(XElement e) =>
        new((double)e.Attribute("Low")!, (double)e.Attribute("High")!);

    private PublishDeclaration ParsePublish(XElement e) => new()
    {
        Connector = (string)e.Attribute("Connector")!,
        Topic = (string?)e.Attribute("Topic"),
        Format = (string?)e.Attribute("Format") ?? "Json",
        Content = (string?)e.Attribute("Content") ?? "ValueQuality",
        Trigger = (string?)e.Attribute("Trigger") ?? "OnChange",
        IntervalMs = (uint?)e.Attribute("IntervalMs"),
        Batch = (bool?)e.Attribute("Batch") ?? false,
        BatchMaxCount = (uint?)e.Attribute("BatchMaxCount") ?? 100,
        BatchMaxMs = (uint?)e.Attribute("BatchMaxMs") ?? 1000,
        Enabled = (bool?)e.Attribute("Enabled") ?? true,
        Fields = e.Elements("Field").Select(f => new PublishFieldDeclaration(
            (string)f.Attribute("Source")!,
            (string?)f.Attribute("Name"),
            (string?)f.Attribute("Value"),
            (string?)f.Attribute("Format"))).ToList(),
    };

    private TransformPipelineDeclaration ParseTransform(XElement e) => new(
        ParseDirection((string)e.Attribute("Direction")!),
        e.Elements().Select(ParseStage).ToList())
    {
        Enabled = (bool?)e.Attribute("Enabled") ?? true,
    };

    private static TransformDirection ParseDirection(string s) => s switch
    {
        "Inbound" => TransformDirection.Inbound,
        "Outbound" => TransformDirection.Outbound,
        "Both" => TransformDirection.Both,
        _ => throw new SugarParseException($"未知の Direction: {s}"),
    };

    private static TransformStageDeclaration ParseStage(XElement e)
    {
        var enabled = (bool?)e.Attribute("Enabled") ?? true;
        var stage = e.Name.LocalName switch
        {
            "Scale" => (TransformStageDeclaration)new ScaleStageDeclaration((double)e.Attribute("Factor")!),
            "Offset" => new OffsetStageDeclaration((double)e.Attribute("Value")!),
            "Linear" => new LinearStageDeclaration(
                (double)e.Attribute("InLow")!, (double)e.Attribute("InHigh")!,
                (double)e.Attribute("OutLow")!, (double)e.Attribute("OutHigh")!),
            "Round" => new RoundStageDeclaration(
                (uint?)e.Attribute("Decimals") ?? 0, ParseRoundMode((string?)e.Attribute("Mode") ?? "HalfUp")),
            "Clamp" => new ClampStageDeclaration(
                (double?)e.Attribute("Low"), (double?)e.Attribute("High"),
                ParseClampViolation((string?)e.Attribute("OnViolation") ?? "Clamp")),
            "Deadband" => new DeadbandStageDeclaration((double?)e.Attribute("Abs"), (double?)e.Attribute("Percent")),
            "BitUnpack" => new BitUnpackStageDeclaration(
                (uint?)e.Attribute("Bit"), (ulong?)e.Attribute("Mask"), (uint?)e.Attribute("Shift") ?? 0),
            "BcdDecode" => new BcdDecodeStageDeclaration((uint)e.Attribute("Digits")!),
            "BcdEncode" => new BcdEncodeStageDeclaration((uint)e.Attribute("Digits")!),
            "Swap" => new SwapStageDeclaration(
                (bool?)e.Attribute("Words") ?? false, (bool?)e.Attribute("Bytes") ?? false, (bool?)e.Attribute("Nibbles") ?? false),
            "Abs" => new AbsStageDeclaration(),
            "Negate" => new NegateStageDeclaration(),
            "Sqrt" => new SqrtStageDeclaration(),
            "Log" => new LogStageDeclaration(),
            "UnitConvert" => new UnitConvertStageDeclaration((string)e.Attribute("From")!, (string)e.Attribute("To")!),
            "EnumMap" => new EnumMapStageDeclaration(ParseMapEntries(e), (string?)e.Attribute("Default"), (bool?)e.Attribute("IgnoreCase") ?? false),
            "Trim" => new TrimStageDeclaration((string?)e.Attribute("Chars")),
            "Replace" => new ReplaceStageDeclaration(
                (string)e.Attribute("Pattern")!, (string?)e.Attribute("With") ?? "",
                (bool?)e.Attribute("Regex") ?? false, (bool?)e.Attribute("IgnoreCase") ?? false,
                (int?)e.Attribute("Count") ?? -1),
            "RegexExtract" => new RegexExtractStageDeclaration(
                (string)e.Attribute("Pattern")!, (int?)e.Attribute("Group") ?? 1,
                ParseNoMatch((string?)e.Attribute("OnNoMatch") ?? "Keep")),
            "Case" => new CaseStageDeclaration(ParseCaseMode((string)e.Attribute("Mode")!)),
            "Pad" => new PadStageDeclaration(
                (uint)e.Attribute("Length")!, (string?)e.Attribute("Char") ?? " ",
                ParsePadSide((string?)e.Attribute("Side") ?? "Left")),
            "Substring" => new SubstringStageDeclaration((int)e.Attribute("Start")!, (int?)e.Attribute("Length") ?? -1),
            "Split" => new SplitStageDeclaration((string)e.Attribute("Separator")!, (int?)e.Attribute("Index") ?? -1),
            "Join" => new JoinStageDeclaration((string?)e.Attribute("Separator") ?? ""),
            "Map" => new MapStageDeclaration(ParseMapEntries(e), (string?)e.Attribute("Default"), (bool?)e.Attribute("IgnoreCase") ?? false),
            "Normalize" => new NormalizeStageDeclaration(ParseNormalizeForm((string?)e.Attribute("Form") ?? "NFC")),
            "Unescape" => new UnescapeStageDeclaration(ParseUnescapeFormat((string)e.Attribute("Format")!)),
            "Truncate" => new TruncateStageDeclaration((uint)e.Attribute("MaxLength")!, (string?)e.Attribute("Ellipsis")),
            "Cast" => new CastStageDeclaration((string)e.Attribute("To")!, ParseCastRounding((string?)e.Attribute("Rounding") ?? "HalfToEven")),
            "QualityOverride" => new QualityOverrideStageDeclaration((string)e.Attribute("When")!, (string)e.Attribute("Quality")!),
            "TimestampShift" => new TimestampShiftStageDeclaration((long)e.Attribute("OffsetMs")!),
            "Filter" => new FilterStageDeclaration((string)e.Attribute("When")!),
            "Hold" => new HoldStageDeclaration((string)e.Attribute("When")!),
            "Aggregate" => new AggregateStageDeclaration(
                ParseAggregateFunction((string)e.Attribute("Function")!), (ulong)e.Attribute("WindowMs")!),
            "Script" => new ScriptStageDeclaration((string?)e.Attribute("Source"), e.Value, (uint?)e.Attribute("LimitStatements") ?? 10000),
            _ => throw new SugarParseException($"未知のステージ {e.Name.LocalName}"),
        };

        return stage with { Enabled = enabled };
    }

    private static List<MapEntry> ParseMapEntries(XElement e) =>
        e.Elements("Entry").Select(x => new MapEntry((string)x.Attribute("From")!, (string)x.Attribute("To")!)).ToList();

    private static RoundMode ParseRoundMode(string s) => Enum.Parse<RoundMode>(s);
    private static ClampViolationMode ParseClampViolation(string s) => Enum.Parse<ClampViolationMode>(s);
    private static RegexNoMatchMode ParseNoMatch(string s) => Enum.Parse<RegexNoMatchMode>(s);
    private static CaseMode ParseCaseMode(string s) => Enum.Parse<CaseMode>(s);
    private static PadSide ParsePadSide(string s) => Enum.Parse<PadSide>(s);
    private static NormalizeForm ParseNormalizeForm(string s) => Enum.Parse<NormalizeForm>(s);
    private static UnescapeFormat ParseUnescapeFormat(string s) => Enum.Parse<UnescapeFormat>(s);
    private static CastRounding ParseCastRounding(string s) => Enum.Parse<CastRounding>(s);
    private static AggregateFunction ParseAggregateFunction(string s) => Enum.Parse<AggregateFunction>(s);

    private static int ParseValueRank(XElement e)
    {
        var raw = (string?)e.Attribute("ValueRank");
        if (raw is null)
        {
            return 0;
        }

        return raw.Equals("Scalar", StringComparison.OrdinalIgnoreCase) ? 0 : int.Parse(raw, CultureInfo.InvariantCulture);
    }

    private static uint[]? ParseArrayDimensions(XElement e)
    {
        var raw = (string?)e.Attribute("ArrayDimensions");
        return raw is null
            ? null
            : raw.Split(',').Select(p => (uint)int.Parse(p, CultureInfo.InvariantCulture)).ToArray();
    }
}

/// <summary>
/// 糖衣パースエラー。
/// </summary>
public sealed class SugarParseException : AddressSpaceException
{
    /// <summary>インスタンスを作る。</summary>
    /// <param name="message">エラーメッセージ。</param>
    public SugarParseException(string message) : base(message) { }
}
