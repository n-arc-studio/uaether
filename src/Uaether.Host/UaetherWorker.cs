using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Uaether.AddressSpace;
using Uaether.Core;
using Uaether.Drivers.Abstractions;
using Uaether.Drivers.Modbus;
using Uaether.Drivers.Virtual;
using Uaether.Server;

namespace Uaether.Host;

/// <summary>ドライバ、アドレス空間、OPC UA サーバーのライフサイクルを管理する。</summary>
public sealed class UaetherWorker : BackgroundService
{
    private static readonly Action<ILogger, int, Exception?> BackendStartedLog =
        LoggerMessage.Define<int>(
            LogLevel.Information,
            new EventId(4, "BackendStarted"),
            "uaether backend is running with {NodeCount} address-space nodes.");
    private static readonly Action<ILogger, Exception?> NoDriverNodesLog =
        LoggerMessage.Define(
            LogLevel.Information,
            new EventId(5, "NoDriverNodes"),
            "AddressSpace has no driver-backed variables.");

    private readonly IConfiguration _configuration;
    private readonly IHostEnvironment _environment;
    private readonly ILogger<UaetherWorker> _logger;
    private readonly ILoggerFactory _loggerFactory;

    /// <summary>ワーカーを作成する。</summary>
    public UaetherWorker(
        IConfiguration configuration,
        IHostEnvironment environment,
        ILogger<UaetherWorker> logger,
        ILoggerFactory loggerFactory)
    {
        _configuration = configuration;
        _environment = environment;
        _logger = logger;
        _loggerFactory = loggerFactory;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var modelPath = _configuration["Uaether:AddressSpacePath"];
        var model = string.IsNullOrWhiteSpace(modelPath)
            ? CreateDemoModel()
            : await LoadModelAsync(ResolvePath(modelPath), stoppingToken).ConfigureAwait(false);
        var registry = new DeviceRegistry();
        var drivers = await CreateAndConnectDriversAsync(model, registry, stoppingToken).ConfigureAwait(false);
        UaetherServerHost? serverHost = null;

        try
        {
            var serverOptions = new UaetherServerOptions { BaseAddresses = [] };
            _configuration.GetSection("Uaether:Server").Bind(serverOptions);
            if (serverOptions.BaseAddresses.Length == 0)
            {
                serverOptions.BaseAddresses = ["opc.tcp://localhost:4840/uaether"];
            }
            var nodeManagerFactory = new UaetherNodeManagerFactory(
                model,
                registry,
                serverOptions.DefaultSamplingInterval,
                _loggerFactory.CreateLogger<UaetherNodeManager>());
            serverHost = new UaetherServerHost(
                serverOptions,
                nodeManagerFactory,
                _loggerFactory.CreateLogger<UaetherServerHost>());
            await serverHost.StartAsync(stoppingToken).ConfigureAwait(false);
            BackendStartedLog(_logger, model.NodeCount, null);
            await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            if (serverHost is not null)
            {
                await serverHost.StopAsync(CancellationToken.None).ConfigureAwait(false);
            }

            foreach (var driver in drivers)
            {
                await driver.DisconnectAsync(CancellationToken.None).ConfigureAwait(false);
                await driver.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private async Task<IReadOnlyList<IDriver>> CreateAndConnectDriversAsync(
        AddressSpaceModel model,
        DeviceRegistry registry,
        CancellationToken cancellationToken)
    {
        var deviceConfigurations = _configuration.GetSection("Uaether:Devices")
            .GetChildren()
            .Where(section => section.GetValue("Enabled", true))
            .Select(ParseDeviceConfiguration)
            .ToDictionary(configuration => configuration.DeviceId, StringComparer.Ordinal);
        var requiredDeviceIds = model.Nodes
            .Where(node => node.DriverMapping is not null)
            .Select(node => node.DriverMapping!.DeviceId)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (deviceConfigurations.Count == 0 && string.IsNullOrWhiteSpace(_configuration["Uaether:AddressSpacePath"]))
        {
            deviceConfigurations.Add(
                "demo",
                new DeviceConnectionConfig
                {
                    DeviceId = "demo",
                    Protocol = VirtualDriver.Protocol,
                    DisplayName = "Demo simulator",
                    Extra = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["tickMs"] = "250" },
                });
        }

        foreach (var deviceId in requiredDeviceIds)
        {
            if (!deviceConfigurations.ContainsKey(deviceId))
            {
                throw new InvalidOperationException(
                    $"AddressSpace が参照するデバイス '{deviceId}' の設定が Uaether:Devices にありません。");
            }
        }

        var drivers = new List<IDriver>(requiredDeviceIds.Length);
        try
        {
            foreach (var deviceId in requiredDeviceIds)
            {
                var deviceConfiguration = deviceConfigurations[deviceId];
                var factory = CreateDriverFactory(deviceConfiguration.Protocol);
                var driver = factory.Create(
                    deviceId,
                    deviceConfiguration,
                    _loggerFactory.CreateLogger(factory.GetType()));
                if (driver is VirtualDriver virtualDriver && deviceId == "demo")
                {
                    foreach (var mapping in model.Nodes
                        .Where(node => node.DriverMapping?.DeviceId == deviceId)
                        .Select(node => node.DriverMapping!)
                        .Where(mapping => mapping.DataType is null or "Double" && mapping.Address is not null))
                    {
                        virtualDriver.SetWaveform(
                            mapping.Address!,
                            new Waveform(WaveformKind.Sine, Amplitude: 5, Offset: 20));
                    }
                }

                registry.Register(deviceConfiguration, driver);
                drivers.Add(driver);
                await driver.ConnectAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch
        {
            foreach (var driver in drivers)
            {
                await driver.DisconnectAsync(CancellationToken.None).ConfigureAwait(false);
                await driver.DisposeAsync().ConfigureAwait(false);
            }

            throw;
        }

        if (requiredDeviceIds.Length == 0)
        {
            NoDriverNodesLog(_logger, null);
        }

        return drivers;
    }

    private static DeviceConnectionConfig ParseDeviceConfiguration(IConfigurationSection section)
    {
        var deviceId = section["DeviceId"] ?? section.Key;
        var protocol = section["Protocol"] ?? throw new InvalidOperationException(
            $"Uaether:Devices:{deviceId}:Protocol が必要です。");
        var extra = section.GetSection("Extra")
            .GetChildren()
            .ToDictionary(child => child.Key, child => child.Value ?? string.Empty, StringComparer.OrdinalIgnoreCase);

        return new DeviceConnectionConfig
        {
            DeviceId = deviceId,
            Protocol = protocol,
            DisplayName = section["DisplayName"] ?? deviceId,
            Enabled = section.GetValue("Enabled", true),
            Host = section["Host"],
            Port = section.GetValue<int?>("Port"),
            ConnectTimeout = TimeSpan.FromMilliseconds(section.GetValue("ConnectTimeoutMs", 5000)),
            ReadTimeout = TimeSpan.FromMilliseconds(section.GetValue("ReadTimeoutMs", 2000)),
            Extra = extra,
        };
    }

    private static IDriverFactory CreateDriverFactory(string protocol) =>
        protocol switch
        {
            VirtualDriver.Protocol => new VirtualDriverFactory(),
            ModbusTcpDriver.Protocol => new ModbusDriverFactory(),
            _ => throw new InvalidOperationException($"未対応のドライバプロトコルです: {protocol}"),
        };

    private static async Task<AddressSpaceModel> LoadModelAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("AddressSpace XML が見つかりません。", path);
        }

        var xml = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
        var schemaPath = Path.Combine(AppContext.BaseDirectory, "schemas", "uaether-sugar.xsd");
        var document = new SugarParser().Parse(xml, File.Exists(schemaPath) ? schemaPath : null);
        return SugarNormalizer.Normalize(document, new NodeIdMap());
    }

    private string ResolvePath(string path) =>
        Path.IsPathRooted(path) ? path : Path.GetFullPath(Path.Combine(_environment.ContentRootPath, path));

    private static AddressSpaceModel CreateDemoModel()
    {
        var model = new AddressSpaceModel();
        var namespaceIndex = model.Namespaces.Register("urn:uaether:demo");
        var folderId = new NodeId(5000, namespaceIndex);
        var temperatureId = new NodeId(5001, namespaceIndex);
        model.AddNode(new NodeEntry
        {
            NodeId = folderId,
            BrowseName = new QualifiedName("Demo", namespaceIndex),
            DisplayName = new LocalizedText("Demo", "en-US"),
            Description = new LocalizedText("uaether virtual device demo"),
            NodeClass = NodeClass.Object,
        });
        model.AddNode(new NodeEntry
        {
            NodeId = temperatureId,
            BrowseName = new QualifiedName("Temperature", namespaceIndex),
            DisplayName = new LocalizedText("Temperature", "en-US"),
            Description = new LocalizedText("Simulated temperature value"),
            NodeClass = NodeClass.Variable,
            ParentNodeId = folderId,
            DataType = "Double",
            AccessLevel = AccessLevel.CurrentRead,
            DriverMapping = new DriverMappingDeclaration
            {
                DeviceId = "demo",
                Address = "Temperature",
                DataType = "Double",
            },
        });
        return model;
    }
}
