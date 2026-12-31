namespace Uaether.Audit;

/// <summary>
/// 監査ログの操作種別（→ DESIGN.md §9.3）。
/// 書き込み・設定変更・ログイン系は規制要件により無効化できない（→ §9.7）。
/// </summary>
public enum AuditAction
{
    /// <summary>不明な種別。</summary>
    Unknown = 0,

    /// <summary>ノード値の読み取り。</summary>
    Read,

    /// <summary>ノード値の書き込み。</summary>
    Write,

    /// <summary>メソッド呼び出し。</summary>
    Call,

    /// <summary>設定（アドレス空間 / 接続設定）の変更。</summary>
    ConfigChange,

    /// <summary>デバイス接続。</summary>
    Connect,

    /// <summary>デバイス切断。</summary>
    Disconnect,

    /// <summary>デバイスの手動再接続（→ Issue #61 / V6）。</summary>
    Reconnect,

    /// <summary>購読の作成。</summary>
    Subscribe,

    /// <summary>購読の削除。</summary>
    Unsubscribe,

    /// <summary>ファイル転送。</summary>
    FileTransfer,

    /// <summary>OTA 更新の適用。</summary>
    Update,

    /// <summary>ログイン（セッション確立 / 有効化を含む）。</summary>
    Login,

    /// <summary>ログアウト。</summary>
    Logout,

    /// <summary>ログイン失敗。</summary>
    LoginFailed,

    /// <summary>セッションタイムアウト。</summary>
    SessionTimeout,

    /// <summary>証明書の信頼追加 / 拒否。</summary>
    CertificateTrust,

    /// <summary>セキュリティ関連（チャネル / ポリシー / 検証失敗）。</summary>
    Security,

    /// <summary>履歴データの書き込み・削除。</summary>
    HistoryUpdate,

    /// <summary>イベント（アラーム / 条件）操作。</summary>
    Event,
}
