using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using MyApi.Application.Common;
using MyApi.Application.Contracts.Auth;
using MyApi.Client;

namespace MyApi.Tests;

public sealed class AutomaticTokenRefreshTests
{
    [Fact]
    public async Task Concurrent_expiring_requests_share_one_refresh_before_sending()
    {
        var started = Signal();
        var release = Signal();
        using var scenario = new Scenario(expiring: true);
        scenario.OnRefresh = async _ =>
        {
            started.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(5));
            return Success(scenario.Renewed);
        };
        await scenario.LoginAsync();
        var first = scenario.Client.Api.GetAsync("api/v1/users/GetCurrentUser");
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var pending = Enumerable.Range(0, 9).Select(_ => scenario.Client.Api.GetAsync("api/v1/users/GetCurrentUser")).Append(first).ToArray();
        release.TrySetResult();
        var responses = await Task.WhenAll(pending);
        foreach (var response in responses)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            response.Dispose();
        }
        Assert.Equal(1, scenario.RefreshCalls);
        Assert.Equal(10, scenario.ApiCalls);
    }

    [Fact]
    public async Task Concurrent_401s_share_one_rotation_and_preserve_request_bodies_and_headers()
    {
        const int requests = 8;
        int arrivals = 0;
        var allExpired = Signal();
        using var scenario = new Scenario();
        scenario.OnApi = async (request, cancellationToken) =>
        {
            Assert.Equal("payload", await request.Content!.ReadAsStringAsync(cancellationToken));
            Assert.Equal("application/custom", request.Content.Headers.ContentType!.MediaType);
            Assert.Equal("request-id", Assert.Single(request.Headers.GetValues("X-Request-Id")));
            if (request.Headers.Authorization?.Parameter == "old-access")
            {
                if (Interlocked.Increment(ref arrivals) == requests) allExpired.TrySetResult();
                await allExpired.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
                return Expired();
            }
            Assert.Equal("new-access", request.Headers.Authorization?.Parameter);
            return new HttpResponseMessage(HttpStatusCode.OK);
        };
        await scenario.LoginAsync();
        var pending = Enumerable.Range(0, requests).Select(async _ =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Put, "api/v1/users/UpdateUser")
            {
                Content = new StreamContent(new MemoryStream("payload"u8.ToArray()))
            };
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/custom");
            request.Headers.Add("X-Request-Id", "request-id");
            using var response = await scenario.Client.Api.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        });
        await Task.WhenAll(pending);
        Assert.Equal(1, scenario.RefreshCalls);
        Assert.Equal(2 * requests, scenario.ApiCalls);
    }

    [Fact]
    public async Task A_second_401_is_returned_without_a_refresh_loop()
    {
        using var scenario = new Scenario { OnApi = (_, _) => Task.FromResult(Expired()) };
        await scenario.LoginAsync();
        using var response = await scenario.Client.Api.GetAsync("api/test");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(1, scenario.RefreshCalls);
        Assert.Equal(2, scenario.ApiCalls);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task Non_expiration_failures_are_never_retried(HttpStatusCode status)
    {
        using var scenario = new Scenario { OnApi = (_, _) => Task.FromResult(new HttpResponseMessage(status)) };
        await scenario.LoginAsync();
        using var response = await scenario.Client.Api.GetAsync("api/test");
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(0, scenario.RefreshCalls);
        Assert.Equal(1, scenario.ApiCalls);
        Assert.True(scenario.Client.IsAuthenticated);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Throttled_refresh_preserves_credentials_and_waits_for_Retry_After_before_another_attempt(bool httpDate)
    {
        var clock = new TestClock();
        using var scenario = new Scenario(expiring: true, clock: clock);
        scenario.OnRefresh = _ =>
        {
            var rejected = Failure(HttpStatusCode.TooManyRequests);
            rejected.Headers.RetryAfter = httpDate
                ? new RetryConditionHeaderValue(clock.GetUtcNow().AddSeconds(3))
                : new RetryConditionHeaderValue(TimeSpan.FromSeconds(3));
            return Task.FromResult(rejected);
        };
        await scenario.LoginAsync();
        var first = await Assert.ThrowsAsync<RateLimitExceededException>(() => scenario.Client.Api.GetAsync("api/test"));
        Assert.Equal(HttpStatusCode.TooManyRequests, first.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(3), first.RetryAfter);
        Assert.True(scenario.Client.IsAuthenticated);
        Assert.Equal(1, scenario.RefreshCalls);
        Assert.Equal(0, scenario.ApiCalls);

        clock.Advance(TimeSpan.FromSeconds(1));
        var waiting = await Assert.ThrowsAsync<RateLimitExceededException>(() => scenario.Client.Api.GetAsync("api/test"));
        Assert.Equal(TimeSpan.FromSeconds(2), waiting.RetryAfter);
        Assert.Equal(1, scenario.RefreshCalls);

        clock.Advance(TimeSpan.FromSeconds(2));
        scenario.OnRefresh = null;
        using var response = await scenario.Client.Api.GetAsync("api/test");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, scenario.RefreshCalls);
        Assert.Equal(1, scenario.ApiCalls);
    }

    [Fact]
    public async Task Rejected_refresh_clears_the_session_and_preserves_the_original_401()
    {
        using var scenario = new Scenario
        {
            OnRefresh = _ => Task.FromResult(Failure(HttpStatusCode.Unauthorized))
        };
        await scenario.LoginAsync();
        using var response = await scenario.Client.Api.GetAsync("api/test");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(scenario.Client.IsAuthenticated);
        using var next = await scenario.Client.Api.GetAsync("api/test");
        Assert.Equal(1, scenario.RefreshCalls);
    }

    [Fact]
    public async Task Ambiguous_network_failure_clears_credentials_instead_of_reusing_a_consumed_token()
    {
        var logger = new CollectingLogger<MyApiClient>();
        using var scenario = new Scenario(expiring: true, logger: logger)
        {
            OnRefresh = _ => throw new HttpRequestException("Simulated connection loss")
        };
        await scenario.LoginAsync();
        await Assert.ThrowsAsync<HttpRequestException>(() => scenario.Client.Api.GetAsync("api/test"));
        Assert.False(scenario.Client.IsAuthenticated);
        Assert.Equal(1, scenario.RefreshCalls);
        Assert.Equal(0, scenario.ApiCalls);
        Assert.Single(logger.Entries, entry => entry.Exception is not null);
        Assert.Equal("Faulted", logger.Entries.Last().Properties["Outcome"]);
    }

    [Fact]
    public async Task Cancelled_refresh_clears_the_session_and_does_not_send_the_protected_request()
    {
        var started = Signal();
        var logger = new CollectingLogger<MyApiClient>();
        using var scenario = new Scenario(expiring: true, logger: logger)
        {
            OnRefresh = async cancellationToken =>
            {
                started.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                return Success(Tokens("unreachable", false));
            }
        };
        await scenario.LoginAsync();
        using var cancellation = new CancellationTokenSource();
        var request = scenario.Client.Api.GetAsync("api/test", cancellation.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        Assert.False(scenario.Client.IsAuthenticated);
        Assert.Equal(0, scenario.ApiCalls);
        Assert.Equal("Cancelled", logger.Entries.Last().Properties["Outcome"]);
        Assert.DoesNotContain(logger.Entries, entry => entry.Event == "OperationFaulted");
    }

    [Fact]
    public async Task In_flight_request_cannot_be_replayed_as_a_different_login()
    {
        var started = Signal();
        var release = Signal();
        using var scenario = new Scenario
        {
            OnApi = async (_, cancellationToken) =>
            {
                started.TrySetResult();
                await release.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
                return Expired();
            }
        };
        await scenario.LoginAsync();
        var pending = scenario.Client.Api.GetAsync("api/test");
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        scenario.LoginTokens = Tokens("another-user", false);
        await scenario.LoginAsync();
        release.TrySetResult();
        using var response = await pending;
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, scenario.RefreshCalls);
        Assert.Equal(1, scenario.ApiCalls);
        Assert.True(scenario.Client.IsAuthenticated);
    }

    [Fact]
    public async Task Logout_uses_the_latest_refresh_token_and_clears_session_state()
    {
        var logger = new CollectingLogger<MyApiClient>();
        using var scenario = new Scenario(expiring: true, logger: logger);
        await scenario.LoginAsync();
        using var response = await scenario.Client.Api.GetAsync("api/test");
        await scenario.Client.LogoutAsync();
        Assert.Equal(scenario.Renewed.RefreshToken, scenario.RevokedToken);
        Assert.False(scenario.Client.IsAuthenticated);
        Assert.Contains(logger.Entries, entry => entry.Event == "OperationStarted" && Equals(entry.Properties["Operation"], "MyApiClient.RefreshAsync"));
        Assert.Equal(logger.Entries.Count(entry => entry.Event == "OperationStarted"), logger.Entries.Count(entry => entry.Event == "OperationFinished"));
        string logs = string.Join('\n', logger.Entries.Select(entry => entry.Message + string.Join(',', entry.Properties.Values)));
        foreach (string secret in new[] { "test-api-key", "user@example.com", "old-access", "old-refresh", "new-access", "new-refresh" })
            Assert.DoesNotContain(secret, logs);
    }

    [Fact]
    public async Task Credentials_are_not_sent_to_another_origin()
    {
        using var scenario = new Scenario();
        await scenario.LoginAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => scenario.Client.Api.GetAsync("https://other.example/api/test"));
        Assert.Equal(0, scenario.RefreshCalls);
        Assert.Equal(0, scenario.ApiCalls);
    }

    [Fact]
    public async Task Oversized_request_bodies_fail_before_the_first_send()
    {
        using var scenario = new Scenario(maxBodyBytes: 2);
        await scenario.LoginAsync();
        using var content = new StringContent("larger than the limit");
        await Assert.ThrowsAsync<HttpRequestException>(() => scenario.Client.Api.PostAsync("api/test", content));
        Assert.Equal(0, scenario.ApiCalls);
    }

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static LoginResponse Tokens(string prefix, bool expiring) => new()
    {
        AccessToken = prefix + "-access", RefreshToken = prefix + "-refresh",
        AccessTokenExpiresAtUtc = DateTime.UtcNow.AddMinutes(expiring ? -1 : 10),
        RefreshTokenExpiresAtUtc = DateTime.UtcNow.AddDays(7)
    };

    private static HttpResponseMessage Success(LoginResponse tokens) => new(HttpStatusCode.OK)
    {
        Content = JsonContent.Create(ApiResponse<LoginResponse>.CreateSuccess(200, "OK", tokens))
    };

    private static HttpResponseMessage Failure(HttpStatusCode status) => new(status)
    {
        Content = JsonContent.Create(ApiResponse<object>.CreateFailure((int)status, "Rejected", "AUTH_INVALID_REFRESH_TOKEN"))
    };

    private static HttpResponseMessage Expired()
    {
        var response = Failure(HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.Add(new AuthenticationHeaderValue("Bearer", "error=\"invalid_token\""));
        return response;
    }

    private sealed class Scenario : IDisposable
    {
        public MyApiClient Client { get; }
        public LoginResponse LoginTokens { get; set; }
        public LoginResponse Renewed { get; } = Tokens("new", false);
        public Func<CancellationToken, Task<HttpResponseMessage>>? OnRefresh { get; set; }
        public Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? OnApi { get; set; }
        public string? RevokedToken { get; private set; }
        public int RefreshCalls;
        public int ApiCalls;

        public Scenario(bool expiring = false, long maxBodyBytes = 1024, TimeProvider? clock = null,
            CollectingLogger<MyApiClient>? logger = null)
        {
            LoginTokens = Tokens("old", expiring);
            var transport = new StubHandler(async (request, cancellationToken) =>
            {
                Interlocked.Increment(ref ApiCalls);
                Assert.Equal("test-api-key", Assert.Single(request.Headers.GetValues("ApiKey")));
                if (OnApi is not null) return await OnApi(request, cancellationToken);
                return request.Headers.Authorization?.Parameter == Renewed.AccessToken
                    ? new HttpResponseMessage(HttpStatusCode.OK) : Expired();
            });
            var authentication = new HttpClient(new StubHandler(async (request, cancellationToken) =>
            {
                Assert.Null(request.Headers.Authorization);
                Assert.Equal("test-api-key", Assert.Single(request.Headers.GetValues("ApiKey")));
                if (request.RequestUri!.AbsolutePath.EndsWith("/Login")) return Success(LoginTokens);
                var body = await request.Content!.ReadFromJsonAsync<RefreshTokenRequest>(cancellationToken);
                if (request.RequestUri.AbsolutePath.EndsWith("/Revoke"))
                {
                    RevokedToken = body!.RefreshToken;
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = JsonContent.Create(ApiResponse<object>.CreateSuccess(200, "Signed out", null))
                    };
                }
                Assert.EndsWith("/Refresh", request.RequestUri.AbsolutePath);
                Assert.Equal(LoginTokens.RefreshToken, body!.RefreshToken);
                Interlocked.Increment(ref RefreshCalls);
                return OnRefresh is null ? Success(Renewed) : await OnRefresh(cancellationToken);
            }));
            Client = new MyApiClient(transport, authentication,
                new MyApiClientOptions { BaseAddress = new Uri("https://api.example/"), ApiKey = "test-api-key", MaxRetryBodyBytes = maxBodyBytes }, clock, logger);
        }

        public Task<ApiResponse<LoginResponse>> LoginAsync() => Client.LoginAsync(new LoginRequest { Email = "user@example.com", Password = "test" });
        public void Dispose() => Client.Dispose();
    }

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request, cancellationToken);
    }

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan duration) => _now += duration;
    }
}
