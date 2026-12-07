using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using MyApi.Application.Common;
using MyApi.Application.Contracts.Auth;
using MyApi.Domain.Entities;
using Serilog.Core;
using Serilog.Events;

namespace MyApi.IntegrationTests;

public sealed class LoggingTests
{
    private static Dictionary<string, string?> Settings() => new()
    {
        ["Serilog:MinimumLevel:Override:MyApi"] = "Debug"
    };

    [Fact]
    public async Task Login_logs_balanced_nested_operations_across_layers_without_credentials()
    {
        var sink = new MemorySink();
        await using var factory = await PermissionApiFactory.StartAsync(configuration: Settings(), logSink: sink);
        using var client = factory.Client();
        client.DefaultRequestHeaders.Add("X-Correlation-ID", "untrusted-client-value");
        using var response = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest
        {
            Email = factory.AdminEmail, Password = factory.Password
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string correlation = Assert.Single(response.Headers.GetValues("X-Correlation-ID"));
        Assert.True(Guid.TryParseExact(correlation, "N", out _));
        var events = sink.ForCorrelation(correlation);
        AssertLifecycle(events, "HttpRequest", "Completed");
        AssertLifecycle(events, "AuthController.Login", "Completed");
        AssertLifecycle(events, "AuthService.LoginAsync", "Completed");
        AssertLifecycle(events, "UserIdentityService.FindByEmailAsync", "Completed");
        AssertLifecycle(events, "TokenService.CreateAccessToken", "Completed");
        AssertLifecycle(events, "RefreshTokenRepository.AddAsync", "Completed");
        var starts = events.Where(IsStart).ToArray();
        Assert.Equal(starts.Length, events.Count(IsFinish));
        foreach (var start in starts)
        {
            string operationId = Property(start, "OperationId");
            Assert.Single(events, entry => IsFinish(entry) && Property(entry, "OperationId") == operationId);
            if (Property(start, "Operation") == "HttpRequest") continue;
            Assert.Contains(starts, parent => Property(parent, "OperationId") == Property(start, "ParentOperationId"));
        }
        var body = await response.Content.ReadFromJsonAsync<ApiResponse<LoginResponse>>();
        Assert.NotNull(body?.Data);
        string logs = sink.Text();
        foreach (string secret in new[] { factory.Password, factory.ApiKey, factory.AdminEmail,
                     body.Data.AccessToken, body.Data.RefreshToken, "untrusted-client-value" })
            Assert.DoesNotContain(secret, logs);
    }

    [Fact]
    public async Task Failure_logs_the_full_exception_at_the_handler_and_finishes_all_started_operations()
    {
        var sink = new MemorySink();
        var interceptor = new FailTokenInsert();
        await using var factory = await PermissionApiFactory.StartAsync(interceptor, Settings(), sink);
        using var client = factory.Client();
        interceptor.Enabled = true;
        using var response = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest
        {
            Email = factory.AdminEmail, Password = factory.Password
        });
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        string correlation = Assert.Single(response.Headers.GetValues("X-Correlation-ID"));
        var events = sink.ForCorrelation(correlation);
        AssertLifecycle(events, "HttpRequest", "Failed");
        AssertLifecycle(events, "AuthController.Login", "Faulted");
        AssertLifecycle(events, "AuthService.LoginAsync", "Faulted");
        AssertLifecycle(events, "RefreshTokenRepository.AddAsync", "Faulted");
        var exceptionEvent = Assert.Single(events, entry => entry.Exception is not null);
        Assert.Same(interceptor.Failure, exceptionEvent.Exception);
        Assert.EndsWith("GlobalExceptionHandler", Property(exceptionEvent, "SourceContext"));
        Assert.Equal(events.Count(IsStart), events.Count(IsFinish));
        string body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(interceptor.Failure.Message, body);
        Assert.DoesNotContain(factory.Password, sink.Text());
        Assert.DoesNotContain(factory.ApiKey, sink.Text());
    }

    [Fact]
    public async Task Early_API_key_and_rate_limit_rejections_still_have_request_lifetimes_and_distinct_ids()
    {
        var sink = new MemorySink();
        var settings = Settings();
        settings["RateLimiting:Enabled"] = "true";
        settings["RateLimiting:Api:TokenLimit"] = "1";
        settings["RateLimiting:Api:TokensPerPeriod"] = "1";
        settings["RateLimiting:Api:ReplenishmentPeriodSeconds"] = "60";
        await using var factory = await PermissionApiFactory.StartAsync(configuration: settings, logSink: sink);
        using var client = factory.Client();
        client.DefaultRequestHeaders.Remove("ApiKey");
        using var first = await client.GetAsync("/api/v1/users/GetCurrentUser?password=never-log-this-query");
        using var second = await client.GetAsync("/api/v1/users/GetCurrentUser");
        Assert.Equal(HttpStatusCode.Unauthorized, first.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        var ids = new HashSet<string>();
        foreach (var response in new[] { first, second })
        {
            string correlation = Assert.Single(response.Headers.GetValues("X-Correlation-ID"));
            Assert.True(ids.Add(correlation));
            var events = sink.ForCorrelation(correlation);
            AssertLifecycle(events, "HttpRequest", "Rejected");
            Assert.Equal(((int)response.StatusCode).ToString(), Property(events.Last(IsFinish), "StatusCode"));
            Assert.DoesNotContain(events, entry => IsStart(entry) && Property(entry, "Operation").StartsWith("AuthController"));
        }
        Assert.DoesNotContain("never-log-this-query", sink.Text());
    }

    private static void AssertLifecycle(LogEvent[] events, string operation, string outcome)
    {
        var matching = events.Where(entry => Property(entry, "Operation") == operation).ToArray();
        var start = Assert.Single(matching, IsStart);
        var finish = Assert.Single(matching, IsFinish);
        Assert.Equal(Property(start, "OperationId"), Property(finish, "OperationId"));
        Assert.Equal(outcome, Property(finish, "Outcome"));
        Assert.True(finish.Timestamp >= start.Timestamp);
    }

    private static bool IsStart(LogEvent entry) => entry.MessageTemplate.Text == "Operation started: {Operation}";
    private static bool IsFinish(LogEvent entry) => entry.MessageTemplate.Text.StartsWith("Operation finished.");
    private static string Property(LogEvent entry, string key) => entry.Properties.TryGetValue(key, out var value)
        ? (value as ScalarValue)?.Value?.ToString() ?? "" : "";

    private sealed class MemorySink : ILogEventSink
    {
        private readonly ConcurrentQueue<LogEvent> _events = new();
        public void Emit(LogEvent logEvent) => _events.Enqueue(logEvent);
        public LogEvent[] ForCorrelation(string correlation) => _events.Where(entry => Property(entry, "CorrelationId") == correlation).ToArray();
        public string Text() => string.Join('\n', _events.Select(entry => entry.RenderMessage() + string.Join(',', entry.Properties) + entry.Exception));
    }

    private sealed class FailTokenInsert : SaveChangesInterceptor
    {
        public bool Enabled { get; set; }
        public InvalidOperationException Failure { get; } = new("Simulated token persistence failure.");
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Enabled && eventData.Context!.ChangeTracker.Entries<RefreshToken>().Any(entry => entry.State == EntityState.Added))
                throw Failure;
            return ValueTask.FromResult(result);
        }
    }
}
