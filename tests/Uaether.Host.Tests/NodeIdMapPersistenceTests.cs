using System.Net.Sockets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Uaether.AddressSpace;
using Uaether.Core;
using Uaether.Host;

namespace Uaether.Host.Tests;

/// <summary>
/// <see cref="UaetherBackend"/> の NodeIdMap 永続化テスト（→ Issue #5 / DESIGN.md §4.1.3）。
/// 「再起動シミュレーション」: 同一マッピングファイルを共有する 2 つのバックエンドで
/// 自動採番 NodeId が巻き戻らないことを検証する。
/// </summary>
public sealed class NodeIdMapPersistenceTests : IAsyncDisposable
{
    private static readonly System.Text.Json.JsonSerializerOptions MapJsonOptions = new()
    {
        PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
    };

    private readonly string _tempDir;
    private readonly string _mapPath;
    private UaetherBackend? _backend;

    /// <summary>コンストラクタ。</summary>
    public NodeIdMapPersistenceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "uaether-host-tests", $"nodeidmap-{Guid.NewGuid():N}");
        _mapPath = Path.Combine(_tempDir, "nodeidmap.json");
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_backend is not null)
        {
            await _backend.DisposeAsync();
        }

        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch (IOException)
        {
            // テストクリーンアップは失敗しても無視する
        }
    }

    [Fact]
    public async Task Restart_SameCsvTag_KeepsAllocatedNodeId()
    {
        const string Csv = """
            name,data_type
            PersistTag,Double
            """;

        // --- 1 回目: CSV インポートで採番して終了 ---
        _backend = await CreateBackendAsync();
        var first = await _backend.ImportCsvCoreAsync(Csv, new Dictionary<string, string>(), dryRun: false, CancellationToken.None);
        Assert.DoesNotContain(first.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        var firstId = FindByBrowseName(_backend.Model, "PersistTag")!.NodeId.ToString();
        Assert.True(File.Exists(_mapPath), "NodeIdMap ファイルが保存されていない");
        await _backend.DisposeAsync();
        _backend = null;

        // --- 2 回目: 同一マッピングファイルで「再起動」し、同一 CSV を再インポート ---
        _backend = await CreateBackendAsync();
        var second = await _backend.ImportCsvCoreAsync(Csv, new Dictionary<string, string>(), dryRun: false, CancellationToken.None);
        Assert.DoesNotContain(second.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        var secondId = FindByBrowseName(_backend.Model, "PersistTag")!.NodeId.ToString();

        // 台帳が復元されていれば同一 BrowsePath → 同一 NodeId（巻き戻り・重複採番しない）
        Assert.Equal(firstId, secondId);
    }

    [Fact]
    public async Task Restart_AllocatesFreshIds_AfterPersistedCounter()
    {
        // --- 1 回目: 1 タグ採番 ---
        _backend = await CreateBackendAsync();
        await _backend.ImportCsvCoreAsync("name,data_type\nFirstTag,Double\n", new Dictionary<string, string>(), dryRun: false, CancellationToken.None);
        await _backend.DisposeAsync();
        _backend = null;

        // --- 2 回目: 別タグは進んだカウンタから採番される ---
        _backend = await CreateBackendAsync();
        var result = await _backend.ImportCsvCoreAsync("name,data_type\nSecondTag,Double\n", new Dictionary<string, string>(), dryRun: false, CancellationToken.None);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);

        var firstId = NodeId.Parse(AllocatedIdFor(_mapPath, "FirstTag"));
        var secondTag = FindByBrowseName(_backend.Model, "SecondTag")!;
        Assert.True(secondTag.NodeId.NumericId > firstId.NumericId,
            $"再起動後の採番 ({secondTag.NodeId}) が 1 回目 ({firstId}) より進んでいない");
    }

    [Fact]
    public void Load_CorruptFile_ThrowsAddressSpaceException()
    {
        Directory.CreateDirectory(_tempDir);
        File.WriteAllText(_mapPath, "{ not json");

        Assert.Throws<AddressSpaceException>(() => NodeIdMapStore.Load(_mapPath, new NodeIdMap()));
    }

    private static string AllocatedIdFor(string mapPath, string browseName)
    {
        var state = System.Text.Json.JsonSerializer.Deserialize<NodeIdMapState>(File.ReadAllText(mapPath), MapJsonOptions)!;
        return state.Entries.First(kv => kv.Key.EndsWith($"|1:{browseName}", StringComparison.Ordinal)).Value;
    }

    private static NodeEntry? FindByBrowseName(AddressSpaceModel model, string name) =>
        model.Nodes.FirstOrDefault(n => n.BrowseName.Name == name);

    private async Task<UaetherBackend> CreateBackendAsync()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Uaether:Server:BaseAddresses:0"] = $"opc.tcp://localhost:{FreePort()}/uaether-test",
                ["Uaether:Server:PkiRootPath"] = Path.Combine(_tempDir, $"pki-{Guid.NewGuid():N}"),
                ["Uaether:AddressSpace:NodeIdMapPath"] = _mapPath,
                ["Uaether:Devices:0:DeviceId"] = "demo",
                ["Uaether:Devices:0:Protocol"] = "Virtual",
                ["Uaether:Devices:0:DisplayName"] = "Demo simulator",
            })
            .Build();
        ILoggerFactory loggerFactory = new NullLoggerFactory();
        var backend = new UaetherBackend(configuration, loggerFactory);
        await backend.StartAsync(CancellationToken.None);
        return backend;
    }

    private static int FreePort()
    {
        var listener = new TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
