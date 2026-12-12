using Microsoft.AspNetCore.Http;

namespace Enterprise.Shared.Web.Middleware;

/// <summary>Baseline security headers for JSON APIs (the gateway adds CSP for the SPA).</summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        context.Response.OnStarting(() =>
        {
            var h = context.Response.Headers;
            h["X-Content-Type-Options"] = "nosniff";
            h["X-Frame-Options"] = "DENY";
            h["Referrer-Policy"] = "no-referrer";
            h["Cache-Control"] = "no-store";
            h["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'";
            h.Remove("Server");
            return Task.CompletedTask;
        });
        return next(context);
    }
}
