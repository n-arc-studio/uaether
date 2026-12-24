using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Uaether.Host;

namespace Uaether.Host.Tests;

/// <summary>
/// <c>Uaether</c> セクションの起動時検証テスト（→ Issue #12 / DESIGN.md §7.2）。
/// 不正設定で明確なエラーが出ること、同梱 appsettings.json がスキーマと一致することを検証する。
/// </summary>
public sealed class ConfigValidationTests
{
    private static readonly string RepoRoot = FindRepoRoot();

    [Fact]
    public void Validate_ShippedAppsettings_IsValid()
    {
        var configuration = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(RepoRoot, "src", "Uaether.Host", "appsettings.json"))
            .Build();

        var errors = UaetherConfigValidator.Validate(configuration);

        Assert.Empty(errors);
    }

    [Fact]
    public void Validate_MissingDeviceProtocol_ReportsClearError()
    {
        var configuration = Build("""
            { "Uaether": { "Devices": [ { "DeviceId": "plc1" } ] } }
            """);

        var errors = UaetherConfigValidator.Validate(configuration);

        Assert.Contains(errors, e => e.Contains("Protocol", StringComparison.Ordinal));
    }

    [Fact]
    public void Validate_PortOutOfRange_ReportsClearError()
    {
        var configuration = Build("""
            { "Uaether": { "Devices": [ { "DeviceId": "plc1", "Protocol": "ModbusTCP", "Port": 99999 } ] } }
            """);

        var errors = UaetherConfigValidator.Validate(configuration);

        Assert.Contains(errors, e => e.Contains("Port", StringComparison.Ordinal));
    }

    [Fact]
    public void Validate_EmptyServerApplicationName_ReportsClearError()
    {
        var configuration = Build("""
            { "Uaether": { "Server": { "ApplicationName": "" } } }
            """);

        var errors = UaetherConfigValidator.Validate(configuration);

        Assert.Contains(errors, e => e.Contains("ApplicationName", StringComparison.Ordinal));
    }

    [Fact]
    public void Validate_NonOpcTcpBaseAddress_ReportsClearError()
    {
        // 空配列は設定プロバイダがキーを生成しないため既定値が残る。スキーム不正で検証する
        var configuration = Build("""
            { "Uaether": { "Server": { "BaseAddresses": [ "http://localhost:4840/uaether" ] } } }
            """);

        var errors = UaetherConfigValidator.Validate(configuration);

        Assert.Contains(errors, e => e.Contains("opc.tcp", StringComparison.Ordinal));
    }

    [Fact]
    public void AppsettingsKeys_AreCoveredBySchema()
    {
        var schema = JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot, "schemas", "uaether-config.schema.json")))!;
        var appsettings = JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot, "src", "Uaether.Host", "appsettings.json")))!;
        var uaether = appsettings["Uaether"]!.AsObject();

        var unmatched = new List<string>();
        CheckKeys(uaether, schema, "Uaether", unmatched);

        Assert.Empty(unmatched);
    }

    private static void CheckKeys(JsonObject instance, JsonNode schema, string path, List<string> unmatched)
    {
        var properties = schema["properties"]?.AsObject();
        // additionalProperties がスキーマ（false 以外）なら動的キー（Extra.* など）を受け入れる
        var additional = schema["additionalProperties"];
        var allowsDynamicKeys = additional is JsonObject;
        foreach (var (key, value) in instance)
        {
            var propertySchema = properties?[key]?.AsObject() ?? (allowsDynamicKeys ? additional?.AsObject() : null);
            if (propertySchema is null)
            {
                unmatched.Add($"{path}.{key} がスキーマに定義されていない");
                continue;
            }

            if (value is JsonObject child)
            {
                CheckKeys(child, propertySchema, $"{path}.{key}", unmatched);
            }
            else if (value is JsonArray array && propertySchema["items"] is JsonNode items)
            {
                foreach (var element in array.OfType<JsonObject>())
                {
                    CheckKeys(element, items, $"{path}.{key}[]", unmatched);
                }
            }
        }
    }

    private static IConfiguration Build(string json)
    {
        var path = Path.Combine(Path.GetTempPath(), $"uaether-config-test-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, json);
        try
        {
            return new ConfigurationBuilder().AddJsonFile(path).Build();
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "uaether.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException("uaether.slnx が見つかりません");
    }
}
