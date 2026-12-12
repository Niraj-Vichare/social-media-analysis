using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Enterprise.CommentService.Tests.Api;

/// <summary>
/// HTTP-level tests of the real pipeline: authentication (401), tenant isolation (404 for another tenant's data),
/// validation (400 in the ApiResponse envelope) and the envelope shape (TARGET_SPEC §2–§3).
/// </summary>
public sealed class CommentApiTests : IClassFixture<CommentServiceApiFactory>
{
    private readonly CommentServiceApiFactory _factory;

    public CommentApiTests(CommentServiceApiFactory factory)
    {
        _factory = factory;
        factory.Comments.Add(CommentServiceApiFactory.TenantA, "a-comment-1");
        factory.Comments.Add(CommentServiceApiFactory.TenantA, "a-spam-1", isSpam: true);
        factory.Comments.Add(CommentServiceApiFactory.TenantB, "b-comment-1");
        factory.Moderation.Add(CommentServiceApiFactory.TenantA, 11);
        factory.Moderation.Add(CommentServiceApiFactory.TenantB, 22);
    }

    private HttpClient Client(int? creatorId = null, string? token = null)
    {
        var client = _factory.CreateClient();
        token ??= creatorId is { } id ? _factory.Token(id) : null;
        if (token is not null) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    [Theory]
    [InlineData("GET", "/api/comments")]
    [InlineData("GET", "/api/comments/a-comment-1")]
    [InlineData("GET", "/api/moderation/queue")]
    [InlineData("PATCH", "/api/moderation/queue/11")]
    [InlineData("PATCH", "/api/comments/a-comment-1/moderation")]
    [InlineData("GET", "/api/spam/feed")]
    [InlineData("GET", "/api/analytics/overview")]
    [InlineData("GET", "/api/analytics/timeseries")]
    public async Task Every_api_endpoint_requires_a_token(string method, string path)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method == "PATCH") request.Content = JsonContent.Create(new { decision = "approve" });

