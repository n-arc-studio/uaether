using System.ComponentModel.DataAnnotations;

namespace Uaether.Server;

/// <summary>OPC UA サーバーの起動設定。</summary>
public sealed class UaetherServerOptions
{
    /// <summary>アプリケーション名。</summary>
    [Required(ErrorMessage = "Uaether:Server:ApplicationName は必須です。")]
    public string ApplicationName { get; set; } = "uaether";

    /// <summary>アプリケーション URI。</summary>
    [Required(ErrorMessage = "Uaether:Server:ApplicationUri は必須です。")]
    public string ApplicationUri { get; set; } = "urn:uaether:server";

    /// <summary>製品 URI。</summary>
    [Required(ErrorMessage = "Uaether:Server:ProductUri は必須です。")]
    public string ProductUri { get; set; } = "urn:uaether:product";

    /// <summary>待ち受けアドレス。</summary>
    [MinLength(1, ErrorMessage = "Uaether:Server:BaseAddresses は 1 つ以上必要です。")]
    public string[] BaseAddresses { get; set; } = ["opc.tcp://localhost:4840/uaether"];

    /// <summary>SecurityPolicy None のエンドポイントを公開するか。</summary>
    public bool EnableUnsecurePolicyNone { get; set; } = true;

    /// <summary>Sign / SignAndEncrypt ポリシーを公開するか。</summary>
    public bool EnableSignAndEncryptPolicies { get; set; }

    /// <summary>信頼されていない証明書を自動承認するか。</summary>
    public bool AutoAcceptUntrustedCertificates { get; set; }

    /// <summary>PKI ストアのルートディレクトリ。</summary>
    [Required(ErrorMessage = "Uaether:Server:PkiRootPath は必須です。")]
    public string PkiRootPath { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "uaether", "pki");

    /// <summary>既定のドライバサンプリング間隔。</summary>
    public TimeSpan DefaultSamplingInterval { get; set; } = TimeSpan.FromMilliseconds(250);

    /// <summary>MonitoredItem 1 個あたりの通知キュー上限。未設定なら SDK 既定。</summary>
    [Range(1, int.MaxValue, ErrorMessage = "Uaether:Server:MaxNotificationQueueSize は 1 以上で指定してください。")]
    public int? MaxNotificationQueueSize { get; set; }

    /// <summary>Retain に保持するヒストリカルイベントの最大件数（→ DESIGN.md §8.4.3 / Issue #21）。</summary>
    [Range(1, int.MaxValue, ErrorMessage = "Uaether:Server:EventRetainSize は 1 以上で指定してください。")]
    public int EventRetainSize { get; set; } = 1000;

    /// <summary>
    /// ヒストリカルイベントの永続化 SQLite パス。未設定なら永続化しない（Retain のみ、→ §8.4.5 / Issue #21）。
    /// </summary>
    public string? EventHistoryPath { get; set; }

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
