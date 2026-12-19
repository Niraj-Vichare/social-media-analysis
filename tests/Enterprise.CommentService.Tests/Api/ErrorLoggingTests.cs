using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using Enterprise.CommentService.Persistence;
using Enterprise.Shared.Web.Auth;
using Enterprise.Shared.Web.Middleware;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Enterprise.CommentService.Tests.Api;

/// <summary>
/// Expected 4xx failures must not be logged as errors (they would drown real incidents), while genuine 5xx failures must
/// still be logged at Error with the exception, exactly once, by <see cref="ApiExceptionHandler"/>.
/// </summary>
public sealed class ErrorLoggingTests : IClassFixture<CommentServiceApiFactory>
{
    private readonly CommentServiceApiFactory _factory;

    public ErrorLoggingTests(CommentServiceApiFactory factory) => _factory = factory;

    private (HttpClient Client, CapturingLoggerProvider Logs) Create(Action<IServiceCollection>? configure = null)
    {
        var logs = new CapturingLoggerProvider();
        var app = _factory.WithWebHostBuilder(b => b
            .ConfigureLogging(l => l.AddProvider(logs))
            .ConfigureTestServices(s => configure?.Invoke(s)));
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", _factory.Token(CommentServiceApiFactory.TenantA));
        return (client, logs);
    }

    [Fact]
    public async Task Validation_failure_is_logged_once_at_information_without_an_error_entry()
    {
        var (client, logs) = Create();

        var response = await client.GetAsync("/api/comments?pageSize=101");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain(logs.Entries, e => e.Level >= LogLevel.Error);
        Assert.DoesNotContain(logs.Entries, e => e.Category == SmaAuthExtensions.FrameworkExceptionHandlerLogCategory);
        var handled = Assert.Single(logs.Entries, e => e.Category == typeof(ApiExceptionHandler).FullName);
        Assert.Equal(LogLevel.Information, handled.Level);
        Assert.Null(handled.Exception);
    }

    [Fact]
    public async Task Unexpected_failure_is_still_logged_once_at_error_with_the_exception()
    {
        var failing = Substitute.For<ICommentReadRepository>();
        failing.GetCommentAsync(default, default!, default).ThrowsAsyncForAnyArgs(new InvalidOperationException("boom"));
        var (client, logs) = Create(s =>
        {
            s.RemoveAll<ICommentReadRepository>();
            s.AddSingleton(failing);
        });

        var response = await client.GetAsync("/api/comments/a-comment-1");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain("boom", await response.Content.ReadAsStringAsync());
        var errors = logs.Entries.Where(e => e.Level >= LogLevel.Error).ToList();
        var error = Assert.Single(errors);
        Assert.Equal(typeof(ApiExceptionHandler).FullName, error.Category);
        Assert.IsType<InvalidOperationException>(error.Exception);
    }

    private sealed record LogEntry(string Category, LogLevel Level, Exception? Exception);

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        private readonly ConcurrentQueue<LogEntry> _entries = new();
        public IReadOnlyCollection<LogEntry> Entries => _entries.ToArray();
        public ILogger CreateLogger(string categoryName) => new Logger(categoryName, _entries);
        public void Dispose() { }

        private sealed class Logger(string category, ConcurrentQueue<LogEntry> sink) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter) => sink.Enqueue(new LogEntry(category, logLevel, exception));
        }
    }
}
