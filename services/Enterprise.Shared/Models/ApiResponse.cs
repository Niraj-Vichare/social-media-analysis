using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Enterprise.Shared.Models
{
    public class ApiResponse<T>
    {
        public bool Success { get; set; }
        public string Message { get; set; } = string.Empty;
        public T? Data { get; set; }
        public int StatusCode { get; set; }
        public string? TraceId { get; set; }  // correlate with logs
        public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.UtcNow;

        public static ApiResponse<T> SuccessResponse(T data, string message = "Success") =>
            new() { Success = true, Data = data, Message = message, StatusCode = 200 };

        public static ApiResponse<T> FailResponse(string message, int statusCode = 500, string? traceId = null) =>
            new() { Success = false, Message = message, StatusCode = statusCode, TraceId = traceId };
    }
}
