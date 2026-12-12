using Enterprise.SpamFilterDetection.Redis;
using Enterprise.SpamFilterDetection.Signals;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Enterprise.SpamFilterDetection.Tests;

/// <summary>Regression tests for each audited signal bug (X-18, X-19, BE-S-27/28/30/31/34).</summary>
public sealed class SignalTests
{
    private readonly KeywordSignal _keyword = new(NullLogger<KeywordSignal>.Instance);

    // ── Velocity (X-18 / BE-S-27) ─────────────────────────────
    [Theory]
    [InlineData("{0}")]
    [InlineData("a{b}")]
    [InlineData("}{")]
    [InlineData("{}")]
    public async Task Velocity_FormatCharactersInIds_DoNotThrow_AndKeyIsPrefixed(string hostile)
    {
        var store = new InMemorySpamSignalStore();
        var signal = new VelocitySignal(store, TimeProvider.System);

        var score = await signal.EvaluateAsync(Scorers.Comment("hello", username: hostile, userId: hostile), CancellationToken.None);

        Assert.Equal(0, score);
        Assert.Equal("spam:velocity:" + hostile, Assert.Single(store.Keys));
    }

    [Fact]
    public async Task Velocity_IsKeyedByUserId_NotUsername()
    {
        var store = new InMemorySpamSignalStore();
        var signal = new VelocitySignal(store, TimeProvider.System);

        await signal.EvaluateAsync(Scorers.Comment("x", username: "name_a", userId: "42"), CancellationToken.None);

        Assert.Equal("spam:velocity:42", Assert.Single(store.Keys));
    }

    [Fact]
    public async Task Velocity_BurstRaisesScore_RetriesOfSameCommentDoNot()
    {
        var store = new InMemorySpamSignalStore();
        var signal = new VelocitySignal(store, TimeProvider.System);
        double last = 0;
        for (var i = 0; i < 12; i++)
            last = await signal.EvaluateAsync(Scorers.Comment("x", userId: "u1", commentId: $"c{i}"), CancellationToken.None);
        Assert.Equal(1.0, last);

        var retryStore = new InMemorySpamSignalStore();
        var retrySignal = new VelocitySignal(retryStore, TimeProvider.System);
        for (var i = 0; i < 12; i++)
            last = await retrySignal.EvaluateAsync(Scorers.Comment("x", userId: "u1", commentId: "same"), CancellationToken.None);
        Assert.Equal(0, last);
    }

    [Theory]
    [InlineData(1, 0.0)]
    [InlineData(3, 0.0)]
    [InlineData(4, 0.3)]
    [InlineData(6, 0.7)]
    [InlineData(11, 1.0)]
    public void Velocity_CountMapping(long count, double expected) => Assert.Equal(expected, VelocitySignal.ScoreForCount(count));

    // ── Keyword (X-19 / BE-S-28) ──────────────────────────────
    [Theory]
    [InlineData("absolutely wonderful photography, breathtaking")]   // long lower-case words were flagged as "shouting"
    [InlineData("Absolutely Wonderful Photography")]
    [InlineData("Been following you for 2 years and your content keeps getting better!")]
    [InlineData("This deserves way more likes. The algorithm is sleeping on you")]
    public void Keyword_OrdinaryText_ScoresZero(string text)
    {
        Assert.Empty(_keyword.MatchedPatterns(text));
    }

    [Fact]
    public void Keyword_ShoutingIsCaseSensitive()
    {
        Assert.Contains("shouting", _keyword.MatchedPatterns("this is WONDERFUL"));
        Assert.DoesNotContain("shouting", _keyword.MatchedPatterns("this is wonderful"));
    }

    [Theory]
    [InlineData("Win free iPhone click bio", new[] { "prize_bait", "free_offer", "link_in_bio" })]
    [InlineData("Check DM for promotion", new[] { "dm_solicitation", "growth_offer", "promotion" })]
    [InlineData("Follow my page for growth", new[] { "follow_solicitation", "growth_offer" })]
    [InlineData("FOLLOW ME", new[] { "follow_solicitation" })]   // case-insensitive phrases still match upper case
    public void Keyword_SpamPhrases_Match(string text, string[] expected)
    {
        var matched = _keyword.MatchedPatterns(text);
        foreach (var name in expected) Assert.Contains(name, matched);
    }

