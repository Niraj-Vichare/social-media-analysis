using Enterprise.Shared.Web.Api;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Enterprise.Shared.Web.Middleware;

/// <summary>
/// Converts exceptions to the ApiResponse envelope. Never echoes exception messages for unexpected errors
/// (audit BE-C-20/BE-S-11); client-facing messages come only from the dedicated exception types.
/// </summary>
public sealed class ApiExceptionHandler(ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception exception, CancellationToken ct)
    {
        var traceId = http.TraceIdentifier;
        var (status, message, errors) = exception switch
        {
            RequestValidationException v => (400, v.Message, v.Errors),
            ResourceNotFoundException nf => (404, nf.Message, null),
            ResourceConflictException c => (409, c.Message, null),
            UnauthorizedAccessException => (401, "Authentication required.", null),
            BadHttpRequestException b => (b.StatusCode, "Bad request.", null),
            OperationCanceledException when http.RequestAborted.IsCancellationRequested => (499, "Request cancelled.", null),
            _ => (500, "An unexpected error occurred.", (IDictionary<string, string[]>?)null),
        };

        if (status >= 500)
            logger.LogError(exception, "Unhandled exception. TraceId={TraceId}", traceId);
        else
            logger.LogInformation("Request failed with {Status} ({ExceptionType}). TraceId={TraceId}", status, exception.GetType().Name, traceId);

        if (http.Response.HasStarted) return false;
        http.Response.StatusCode = status;
        await http.Response.WriteAsJsonAsync(ApiResponse<object>.Fail(message, status, traceId, errors), ct);
        return true;
    }
}
