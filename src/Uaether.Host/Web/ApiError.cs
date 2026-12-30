using Microsoft.AspNetCore.Http;
using Uaether.AddressSpace;
using CoreDiagnostic = Uaether.AddressSpace.Diagnostic;

namespace Uaether.Host.Web;

/// <summary>
/// 業務エラーを HTTP レスポンスへ変換する（→ DESIGN.md §5.3.1 / Issue #54）。
/// gRPC の <see cref="GrpcErrorMapper"/> と同じ文字列コードを使い、対応表も一致させる
/// （REST と gRPC でクライアントの分岐が変わらないようにするため）。
/// </summary>
public static class ApiError
{
    /// <summary>安定した文字列コードと診断一覧から HTTP レスポンスを作る。</summary>
    /// <param name="code">安定した文字列コード（例 <c>REVISION_CONFLICT</c>）。</param>
    /// <param name="message">en フォールバックのメッセージ。</param>
    /// <param name="diagnostics">診断一覧（検証系エラーで載せる）。</param>
    /// <returns>§5.3.1 の対応表に沿ったステータスコードと <see cref="ApiContracts.ApiErrorDto"/> ボディ。</returns>
    public static IResult ToProblem(string code, string message, IReadOnlyList<CoreDiagnostic>? diagnostics = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        var body = new ApiContracts.ApiErrorDto(
            code,
            code,
            message,
            (diagnostics ?? []).Select(d => d.ToDto()).ToArray());

        return Results.Json(body, statusCode: ToHttpStatus(code));
    }

    /// <summary>
    /// 編集系リクエストの結果から、error 診断があればエラーレスポンス、無ければ正常レスポンスを作る。
    /// </summary>
    /// <param name="result">ApplyEdit / ImportXml の結果。</param>
    /// <param name="successFactory">error 診断が無かった場合に成功ボディを作る。</param>
    /// <returns>HTTP レスポンス。</returns>
    public static IResult FromEditLike(ImportResult result, Func<IReadOnlyList<ApiContracts.DiagnosticDto>, IResult> successFactory)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(successFactory);

        return FromDiagnostics(result.Diagnostics, successFactory);
    }

    /// <summary>
    /// Undo / Redo など ApplyEdit 以外の編集系結果も同様に扱うオーバーロード。
    /// </summary>
    /// <param name="result">編集系リクエストの結果。</param>
    /// <param name="successFactory">error 診断が無かった場合に成功ボディを作る。</param>
    /// <returns>HTTP レスポンス。</returns>
    public static IResult FromEditLike(EditResult result, Func<IReadOnlyList<ApiContracts.DiagnosticDto>, IResult> successFactory)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(successFactory);

        return FromDiagnostics(result.Diagnostics, successFactory);
    }

    private static IResult FromDiagnostics(
        IReadOnlyList<CoreDiagnostic> diagnostics,
        Func<IReadOnlyList<ApiContracts.DiagnosticDto>, IResult> successFactory)
    {
        var firstError = diagnostics.FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error);
        return firstError is null
            ? successFactory(diagnostics.Select(d => d.ToDto()).ToArray())
            : ToProblem(firstError.Code, firstError.Message, diagnostics);
    }

    /// <summary>§5.3.1 の対応表（文字列コード → HTTP status）。</summary>
    /// <param name="code">安定した文字列コード。</param>
    /// <returns>対応する HTTP ステータスコード。</returns>
    /// <remarks>
    /// gRPC 側との対応は次のとおり。
    /// InvalidArgument→400 / NotFound→404 / FailedPrecondition→412 / Aborted→409 /
    /// Unavailable→503 / PermissionDenied→403 / Internal→500。
    /// </remarks>
    public static int ToHttpStatus(string code) => code switch
    {
        "REVISION_CONFLICT" => StatusCodes.Status409Conflict,
        "NODE_NOT_FOUND" or "DEVICE_NOT_FOUND" or "REQUEST_NOT_FOUND" => StatusCodes.Status404NotFound,
        "PARSE_ERROR" or "EDIT_ERROR" or "VALIDATION_ERROR" or "CSV_PARSE_ERROR" or "CSV_COLUMN_MAPPING"
            => StatusCodes.Status400BadRequest,
        "FLEET_NOT_SUPPORTED" or "EDIT_NOT_SUPPORTED" or "CSV_REQUIRES_SUGAR" or "SETUP_COMPLETED"
            => StatusCodes.Status412PreconditionFailed,
        "PERMISSION_DENIED" => StatusCodes.Status403Forbidden,
        "UNAUTHORIZED" => StatusCodes.Status401Unauthorized,
        "UNAVAILABLE" => StatusCodes.Status503ServiceUnavailable,
        _ => StatusCodes.Status500InternalServerError,
    };

    /// <summary>
    /// ログイン失敗の汎用 401 ボディ（→ §9.8「失敗時は原因を曖昧にする」）。
    /// ユーザー不在 / パスワード不一致 / ロックアウトで同じ応答を返す。
    /// </summary>
    /// <returns>401 + <see cref="ApiContracts.ApiErrorDto"/>。</returns>
    public static IResult UnauthorizedBody() =>
        ToProblem("UNAUTHORIZED", "ユーザー名またはパスワードが正しくありません。");

    /// <summary>REST 側で投げる業務エラー（→ ミドルウェアで §5.3.1 ボディへ変換する）。</summary>
    public sealed class UaetherApiException : Exception
    {
        /// <summary>業務エラーを作る。</summary>
        /// <param name="code">安定した文字列コード。</param>
        /// <param name="message">en フォールバックのメッセージ。</param>
        /// <param name="diagnostics">診断一覧。</param>
        public UaetherApiException(string code, string message, IReadOnlyList<CoreDiagnostic>? diagnostics = null)
            : base(message)
        {
            Code = code;
            Diagnostics = diagnostics ?? [];
        }

        /// <summary>安定した文字列コード。</summary>
        public string Code { get; }

        /// <summary>診断一覧。</summary>
        public IReadOnlyList<CoreDiagnostic> Diagnostics { get; }
    }
}
