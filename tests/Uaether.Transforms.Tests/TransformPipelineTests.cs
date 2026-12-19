using Uaether.Core;

namespace Uaether.Transforms.Tests;

/// <summary>
/// コンパイル済みパイプラインの実行テスト（→ DESIGN.md §4.6）。
/// </summary>
public sealed class TransformPipelineTests
{
    [Fact]
    public void Scale_Round_ProducesExpectedValue()
    {
        var pipeline = TransformPipelineCompiler.Compile(new TransformPipelineDeclaration(
            TransformDirection.Inbound,
            [new ScaleStageDeclaration(0.1), new RoundStageDeclaration(1)]));

        var result = pipeline.Apply(1234);

        Assert.True(result.IsSuccess);
        Assert.Equal(123.4, Convert.ToDouble(result.Value.Value, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Clamp_QualityMode_DegradesQuality()
    {
        var pipeline = TransformPipelineCompiler.Compile(new TransformPipelineDeclaration(
            TransformDirection.Inbound,
            [new ClampStageDeclaration(-50, 150, ClampViolationMode.Quality)]));

        var result = pipeline.Apply(200);

        Assert.True(result.IsSuccess);
        Assert.Equal(StatusCode.BadOutOfRange, result.Value.StatusCode);
    }

    [Fact]
    public void Clamp_RejectMode_FailsAtStage()
    {
        var pipeline = TransformPipelineCompiler.Compile(new TransformPipelineDeclaration(
            TransformDirection.Inbound,
            [new ClampStageDeclaration(-50, 150, ClampViolationMode.Reject)]));

        var result = pipeline.Apply(200);

        Assert.False(result.IsSuccess);
        Assert.Equal(0, result.FailedStageIndex);
        Assert.Equal(StatusCode.BadOutOfRange, result.Value.StatusCode);
    }

    [Fact]
    public void Map_WithDefault_MapsUnmatched()
    {
        var pipeline = TransformPipelineCompiler.Compile(new TransformPipelineDeclaration(
            TransformDirection.Inbound,
            [new MapStageDeclaration([new MapEntry("R", "RUN"), new MapEntry("S", "STOP")], Default: "UNKNOWN")]));

        Assert.Equal("RUN", pipeline.Apply("R").Value.Value);
        Assert.Equal("STOP", pipeline.Apply("S").Value.Value);
        Assert.Equal("UNKNOWN", pipeline.Apply("X").Value.Value);
    }

    [Fact]
    public void QualityOverride_WhenCondition_SetsQuality()
    {
        var pipeline = TransformPipelineCompiler.Compile(new TransformPipelineDeclaration(
            TransformDirection.Inbound,
            [new QualityOverrideStageDeclaration("value < 0", "Bad_OutOfRange")]));

        var result = pipeline.Apply(-1);

        Assert.Equal(StatusCode.BadOutOfRange, result.Value.StatusCode);
    }
}
