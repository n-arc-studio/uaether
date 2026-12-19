using Uaether.Core;

namespace Uaether.Transforms;

/// <summary>
/// 変換パイプラインのコンパイルエラー（宣言が実行可能でない）。
/// </summary>
public sealed class TransformCompileException : Exception
{
    /// <summary>エラーになったステージのインデックス（-1 はパイプライン全体）。</summary>
    public int StageIndex { get; }

    /// <summary>インスタンスを作る。</summary>
    public TransformCompileException(string message) : base(message)
    {
        StageIndex = -1;
    }

    /// <summary>インスタンスを作る。</summary>
    public TransformCompileException(int stageIndex, string message) : base(message)
    {
        StageIndex = stageIndex;
    }

    /// <summary>インスタンスを作る。</summary>
    public TransformCompileException(string message, Exception innerException) : base(message, innerException)
    {
        StageIndex = -1;
    }
}

/// <summary>
/// 変換ステージの実行時失敗。失敗した読み取りは <c>Bad</c> とし、
/// 呼び出し側は直前の有効値を保持する（→ §4.6.1）。
/// </summary>
public sealed class TransformStageException : Exception
{
    /// <summary>失敗したステージのインデックス。</summary>
    public int StageIndex { get; }

    /// <summary>伝播する状態コード。</summary>
    public StatusCode StatusCode { get; }

    /// <summary>インスタンスを作る。</summary>
    public TransformStageException(int stageIndex, StatusCode statusCode, string message) : base(message)
    {
        StageIndex = stageIndex;
        StatusCode = statusCode;
    }

    /// <summary>インスタンスを作る。</summary>
    public TransformStageException(int stageIndex, StatusCode statusCode, string message, Exception innerException)
        : base(message, innerException)
    {
        StageIndex = stageIndex;
        StatusCode = statusCode;
    }
}
