using Opc.Ua;
using Opc.Ua.Client;
using Opc.Ua.Configuration;

namespace Uaether.IntegrationTests;

/// <summary>
/// UA クライアント接続などの共通ヘルパー（→ Issue #52）。
/// </summary>
internal static class CoreScenarioHelpers
{
    /// <summary>
    /// 一時 PKI を使って <paramref name="endpointUrl"/> へのセッションを作成する。
    /// </summary>
    public static async Task<Session> CreateSessionAsync(string endpointUrl, string sessionName)
    {
        var application = new ApplicationInstance
        {
            ApplicationName = "uaether-integration-client",
            ApplicationType = ApplicationType.Client,
        };
        var pkiRoot = Path.Combine(Path.GetTempPath(), "uaether-integration-tests", $"client-pki-{Guid.NewGuid():N}");
        var configuration = await application
            .Build($"urn:uaether:integration-client:{Guid.NewGuid():N}", "urn:uaether:product")
            .AsClient()
            .AddSecurityConfiguration("CN=uaether-integration-client", Path.Combine(pkiRoot, "own"), Path.Combine(pkiRoot, "trusted"), Path.Combine(pkiRoot, "rejected"))
            .SetAutoAcceptUntrustedCertificates(true)
            .SetAddAppCertToTrustedStore(false)
            .CreateAsync(CancellationToken.None);

        var endpoint = CoreClientUtils.SelectEndpoint(configuration, endpointUrl, false, 10_000);
        var configuredEndpoint = new ConfiguredEndpoint(null, endpoint, EndpointConfiguration.Create(configuration));
        return await Session.Create(
            configuration,
            configuredEndpoint,
            false,
            false,
            sessionName,
            60_000,
            null,
            null,
            CancellationToken.None);
    }

    /// <summary>
    /// 条件が成立するまで最大 <paramref name="timeout"/> 待機する。
    /// </summary>
    public static async Task<bool> WaitForAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return true;
            }

            await Task.Delay(50);
        }

        return false;
    }
}
