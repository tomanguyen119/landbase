namespace LandBase.SharedKernel;

/// <summary>Base exception for expected business failures. Mapped to a uniform API error response (06-API-SPEC §2).</summary>
public abstract class AppException : Exception
{
    protected AppException(string code, string message, int statusCode, IReadOnlyDictionary<string, string[]>? details = null)
        : base(message)
    {
        Code = code;
        StatusCode = statusCode;
        Details = details;
    }

    public string Code { get; }
    public int StatusCode { get; }
    public IReadOnlyDictionary<string, string[]>? Details { get; }
}

public sealed class ValidationException : AppException
{
    public ValidationException(string message, IReadOnlyDictionary<string, string[]>? details = null)
        : base("VALIDATION_ERROR", message, 400, details) { }

    public static ValidationException For(string field, string message) =>
        new(message, new Dictionary<string, string[]> { [field] = [message] });
}

/// <summary>Also used for records outside the caller's data scope (05-AUTHORIZATION §3.7): never reveal existence.</summary>
public sealed class NotFoundException(string entity, object id)
    : AppException("NOT_FOUND", $"{entity} '{id}' không tồn tại hoặc bạn không có quyền truy cập.", 404);

public sealed class ForbiddenException(string message = "Bạn không có quyền thực hiện thao tác này.")
    : AppException("FORBIDDEN", message, 403);

public sealed class UnauthorizedException(string message = "Phiên đăng nhập không hợp lệ.")
    : AppException("UNAUTHORIZED", message, 401);

public sealed class ConflictException(string message, string code = "CONFLICT")
    : AppException(code, message, 409);

/// <summary>An update without the rowVersion it must carry (06 §1.7): 428 ROW_VERSION_REQUIRED.</summary>
public sealed class RowVersionRequiredException()
    : AppException("ROW_VERSION_REQUIRED", "Thiếu rowVersion của bản ghi (tải lại bản ghi rồi gửi kèm).", 428);

/// <summary>The record changed since the client read it (06 §1.7): 409 CONCURRENCY_CONFLICT.</summary>
public sealed class ConcurrencyConflictException()
    : AppException("CONCURRENCY_CONFLICT", "Bản ghi đã bị người khác thay đổi. Tải lại rồi thử lại.", 409);

public sealed class BusinessRuleException(string code, string message, IReadOnlyDictionary<string, string[]>? details = null)
    : AppException(code, message, 422, details);

/// <summary>
/// A legal / tax / accounting / business rule has no approved, effective value for the requested scope and date.
/// The system never substitutes a default (ADR-005): the operation is blocked until an authorised person configures the rule.
/// </summary>
public sealed class RuleNotConfiguredException(string ruleCode, DateOnly businessDate)
    : AppException("RULE_NOT_CONFIGURED",
        $"Quy tắc '{ruleCode}' chưa được cấu hình và phê duyệt cho phạm vi này tại ngày {businessDate:dd/MM/yyyy}.", 422,
        new Dictionary<string, string[]> { ["ruleCode"] = [ruleCode] })
{
    public string RuleCode { get; } = ruleCode;
}

/// <summary>An external dependency failed; nothing was changed.</summary>
public sealed class UpstreamException(string code, string message)
    : AppException(code, message, 503);

/// <summary>The permission needs a recent re-authentication (05 §5.3). The client calls POST /api/v1/security/step-up and retries.</summary>
public sealed class StepUpRequiredException(string permissionCode)
    : AppException("STEP_UP_REQUIRED", "Thao tác này cần xác thực lại.", 403,
        new Dictionary<string, string[]> { ["permission"] = [permissionCode] });

/// <summary>A 403 with a specific code (USER_TYPE_FORBIDDEN, LEGAL_ENTITY_FORBIDDEN, PASSWORD_CHANGE_REQUIRED, AUTH_ACCOUNT_LOCKED…).</summary>
public sealed class AccessDeniedException(string code, string message)
    : AppException(code, message, 403);

/// <summary>A 401 with a specific code (AUTH_INVALID_CREDENTIALS, AUTH_REFRESH_REUSED…). Never says which part was wrong.</summary>
public sealed class AuthenticationFailedException(string code, string message)
    : AppException(code, message, 401);

/// <summary>The request body itself is refused: PAYLOAD_TOO_LARGE (413), DOC_FILE_TYPE_NOT_ALLOWED (415).</summary>
public sealed class PayloadRejectedException(string code, string message, int statusCode)
    : AppException(code, message, statusCode);
