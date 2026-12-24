using System.ComponentModel.DataAnnotations;
using Uaether.Server;

namespace Uaether.Host;

/// <summary>
/// <c>Uaether</c> セクション全体の起動時検証用オプション（→ Issue #12 / DESIGN.md §7.2）。
/// <c>ValidateDataAnnotations</c> + <c>ValidateOnStart</c> で、不正設定を起動時に明確なエラーとして落とす。
/// </summary>
public sealed class UaetherHostOptions
{
    /// <summary>OPC UA サーバー設定（→ <see cref="UaetherServerOptions"/>）。</summary>
    [ValidateObject]
    public UaetherServerOptions Server { get; set; } = new();

    /// <summary>アドレス空間関連の設定。</summary>
    [ValidateObject]
    public UaetherAddressSpaceOptions AddressSpace { get; set; } = new();

    /// <summary>デバイス接続設定（→ DESIGN.md §6.2）。</summary>
    [ValidateObject]
    public List<UaetherDeviceOptions> Devices { get; set; } = [];
}

/// <summary><c>Uaether:AddressSpace</c> の設定。</summary>
public sealed class UaetherAddressSpaceOptions
{
    /// <summary>
    /// NodeIdMap の永続化先 JSON パス。未設定時は永続化しない（→ Issue #5 / §4.1.3）。
    /// </summary>
    public string? NodeIdMapPath { get; set; }
}

/// <summary><c>Uaether:Devices[*]</c> の設定（→ <c>DeviceConnectionConfig</c>）。</summary>
public sealed class UaetherDeviceOptions
{
    /// <summary>デバイス ID（アドレス空間の <c>deviceId</c> と一致させる）。</summary>
    [Required(ErrorMessage = "Uaether:Devices の DeviceId は必須です。")]
    public string DeviceId { get; set; } = string.Empty;

    /// <summary>ドライバプロトコル（Virtual / ModbusTCP）。</summary>
    [Required(ErrorMessage = "Uaether:Devices の Protocol は必須です。")]
    public string Protocol { get; set; } = string.Empty;

    /// <summary>表示名。未設定なら DeviceId。</summary>
    public string? DisplayName { get; set; }

    /// <summary>有効/無効。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>TCP ホスト（ModbusTCP など）。</summary>
    public string? Host { get; set; }

    /// <summary>TCP ポート。</summary>
    [Range(1, 65535, ErrorMessage = "Uaether:Devices の Port は 1〜65535 の範囲で指定してください。")]
    public int? Port { get; set; }

    /// <summary>接続タイムアウト（ミリ秒）。</summary>
    [Range(1, int.MaxValue, ErrorMessage = "ConnectTimeoutMs は 1 以上で指定してください。")]
    public int ConnectTimeoutMs { get; set; } = 5000;

    /// <summary>読み取りタイムアウト（ミリ秒）。</summary>
    [Range(1, int.MaxValue, ErrorMessage = "ReadTimeoutMs は 1 以上で指定してください。")]
    public int ReadTimeoutMs { get; set; } = 2000;

    /// <summary>プロトコル固有情報。</summary>
    public Dictionary<string, string> Extra { get; set; } = [];
}

/// <summary>
/// ネストしたオブジェクト / リストの要素へ DataAnnotations 検証を再帰させる属性
/// （<see cref="Validator.TryValidateObject(object?, ValidationContext, ICollection{ValidationResult}?, bool)"/>
/// はデフォルトでネストを検証しないため）。
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class ValidateObjectAttribute : ValidationAttribute
{
    /// <inheritdoc />
    protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
    {
        if (value is null)
        {
            return ValidationResult.Success;
        }

        var results = new List<ValidationResult>();
        if (value is System.Collections.IEnumerable enumerable and not string)
        {
            var index = 0;
            foreach (var item in enumerable)
            {
                var itemResults = new List<ValidationResult>();
                Validator.TryValidateObject(item, new ValidationContext(item, validationContext, null), itemResults, validateAllProperties: true);
                results.AddRange(itemResults.Select(r => new ValidationResult(
                    $"{validationContext.DisplayName}[{index}].{string.Join(".", r.MemberNames)}: {r.ErrorMessage}",
                    [validationContext.DisplayName])));
                index++;
            }
        }
        else
        {
            var itemResults = new List<ValidationResult>();
            Validator.TryValidateObject(value, new ValidationContext(value, validationContext, null), itemResults, validateAllProperties: true);
            results.AddRange(itemResults.Select(r => new ValidationResult(
                $"{validationContext.DisplayName}.{string.Join(".", r.MemberNames)}: {r.ErrorMessage}",
                [validationContext.DisplayName])));
        }

        return results.Count == 0 ? ValidationResult.Success : new ValidationResult(string.Join(" / ", results.Select(r => r.ErrorMessage)));
    }
}

/// <summary>
/// <see cref="IConfiguration"/> の <c>Uaether</c> セクションを検証する（→ Issue #12）。
/// DI 経由 (<c>ValidateOnStart</c>) と、テスト / ホスト外利用の両方から呼べる共通ゲート。
/// </summary>
public static class UaetherConfigValidator
{
    /// <summary>
    /// 設定を検証し、エラーメッセージ一覧を返す（正常時は空）。
    /// </summary>
    /// <param name="configuration">アプリケーション設定。</param>
    /// <returns>検証エラー（空なら正常）。</returns>
    public static IReadOnlyList<string> Validate(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var options = configuration.GetSection("Uaether").Get<UaetherHostOptions>() ?? new UaetherHostOptions();
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(options, new ValidationContext(options), results, validateAllProperties: true);

        // DataAnnotations では捕捉できない相関チェック（空 BaseAddresses、opc.tcp スキーム等）を補完する
        try
        {
            options.Server.Validate();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            results.Add(new ValidationResult($"Uaether:Server: {ex.Message}"));
        }

        return results
            .Where(r => r.ErrorMessage is not null)
            .Select(r => r.ErrorMessage!)
            .ToArray();
    }
}
