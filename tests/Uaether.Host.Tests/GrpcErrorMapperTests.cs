using Grpc.Core;
using Uaether.Api.V1;
using Uaether.Host;
using GrpcStatusCode = Grpc.Core.StatusCode;

namespace Uaether.Host.Tests;

/// <summary>
/// <see cref="GrpcErrorMapper"/> の単体テスト（→ Issue #10 / DESIGN.md §5.3.1）。
/// </summary>
public sealed class GrpcErrorMapperTests
{
    [Fact]
    public void ToRpcException_RevisionConflict_MapsToAborted() =>
        Assert.Equal(GrpcStatusCode.Aborted, GrpcErrorMapper.ToGrpcStatusCode("REVISION_CONFLICT"));

    [Theory]
    [InlineData("NODE_NOT_FOUND", GrpcStatusCode.NotFound)]
    [InlineData("PARSE_ERROR", GrpcStatusCode.InvalidArgument)]
    [InlineData("CSV_REQUIRES_SUGAR", GrpcStatusCode.FailedPrecondition)]
    [InlineData("FLEET_NOT_SUPPORTED", GrpcStatusCode.FailedPrecondition)]
    [InlineData("UNAVAILABLE", GrpcStatusCode.Unavailable)]
    [InlineData("SOMETHING_ELSE", GrpcStatusCode.Internal)]
    public void ToGrpcStatusCode_FollowsDesignTable(string code, GrpcStatusCode expected) =>
        Assert.Equal(expected, GrpcErrorMapper.ToGrpcStatusCode(code));

    [Fact]
    public void ToRpcException_RoundTripsUaetherErrorWithDiagnostics()
    {
        var diagnostics = new List<Uaether.AddressSpace.Diagnostic>
        {
            new(Uaether.AddressSpace.DiagnosticSeverity.Error, "VALIDATION_ERROR", "bad node", null),
        };
        var exception = GrpcErrorMapper.ToRpcException("VALIDATION_ERROR", "検証エラー", diagnostics);

        var error = GrpcErrorMapper.TryGetUaetherError(exception);

        Assert.NotNull(error);
        Assert.Equal("VALIDATION_ERROR", error.Code);
        Assert.Equal("VALIDATION_ERROR", error.MessageKey);
        Assert.Single(error.Diagnostics);
        Assert.Equal("bad node", error.Diagnostics[0].Message);
    }

    [Fact]
    public void TryGetUaetherError_WithoutDetails_ReturnsNull()
    {
        var exception = new RpcException(new Status(GrpcStatusCode.NotFound, "plain"));
        Assert.Null(GrpcErrorMapper.TryGetUaetherError(exception));
    }
}
