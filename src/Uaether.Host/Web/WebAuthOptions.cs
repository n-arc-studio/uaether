namespace Uaether.Host.Web;

/// <summary>
/// <c>Uaether:WebAuth</c> の設定（→ Issue #55 / §9.8）。
/// </summary>
public sealed class WebAuthOptions
{
    /// <summary>セッションタイムアウト（分、スライディング）。既定 60。</summary>
    public int SessionTimeoutMinutes { get; set; } = 60;

    /// <summary>連続ログイン失敗(this数)でロックアウト。既定 5。</summary>
    public int MaxFailedLogins { get; set; } = 5;

    /// <summary>ロックアウト時間（分）。既定 15。</summary>
    public int LockoutMinutes { get; set; } = 15;
}
