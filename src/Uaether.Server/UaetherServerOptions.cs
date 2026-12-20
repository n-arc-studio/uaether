namespace Uaether.Server;

/// <summary>OPC UA サーバーの起動設定。</summary>
public sealed class UaetherServerOptions
{
    /// <summary>アプリケーション名。</summary>
    public string ApplicationName { get; set; } = "uaether";

    /// <summary>アプリケーション URI。</summary>
    public string ApplicationUri { get; set; } = "urn:uaether:server";

    /// <summary>製品 URI。</summary>
    public string ProductUri { get; set; } = "urn:uaether:product";

    /// <summary>待ち受けアドレス。</summary>
    public string[] BaseAddresses { get; set; } = ["opc.tcp://localhost:4840/uaether"];

    /// <summary>SecurityPolicy None のエンドポイントを公開するか。</summary>
    public bool EnableUnsecurePolicyNone { get; set; } = true;

    /// <summary>Sign / SignAndEncrypt ポリシーを公開するか。</summary>
    public bool EnableSignAndEncryptPolicies { get; set; }

    /// <summary>信頼されていない証明書を自動承認するか。</summary>
    public bool AutoAcceptUntrustedCertificates { get; set; }

    /// <summary>PKI ストアのルートディレクトリ。</summary>
    public string PkiRootPath { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "uaether", "pki");

    /// <summary>既定のドライバサンプリング間隔。</summary>
    public TimeSpan DefaultSamplingInterval { get; set; } = TimeSpan.FromMilliseconds(250);

    /// <summary>MonitoredItem 1 個あたりの通知キュー上限。未設定なら SDK 既定。</summary>
    public int? MaxNotificationQueueSize { get; set; }

    /// <summary>設定が有効か検証する。</summary>
    public void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ApplicationName);
        ArgumentException.ThrowIfNullOrWhiteSpace(ApplicationUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(ProductUri);
        if (BaseAddresses is null || BaseAddresses.Length == 0)
        {
            throw new InvalidOperationException("少なくとも 1 つの OPC UA ベースアドレスが必要です。");
        }

        foreach (var address in BaseAddresses)
        {
            if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) ||
                !string.Equals(uri.Scheme, "opc.tcp", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"OPC UA ベースアドレスは絶対 opc.tcp URI である必要があります: {address}");
            }
        }

        if (DefaultSamplingInterval <= TimeSpan.Zero)
        {
            throw new InvalidOperationException("DefaultSamplingInterval は 0 より大きい必要があります。");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(PkiRootPath);
    }
}
