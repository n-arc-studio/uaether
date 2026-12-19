using Uaether.Core;

namespace Uaether.Transforms;

/// <summary>
/// 変換パイプラインの実行結果（→ DESIGN.md §4.6.1）。
/// 失敗時は <see cref="Value"/> が <c>Bad</c> 品質になる。呼び出し側は
/// 直前の有効値を保持し、暴値を流さない。
/// </summary>
public readonly struct TransformResult
{
    /// <summary>全段が成功したか。</summary>
    public bool IsSuccess { get; }

    /// <summary>変換後の値（失敗時は品質のみ持つ）。</summary>
    public DataValue Value { get; }

    /// <summary>失敗したステージのインデックス（成功時 -1、診断のヒートマップに使用）。</summary>
    public int FailedStageIndex { get; }

    private TransformResult(bool isSuccess, DataValue value, int failedStageIndex)
    {
        IsSuccess = isSuccess;
        Value = value;
        FailedStageIndex = failedStageIndex;
    }

    /// <summary>成功結果を作る。</summary>
    /// <param name="value">変換後の値。</param>
    /// <returns>成功結果。</returns>
    public static TransformResult Success(DataValue value) => new(true, value, -1);

    /// <summary>失敗結果を作る。</summary>
    /// <param name="value">品質のみ持つ値。</param>
    /// <param name="failedStageIndex">失敗ステージのインデックス。</param>
    /// <returns>失敗結果。</returns>
    public static TransformResult Failure(DataValue value, int failedStageIndex) => new(false, value, failedStageIndex);
}

/// <summary>
/// コンパイル済み変換パイプライン（→ DESIGN.md §4.6.6）。
/// 設定時に <see cref="TransformPipelineCompiler"/> で宣言からコンパイルし、
/// 実行時は XML を読まずデリゲートチェーンを走らせる。
/// </summary>
public sealed class CompiledTransformPipeline
{
    internal delegate void StageDelegate(TransformContext context);

    private readonly CompiledStage[] _stages;

    internal CompiledTransformPipeline(TransformDirection direction, CompiledStage[] stages)
    {
        Direction = direction;
        _stages = stages;
    }

    /// <summary>変換方向。</summary>
    public TransformDirection Direction { get; }

    /// <summary>ステージ数。</summary>
    public int StageCount => _stages.Length;

    /// <summary>恒等変換か（空パイプライン）。</summary>
    public bool IsIdentity => _stages.Length == 0;

    /// <summary>
    /// 生値を変換する。
    /// </summary>
    /// <param name="rawValue">設備から届いた生値。</param>
    /// <param name="quality">入力品質。</param>
    /// <param name="sourceTimestamp">発生源の時刻。</param>
    /// <returns>変換結果。</returns>
    public TransformResult Apply(object? rawValue, StatusCode quality = default, DateTimeOffset? sourceTimestamp = null)
        => Apply(new TransformContext(rawValue, quality, sourceTimestamp));

    /// <summary>
    /// コンテキストを変換する。1 段で失敗したらそこで停止し、失敗段の品質を返す（→ §4.6.1）。
    /// </summary>
    /// <param name="context">変換コンテキスト。</param>
    /// <returns>変換結果。</returns>
    public TransformResult Apply(TransformContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        try
        {
            foreach (var stage in _stages)
            {
                stage.Invoke(context);
            }

            return TransformResult.Success(context.ToDataValue());
        }
        catch (TransformStageException ex)
        {
            return TransformResult.Failure(new DataValue(null, ex.StatusCode), ex.StageIndex);
        }
        catch (Exception)
        {
            return TransformResult.Failure(new DataValue(null, StatusCode.BadInternalError), -1);
        }
    }

    internal sealed record CompiledStage(int Index, TransformStageKind Kind, StageDelegate Invoke);
}
