using Opc.Ua;
using Opc.Ua.Client;

namespace Uaether.Server.Tests;

/// <summary>
/// ObjectType / VariableType / ReferenceType の NodeEntry を OPC UA で公開する統合テスト（→ Issue #1）。
/// インプロセスの OPC UA サーバーに本物のクライアントを接続し、Types ツリーへの HasSubtype 接続と
/// IsAbstract / InverseName / Symmetric の反映を検証する。
/// </summary>
public sealed class TypeNodeIntegrationTests
{
    private const string TypeNodesXml = """
        <uaether:AddressSpace xmlns:uaether="urn:uaether:extensions" SchemaVersion="1.0">
          <uaether:Namespaces>
            <uaether:Namespace Index="1" Uri="urn:uaether:test" />
          </uaether:Namespaces>
          <uaether:Nodes>
            <uaether:Node NodeId="ns=1;i=5000" BrowseName="1:PumpType" NodeClass="ObjectType" DisplayName="Pump Type" />
            <uaether:Node NodeId="ns=1;i=5001" BrowseName="1:MachineBaseType" NodeClass="ObjectType" IsAbstract="true" />
            <uaether:Node NodeId="ns=1;i=5002" BrowseName="1:DerivedMachineType" NodeClass="ObjectType" ParentNodeId="ns=1;i=5001" />
            <uaether:Node NodeId="ns=1;i=5003" BrowseName="1:TemperatureType" NodeClass="VariableType" DataType="Double" />
            <uaether:Node NodeId="ns=1;i=5004" BrowseName="1:HasDriverMapping" NodeClass="ReferenceType" InverseName="MappedToDriverMapping" />
            <uaether:Node NodeId="ns=1;i=5010" BrowseName="1:Plant" NodeClass="Object" />
          </uaether:Nodes>
        </uaether:AddressSpace>
        """;

    private static async Task<(UaServerTestHost Host, Session Session, ushort Ns)> StartAsync(string sessionName)
    {
        var driver = new TestDriver("test", TimeSpan.FromMilliseconds(10));
        var host = new UaServerTestHost(TypeNodesXml, driver, "Test");
        await host.InitializeAsync().ConfigureAwait(false);
        var session = await host.CreateSessionAsync(sessionName).ConfigureAwait(false);
        var ns = (ushort)session.NamespaceUris.GetIndex("urn:uaether:test");
        Assert.True(ns > 0, "urn:uaether:test がサーバーの名前空間に登録されていません");
        return (host, session, ns);
    }

    private static async Task<List<ReferenceDescription>> BrowseSubtypesAsync(Session session, NodeId nodeId, uint nodeClassMask)
    {
        var browser = new Browser(session)
        {
            BrowseDirection = BrowseDirection.Forward,
            ReferenceTypeId = new NodeId(ReferenceTypeIds.HasSubtype),
            IncludeSubtypes = false,
            NodeClassMask = nodeClassMask,
        };
        var result = await browser.BrowseAsync(nodeId).ConfigureAwait(false);
        return [.. result];
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Browse_BaseObjectType_FindsCustomObjectTypes()
    {
        var (host, session, _) = await StartAsync("browse-objecttype");
        await using var _h = host;
        using var _s = session;

        var refs = await BrowseSubtypesAsync(session, new NodeId(ObjectTypeIds.BaseObjectType), (uint)NodeClass.ObjectType);

        Assert.Contains("PumpType", refs.Select(r => r.BrowseName.Name));
        Assert.Contains("MachineBaseType", refs.Select(r => r.BrowseName.Name));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Browse_AbstractObjectType_FindsDerivedSubtype()
    {
        var (host, session, ns) = await StartAsync("browse-chain");
        await using var _h = host;
        using var _s = session;

        var refs = await BrowseSubtypesAsync(session, new NodeId(5001, ns), (uint)NodeClass.ObjectType);

        Assert.Contains("DerivedMachineType", refs.Select(r => r.BrowseName.Name));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Browse_BaseVariableType_FindsCustomVariableType()
    {
        var (host, session, _) = await StartAsync("browse-variabletype");
        await using var _h = host;
        using var _s = session;

        // 既定スーパータイプは BaseVariableType（i=62）。IncludeSubtypes で BaseDataVariableType 経由も拾う
        var browser = new Browser(session)
        {
            BrowseDirection = BrowseDirection.Forward,
            ReferenceTypeId = new NodeId(ReferenceTypeIds.HasSubtype),
            IncludeSubtypes = true,
            NodeClassMask = (uint)NodeClass.VariableType,
        };
        var result = await browser.BrowseAsync(new NodeId(VariableTypeIds.BaseVariableType));

        Assert.Contains("TemperatureType", result.Select(r => r.BrowseName.Name));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Browse_ReferenceTypeRoot_FindsCustomReferenceType()
    {
        var (host, session, _) = await StartAsync("browse-referencetype");
        await using var _h = host;
        using var _s = session;

        var refs = await BrowseSubtypesAsync(session, new NodeId(31), (uint)NodeClass.ReferenceType);

        Assert.Contains("HasDriverMapping", refs.Select(r => r.BrowseName.Name));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ReadNode_TypeNodes_ExposeTypeAttributes()
    {
        var (host, session, ns) = await StartAsync("read-attributes");
        await using var _h = host;
        using var _s = session;

        var pump = await session.ReadNodeAsync(new NodeId(5000, ns));
        var machineBase = await session.ReadNodeAsync(new NodeId(5001, ns));
        var hasMapping = await session.ReadNodeAsync(new NodeId(5004, ns));

        Assert.False(((ObjectTypeNode)pump).IsAbstract);
        Assert.True(((ObjectTypeNode)machineBase).IsAbstract);
        var referenceType = (ReferenceTypeNode)hasMapping;
        Assert.False(referenceType.Symmetric);
        Assert.Equal("MappedToDriverMapping", referenceType.InverseName?.Text);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Browse_ObjectsFolder_StillContainsInstanceNodes()
    {
        var (host, session, _) = await StartAsync("browse-regression");
        await using var _h = host;
        using var _s = session;

        var browser = new Browser(session)
        {
            BrowseDirection = BrowseDirection.Forward,
            ReferenceTypeId = new NodeId(ReferenceTypeIds.Organizes),
            IncludeSubtypes = false,
            NodeClassMask = (uint)NodeClass.Object,
        };
        var result = await browser.BrowseAsync(new NodeId(ObjectIds.ObjectsFolder));

        Assert.Contains("Plant", result.Select(r => r.BrowseName.Name));
    }
}
