using System.Text;
using Enterprise.CreatorService.Protos;
using Enterprise.IngestionService.Configuration;
using Enterprise.IngestionService.Creators;
using Enterprise.IngestionService.Webhooks;
using Grpc.Core;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;
using CreatorGrpcClient = Enterprise.CreatorService.Protos.CreatorService.CreatorServiceClient;

namespace Enterprise.IngestionService.Tests;

/// <summary>HMAC/verify-token checks (BE-S-01/09/10).</summary>
public sealed class MetaWebhookSecurityTests
{
    private const string Secret = "test-app-secret-0123456789abcdef";
    private static readonly byte[] Body = Encoding.UTF8.GetBytes("{\"object\":\"instagram\"}");

    [Fact]
    public void ValidSignature_Passes_InEitherHexCase()
    {
        var header = MetaWebhookSecurity.ComputeSignatureHeader(Body, Secret);

        Assert.True(MetaWebhookSecurity.IsValidSignature(Body, header, Secret));
        Assert.True(MetaWebhookSecurity.IsValidSignature(Body, "sha256=" + header["sha256=".Length..].ToUpperInvariant(), Secret));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("sha1=abcdef")]
    [InlineData("sha256=")]
    [InlineData("sha256=zz")]
    [InlineData("sha256=0000000000000000000000000000000000000000000000000000000000000000")]
    [InlineData("sha256=gggggggggggggggggggggggggggggggggggggggggggggggggggggggggggggggg")]
    public void MalformedOrWrongSignature_Fails(string? header)
    {
        Assert.False(MetaWebhookSecurity.IsValidSignature(Body, header, Secret));
    }

    [Fact]
    public void EmptySecret_NeverValidates()
    {
        var header = MetaWebhookSecurity.ComputeSignatureHeader(Body, "");
        Assert.False(MetaWebhookSecurity.IsValidSignature(Body, header, ""));
    }

    [Fact]
    public void VerifyToken_ComparesExactly_AndEmptyConfiguredTokenNeverMatches()
    {
        Assert.True(MetaWebhookSecurity.IsValidVerifyToken("token-abc", "token-abc"));
        Assert.False(MetaWebhookSecurity.IsValidVerifyToken("token-abd", "token-abc"));
        Assert.False(MetaWebhookSecurity.IsValidVerifyToken("token-ab", "token-abc"));
        Assert.False(MetaWebhookSecurity.IsValidVerifyToken("", ""));
        Assert.False(MetaWebhookSecurity.IsValidVerifyToken(null, "token-abc"));
    }
}

/// <summary>gRPC creator validation: deadline, retry policy and invalid-vs-unavailable distinction (BE-S-07, X-15).</summary>
public sealed class GrpcCreatorValidatorTests
{
    private readonly CreatorGrpcClient _client = Substitute.For<CreatorGrpcClient>();

    private GrpcCreatorValidator CreateSut() => new(
        _client,
        Options.Create(new CreatorServiceOptions { CreatorMaxAttempts = 3, CreatorRetryBaseDelayMs = 1, CreatorDeadlineSeconds = 3 }),
        TimeProvider.System,
        NullLogger<GrpcCreatorValidator>.Instance);

    private static AsyncUnaryCall<ValidateCreatorResponse> Reply(ValidateCreatorResponse response) =>
        new(Task.FromResult(response), Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => { });

    private static AsyncUnaryCall<ValidateCreatorResponse> Fail(StatusCode code) =>
        new(Task.FromException<ValidateCreatorResponse>(new RpcException(new Status(code, "x"))),
            Task.FromResult(new Metadata()), () => new Status(code, "x"), () => [], () => { });

    private void Setup(params AsyncUnaryCall<ValidateCreatorResponse>[] calls)
    {
        var queue = new Queue<AsyncUnaryCall<ValidateCreatorResponse>>(calls);
        _client.ValidateCreatorAsync(Arg.Any<ValidateCreatorRequest>(), Arg.Any<Metadata>(), Arg.Any<DateTime?>(), Arg.Any<CancellationToken>())
            .Returns(_ => queue.Count > 1 ? queue.Dequeue() : queue.Peek());
    }

    private int Calls => _client.ReceivedCalls().Count();

    [Fact]
    public async Task ValidActiveCreator_ReturnsIntegerCreatorId_AndSendsEntryIdWithDeadline()
    {
        Setup(Reply(new ValidateCreatorResponse { CreatorId = "1001", IsValid = true, IsActive = true }));

        var result = await CreateSut().ValidateAsync("17841405309211844", CancellationToken.None);

        Assert.Equal(CreatorValidation.Valid(1001), result);
        _ = _client.Received(1).ValidateCreatorAsync(
            Arg.Is<ValidateCreatorRequest>(r => r.InstagramUserId == "17841405309211844"),
            Arg.Any<Metadata>(), Arg.Is<DateTime?>(d => d.HasValue && d.Value > DateTime.UtcNow), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task UnknownOrInactiveCreator_IsInvalid_NotAnError(bool isValid, bool isActive)
    {
        Setup(Reply(new ValidateCreatorResponse { CreatorId = "1001", IsValid = isValid, IsActive = isActive }));

        var result = await CreateSut().ValidateAsync("x", CancellationToken.None);

        Assert.False(result.IsValid);
    }

    [Fact]
    public async Task NotFound_IsTreatedAsInvalid()
    {
        Setup(Fail(StatusCode.NotFound));
        Assert.False((await CreateSut().ValidateAsync("x", CancellationToken.None)).IsValid);
    }

    [Fact]
    public async Task TransientFailures_AreRetried_ThenSucceed()
    {
        Setup(Fail(StatusCode.Unavailable), Fail(StatusCode.DeadlineExceeded),
            Reply(new ValidateCreatorResponse { CreatorId = "1003", IsValid = true, IsActive = true }));

        var result = await CreateSut().ValidateAsync("x", CancellationToken.None);

        Assert.Equal(1003, result.CreatorId);
        Assert.Equal(3, Calls);
    }

    [Fact]
    public async Task TransientFailures_ExhaustRetries_ThenThrowUnavailable()
    {
        Setup(Fail(StatusCode.Unavailable));

        await Assert.ThrowsAsync<CreatorServiceUnavailableException>(() => CreateSut().ValidateAsync("x", CancellationToken.None));
        Assert.Equal(3, Calls);
    }

    [Theory]
    [InlineData(StatusCode.Unauthenticated)]
    [InlineData(StatusCode.Internal)]
    [InlineData(StatusCode.Unimplemented)]
    public async Task NonTransientErrors_AreNotRetried_AndThrowUnavailable(StatusCode code)
    {
        Setup(Fail(code));

        await Assert.ThrowsAsync<CreatorServiceUnavailableException>(() => CreateSut().ValidateAsync("x", CancellationToken.None));
        Assert.Equal(1, Calls);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("-5")]
    [InlineData("0")]
    public async Task ValidCreatorWithNonIntegerId_IsAContractFailure_NotADrop(string creatorId)
    {
        Setup(Reply(new ValidateCreatorResponse { CreatorId = creatorId, IsValid = true, IsActive = true }));

        await Assert.ThrowsAsync<CreatorServiceUnavailableException>(() => CreateSut().ValidateAsync("x", CancellationToken.None));
    }
}
