using Enterprise.Shared.Web.Api;

namespace Enterprise.CreatorService.Security;

/// <summary>
/// CSRF defence for cookie-authenticated endpoints (refresh, logout, logout-all; TARGET_SPEC §2): requires
/// <c>X-Requested-With: sma-web</c>. A cross-site form cannot set custom headers, and a cross-site script cannot
/// send one without a CORS preflight that this service does not grant. Complements SameSite=Strict.
/// Rejects with 403 in the standard envelope.
/// </summary>
public sealed class CsrfHeaderFilter : IEndpointFilter
{
    /// <summary>Header name.</summary>
    public const string HeaderName = "X-Requested-With";

    /// <summary>Required value (exact, case-sensitive).</summary>
    public const string ExpectedValue = "sma-web";

    /// <inheritdoc />
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var values = http.Request.Headers[HeaderName];
        if (values.Count != 1 || !string.Equals(values[0], ExpectedValue, StringComparison.Ordinal))
        {
            return Results.Json(ApiResponse<object>.Fail("Missing or invalid X-Requested-With header.",
                StatusCodes.Status403Forbidden, http.TraceIdentifier), statusCode: StatusCodes.Status403Forbidden);
        }
        return await next(context);
    }
}
