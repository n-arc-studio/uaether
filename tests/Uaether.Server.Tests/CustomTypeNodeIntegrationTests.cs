using Opc.Ua;
using Opc.Ua.Client;
using Uaether.AddressSpace;
using Uaether.Core;
using NodeClass = Opc.Ua.NodeClass;
using NodeId = Opc.Ua.NodeId;
using DataValue = Opc.Ua.DataValue;

namespace Uaether.Server.Tests;

/// <summary>
/// カスタム Structure / Enumeration の実体 NodeId・Default Binary エンコーディングノードの
/// 統合テスト（→ Issue #4）。インプロセスの OPC UA サーバーに本物のクライアントを接続し、
/// BaseDataType / Enumeration ツリーからの閲覧、HasEncoding、DataTypeDefinition 属性、
/// 構造体値（ExtensionObject）の読み書き往復を検証する。
/// </summary>
public sealed class CustomTypeNodeIntegrationTests
{
    private const string TypesXml = """
        <uaether:AddressSpace xmlns:uaether="urn:uaether:extensions" SchemaVersion="1.0">
          <uaether:Namespaces>
            <uaether:Namespace Index="1" Uri="urn:uaether:test" />
          </uaether:Namespaces>
          <uaether:Types>
            <uaether:StructureType Name="MotorStatus">
              <uaether:Field Name="Rpm" DataType="Int32" />
              <uaether:Field Name="Temp" DataType="Double" />
            </uaether:StructureType>
            <uaether:EnumType Name="Mode">
              <uaether:EnumField Name="Off" Value="0" />
              <uaether:EnumField Name="On" Value="1" DisplayName="運転" />
            </uaether:EnumType>
          </uaether:Types>
          <uaether:Nodes>
            <uaether:Node NodeId="ns=1;i=5000" BrowseName="1:Motor" NodeClass="Variable"
                          DataType="MotorStatus" AccessLevel="CurrentRead|CurrentWrite">
              <uaether:DriverMapping DeviceId="test" Address="Motor" DataType="ByteString" Decode="MotorStatus" />
            </uaether:Node>
          </uaether:Nodes>
        </uaether:AddressSpace>
        """;

    private static AddressSpaceModel BuildModel() =>
        SugarNormalizer.Normalize(new SugarParser().Parse(TypesXml), new NodeIdMap());

    private static async Task<(UaServerTestHost Host, Session Session, ushort Ns, TestDriver Driver)> StartAsync(string sessionName)
    {
        var driver = new TestDriver("test", TimeSpan.FromMilliseconds(10));
        var host = new UaServerTestHost(TypesXml, driver, "Test");
        await host.InitializeAsync().ConfigureAwait(false);
        var session = await host.CreateSessionAsync(sessionName).ConfigureAwait(false);
        var ns = (ushort)session.NamespaceUris.GetIndex("urn:uaether:test");
        Assert.True(ns > 0, "urn:uaether:test がサーバーの名前空間に登録されていません");
        return (host, session, ns, driver);
    }

    private static async Task<List<ReferenceDescription>> BrowseAsync(
        Session session,
        NodeId nodeId,
        NodeId? referenceTypeId,
        uint nodeClassMask)
    {
        var browser = new Browser(session)
        {
            BrowseDirection = BrowseDirection.Forward,
            IncludeSubtypes = true,
            NodeClassMask = nodeClassMask,
        };
        if (referenceTypeId is not null)
        {
            browser.ReferenceTypeId = referenceTypeId;
        }
        var result = await browser.BrowseAsync(nodeId).ConfigureAwait(false);
        return [.. result];
    }

