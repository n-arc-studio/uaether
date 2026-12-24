using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Uaether.AddressSpace;
using Uaether.Api.V1;
using CoreDiagnostic = Uaether.AddressSpace.Diagnostic;
using RpcStatus = Google.Rpc.Status;

namespace Uaether.Host;

/// <summary>
/// 業務エラーを <c>google.rpc.Status</c> details の <see cref="UaetherError"/> へ変換する（→ DESIGN.md §5.3.1 / Issue #10）。
/// サーバー側は <see cref="ToRpcException"/>、クライアント側は <see cref="TryGetUaetherError"/> で使う。
/// </summary>
public static class GrpcErrorMapper
{
    /// <summary>
    /// 安定した文字列コードと診断一覧から <see cref="RpcException"/> を作る。
    /// gRPC status code は §5.3.1 の対応表で決める。
    /// </summary>
    /// <param name="code">安定した文字列コード（例 <c>REVISION_CONFLICT</c>）。</param>
    /// <param name="message">en フォールバックのメッセージ。</param>
    /// <param name="diagnostics">診断一覧（InvalidArgument 系で載せる）。</param>
    /// <returns>details に <see cref="UaetherError"/> を載せた <see cref="RpcException"/>。</returns>
    public static RpcException ToRpcException(string code, string message, IReadOnlyList<CoreDiagnostic>? diagnostics = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        var error = new UaetherError
        {
            Code = code,
            MessageKey = code,
        };
        foreach (var diagnostic in diagnostics ?? [])
        {
            error.Diagnostics.Add(GrpcMapping.ToProto(diagnostic));
        }

        var rpcStatus = new RpcStatus
        {
            Code = (int)ToGrpcStatusCode(code),
            Message = message,
        };
        rpcStatus.Details.Add(Any.Pack(error));

        // Grpc.StatusProto が grpc-status-details-bin trailer へ変換する（→ richer error model）
        var trailers = new Metadata();
        trailers.SetRpcStatus(rpcStatus);
        return new RpcException(new Grpc.Core.Status(ToGrpcStatusCode(code), message), trailers);
    }

    /// <summary>
    /// <see cref="RpcException"/> から <see cref="UaetherError"/> を取り出す（クライアント側ヘルパー）。
    /// </summary>
    /// <param name="exception">gRPC 例外。</param>
    /// <returns>details に <see cref="UaetherError"/> があればそれ。無ければ null。</returns>
    public static UaetherError? TryGetUaetherError(RpcException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var rpcStatus = exception.GetRpcStatus();
        if (rpcStatus is null)
        {
            return null;
        }

        try
        {
            foreach (var detail in rpcStatus.Details)
            {
                if (detail.Is(UaetherError.Descriptor))
                {
                    return detail.Unpack<UaetherError>();
                }
            }
            return null;
        }
        catch (InvalidProtocolBufferException)
        {
            return null;
        }
    }

    /// <summary>§5.3.1 の対応表（文字列コード → gRPC status）。</summary>
    /// <param name="code">安定した文字列コード。</param>
    /// <returns>対応する gRPC status code。</returns>
    public static Grpc.Core.StatusCode ToGrpcStatusCode(string code) => code switch
    {
        "REVISION_CONFLICT" => Grpc.Core.StatusCode.Aborted,
        "NODE_NOT_FOUND" or "DEVICE_NOT_FOUND" or "REQUEST_NOT_FOUND" => Grpc.Core.StatusCode.NotFound,
        "PARSE_ERROR" or "EDIT_ERROR" or "VALIDATION_ERROR" or "CSV_PARSE_ERROR" or "CSV_COLUMN_MAPPING"
            => Grpc.Core.StatusCode.InvalidArgument,
        "FLEET_NOT_SUPPORTED" or "EDIT_NOT_SUPPORTED" or "CSV_REQUIRES_SUGAR" => Grpc.Core.StatusCode.FailedPrecondition,
        "UNAVAILABLE" => Grpc.Core.StatusCode.Unavailable,
        _ => Grpc.Core.StatusCode.Internal,
    };
}