        var response = await Client().SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Expired_token_is_rejected()
    {
        var response = await Client(token: _factory.Token(CommentServiceApiFactory.TenantA, expires: DateTime.UtcNow.AddMinutes(-5)))
            .GetAsync("/api/comments");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Wrong_audience_is_rejected()
    {
        var response = await Client(token: _factory.Token(CommentServiceApiFactory.TenantA, audience: "other-api")).GetAsync("/api/comments");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Token_signed_by_unknown_key_is_rejected()
    {
        var forged = _factory.Token(CommentServiceApiFactory.TenantA, key: new RsaSecurityKey(RSA.Create(2048)) { KeyId = "test-key" });
        var response = await Client(token: forged).GetAsync("/api/comments");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Health_live_is_anonymous()
    {
        var response = await Client().GetAsync("/health/live");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Own_comment_is_returned_in_camel_case_envelope()
    {
        var response = await Client(CommentServiceApiFactory.TenantA).GetAsync("/api/comments/a-comment-1");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await Json(response);
        Assert.True(body.GetProperty("success").GetBoolean());
        Assert.Equal(200, body.GetProperty("statusCode").GetInt32());
        Assert.False(string.IsNullOrEmpty(body.GetProperty("traceId").GetString()));
        Assert.Equal("a-comment-1", body.GetProperty("data").GetProperty("commentId").GetString());
        Assert.Equal(JsonValueKind.Object, body.GetProperty("data").GetProperty("signalScores").ValueKind);
    }

    [Fact]
    public async Task Another_tenants_comment_is_404_not_403()
    {
        var response = await Client(CommentServiceApiFactory.TenantA).GetAsync("/api/comments/b-comment-1");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var body = await Json(response);
        Assert.False(body.GetProperty("success").GetBoolean());
        Assert.Equal(404, body.GetProperty("statusCode").GetInt32());
    }

    [Fact]
    public async Task Client_supplied_creator_id_is_ignored()
    {
        var response = await Client(CommentServiceApiFactory.TenantA).GetAsync($"/api/comments?creatorId={CommentServiceApiFactory.TenantB}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var ids = (await Json(response)).GetProperty("data").GetProperty("items").EnumerateArray()
            .Select(i => i.GetProperty("commentId").GetString()).ToList();
        Assert.Contains("a-comment-1", ids);
        Assert.DoesNotContain("b-comment-1", ids);
    }

    [Fact]
    public async Task Moderating_another_tenants_item_is_404()
    {
        var response = await Client(CommentServiceApiFactory.TenantA)
            .PatchAsJsonAsync("/api/moderation/queue/22", new { decision = "reject" });
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Moderation_decision_is_idempotent_and_records_reviewer()
    {
        var client = Client(CommentServiceApiFactory.TenantA);

        var first = await client.PatchAsJsonAsync("/api/moderation/queue/11", new { decision = "approve", note = "legit" });
        var second = await client.PatchAsJsonAsync("/api/moderation/queue/11", new { decision = "approve", note = "legit" });

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var a = (await Json(first)).GetProperty("data");
        var b = (await Json(second)).GetProperty("data");
        Assert.Equal("approved", b.GetProperty("status").GetString());
        Assert.Equal(CommentServiceApiFactory.TenantA, b.GetProperty("reviewedBy").GetInt32());
        Assert.Equal(a.GetProperty("reviewedAt").GetString(), b.GetProperty("reviewedAt").GetString());
    }

    [Theory]
    [InlineData("/api/comments?pageSize=101", "pageSize")]
    [InlineData("/api/comments?page=0", "page")]
    [InlineData("/api/comments?status=deleted", "status")]
    [InlineData("/api/comments?sort=text", "sort")]
    [InlineData("/api/comments?isSpam=maybe", "isSpam")]
    [InlineData("/api/comments?from=2026-12-02T00:00:00Z&to=2026-12-01T00:00:00Z", "from")]
    [InlineData("/api/comments/bad%20id", "commentId")]
    [InlineData("/api/moderation/queue?status=confirmed_spam", "status")]
    [InlineData("/api/spam/feed?pageSize=1000000", "pageSize")]
    [InlineData("/api/analytics/overview?from=2020-01-01T00:00:00Z&to=2026-01-01T00:00:00Z", "from")]
    [InlineData("/api/analytics/timeseries?interval=hour", "interval")]
    public async Task Invalid_query_returns_400_envelope_with_field_errors(string url, string field)
    {
        var response = await Client(CommentServiceApiFactory.TenantA).GetAsync(url);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await Json(response);
        Assert.False(body.GetProperty("success").GetBoolean());
        Assert.Equal(400, body.GetProperty("statusCode").GetInt32());
        Assert.True(body.GetProperty("errors").TryGetProperty(field, out _), $"missing error for {field}: {body}");
    }

    [Theory]
    [InlineData("""{"decision":"maybe"}""", "decision")]
    [InlineData("""{"note":"no decision"}""", "decision")]
    public async Task Invalid_decision_body_returns_400(string json, string field)
    {
        var response = await Client(CommentServiceApiFactory.TenantA)
            .PatchAsync("/api/moderation/queue/11", new StringContent(json, System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await Json(response)).GetProperty("errors").TryGetProperty(field, out _));
    }

    [Fact]
    public async Task Note_longer_than_500_returns_400()
    {
        var response = await Client(CommentServiceApiFactory.TenantA)
            .PatchAsJsonAsync("/api/moderation/queue/11", new { decision = "reject", note = new string('n', 501) });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Malformed_json_body_returns_400_envelope_without_echoing_input()
    {
        var response = await Client(CommentServiceApiFactory.TenantA)
            .PatchAsync("/api/moderation/queue/11", new StringContent("{\"decision\": <script>", System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var raw = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("<script>", raw, StringComparison.Ordinal);
        Assert.False((await Json(response)).GetProperty("success").GetBoolean());
    }

    [Fact]
    public async Task Analytics_endpoints_return_envelopes()
    {
        var client = Client(CommentServiceApiFactory.TenantA);

        var overview = await Json(await client.GetAsync("/api/analytics/overview"));
        var series = await Json(await client.GetAsync("/api/analytics/timeseries?interval=day"));

        Assert.Equal(2, overview.GetProperty("data").GetProperty("totalComments").GetInt64());
        Assert.Equal(1, overview.GetProperty("data").GetProperty("spamComments").GetInt64());
        Assert.Equal(JsonValueKind.Array, series.GetProperty("data").ValueKind);
    }

    [Fact]
    public async Task Security_headers_and_correlation_id_are_set()
    {
        var response = await Client(CommentServiceApiFactory.TenantA).GetAsync("/api/spam/feed");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.Contains("X-Correlation-Id"));
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
    }

    [Fact]
    public async Task Comment_level_decision_reverses_a_spam_feed_item_idempotently()
    {
        var client = Client(CommentServiceApiFactory.TenantA);

        var first = await client.PatchAsJsonAsync("/api/comments/a-spam-1/moderation", new { decision = "approve" });
        var second = await client.PatchAsJsonAsync("/api/comments/a-spam-1/moderation", new { decision = "approve" });

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var data = (await Json(second)).GetProperty("data");
        Assert.Equal("a-spam-1", data.GetProperty("commentId").GetString());
        Assert.Equal("approved", data.GetProperty("moderationStatus").GetString());
    }

    [Fact]
    public async Task Comment_level_decision_on_another_tenants_comment_is_404()
    {
        var response = await Client(CommentServiceApiFactory.TenantA).PatchAsJsonAsync("/api/comments/b-comment-1/moderation", new { decision = "reject" });
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("/api/comments/a-comment-1/moderation", """{"decision":"hide"}""", "decision")]
    [InlineData("/api/comments/bad%20id/moderation", """{"decision":"approve"}""", "commentId")]
    public async Task Comment_level_decision_validation_returns_400(string url, string json, string field)
    {
        var response = await Client(CommentServiceApiFactory.TenantA)
            .PatchAsync(url, new StringContent(json, System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await Json(response)).GetProperty("errors").TryGetProperty(field, out _));
    }
}