    [Fact]
    public async Task Keyword_SinglePhraseIsReviewLevel_TwoPhrasesSaturate()
    {
        Assert.Equal(0.6, await _keyword.EvaluateAsync(Scorers.Comment("dm me"), CancellationToken.None), precision: 6);
        Assert.Equal(1.0, await _keyword.EvaluateAsync(Scorers.Comment("dm me, link in bio"), CancellationToken.None), precision: 6);
        Assert.Equal(0.0, await _keyword.EvaluateAsync(Scorers.Comment(""), CancellationToken.None));
    }

    [Fact]
    public void Keyword_PathologicalInput_CompletesQuickly()
    {
        var text = new string('a', 5000) + "!" + new string(' ', 2000);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        _keyword.MatchedPatterns(text);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2));
        Assert.All(KeywordPatternCatalog.Patterns, p => Assert.Equal(KeywordPatternCatalog.MatchTimeout, p.Regex.MatchTimeout));
    }

    // ── Duplicate (BE-S-30) ───────────────────────────────────
    [Fact]
    public async Task Duplicate_SameUserRepeatingText_IsDetected_RegardlessOfCaseAndPunctuation()
    {
        var store = new InMemorySpamSignalStore();
        var signal = new DuplicateHashSignal(store);

        var first = await signal.EvaluateAsync(Scorers.Comment("Check out my new travel vlog today", userId: "u1"), CancellationToken.None);
        var second = await signal.EvaluateAsync(Scorers.Comment("check out my NEW travel vlog today!!!", userId: "u1"), CancellationToken.None);
        var third = await signal.EvaluateAsync(Scorers.Comment("Check out my new travel vlog today.", userId: "u1"), CancellationToken.None);

        Assert.Equal(0, first);
        Assert.Equal(0.8, second);
        Assert.Equal(1.0, third);
    }

    [Fact]
    public async Task Duplicate_CrossUserCopies_ScoreLower_AndRetriesAreIdempotent()
    {
        var store = new InMemorySpamSignalStore();
        var signal = new DuplicateHashSignal(store);
        const string text = "Amazing content keep going";

        double score = 0;
        for (var i = 0; i < 3; i++)
            score = await signal.EvaluateAsync(Scorers.Comment(text, userId: $"u{i}", commentId: $"c{i}"), CancellationToken.None);
        Assert.Equal(0.5, score);

        var retry = await signal.EvaluateAsync(Scorers.Comment(text, userId: "u0", commentId: "c0"), CancellationToken.None);
        Assert.Equal(0.5, retry); // same comment id again: no inflation
    }

    [Theory]
    [InlineData("nice!")]
    [InlineData("😍😍😍")]
    [InlineData("so beautiful")]
    public async Task Duplicate_ShortGenericText_IsNotFingerprinted(string text)
    {
        var store = new InMemorySpamSignalStore();
        Assert.Equal(0, await new DuplicateHashSignal(store).EvaluateAsync(Scorers.Comment(text), CancellationToken.None));
        Assert.Equal(0, store.TextCalls);
    }

    [Fact]
    public void Fingerprint_NormalizesEquivalentTexts()
    {
        Assert.Equal(TextFingerprint.Normalize("Follow   ME!!! now"), TextFingerprint.Normalize("follow me now"));
        Assert.Equal(64, TextFingerprint.Hash("x").Length);
    }

    // ── Username (BE-S-34) ────────────────────────────────────
    [Theory]
    [InlineData("darwin_photos", 0.0)]
    [InlineData("edwin.travels", 0.0)]
    [InlineData("freedom_rider", 0.0)]
    [InlineData("travel_vibe_243", 0.0)]
    [InlineData("win_free_iphone_now", 0.6)]
    [InlineData("free_followers_2024", 1.0)]
    [InlineData("ab", 0.3)]
    [InlineData("{0}{1}", 0.0)]
    public void Username_UsesWordBoundaries(string username, double expected)
    {
        Assert.Equal(expected, UsernamePatternSignal.Score(username), precision: 6);
    }

    [Fact]
    public void RedisKeys_AreInSpamNamespace()
    {
        Assert.StartsWith(SpamRedisKeys.Prefix, SpamRedisKeys.Velocity("1"));
        Assert.StartsWith(SpamRedisKeys.Prefix, SpamRedisKeys.DuplicateComments("h"));
        Assert.StartsWith(SpamRedisKeys.Prefix, SpamRedisKeys.DuplicateUsers("h"));
    }
}