    private static StructureValue CreateMotorStatus(int rpm, double temp)
    {
        var value = new StructureValue(["Rpm", "Temp"]);
        value["Rpm"] = rpm;
        value["Temp"] = temp;
        return value;
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Browse_BaseDataType_FindsCustomStructureType()
    {
        var (host, session, _, _) = await StartAsync("browse-structure");
        await using var _h = host;
        using var _s = session;

        var refs = await BrowseAsync(session, new NodeId(DataTypeIds.Structure), ReferenceTypeIds.HasSubtype, (uint)NodeClass.DataType);

        Assert.Contains("MotorStatus", refs.Select(r => r.BrowseName.Name));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Browse_Enumeration_FindsCustomEnumType()
    {
        var (host, session, _, _) = await StartAsync("browse-enum");
        await using var _h = host;
        using var _s = session;

        var refs = await BrowseAsync(session, new NodeId(DataTypeIds.Enumeration), ReferenceTypeIds.HasSubtype, (uint)NodeClass.DataType);

        Assert.Contains("Mode", refs.Select(r => r.BrowseName.Name));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Browse_StructureTypeNode_FindsDefaultBinaryEncoding()
    {
        var (host, session, ns, _) = await StartAsync("browse-encoding");
        await using var _h = host;
        using var _s = session;

        var typeId = new NodeId(UaetherTypeNodeIds.TypeIdString("MotorStatus"), ns);
        // HasEncoding 参照は NodeClassMask / ReferenceTypeId フィルタで除外されるため、
        // フィルタなしで Browse し、参照型と NodeClass をクライアント側で検証する
        var refs = await BrowseAsync(session, typeId, referenceTypeId: null, 0);

        var encoding = Assert.Single(refs, r =>
            r.BrowseName.Name == UaetherTypeNodeIds.DefaultBinaryBrowseName &&
            r.ReferenceTypeId == new NodeId(ReferenceTypeIds.HasEncoding));
        Assert.Equal(NodeClass.Variable, encoding.NodeClass);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ReadNode_StructureTypeNode_ExposesStructureDefinition()
    {
        var (host, session, ns, _) = await StartAsync("read-structdef");
        await using var _h = host;
        using var _s = session;

        var typeId = new NodeId(UaetherTypeNodeIds.TypeIdString("MotorStatus"), ns);
        var node = await session.ReadNodeAsync(typeId);

        var dataTypeNode = Assert.IsType<DataTypeNode>(node);
        Assert.NotNull(dataTypeNode.DataTypeDefinition);

        // クライアント側で ExtensionObject Body は StructureDefinition にデコード済み
        var definition = Assert.IsType<StructureDefinition>(dataTypeNode.DataTypeDefinition!.Body);
        Assert.Equal(2, definition.Fields.Count);
        Assert.Equal("Rpm", definition.Fields[0].Name);
        Assert.Equal(new NodeId(DataTypeIds.Int32), definition.Fields[0].DataType);
        Assert.Equal("Temp", definition.Fields[1].Name);
        Assert.Equal(new NodeId(DataTypeIds.Double), definition.Fields[1].DataType);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ReadNode_EnumTypeNode_ExposesEnumDefinition()
    {
        var (host, session, ns, _) = await StartAsync("read-enumdef");
        await using var _h = host;
        using var _s = session;

        var typeId = new NodeId(UaetherTypeNodeIds.TypeIdString("Mode"), ns);
        var node = await session.ReadNodeAsync(typeId);

        var dataTypeNode = Assert.IsType<DataTypeNode>(node);
        Assert.NotNull(dataTypeNode.DataTypeDefinition);
        var definition = Assert.IsType<EnumDefinition>(dataTypeNode.DataTypeDefinition!.Body);
        Assert.Equal(2, definition.Fields.Count);
        Assert.Equal("Off", definition.Fields[0].Name);
        Assert.Equal(0, definition.Fields[0].Value);
        Assert.Equal("On", definition.Fields[1].Name);
        Assert.Equal(1, definition.Fields[1].Value);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ReadVariable_ReturnsExtensionObjectWithDefaultBinaryTypeId()
    {
        var (host, session, ns, driver) = await StartAsync("read-structure-value");
        await using var _h = host;
        using var _s = session;

        var model = BuildModel();
        var codec = StructureValueCodec.TryCreate(model, "MotorStatus", byteOrder: null, packing: null);
        Assert.NotNull(codec);
        driver.Push("Motor", codec!.Encode(CreateMotorStatus(1500, 72.5)));

        var raw = await session.ReadValueAsync(new NodeId(5000, ns));

        var extension = Assert.IsType<ExtensionObject>(raw is DataValue dataValue ? dataValue.Value : raw);
        // サーバーは NamespaceUri 形式（nsu=）で返すため、識別子と URI で照合する
        Assert.Equal(
            UaetherTypeNodeIds.EncodingIdString("MotorStatus", UaetherTypeNodeIds.DefaultBinaryBrowseName),
            extension.TypeId.Identifier);
        Assert.Equal("urn:uaether:test", extension.TypeId.NamespaceUri);
        var body = Assert.IsType<byte[]>(extension.Body);
        var decoded = StructureUaCodec.Decode(model, "MotorStatus", body, session.MessageContext!);
        Assert.Equal(1500, decoded["Rpm"]);
        Assert.Equal(72.5, decoded["Temp"]);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task WriteVariable_ExtensionObject_RoundTripsThroughDriver()
    {
        var driver = new TestDriver("test", TimeSpan.FromMilliseconds(10));
        var host = new UaServerTestHost(TypesXml, driver, "Test");
        await host.InitializeAsync();
        await using var _h = host;
        using var session = await host.CreateSessionAsync("write-structure-value");
        var ns = (ushort)session.NamespaceUris.GetIndex("urn:uaether:test");

        var model = BuildModel();
        var expected = CreateMotorStatus(3000, 88.25);
        var extension = StructureUaCodec.ToExtensionObject(model, "MotorStatus", expected, session.MessageContext!, ns);

        var nodeId = new NodeId(5000, ns);
        var writeValue = new WriteValue
        {
            NodeId = nodeId,
            AttributeId = Attributes.Value,
            Value = new DataValue(extension),
        };
        session.Write(null, [writeValue], out var writeResults, out _);
        Assert.Single(writeResults);
        Assert.True(Opc.Ua.StatusCode.IsGood(writeResults[0]), $"書き込み失敗: {writeResults[0]}");

        // サーバーは書き込み値をキャッシュするので、読み戻して往復を検証する
        var raw = await session.ReadValueAsync(nodeId);
        var readBack = Assert.IsType<ExtensionObject>(raw is DataValue dataValue ? dataValue.Value : raw);
        var body = Assert.IsType<byte[]>(readBack.Body);
        var decoded = StructureUaCodec.Decode(model, "MotorStatus", body, session.MessageContext!);
        Assert.Equal(3000, decoded["Rpm"]);
        Assert.Equal(88.25, decoded["Temp"]);
    }
}
