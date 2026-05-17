namespace Enterprise.IngestionService.Middleware
{
    public class ExceptionMiddleware
    {
        private readonly RequestDelegate _next;
        private readonly ILogger<ExceptionMiddleware> _logger;
        public ExceptionMiddleware(RequestDelegate next, ILogger<ExceptionMiddleware> logger)
        {
            _next = next;
            _logger = logger;
        }

        /// <summary>
        /// Catches any unhandled exception from downstream middleware or controllers.
        /// Logs the full exception with TraceId for correlation.
        /// Returns a consistent ApiResponse shape — never leaks stack traces to client.
        /// Maps known exception types to correct HTTP status codes:
        ///   ArgumentException       → 400
        ///   KeyNotFoundException    → 404
        ///   UnauthorizedAccess      → 401
        ///   NotImplementedException → 501
        ///   Everything else         → 500
        /// </summary>
        public async Task InvokeAsync(HttpContext context)
        {
            try
            {
                await _next(context);
            }
            catch (Exception ex)
            {
                var traceId = context.TraceIdentifier;
                _logger.LogError(ex,
                        "Unhandled exception. TraceId={TraceId} Method={Method} Path={Path}",
                        traceId,
                        context.Request.Method,
                        context.Request.Path);

                var statusCode = ResolveStatusCode(ex);
                var message = ex.Message;
                await WriteErrorResponseAsync(context, statusCode, message, traceId);
            }
        }

        private static int ResolveStatusCode(Exception exception) => exception switch
        {
            ArgumentException => 400,
            KeyNotFoundException => 404,
            UnauthorizedAccessException => 401,
            NotImplementedException => 501,
            _ => 500
        };

        private static async Task WriteErrorResponseAsync(HttpContext context, int statusCode, string message, string traceId)
        {
            context.Response.ContentType = "application/json";
            context.Response.StatusCode = statusCode;

            var clientMessage = statusCode == 500
                    ? "An unexpected error occurred. Please try again later."
                    : message;
            var response = Enterprise.Shared.Models.ApiResponse<object>.FailResponse(clientMessage, statusCode, traceId);
            await context.Response.WriteAsJsonAsync(response);
        }
    }
}
