using Grpc.Core;

namespace Enterprise.CreatorService.Tests.TestSupport;

/// <summary>Minimal <see cref="ServerCallContext"/> for calling the gRPC service class directly.</summary>
internal sealed class FakeServerCallContext(CancellationToken ct = default) : ServerCallContext
{
    protected override string MethodCore => "/creator.validation.v1.CreatorService/Test";
    protected override string HostCore => "localhost";
    protected override string PeerCore => "ipv4:127.0.0.1:1";
    protected override DateTime DeadlineCore => DateTime.MaxValue;
    protected override Metadata RequestHeadersCore => [];
    protected override CancellationToken CancellationTokenCore => ct;
    protected override Metadata ResponseTrailersCore { get; } = [];
    protected override Status StatusCore { get; set; }
    protected override WriteOptions? WriteOptionsCore { get; set; }
    protected override AuthContext AuthContextCore => new(null, new Dictionary<string, List<AuthProperty>>());
    protected override ContextPropagationToken CreatePropagationTokenCore(ContextPropagationOptions? options) => throw new NotSupportedException();
    protected override Task WriteResponseHeadersAsyncCore(Metadata responseHeaders) => Task.CompletedTask;
}
