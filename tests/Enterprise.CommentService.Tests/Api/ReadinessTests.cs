using System.Net;
using Xunit;

namespace Enterprise.CommentService.Tests.Api;

/// <summary>
/// Readiness must fail while a dependency is down (the test host points PostgreSQL and Kafka at closed ports), liveness must not,
/// and the anonymous probe must not describe the failure.
/// </summary>
public sealed class ReadinessTests(CommentServiceApiFactory factory) : IClassFixture<CommentServiceApiFactory>
{
    [Fact]
    public async Task Ready_is_503_while_dependencies_are_down_and_live_stays_200()
    {
        var client = factory.CreateClient();

        var ready = await client.GetAsync("/health/ready");
        var live = await client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        Assert.Equal("Unhealthy", await ready.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
    }
}
