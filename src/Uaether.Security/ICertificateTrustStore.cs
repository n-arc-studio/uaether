namespace Uaether.Security;

/// <summary>証明書の信頼状態（→ DESIGN.md §9.5 の承認キュー）。</summary>
public enum CertificateTrustState
{
    /// <summary>承認待ち。</summary>
    Pending,

    /// <summary>信頼済み。</summary>
    Trusted,

    /// <summary>拒否済み。</summary>
    Rejected,
}

/// <summary>
/// 証明書信頼エントリ（→ §9.5）。指紋（SHA-1 / SHA-256 の 16 進）で一意化する。
/// </summary>
/// <param name="Fingerprint">証明書指紋。</param>
/// <param name="Subject">Subject 名。</param>
/// <param name="ApplicationUri">証明書の ApplicationUri。</param>
/// <param name="State">信頼状態。</param>
/// <param name="AddedAtUtc">登録日時（UTC）。</param>
public sealed record CertificateTrustEntry(
    string Fingerprint,
    string Subject,
    string ApplicationUri,
    CertificateTrustState State,
    DateTimeOffset AddedAtUtc);

/// <summary>
/// 証明書信頼リスト / 承認キュー（→ DESIGN.md §9.5）。未知のクライアント証明書を承認キューに
/// 登録し、承認・拒否を管理する。TrustList の追加・削除は監査対象。
/// </summary>
public interface ICertificateTrustStore
{
    /// <summary>未知の証明書を承認待ちとして登録する（既存なら更新しない）。</summary>
    /// <param name="fingerprint">証明書指紋。</param>
    /// <param name="subject">Subject 名。</param>
    /// <param name="applicationUri">証明書の ApplicationUri。</param>
    /// <returns>登録されたエントリ。</returns>
    CertificateTrustEntry AddPending(string fingerprint, string subject, string applicationUri);

    /// <summary>証明書を信頼済みとして承認する。</summary>
    /// <param name="fingerprint">証明書指紋。</param>
    /// <returns>承認できれば <see langword="true"/>。</returns>
    bool Approve(string fingerprint);

    /// <summary>証明書を拒否する。</summary>
    /// <param name="fingerprint">証明書指紋。</param>
    /// <returns>拒否できれば <see langword="true"/>。</returns>
    bool Reject(string fingerprint);

    /// <summary>証明書が信頼済みかどうか。</summary>
    /// <param name="fingerprint">証明書指紋。</param>
    /// <returns>信頼済みなら <see langword="true"/>。</returns>
    bool IsTrusted(string fingerprint);

    /// <summary>承認待ちのエントリを一覧する。</summary>
    /// <returns>承認待ちエントリ。</returns>
    IReadOnlyList<CertificateTrustEntry> GetPending();
}
