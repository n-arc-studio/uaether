namespace Uaether.Transforms;

/// <summary>
/// 変換パイプライン宣言（→ DESIGN.md §4.6.2 / uaether-sugar.xsd <c>TransformType</c>）。
/// ステージは宣言順に直列実行する。
/// </summary>
/// <param name="Direction">変換方向。</param>
/// <param name="Stages">宣言順のステージ列。</param>
public sealed record TransformPipelineDeclaration(
    TransformDirection Direction,
    IReadOnlyList<TransformStageDeclaration> Stages)
{
    /// <summary>無効化フラグ（XSD <c>@Enabled</c>、既定 true）。</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>
    /// Outbound に置くと警告 + 承認が必要な不可逆ステージか（→ §4.6.4）。
    /// </summary>
    /// <param name="kind">ステージの種類。</param>
    /// <returns>不可逆なら true。</returns>
    public static bool IsIrreversible(TransformStageKind kind) => kind switch
    {
        TransformStageKind.Round => true,
        TransformStageKind.Clamp => true,
        TransformStageKind.Aggregate => true,
        TransformStageKind.Map => true,
        TransformStageKind.EnumMap => true,
        TransformStageKind.Deadband => true,
        TransformStageKind.Filter => true,
        TransformStageKind.Hold => true,
        TransformStageKind.Split => true,
        TransformStageKind.Truncate => true,
        _ => false,
    };
}
