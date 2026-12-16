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
        if (exception is AppException app)
        {
            status = app.StatusCode;
            error = new ApiError(app.Code, app.Message, app.Details);
            logger.LogInformation("Business error {Code} ({Status}) trace {TraceId}", app.Code, status, traceId);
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
