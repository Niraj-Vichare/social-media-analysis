using System.Net;
using System.Text.Json;
using Enterprise.IngestionService.Webhooks;
using Enterprise.Shared.Contracts;
using Microsoft.Extensions.Options;
using Xunit;

namespace Enterprise.IngestionService.Tests;

/// <summary>HTTP-level behaviour of the Meta webhook (WebApplicationFactory, Testing environment).</summary>
public sealed class WebhookApiTests : IDisposable
{
    private readonly IngestionApiFactory _factory = new();
    private readonly string _payload = RepoPaths.Fixture("meta-comments-webhook.json");

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task ValidSignature_Returns200_AndQueuesOneContractValidOutboxRow()
    {
        var client = _factory.CreateClient();

        var response = await client.SendAsync(IngestionApiFactory.SignedPost(_payload));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var (topic, key, payload) = Assert.Single(_factory.Store.Outbox);
        Assert.Equal(KafkaTopics.Raw, topic);
        Assert.Equal("17999999999999999", key);
        var message = ContractJson.Deserialize<RawCommentV1>(payload);
        Assert.Equal(1002, message.CreatorId);
        Assert.Equal("webhook", message.Source);
    }

    [Fact]
    public async Task InvalidSignature_Returns401_AndQueuesNothing()
    {
        var client = _factory.CreateClient();

        var response = await client.SendAsync(IngestionApiFactory.SignedPost(_payload, secret: "some-other-secret-value-123456"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(_factory.Store.Outbox);
        Assert.Equal(0, _factory.Creators.Calls);
    }

    [Fact]
    public async Task MissingSignature_Returns401()
    {
        var client = _factory.CreateClient();

        var response = await client.SendAsync(IngestionApiFactory.SignedPost(_payload, secret: null));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(_factory.Store.Outbox);
    }

    [Fact]
    public async Task SignatureOverDifferentBytes_Returns401()
    {
        // Same JSON, re-serialized (whitespace differs): the HMAC must be over the exact raw bytes.
        var reserialized = JsonSerializer.Serialize(JsonDocument.Parse(_payload));
        var client = _factory.CreateClient();
        var signatureOfOriginal = MetaWebhookSecurity.ComputeSignatureHeader(System.Text.Encoding.UTF8.GetBytes(_payload), IngestionApiFactory.AppSecret);

        var response = await client.SendAsync(IngestionApiFactory.SignedPost(reserialized, signatureOverride: signatureOfOriginal));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task OversizedBody_Returns413_BeforeSignatureCheck()
    {
        var client = _factory.CreateClient();
        var huge = "{\"object\":\"instagram\",\"pad\":\"" + new string('x', 5000) + "\"}";

        var response = await client.SendAsync(IngestionApiFactory.SignedPost(huge));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Empty(_factory.Store.Outbox);
    }

    [Fact]
    public async Task OversizedChunkedBody_WithoutContentLength_Returns413()
    {
        var client = _factory.CreateClient();
        var request = new HttpRequestMessage(HttpMethod.Post, WebhookEndpoints.Route)
        {
            Content = new StreamContent(new MemoryStream(new byte[10_000])),
        };
        request.Headers.TransferEncodingChunked = true;

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task MalformedJson_WithValidSignature_Returns400()
    {
        var client = _factory.CreateClient();

        var response = await client.SendAsync(IngestionApiFactory.SignedPost("{\"object\":\"instagram\",\"entry\":[{"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("JsonException", body);
        Assert.DoesNotContain("LineNumber", body);
    }

    [Fact]
    public async Task DuplicateWebhook_ProducesExactlyOneOutboxRow()
    {
        var client = _factory.CreateClient();

        var first = await client.SendAsync(IngestionApiFactory.SignedPost(_payload));
        var second = await client.SendAsync(IngestionApiFactory.SignedPost(_payload));

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Single(_factory.Store.Outbox);
        using var doc = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
        Assert.Equal(1, doc.RootElement.GetProperty("data").GetProperty("duplicates").GetInt32());
    }

    [Fact]
    public async Task UnknownCreator_IsDropped_With200()
    {
        _factory.Creators.Creators.Clear();
        var client = _factory.CreateClient();

        var response = await client.SendAsync(IngestionApiFactory.SignedPost(_payload));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(_factory.Store.Outbox);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(1, doc.RootElement.GetProperty("data").GetProperty("dropped").GetInt32());
    }

    [Fact]
    public async Task CreatorServiceDown_Returns503_SoMetaRetries_AndQueuesNothing()
    {
        _factory.Creators.Down = true;
        var client = _factory.CreateClient();

        var response = await client.SendAsync(IngestionApiFactory.SignedPost(_payload));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Empty(_factory.Store.Outbox);
        Assert.DoesNotContain("down (test)", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task NonCommentChanges_AreIgnored()
    {
        var body = """{"object":"instagram","entry":[{"id":"17841405309211844","time":1797069598,"changes":[{"field":"mentions","value":{"media_id":"1","comment_id":"2"}}]}]}""";
        var client = _factory.CreateClient();

        var response = await client.SendAsync(IngestionApiFactory.SignedPost(body));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(_factory.Store.Outbox);
        Assert.Equal(0, _factory.Creators.Calls);
    }

    [Fact]
    public async Task VerifyHandshake_EchoesChallenge_OnlyForCorrectToken()
    {
        var client = _factory.CreateClient();

        var ok = await client.GetAsync($"{WebhookEndpoints.Route}?hub.mode=subscribe&hub.verify_token={IngestionApiFactory.VerifyToken}&hub.challenge=1158201444");
        var wrong = await client.GetAsync($"{WebhookEndpoints.Route}?hub.mode=subscribe&hub.verify_token=wrong&hub.challenge=1158201444");
        var empty = await client.GetAsync($"{WebhookEndpoints.Route}?hub.mode=subscribe&hub.verify_token=&hub.challenge=1158201444");

        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal("1158201444", await ok.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Forbidden, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, empty.StatusCode);
    }

    [Fact]
    public async Task RateLimit_Returns429_WhenExceeded()
    {
        _factory.Settings["Webhook:RateLimitPerMinute"] = "2";
        var client = _factory.CreateClient();

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 3; i++)
            statuses.Add((await client.SendAsync(IngestionApiFactory.SignedPost(_payload))).StatusCode);

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests], statuses);
    }

    [Fact]
    public async Task HealthLive_Returns200_WithoutDependencies()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("Meta:AppSecret", "")]
    [InlineData("Meta:AppSecret", "your_meta_app_secret_here")]
    [InlineData("Meta:VerifyToken", "")]
    [InlineData("ConnectionStrings:Default", "")]
    public void Startup_FailsFast_WhenRequiredSecretMissing(string key, string value)
    {
        using var factory = new IngestionApiFactory();
        factory.Settings[key] = value;

        var ex = Record.Exception(() => factory.CreateClient());

        Assert.NotNull(ex);
        var validation = ex as OptionsValidationException ?? ex.InnerException as OptionsValidationException;
        Assert.NotNull(validation);
        Assert.DoesNotContain(IngestionApiFactory.AppSecret, validation.Message);
    }
}
