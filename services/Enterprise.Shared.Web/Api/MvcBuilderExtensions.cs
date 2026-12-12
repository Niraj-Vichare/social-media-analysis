using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace Enterprise.Shared.Web.Api;

/// <summary>MVC conventions shared by every REST service.</summary>
public static class MvcBuilderExtensions
{
    /// <summary>
    /// Renders model-binding failures (e.g. <c>isSpam=abc</c>, malformed JSON body) in the standard
    /// <see cref="ApiResponse{T}"/> 400 envelope. Messages are generic so request input is never echoed back.
    /// </summary>
    public static IMvcBuilder UseApiResponseForInvalidModelState(this IMvcBuilder mvc) =>
        mvc.ConfigureApiBehaviorOptions(o => o.InvalidModelStateResponseFactory = context =>
        {
            var errors = context.ModelState
                .Where(e => e.Value is { Errors.Count: > 0 })
                .ToDictionary(
                    e => string.IsNullOrEmpty(e.Key) ? "body" : JsonNamingPolicy.CamelCase.ConvertName(e.Key),
                    _ => new[] { "Invalid value." });
            var body = ApiResponse<object>.Fail("One or more validation errors occurred.",
                StatusCodes.Status400BadRequest, context.HttpContext.TraceIdentifier, errors);
            return new BadRequestObjectResult(body);
        });
}
