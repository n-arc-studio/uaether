using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Uaether.Host.Web;

namespace Uaether.Host.Tests;

/// <summary>
/// <see cref="BackendPushBridge"/> の中継テスト（→ Issue #54 完了条件「SignalR プッシュの統合テスト」）。
/// バックエンドのイベントが SignalR のメソッド名・ペイロードへ正しく変換されて流れることを検証する。
/// </summary>
public sealed class WebPushBridgeTests : IAsyncLifetime, IAsyncDisposable
{
    private UaetherBackend _backend = null!;
    private readonly FakeSignalR _signalR = new();

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Uaether:Server:BaseAddresses:0"] = $"opc.tcp://localhost:{FreePort()}/uaether-test",
                ["Uaether:Server:PkiRootPath"] = Path.Combine(Path.GetTempPath(), "uaether-host-tests", $"pki-{Guid.NewGuid():N}"),
                ["Uaether:Devices:0:DeviceId"] = "demo",
                ["Uaether:Devices:0:Protocol"] = "Virtual",
                ["Uaether:Devices:0:DisplayName"] = "Demo simulator",
            })
            .Build();
        _backend = new UaetherBackend(configuration, new NullLoggerFactory());
        await _backend.StartAsync(CancellationToken.None);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync() => await _backend.DisposeAsync();

    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task ValuesChanged_ForwardsAsValuesChangedPayload()
    {
        using var bridge = new BackendPushBridge(_backend, _signalR, new NullLogger<BackendPushBridge>());

        // Virtual デバイスがサンプリングするので ValuesChanged が飛んでくる
        var sent = await WaitMethodAsync("ValuesChanged", TimeSpan.FromSeconds(10));
        Assert.Null(sent.Group);
        var evt = Assert.IsType<ApiContracts.ValuesChangedEvent>(sent.Payload);
        Assert.NotEmpty(evt.Values);
        Assert.All(evt.Values, v => Assert.False(string.IsNullOrWhiteSpace(v.NodeId)));
    }

    [Fact]
    public async Task AddressSpaceChange_ForwardsRevisionAndDevices()
    {
        using var bridge = new BackendPushBridge(_backend, _signalR, new NullLogger<BackendPushBridge>());

        var csv = "name,data_type\nWebPushTag,Double\n";
        var import = await _backend.ImportCsvCoreAsync(csv, new Dictionary<string, string>(), dryRun: false, CancellationToken.None);
        Assert.DoesNotContain(import.Diagnostics, d => d.Severity == Uaether.AddressSpace.DiagnosticSeverity.Error);

        var revisionEvent = await WaitMethodAsync("AddressSpaceChanged", TimeSpan.FromSeconds(10));
        Assert.Equal(UaetherHub.AddressSpaceGroup, revisionEvent.Group);
        Assert.Equal(import.Revision, Assert.IsType<ApiContracts.AddressSpaceChangedEvent>(revisionEvent.Payload).Revision);

        var devicesEvent = await WaitMethodAsync("DevicesChanged", TimeSpan.FromSeconds(5));
        Assert.Equal(UaetherHub.DevicesGroup, devicesEvent.Group);
        var devices = Assert.IsType<ApiContracts.DevicesChangedEvent>(devicesEvent.Payload).Devices;
        Assert.Contains(devices, d => d.DeviceId == "demo");
    }

    [Fact]
    public async Task Dispose_UnsubscribesFromBackend()
    {
        var bridge = new BackendPushBridge(_backend, _signalR, new NullLogger<BackendPushBridge>());
        await WaitMethodAsync("ValuesChanged", TimeSpan.FromSeconds(10));
        bridge.Dispose();

        var countBefore = _signalR.Sent.Count;
        await Task.Delay(1500); // Virtual の tick 数回ぶん
        Assert.Equal(countBefore, _signalR.Sent.Count);
    }

    private async Task<FakeSignalR.SentMessage> WaitMethodAsync(string method, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var found = _signalR.Find(method);
            if (found is { } msg)
            {
                return msg;
            }

            await Task.Delay(100);
        }

        Assert.Fail($"{method} のプッシュが {timeout.TotalSeconds} 秒以内に流れてきませんでした（受信: {_signalR.MethodsSummary()}）。");
        throw new InvalidOperationException("unreachable");
    }

    private static int FreePort()
    {
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    /// <summary>IHubContext の手書き fake（モックフレームワークはライセンス台帳を増やさないため使わない）。</summary>
    private sealed class FakeSignalR : IHubContext<UaetherHub>
    {
        internal readonly record struct SentMessage(string Method, object Payload, string? Group);

        internal readonly List<SentMessage> Sent = [];

        internal SentMessage? Find(string method)
        {
            lock (Sent)
            {
                // LastOrDefault は構造体だと不一致時も HasValue の default が返るため自前ループ
                for (var i = Sent.Count - 1; i >= 0; i--)
                {
                    if (Sent[i].Method == method)
                    {
                        return Sent[i];
                    }
                }
            }

            return null;
        }

        internal string MethodsSummary()
        {
            lock (Sent)
            {
                return Sent.Count == 0 ? "なし" : string.Join(",", Sent.Select(m => m.Method));
            }
        }

        private CapturingProxy Proxy(string? group) => new(this, group);

        IHubClients IHubContext<UaetherHub>.Clients => new HubClients(this);

        IGroupManager IHubContext<UaetherHub>.Groups => new GroupManager();

        private sealed class CapturingProxy(FakeSignalR owner, string? group) : ISingleClientProxy
        {
            Task IClientProxy.SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken)
            {
                lock (owner.Sent)
                {
                    owner.Sent.Add(new SentMessage(method, args[0]!, group));
                }

                return Task.CompletedTask;
            }

            Task<T> ISingleClientProxy.InvokeCoreAsync<T>(string method, object?[] args, CancellationToken cancellationToken)
                => Task.FromResult(default(T)!);
        }

        private sealed class HubClients(FakeSignalR owner) : IHubClients
        {
            IClientProxy IHubClients<IClientProxy>.All => owner.Proxy(null);
            IClientProxy IHubClients<IClientProxy>.AllExcept(IReadOnlyList<string> connectionIds) => owner.Proxy(null);
            ISingleClientProxy IHubClients.Client(string connectionId) => owner.Proxy(null);
            IClientProxy IHubClients<IClientProxy>.Client(string connectionId) => owner.Proxy(null);
            IClientProxy IHubClients<IClientProxy>.Clients(IReadOnlyList<string> connectionIds) => owner.Proxy(null);
            IClientProxy IHubClients<IClientProxy>.Group(string groupName) => owner.Proxy(groupName);
            IClientProxy IHubClients<IClientProxy>.Groups(IReadOnlyList<string> groupNames) => owner.Proxy("multi");
            IClientProxy IHubClients<IClientProxy>.GroupExcept(string groupName, IReadOnlyList<string> connectionIds) => owner.Proxy(groupName);
            IClientProxy IHubClients<IClientProxy>.User(string userId) => owner.Proxy(null);
            IClientProxy IHubClients<IClientProxy>.Users(IReadOnlyList<string> userIds) => owner.Proxy(null);
        }

        private sealed class GroupManager : IGroupManager
        {
            Task IGroupManager.AddToGroupAsync(string connectionId, string groupName, CancellationToken ct) => Task.CompletedTask;
            Task IGroupManager.RemoveFromGroupAsync(string connectionId, string groupName, CancellationToken ct) => Task.CompletedTask;
        }
    }
}
