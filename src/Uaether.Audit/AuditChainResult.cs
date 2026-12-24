namespace Uaether.Audit;

/// <summary>ハッシュチェーン検証結果（→ DESIGN.md §8.4.7 改ざん検知）。</summary>
/// <param name="IsValid">チェーンが全て有効か。</param>
/// <param name="FirstBrokenId">最初に不整合を検出したレコード ID（有効なら null）。</param>
/// <param name="CheckedCount">検証したレコード数。</param>
public sealed record AuditChainResult(bool IsValid, long? FirstBrokenId, long CheckedCount);
