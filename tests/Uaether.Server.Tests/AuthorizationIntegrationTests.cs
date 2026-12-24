using Opc.Ua;
using Opc.Ua.Client;
using Uaether.Security;
using UaPermissionType = Uaether.Security.PermissionType;

namespace Uaether.Server.Tests;

/// <summary>
/// 権限モデル（Authorization）の統合テスト（→ DESIGN.md §9.2 / Issue #32）。
/// 匿名セッションのロールに応じて Write / Method が許可・拒否されることを、
/// 本物の OPC UA クライアント経由で検証する。
/// </summary>
public sealed class AuthorizationIntegrationTests
{
    /// <summary>
    /// 書き込み可能な Variable（Outbound 変換つき、→ 承認済みなら Good になる）と、
    /// WriteValue を持つ Method（方式 A、→ IWritableDriver で実行できる）を公開するアドレス空間。
    /// </summary>
    private const string AuthzXml = """
        <uaether:AddressSpace xmlns:uaether="urn:uaether:extensions" SchemaVersion="1.0">
          <uaether:Namespaces>
            <uaether:Namespace Index="1" Uri="urn:uaether:test" />
          </uaether:Namespaces>
          <uaether:Nodes>
            <uaether:Node NodeId="ns=1;i=5000" BrowseName="1:Tag" NodeClass="Variable"
                          DataType="Double" AccessLevel="CurrentRead|CurrentWrite">
              <uaether:DriverMapping DeviceId="test" Address="Tag" DataType="Double" />
              <uaether:Transform Direction="Outbound">
                <Scale Factor="1" />
              </uaether:Transform>
            </uaether:Node>
            <uaether:Node NodeId="ns=1;i=6000" BrowseName="1:Machine" NodeClass="Object">
              <uaether:DeviceRef DeviceId="test" />
            </uaether:Node>
            <uaether:Node NodeId="ns=1;i=6100" BrowseName="1:Start" DisplayName="Start"
                          NodeClass="Method" ParentNodeId="ns=1;i=6000">
              <uaether:DriverMapping DeviceId="test" WriteTarget="RunState" WriteValue="RUNNING" DataType="String" />
              <uaether:Operation />
            </uaether:Node>
          </uaether:Nodes>
        </uaether:AddressSpace>
        """;

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Write_AtAnonymousReadOnly_RejectedWithBadUserAccessDenied()
    {
        var authorization = CreateAuthorization(UaPermissionType.Read);
        var driver = new TestDriver("test", TimeSpan.FromMilliseconds(10));
        await using var host = new UaServerTestHost(AuthzXml, driver, "Test", authorization: authorization);
        await host.InitializeAsync();
        using var session = await host.CreateSessionAsync("authz-write-denied");
        var ns = (ushort)session.NamespaceUris.GetIndex("urn:uaether:test");

        var writeValue = new WriteValue
        {
            NodeId = new NodeId(5000, ns),
            AttributeId = Attributes.Value,
            Value = new DataValue(42.0),
        };
        session.Write(null, [writeValue], out var writeResults, out _);

        Assert.Single(writeResults);
        Assert.Equal(StatusCodes.BadUserAccessDenied, writeResults[0].Code);
        Assert.Equal(0, driver.WriteCount);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Method_AtAnonymousReadOnly_RejectedWithBadUserAccessDenied()
    {
        var authorization = CreateAuthorization(UaPermissionType.Read);
        var driver = new TestDriver("test", TimeSpan.FromMilliseconds(10));
        await using var host = new UaServerTestHost(AuthzXml, driver, "Test", authorization: authorization);
        await host.InitializeAsync();
        using var session = await host.CreateSessionAsync("authz-call-denied");
        var ns = (ushort)session.NamespaceUris.GetIndex("urn:uaether:test");

        var requests = new CallMethodRequestCollection
        {
            new CallMethodRequest
            {
                ObjectId = new NodeId(6000, ns),
                MethodId = new NodeId(6100, ns),
                InputArguments = [],
            },
        };
        var response = await session.CallAsync(null, requests, CancellationToken.None);

        Assert.Equal(StatusCodes.BadUserAccessDenied, response.Results[0].StatusCode.Code);
        Assert.Equal(0, driver.WriteCount);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Write_AtAnonymousReadWrite_Allowed()
    {
        var authorization = CreateAuthorization(UaPermissionType.Read, UaPermissionType.Write, UaPermissionType.Call);
        var driver = new TestDriver("test", TimeSpan.FromMilliseconds(10));
        await using var host = new UaServerTestHost(AuthzXml, driver, "Test", authorization: authorization);
        await host.InitializeAsync();
        using var session = await host.CreateSessionAsync("authz-write-allowed");
        var ns = (ushort)session.NamespaceUris.GetIndex("urn:uaether:test");

        var writeValue = new WriteValue
        {
            NodeId = new NodeId(5000, ns),
            AttributeId = Attributes.Value,
            Value = new DataValue(42.0),
        };
        session.Write(null, [writeValue], out var writeResults, out _);

        Assert.Single(writeResults);
        Assert.True(Opc.Ua.StatusCode.IsGood(writeResults[0]), $"書き込み失敗: {writeResults[0]}");
        Assert.Equal(1, driver.WriteCount);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Method_AtAnonymousReadWrite_Allowed()
    {
        var authorization = CreateAuthorization(UaPermissionType.Read, UaPermissionType.Write, UaPermissionType.Call);
        var driver = new TestDriver("test", TimeSpan.FromMilliseconds(10));
        await using var host = new UaServerTestHost(AuthzXml, driver, "Test", authorization: authorization);
        await host.InitializeAsync();
        using var session = await host.CreateSessionAsync("authz-call-allowed");
        var ns = (ushort)session.NamespaceUris.GetIndex("urn:uaether:test");

        var requests = new CallMethodRequestCollection
        {
            new CallMethodRequest
            {
                ObjectId = new NodeId(6000, ns),
                MethodId = new NodeId(6100, ns),
                InputArguments = [],
            },
        };
        var response = await session.CallAsync(null, requests, CancellationToken.None);

        Assert.True(
            StatusCode.IsGood(response.Results[0].StatusCode),
            $"メソッド呼び出し失敗: {response.Results[0].StatusCode}");
        Assert.Equal(1, driver.WriteCount);
    }

    /// <summary>
    /// 匿名ロールに指定権限のみを付与した認可サービスを作る。
    /// 匿名セッション（null / "Anonymous"）は anonymous ロールにフォールバックする（→ §9.2）。
    /// </summary>
    private static InMemoryAuthorizationService CreateAuthorization(params UaPermissionType[] anonymousPermissions)
        => new([], [new Role { Id = "anonymous", Permissions = new HashSet<UaPermissionType>(anonymousPermissions) }]);
}
