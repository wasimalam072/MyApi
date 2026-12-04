using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using MyApi.Application.Common;
using MyApi.Application.Constants;
using MyApi.Application.Contracts.Auth;
using MyApi.Client;

namespace MyApi.IntegrationTests;

public sealed class RateLimitingTests
{
    [Fact]
    public async Task Valid_JWT_requests_share_the_IP_budget_across_separate_logins()
    {
        await using var factory = await PermissionApiFactory.StartAsync(configuration: Settings(api: 3));
        using var anonymous = factory.Client();
        var request = new LoginRequest { Email = factory.AdminEmail, Password = factory.Password };
        var first = await ApiAssert.Data<LoginResponse>(anonymous.PostAsJsonAsync("/api/v1/auth/login", request));
        var second = await ApiAssert.Data<LoginResponse>(anonymous.PostAsJsonAsync("/api/v1/auth/login", request));
        using var client = factory.Client(first.AccessToken);
        await ApiAssert.Response<object>(client.GetAsync("/api/v1/users/GetCurrentUser"), HttpStatusCode.OK);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", second.AccessToken);
        await ApiAssert.Response<object>(client.GetAsync("/api/v1/users/GetCurrentUser"), HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Global_bucket_counts_failed_API_key_requests_and_returns_the_API_error_envelope()
    {
        await using var factory = await PermissionApiFactory.StartAsync(configuration: Settings(api: 2));
        using var client = factory.Client();
        client.DefaultRequestHeaders.Remove("ApiKey");
        for (int i = 0; i < 2; i++)
            await ApiAssert.Response<object>(client.GetAsync("/api/v1/users/GetCurrentUser"), HttpStatusCode.Unauthorized);

        using var rejected = await client.GetAsync("/api/v1/users/GetCurrentUser");
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.InRange(rejected.Headers.RetryAfter!.Delta!.Value.TotalSeconds, 1, 60);
        Assert.True(rejected.Headers.CacheControl?.NoStore);
        Assert.Empty(rejected.Headers.WwwAuthenticate);
        var body = await rejected.Content.ReadFromJsonAsync<ApiResponse<object>>();
        Assert.NotNull(body);
        Assert.False(body.Success);
        Assert.Equal(429, body.StatusCode);
        Assert.Equal(ErrorCodes.General.RateLimitExceeded, body.ErrorCode);
        Assert.False(string.IsNullOrWhiteSpace(body.TraceId));
    }

    [Fact]
    public async Task Login_and_registration_share_a_tighter_bucket_independent_of_token_renewal()
    {
        await using var factory = await PermissionApiFactory.StartAsync(configuration: Settings(authentication: 2, renewal: 1));
        using var client = factory.Client();
        await ApiAssert.Response<object>(client.PostAsJsonAsync("/api/v1/auth/login", new { }), HttpStatusCode.BadRequest);
        await ApiAssert.Response<object>(client.PostAsJsonAsync("/api/v1/auth/register", new { }), HttpStatusCode.BadRequest);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "untrusted-token");
        await ApiAssert.Response<object>(client.PostAsJsonAsync("/api/v1/auth/login", new { }), HttpStatusCode.TooManyRequests);
        await ApiAssert.Response<object>(client.PostAsJsonAsync("/api/v1/auth/refresh", new { }), HttpStatusCode.BadRequest);
        await ApiAssert.Response<object>(client.PostAsJsonAsync("/api/v1/auth/revoke", new { }), HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Changing_paths_tokens_or_forwarding_headers_cannot_reset_the_same_IP_bucket()
    {
        await using var factory = await PermissionApiFactory.StartAsync(configuration: Settings(api: 1));
        using var client = factory.Client();
        await ApiAssert.Response<object>(client.GetAsync("/api/v1/users/GetCurrentUser"), HttpStatusCode.Unauthorized);
        client.DefaultRequestHeaders.Add("X-Forwarded-For", "198.51.100.99");
        client.DefaultRequestHeaders.Add("X-Real-IP", "198.51.100.98");
        client.DefaultRequestHeaders.Add("Forwarded", "for=198.51.100.97");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "another-untrusted-token");
        await ApiAssert.Response<object>(client.PostAsJsonAsync("/api/v1/auth/login", new { }), HttpStatusCode.TooManyRequests);
        await ApiAssert.Response<object>(client.GetAsync("/API/unknown-route"), HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Different_connection_addresses_have_independent_budgets_and_IPv4_mapped_addresses_share_one()
    {
        await using var factory = await PermissionApiFactory.StartAsync(configuration: Settings(api: 1));
        Assert.Equal(401, (await SendFromAsync(factory, "192.0.2.10")).Response.StatusCode);
        Assert.Equal(429, (await SendFromAsync(factory, "::ffff:192.0.2.10")).Response.StatusCode);
        Assert.Equal(401, (await SendFromAsync(factory, "192.0.2.11")).Response.StatusCode);
        Assert.Equal(429, (await SendFromAsync(factory, "192.0.2.11")).Response.StatusCode);
    }

    [Fact]
    public async Task Simultaneous_requests_cannot_exceed_the_burst_capacity()
    {
        await using var factory = await PermissionApiFactory.StartAsync(configuration: Settings(api: 3));
        var requests = Enumerable.Range(0, 20).Select(_ => SendFromAsync(factory, "192.0.2.20"));
        var results = await Task.WhenAll(requests).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(3, results.Count(result => result.Response.StatusCode == 401));
        Assert.Equal(17, results.Count(result => result.Response.StatusCode == 429));
    }

    [Fact]
    public async Task An_exhausted_bucket_accepts_requests_again_after_replenishment()
    {
        var settings = Settings(api: 1);
        settings["RateLimiting:Api:ReplenishmentPeriodSeconds"] = "1";
        await using var factory = await PermissionApiFactory.StartAsync(configuration: settings);
        Assert.Equal(401, (await SendFromAsync(factory, "192.0.2.30")).Response.StatusCode);
        Assert.Equal(429, (await SendFromAsync(factory, "192.0.2.30")).Response.StatusCode);

        // Wait for the actual built-in timer; allow scheduling jitter on busy CI hosts.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        int status;
        do
        {
            await Task.Delay(100, timeout.Token);
            status = (await SendFromAsync(factory, "192.0.2.30", timeout.Token)).Response.StatusCode;
        } while (status == 429);
        Assert.Equal(401, status);
    }

    [Fact]
    public async Task Swagger_and_root_do_not_spend_API_tokens_and_remain_accessible_after_exhaustion()
    {
        await using var factory = await PermissionApiFactory.StartAsync(configuration: Settings(api: 1));
        using var client = factory.Client();
        for (int i = 0; i < 2; i++)
        {
            using var root = await client.GetAsync("/");
            using var swagger = await client.GetAsync("/swagger/v1/swagger.json");
            Assert.Equal(HttpStatusCode.OK, root.StatusCode);
            Assert.Equal(HttpStatusCode.OK, swagger.StatusCode);
            await ApiAssert.Response<object>(client.GetAsync("/api/v1/users/GetCurrentUser"),
                i == 0 ? HttpStatusCode.Unauthorized : HttpStatusCode.TooManyRequests);
        }
        using var final = await client.GetAsync("/swagger/index.html");
        Assert.Equal(HttpStatusCode.OK, final.StatusCode);
    }

    [Fact]
    public async Task Disabling_rate_limiting_disables_both_global_and_endpoint_policies()
    {
        var settings = Settings(api: 1, authentication: 1, renewal: 1);
        settings["RateLimiting:Enabled"] = "false";
        await using var factory = await PermissionApiFactory.StartAsync(configuration: settings);
        using var client = factory.Client();
        for (int i = 0; i < 3; i++)
        {
            await ApiAssert.Response<object>(client.PostAsJsonAsync("/api/v1/auth/login", new { }), HttpStatusCode.BadRequest);
            await ApiAssert.Response<object>(client.PostAsJsonAsync("/api/v1/auth/refresh", new { }), HttpStatusCode.BadRequest);
        }
    }

    [Fact]
    public async Task Swagger_documents_429_for_authentication_and_protected_endpoints()
    {
        await using var factory = await PermissionApiFactory.StartAsync(configuration: Settings());
        using var client = factory.Client();
        using var document = await JsonDocument.ParseAsync(await client.GetStreamAsync("/swagger/v1/swagger.json"));
        foreach (var path in document.RootElement.GetProperty("paths").EnumerateObject())
        {
            foreach (var operation in path.Value.EnumerateObject())
            {
                if (!operation.Value.TryGetProperty("responses", out var responses)) continue;
                Assert.True(responses.TryGetProperty("429", out _), $"Missing 429 for {operation.Name} {path.Name}");
            }
        }
    }

    [Fact]
    public async Task Throttling_a_real_refresh_does_not_revoke_or_consume_the_login_session()
    {
        await using var factory = await PermissionApiFactory.StartAsync(configuration: Settings(renewal: 1));
        using var client = new MyApiClient(factory.Server.CreateHandler(), factory.Client(), new MyApiClientOptions
        {
            BaseAddress = new Uri("https://localhost/"), ApiKey = factory.ApiKey, RefreshBeforeExpiry = TimeSpan.FromHours(1)
        });
        var login = await client.LoginAsync(new LoginRequest { Email = factory.AdminEmail, Password = factory.Password });
        Assert.True(login.Success);
        // Spend the one renewal permit without presenting a valid refresh credential.
        using var anonymous = factory.Client();
        await ApiAssert.Response<object>(anonymous.PostAsJsonAsync("/api/v1/auth/refresh", new { }), HttpStatusCode.BadRequest);

        var rejected = await Assert.ThrowsAsync<RateLimitExceededException>(() => client.Api.GetAsync("api/v1/users/GetCurrentUser"));
        Assert.True(client.IsAuthenticated);
        Assert.InRange(rejected.RetryAfter!.Value.TotalSeconds, 1, 60);
        // The same token still refreshes from a different address with its own permit.
        var context = await factory.Server.SendAsync(context =>
        {
            context.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.40");
            context.Request.Scheme = "https";
            context.Request.Method = "POST";
            context.Request.Path = "/api/v1/auth/refresh";
            context.Request.Headers["ApiKey"] = factory.ApiKey;
            context.Request.ContentType = "application/json";
            context.Request.Body = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(
                new RefreshTokenRequest { RefreshToken = login.Data!.RefreshToken }));
        });
        Assert.Equal(200, context.Response.StatusCode);
    }

    private static Task<HttpContext> SendFromAsync(PermissionApiFactory factory, string address, CancellationToken cancellationToken = default) =>
        factory.Server.SendAsync(context =>
        {
            context.Connection.RemoteIpAddress = IPAddress.Parse(address);
            context.Request.Scheme = "https";
            context.Request.Method = "GET";
            context.Request.Path = "/api/v1/users/GetCurrentUser";
            // Missing API key produces a cheap 401 if the request passes the limiter.
        }, cancellationToken);

    private static Dictionary<string, string?> Settings(int api = 100, int authentication = 10, int renewal = 10) => new()
    {
        ["RateLimiting:Enabled"] = "true",
        ["RateLimiting:Api:TokenLimit"] = api.ToString(),
        ["RateLimiting:Api:TokensPerPeriod"] = "1",
        ["RateLimiting:Api:ReplenishmentPeriodSeconds"] = "60",
        ["RateLimiting:Authentication:TokenLimit"] = authentication.ToString(),
        ["RateLimiting:Authentication:TokensPerPeriod"] = "1",
        ["RateLimiting:Authentication:ReplenishmentPeriodSeconds"] = "60",
        ["RateLimiting:TokenRenewal:TokenLimit"] = renewal.ToString(),
        ["RateLimiting:TokenRenewal:TokensPerPeriod"] = "1",
        ["RateLimiting:TokenRenewal:ReplenishmentPeriodSeconds"] = "60"
    };
}
