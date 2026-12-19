using Enterprise.CommentService.Api;
using Enterprise.CommentService.Api.Controllers;
using Enterprise.CommentService.Persistence;
using Enterprise.Shared.Web.Api;
using Enterprise.Shared.Web.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using NSubstitute;
using Xunit;

namespace Enterprise.CommentService.Tests.Unit;

/// <summary>Controllers pass ONLY ICurrentCreator.CreatorId to the data layer and map "not mine / not found" to 404 (X-05).</summary>
public sealed class ControllerTenantScopingTests
{
    private const int Tenant = 1001;
    private readonly ICurrentCreator _creator = Substitute.For<ICurrentCreator>();
    private readonly ICommentReadRepository _comments = Substitute.For<ICommentReadRepository>();
    private readonly IModerationRepository _moderation = Substitute.For<IModerationRepository>();

    public ControllerTenantScopingTests() => _creator.CreatorId.Returns(Tenant);

    private static T WithContext<T>(T controller) where T : ControllerBase
    {
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { TraceIdentifier = "trace-1" } };
        return controller;
    }

    [Fact]
    public async Task Comment_list_is_scoped_to_current_creator()
    {
        _comments.GetCommentsAsync(default, default!, default).ReturnsForAnyArgs(new PagedResult<CommentDto> { Page = 1, PageSize = 20 });
        var controller = WithContext(new CommentsController(_comments, _moderation, _creator));

        var result = await controller.List(new CommentListQuery(), CancellationToken.None);

        await _comments.Received(1).GetCommentsAsync(Tenant, Arg.Any<CommentFilter>(), Arg.Any<CancellationToken>());
        var body = Assert.IsType<ApiResponse<PagedResult<CommentDto>>>(Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.True(body.Success);
        Assert.Equal("trace-1", body.TraceId);
    }

    [Fact]
    public async Task Foreign_or_missing_comment_is_404()
    {
        _comments.GetCommentAsync(Tenant, "other-tenant-comment", Arg.Any<CancellationToken>()).Returns((CommentDetailDto?)null);
        var controller = WithContext(new CommentsController(_comments, _moderation, _creator));

        await Assert.ThrowsAsync<ResourceNotFoundException>(() => controller.Get("other-tenant-comment", CancellationToken.None));
        await _comments.Received(1).GetCommentAsync(Tenant, "other-tenant-comment", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Spam_feed_and_analytics_are_scoped_to_current_creator()
    {
        _comments.GetSpamFeedAsync(default, default, default).ReturnsForAnyArgs(new PagedResult<CommentDto>());
        _comments.GetOverviewAsync(default, default, default).ReturnsForAnyArgs(new AnalyticsOverviewDto { Languages = [], Labels = [] });
        _comments.GetTimeseriesAsync(default, default, default!, default).ReturnsForAnyArgs(Array.Empty<TimeseriesPointDto>());

        await WithContext(new SpamController(_comments, _creator)).Feed(null, null, CancellationToken.None);
        var analytics = WithContext(new AnalyticsController(_comments, _creator, TimeProvider.System));
        await analytics.Overview(null, null, CancellationToken.None);
        await analytics.Timeseries(null, null, null, null, CancellationToken.None);

        await _comments.Received(1).GetSpamFeedAsync(Tenant, new Paging(1, 20), Arg.Any<CancellationToken>());
        await _comments.Received(1).GetOverviewAsync(Tenant, Arg.Any<TimeWindow>(), Arg.Any<CancellationToken>());
        await _comments.Received(1).GetTimeseriesAsync(Tenant, Arg.Any<TimeWindow>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Moderation_decision_uses_current_creator_as_tenant_and_reviewer()
    {
        _moderation.ApplyDecisionAsync(Tenant, 7, "approved", "fine", Arg.Any<CancellationToken>())
            .Returns(new ModerationItemDto
            {
                QueueId = 7, CommentId = "c", PostId = "p", Username = "u", Text = "t", Reason = "r", Status = "approved", ReviewedBy = Tenant,
            });
        var controller = WithContext(new ModerationController(_moderation, _creator));

        var result = await controller.Decide(7, new ModerationDecisionRequest { Decision = "approve", Note = "fine" }, CancellationToken.None);

        var body = Assert.IsType<ApiResponse<ModerationItemDto>>(Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.Equal(Tenant, body.Data!.ReviewedBy);
    }

    [Fact]
    public async Task Moderation_decision_on_foreign_item_is_404()
    {
        _moderation.ApplyDecisionAsync(default, default, default!, default, default).ReturnsForAnyArgs((ModerationItemDto?)null);
        var controller = WithContext(new ModerationController(_moderation, _creator));

        await Assert.ThrowsAsync<ResourceNotFoundException>(() =>
            controller.Decide(99, new ModerationDecisionRequest { Decision = "reject" }, CancellationToken.None));
        await _moderation.Received(1).ApplyDecisionAsync(Tenant, 99, "rejected", null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Invalid_input_never_reaches_the_data_layer()
    {
        var controller = WithContext(new ModerationController(_moderation, _creator));

        await Assert.ThrowsAsync<RequestValidationException>(() =>
            controller.Decide(1, new ModerationDecisionRequest { Decision = "delete" }, CancellationToken.None));
        await Assert.ThrowsAsync<RequestValidationException>(() => controller.Queue(0, 500, null, CancellationToken.None));
        await _moderation.DidNotReceiveWithAnyArgs().ApplyDecisionAsync(default, default, default!, default, default);
        await _moderation.DidNotReceiveWithAnyArgs().GetQueueAsync(default, default, default!, default);
    }

    [Fact]
    public async Task Comment_level_decision_is_scoped_to_current_creator()
    {
        _moderation.DecideCommentAsync(Tenant, "c1", "approved", null, Arg.Any<CancellationToken>()).Returns(true);
        _comments.GetCommentAsync(Tenant, "c1", Arg.Any<CancellationToken>()).Returns(new CommentDetailDto
        {
            CommentId = "c1", PostId = "p", Username = "u", Text = "t", Language = "en", ContentLabel = "positive", ContentTier = "tier1",
            ModerationStatus = "approved", SignalScores = new Dictionary<string, double>(), TriggeredSignals = [], DegradedServices = [],
        });
        var controller = WithContext(new CommentsController(_comments, _moderation, _creator));

        var result = await controller.Decide("c1", new ModerationDecisionRequest { Decision = "approve" }, CancellationToken.None);

        var body = Assert.IsType<ApiResponse<CommentDetailDto>>(Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.Equal("approved", body.Data?.ModerationStatus);
        await _moderation.Received(1).DecideCommentAsync(Tenant, "c1", "approved", null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Comment_level_decision_on_foreign_comment_is_404()
    {
        _moderation.DecideCommentAsync(default, default!, default!, default, default).ReturnsForAnyArgs(false);
        var controller = WithContext(new CommentsController(_comments, _moderation, _creator));

        await Assert.ThrowsAsync<ResourceNotFoundException>(() =>
            controller.Decide("other", new ModerationDecisionRequest { Decision = "reject" }, CancellationToken.None));
        await _comments.DidNotReceiveWithAnyArgs().GetCommentAsync(default, default!, default);
    }

    [Fact]
    public async Task Comment_level_decision_validates_before_the_data_layer()
    {
        var controller = WithContext(new CommentsController(_comments, _moderation, _creator));

        await Assert.ThrowsAsync<RequestValidationException>(() =>
            controller.Decide("bad id", new ModerationDecisionRequest { Decision = "approve" }, CancellationToken.None));
        await Assert.ThrowsAsync<RequestValidationException>(() =>
            controller.Decide("c1", new ModerationDecisionRequest { Decision = "hide" }, CancellationToken.None));
        await _moderation.DidNotReceiveWithAnyArgs().DecideCommentAsync(default, default!, default!, default, default);
    }
}
