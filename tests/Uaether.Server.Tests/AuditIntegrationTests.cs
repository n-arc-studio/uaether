using Microsoft.Data.Sqlite;
using Opc.Ua;
using Opc.Ua.Client;
using Uaether.Audit;

namespace Uaether.Server.Tests;

/// <summary>
/// OPC UA クライアント経由の Method 呼び出しに対する監査ログ統合テスト（→ Issue #3 / §8.4.7）。
/// 本物のクライアントがサーバーの Method を呼ぶと、uaether 監査ログに Call レコードが残ることを検証する。
/// </summary>
public sealed class AuditIntegrationTests
{
    private const string MethodXml = """
        <uaether:AddressSpace xmlns:uaether="urn:uaether:extensions" SchemaVersion="1.0">
          <uaether:Namespaces>
            <uaether:Namespace Index="1" Uri="urn:uaether:test" />
          </uaether:Namespaces>
          <uaether:Nodes>
            <uaether:Node NodeId="ns=1;i=5000" BrowseName="1:Machine" NodeClass="Object">
              <uaether:DeviceRef DeviceId="test" />
            </uaether:Node>
            <uaether:Node NodeId="ns=1;i=5100" BrowseName="1:Start" DisplayName="Start"
                          NodeClass="Method" ParentNodeId="ns=1;i=5000">
              <uaether:DriverMapping DeviceId="test" WriteTarget="RunState" WriteValue="RUNNING" DataType="String" />
              <uaether:Operation />
            </uaether:Node>
          </uaether:Nodes>
        </uaether:AddressSpace>
        """;

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ClientCallMethod_LogsAuditRecord()
    {
        var dbDirectory = Path.Combine(Path.GetTempPath(), "uaether-server-audit-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dbDirectory);
        var dbPath = Path.Combine(dbDirectory, "audit.db");

        var driver = new TestDriver("test", TimeSpan.FromMilliseconds(10));
        using var store = new SqliteAuditStore(dbPath);
        IAuditLogService auditLog = new AuditLogService(store);

        await using (var host = new UaServerTestHost(MethodXml, driver, "Test", auditLog: auditLog))
        {
            await host.InitializeAsync();
            using var session = await host.CreateSessionAsync("audit");
            var ns = (ushort)session.NamespaceUris.GetIndex("urn:uaether:test");
            Assert.True(ns > 0, "urn:uaether:test がサーバーの名前空間に登録されていません");

            var requests = new CallMethodRequestCollection
            {
                new CallMethodRequest
                {
                    ObjectId = new NodeId(5000, ns),
                    MethodId = new NodeId(5100, ns),
                    InputArguments = [],
                },
            };
            var response = await session.CallAsync(null, requests, CancellationToken.None);

            Assert.True(StatusCode.IsGood(response.Results[0].StatusCode), $"status={response.Results[0].StatusCode}");
        }

        var records = await store.QueryAsync(new AuditQuery { Action = AuditAction.Call });
        var record = Assert.Single(records);
        Assert.True(record.Success);
        Assert.Contains("5100", record.Target);
        Assert.Contains("Start", record.Target);

        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(dbDirectory, recursive: true);
        }
        catch (IOException)
        {
            // 一時ファイルの掃除に失敗してもテスト結果には影響しない
        }
    }
}
