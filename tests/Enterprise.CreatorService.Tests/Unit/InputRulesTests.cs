using Enterprise.CreatorService.Accounts;
using Enterprise.CreatorService.Data;
using Xunit;

namespace Enterprise.CreatorService.Tests.Unit;

/// <summary>Boundary validation shared by REST and gRPC, and the derived Instagram token status.</summary>
public sealed class InputRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 12, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Email_is_trimmed() => Assert.Equal("a@example.com", InputRules.Email("  a@example.com ", new Dictionary<string, string[]>()));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("plain")]
    [InlineData("Ava <a@example.com>")] // display-name form would let one mailbox register twice
    [InlineData("a b@example.com")]
    public void Invalid_emails_are_rejected(string? value)
    {
        var errors = new Dictionary<string, string[]>();
        Assert.Null(InputRules.Email(value, errors));
        Assert.Contains("email", errors.Keys);
    }

    [Fact]
    public void Email_length_is_limited()
    {
        var errors = new Dictionary<string, string[]>();
        Assert.Null(InputRules.Email(new string('a', InputRules.MaxEmailLength) + "@example.com", errors));
        Assert.Contains("email", errors.Keys);
    }

    [Theory]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public void Display_name_length_boundary(int length, bool valid) =>
        Assert.Equal(valid, InputRules.DisplayName(new string('n', length), new Dictionary<string, string[]>()) is not null);

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData("line\nbreak")]
    public void Invalid_display_names_are_rejected(string? value) =>
        Assert.Null(InputRules.DisplayName(value, new Dictionary<string, string[]>()));

    private static Dictionary<string, string[]> InstagramErrors(string id = "123", string username = "ok.name_1", string token = "tok",
        DateTimeOffset? expires = null, string? type = null)
    {
        var errors = new Dictionary<string, string[]>();
        InputRules.Instagram(id, username, token, expires ?? new DateTimeOffset(Now).AddDays(30), type, Now, errors);
        return errors;
    }

    [Fact]
    public void Valid_instagram_connection_has_no_errors_and_normalises_the_account_type()
    {
        var errors = new Dictionary<string, string[]>();
        var result = InputRules.Instagram(" 123 ", " name ", "tok", new DateTimeOffset(Now).AddDays(1), " Business ", Now, errors);
        Assert.Empty(errors);
        Assert.Equal(("123", "name", "business"), (result.UserId, result.Username, result.AccountType));
    }

    [Fact]
    public void Each_invalid_instagram_field_is_reported_under_its_own_name()
    {
        Assert.Equal(["instagramUserId"], InstagramErrors(id: "12a").Keys);
        Assert.Equal(["username"], InstagramErrors(username: "has space").Keys);
        Assert.Equal(["accessToken"], InstagramErrors(token: "has space").Keys);
        Assert.Equal(["accessToken"], InstagramErrors(token: new string('t', InputRules.MaxInstagramTokenLength + 1)).Keys);
        Assert.Equal(["accountType"], InstagramErrors(type: "personal").Keys);
        Assert.Equal(["expiresAt"], InstagramErrors(expires: new DateTimeOffset(Now)).Keys);             // not in the future
        Assert.Equal(["expiresAt"], InstagramErrors(expires: new DateTimeOffset(Now).AddDays(366)).Keys); // too far away
    }

    [Theory]
    [InlineData(false, "valid", 1, null)]
    [InlineData(true, null, 1, InstagramTokenStatus.Revoked)]
    [InlineData(true, "valid", 1, InstagramTokenStatus.Valid)]
    [InlineData(true, "valid", -1, InstagramTokenStatus.Expired)]
    [InlineData(true, "refresh_failed", 1, "refresh_failed")]
    public void Effective_token_status(bool connected, string? stored, int expiresInHours, string? expected) =>
        Assert.Equal(expected, ProfileMapper.EffectiveTokenStatus(new CreatorAccount
        {
            Email = "a@example.com", InstagramUserId = connected ? "1" : null, InstagramTokenStatus = stored,
            InstagramTokenExpiresAt = Now.AddHours(expiresInHours),
        }, Now));
}
