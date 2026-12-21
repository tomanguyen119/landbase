using LandBase.SharedKernel;
using Microsoft.AspNetCore.Diagnostics;

namespace LandBase.Api;

/// <summary>
/// Maps expected business failures to the uniform error envelope (06-API-SPEC §2). Unexpected exceptions return a generic 500 with the
/// trace id only – never the exception message, stack or SQL text (fixes ConBase SEC-07).
/// </summary>
internal sealed class AppExceptionHandler(ILogger<AppExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception exception, CancellationToken ct)
    {
        var traceId = http.TraceIdentifier;
        ApiError error;
        int status;
        // ADR-120: a database guard met by the loser of a race (THROW "CODE: …", deadlock victim, unique index) is a business answer, not a 500.
        if (LandBase.Platform.Data.SqlErrorTranslator.Translate(exception) is { } translated)
        {
            logger.LogWarning(exception, "Database guard {Code} mapped to {Status} trace {TraceId}", translated.Code, translated.StatusCode, traceId);
            exception = translated;
        }
        if (exception is AppException app)
        {
            status = app.StatusCode;
            error = new ApiError(app.Code, app.Message, app.Details);
            logger.LogInformation("Business error {Code} ({Status}) trace {TraceId}", app.Code, status, traceId);
        }
        else if (exception is BadHttpRequestException bad)
        {
            // Malformed JSON, wrong types, missing body: the client's fault, never a 500. No parser detail is echoed back.
            status = bad.StatusCode is >= 400 and < 500 ? bad.StatusCode : StatusCodes.Status400BadRequest;
            error = new ApiError(status == 413 ? "PAYLOAD_TOO_LARGE" : "VALIDATION_ERROR", "Yêu cầu không hợp lệ (định dạng dữ liệu sai hoặc thiếu).");
        }
        else
        {
            status = StatusCodes.Status500InternalServerError;
            error = new ApiError("INTERNAL_ERROR", "Đã xảy ra lỗi hệ thống. Vui lòng liên hệ quản trị với mã truy vết.");
            logger.LogError(exception, "Unhandled exception trace {TraceId}", traceId);
        }
        http.Response.StatusCode = status;
        await http.Response.WriteAsJsonAsync(ApiResponse.Fail(error, traceId), ct);
        return true;
    }
}
