using Microsoft.AspNetCore.Http;

namespace Enterprise.Shared.Web.Auth;

/// <summary>
/// The authenticated tenant. The creator id comes ONLY from the validated JWT `sub` claim — never from
/// query string, body or headers (TARGET_SPEC §2, audit X-05).
/// </summary>
public interface ICurrentCreator
{
    int CreatorId { get; }
    string? SessionId { get; }
}

public sealed class HttpCurrentCreator(IHttpContextAccessor accessor) : ICurrentCreator
{
    public int CreatorId
    {
        get
        {
            var user = accessor.HttpContext?.User;
            var sub = user?.FindFirst(SmaClaims.Subject)?.Value;
            if (user?.Identity?.IsAuthenticated != true || !int.TryParse(sub, out var id) || id < 1)
                throw new UnauthorizedAccessException("No authenticated creator.");
            return id;
        }
    }

    public string? SessionId => accessor.HttpContext?.User.FindFirst(SmaClaims.SessionId)?.Value;
}

public static class SmaClaims
{
    public const string Subject = "sub";
    public const string SessionId = "sid";
    public const string Email = "email";
    public const string Name = "name";
}
