using Enterprise.CommentService.Api;
using Enterprise.CommentService.Domain;
using Enterprise.Shared.Web.Api;
using Xunit;

namespace Enterprise.CommentService.Tests.Unit;

/// <summary>Boundary validation (BE-C-19 paging, allow-lists, lengths) and moderation idempotency policy.</summary>
public sealed class RequestValidationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Comment_list_defaults()
    {
        var f = RequestValidation.ValidateCommentList(new CommentListQuery());

        Assert.Equal(new Paging(1, 20), f.Paging);
        Assert.Equal(CommentSort.CreatedAt, f.Sort);
        Assert.True(f.Descending);
        Assert.Null(f.Search);
    }

    [Theory]
    [InlineData(0, 20, "page")]
    [InlineData(-1, 20, "page")]
    [InlineData(1, 0, "pageSize")]
    [InlineData(1, 101, "pageSize")]
    public void Paging_out_of_range_is_rejected(int page, int pageSize, string field)
    {
        var ex = Assert.Throws<RequestValidationException>(() => RequestValidation.ValidatePaging(page, pageSize));
        Assert.Contains(field, ex.Errors.Keys);
    }

    [Fact]
    public void Paging_upper_bound_is_accepted() => Assert.Equal(new Paging(3, 100), RequestValidation.ValidatePaging(3, 100));

    [Fact]
    public void All_invalid_fields_are_reported_together()
    {
        var q = new CommentListQuery
        {
            Page = 0, Status = "deleted", Sort = "text", Order = "sideways", Language = "en;drop", Label = "a b",
            Search = new string('x', 201),
        };

        var ex = Assert.Throws<RequestValidationException>(() => RequestValidation.ValidateCommentList(q));

        Assert.Equal(new[] { "label", "language", "order", "page", "search", "sort", "status" }, ex.Errors.Keys.Order());
    }

    [Fact]
    public void Comment_list_maps_allow_listed_values()
    {
        var q = new CommentListQuery
        {
            Status = "approved", Sort = "spamScore", Order = "asc", Search = "  hello  ", IsSpam = true,
            From = new DateTimeOffset(2026, 1, 1, 2, 0, 0, TimeSpan.FromHours(2)), To = Now,
        };

        var f = RequestValidation.ValidateCommentList(q);

        Assert.Equal(CommentSort.SpamScore, f.Sort);
        Assert.False(f.Descending);
        Assert.Equal("hello", f.Search);
        Assert.Equal(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), f.FromUtc);
        Assert.Equal(DateTimeKind.Utc, f.FromUtc!.Value.Kind);
    }

    [Fact]
    public void From_must_be_before_to() =>
        Assert.Throws<RequestValidationException>(() => RequestValidation.ValidateCommentList(new CommentListQuery { From = Now, To = Now }));

    [Theory]
    [InlineData("17841400455970147", true)]
    [InlineData("abc_DEF-1", true)]
    [InlineData("1;drop", false)]
    [InlineData("", false)]
    public void Comment_id_pattern(string id, bool valid)
    {
        if (valid) Assert.Equal(id, RequestValidation.ValidateCommentId(id));
        else Assert.Throws<RequestValidationException>(() => RequestValidation.ValidateCommentId(id));
    }

    [Fact]
    public void Comment_id_longer_than_64_is_rejected() =>
        Assert.Throws<RequestValidationException>(() => RequestValidation.ValidateCommentId(new string('1', 65)));

    [Fact]
    public void Queue_status_defaults_to_pending_and_is_allow_listed()
    {
        Assert.Equal("pending", RequestValidation.ValidateQueueQuery(null, null, null).Status);
        Assert.Equal("rejected", RequestValidation.ValidateQueueQuery(1, 10, "rejected").Status);
        Assert.Throws<RequestValidationException>(() => RequestValidation.ValidateQueueQuery(1, 10, "confirmed_spam"));
    }

    [Theory]
    [InlineData("approve", "approved")]
    [InlineData("reject", "rejected")]
    public void Decision_maps_to_status(string decision, string status) =>
        Assert.Equal(status, RequestValidation.ValidateDecision(new ModerationDecisionRequest { Decision = decision }).Status);

    [Theory]
    [InlineData(null)]
    [InlineData("Approve")]
    [InlineData("false_positive")]
    [InlineData("1")]
    public void Decision_outside_allow_list_is_rejected(string? decision) =>
        Assert.Throws<RequestValidationException>(() => RequestValidation.ValidateDecision(new ModerationDecisionRequest { Decision = decision }));

    [Fact]
    public void Note_is_limited_to_500_characters()
    {
        Assert.Equal(500, RequestValidation.ValidateDecision(new ModerationDecisionRequest { Decision = "approve", Note = new string('n', 500) }).Note!.Length);
        Assert.Throws<RequestValidationException>(() =>
            RequestValidation.ValidateDecision(new ModerationDecisionRequest { Decision = "approve", Note = new string('n', 501) }));
    }

    [Fact]
    public void Missing_body_is_rejected() => Assert.Throws<RequestValidationException>(() => RequestValidation.ValidateDecision(null));

    [Fact]
    public void Analytics_window_defaults_to_last_30_days()
    {
        var w = RequestValidation.ValidateWindow(null, null, Now);
        Assert.Equal(Now.UtcDateTime, w.ToUtc);
        Assert.Equal(Now.UtcDateTime.AddDays(-30), w.FromUtc);
    }

    [Fact]
    public void Analytics_window_is_bounded()
    {
        Assert.Throws<RequestValidationException>(() => RequestValidation.ValidateWindow(Now, Now.AddDays(-1), Now));
        Assert.Throws<RequestValidationException>(() => RequestValidation.ValidateWindow(Now.AddDays(-367), Now, Now));
        var ok = RequestValidation.ValidateWindow(Now.AddDays(-366), Now, Now);
        Assert.Equal(TimeSpan.FromDays(366), ok.ToUtc - ok.FromUtc);
    }

    [Fact]
    public void Only_day_interval_is_supported()
    {
        Assert.Equal("day", RequestValidation.ValidateInterval(null));
        Assert.Throws<RequestValidationException>(() => RequestValidation.ValidateInterval("hour"));
    }

    [Theory]
    // status, note, newStatus, newNote → noOp, resultingNote
    [InlineData("approved", null, "approved", null, true, null)]
    [InlineData("approved", "ok", "approved", null, true, "ok")]
    [InlineData("approved", "ok", "approved", "ok", true, "ok")]
    [InlineData("approved", "ok", "approved", "changed", false, "changed")]
    [InlineData("approved", "ok", "rejected", null, false, "ok")]
    [InlineData("pending", null, "approved", null, false, null)]
    public void Decision_policy_is_idempotent_for_identical_requests(
        string status, string? note, string newStatus, string? newNote, bool noOp, string? resultingNote)
    {
        var outcome = ModerationDecisionPolicy.Evaluate(status, note, newStatus, newNote);
        Assert.Equal(noOp, outcome.IsNoOp);
        Assert.Equal(newStatus, outcome.Status);
        Assert.Equal(resultingNote, outcome.Note);
    }

    [Fact]
    public void Time_zone_defaults_to_utc_and_is_shape_checked()
    {
        Assert.Equal("UTC", RequestValidation.ValidateTimeZone(null));
        Assert.Equal("America/Argentina/Buenos_Aires", RequestValidation.ValidateTimeZone("America/Argentina/Buenos_Aires"));
        foreach (var bad in new[] { "", "+05:30", "Asia/Kolkata'; --", new string('A', 65) })
            Assert.Throws<RequestValidationException>(() => RequestValidation.ValidateTimeZone(bad));
    }
}
