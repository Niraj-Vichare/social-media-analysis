namespace Enterprise.Shared.Web.Api;

/// <summary>Response envelope used by every REST endpoint (TARGET_SPEC §3).</summary>
public sealed class ApiResponse<T>
{
    public bool Success { get; init; }
    public string Message { get; init; } = string.Empty;
    public T? Data { get; init; }
    public int StatusCode { get; init; }
    public string? TraceId { get; init; }
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.UtcNow;
    public IDictionary<string, string[]>? Errors { get; init; }

    public static ApiResponse<T> Ok(T data, string message = "Success", int statusCode = 200, string? traceId = null) =>
        new() { Success = true, Message = message, Data = data, StatusCode = statusCode, TraceId = traceId };

    public static ApiResponse<T> Fail(string message, int statusCode, string? traceId = null, IDictionary<string, string[]>? errors = null) =>
        new() { Success = false, Message = message, StatusCode = statusCode, TraceId = traceId, Errors = errors };
}

public sealed class PagedResult<T>
{
    public IReadOnlyList<T> Items { get; init; } = [];
    public int Page { get; init; }
    public int PageSize { get; init; }
    public long TotalCount { get; init; }
    public int TotalPages => PageSize == 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
}

/// <summary>Validated paging input: page ≥ 1, 1 ≤ pageSize ≤ 100.</summary>
public readonly record struct Paging(int Page, int PageSize)
{
    public const int MaxPageSize = 100;
    public int Offset => (Page - 1) * PageSize;

    public static Paging From(int? page, int? pageSize)
    {
        var p = page ?? 1;
        var s = pageSize ?? 20;
        var errors = new Dictionary<string, string[]>();
        if (p < 1) errors["page"] = ["page must be >= 1"];
        if (s is < 1 or > MaxPageSize) errors["pageSize"] = [$"pageSize must be between 1 and {MaxPageSize}"];
        if (errors.Count > 0) throw new RequestValidationException(errors);
        return new Paging(p, s);
    }
}

/// <summary>Maps to 400 with field errors.</summary>
public sealed class RequestValidationException(IDictionary<string, string[]> errors)
    : Exception("One or more validation errors occurred.")
{
    public IDictionary<string, string[]> Errors { get; } = errors;
    public RequestValidationException(string field, string error) : this(new Dictionary<string, string[]> { [field] = [error] }) { }
}

/// <summary>Maps to 404. Also used for resources owned by another tenant (no existence leak).</summary>
public sealed class ResourceNotFoundException(string message = "Resource not found.") : Exception(message);

/// <summary>Maps to 409.</summary>
public sealed class ResourceConflictException(string message) : Exception(message);
