# Token-bucket rate limiting

The API uses ASP.NET Core's built-in token-bucket limiter. Each client IP starts with a full bucket. A request spends one token; replenishment adds tokens at the configured interval, up to capacity. An empty bucket returns `429 Too Many Requests` immediately, with no request queue.

## Default limits

Rate limiting is enabled in every environment through `src/MyApi.Presentation/appsettings.json`.

| Bucket | Applies to | Initial capacity / maximum burst | Replenishment |
| --- | --- | --- | --- |
| `Api` | All `/api` requests from one IP, including unknown API routes | 120 tokens | 60 tokens every 60 seconds |
| `Authentication` | Login and registration combined, per IP | 10 tokens | 5 tokens every 60 seconds |
| `TokenRenewal` | Refresh and revoke/logout combined, per IP | 30 tokens | 15 tokens every 60 seconds |

These are burst capacities plus refill rates, not fixed-window “requests per minute” limits. For example, a fresh general API bucket can admit 120 requests immediately. If all tokens are spent, it adds 60 at its next replenishment. Idle time cannot grow the bucket beyond 120.

Authentication endpoints require a permit from both the general API bucket and their named bucket. The global check runs first. If a named bucket rejects a request, the already-spent general token is not refunded. Requests with invalid API keys, JWTs, or model data still spend permits. New logins and different access tokens do not reset an IP's budget. Swagger and the root endpoint are outside these buckets.

The middleware runs after routing resolves endpoint policies and before API-key checks, JWT validation, database-backed authorization, and controllers. A throttled refresh never consumes or rotates its refresh token.

## Configuration

```json
"RateLimiting": {
  "Enabled": true,
  "Api": {
    "TokenLimit": 120,
    "TokensPerPeriod": 60,
    "ReplenishmentPeriodSeconds": 60
  },
  "Authentication": {
    "TokenLimit": 10,
    "TokensPerPeriod": 5,
    "ReplenishmentPeriodSeconds": 60
  },
  "TokenRenewal": {
    "TokenLimit": 30,
    "TokensPerPeriod": 15,
    "ReplenishmentPeriodSeconds": 60
  }
}
```

Override individual settings in environment-specific appsettings files or with environment variables, for example `RateLimiting__Api__TokenLimit=240`. Restart the API to apply changes. `RateLimiting__Enabled=false` disables both the general and endpoint limits.

Startup validation requires capacities from 1 to 1,000,000, replenishment counts from 1 to the bucket capacity, and periods from 1 to 86,400 seconds. Queueing is deliberately disabled. Tune the three budgets for expected traffic and shared-IP usage.

## Rejection response

```http
HTTP/1.1 429 Too Many Requests
Content-Type: application/json
Cache-Control: no-store
Retry-After: 60
```

```json
{
  "statusCode": 429,
  "success": false,
  "message": "Too many requests. Please try again later.",
  "errorCode": "RATE_LIMIT_EXCEEDED",
  "traceId": "<request-trace-id>",
  "timestampUtc": "<UTC-response-time>"
}
```

`Retry-After` comes from the rejected limiter's metadata, rounded up to a whole number of seconds. Wait at least that long before another attempt; another caller sharing the bucket may spend the next permit first. Swagger lists `429` for API controller operations. A rate-limit rejection does not include a bearer authentication challenge.

## .NET client behavior

Ordinary requests through `MyApiClient.Api` return `429` directly, including the server's headers. They do not trigger token refresh or an automatic retry.

Authentication methods throw `RateLimitExceededException`, which exposes `StatusCode = 429` and a nullable `RetryAfter`. A throttled automatic refresh preserves the current credentials and remembers the retry deadline. Other waiting requests receive the remaining delay without issuing more refresh calls. After that deadline, a new caller can attempt renewal again; no background retry or sleep is started. If the server omits `Retry-After`, the client suppresses further refresh attempts for one second.

```csharp
try
{
    using var response = await client.Api.GetAsync("api/v1/users/GetCurrentUser", cancellationToken);
    if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
    {
        // Report the delay to the caller or schedule a bounded retry in the application.
        var delay = response.Headers.RetryAfter?.Delta;
        return;
    }
    response.EnsureSuccessStatusCode();
}
catch (MyApi.Client.RateLimitExceededException exception)
{
    // An authentication/refresh call was throttled. A refresh keeps the login session.
    var delay = exception.RetryAfter;
}
```

Logout retains its existing behavior: it clears local credentials even if remote revocation fails, including a rate-limit rejection. A failed remote logout does not revoke the server-side refresh family. See [authentication](authentication.md) for session lifetime and revocation semantics.

## IP addresses and deployment

The partition key is `HttpContext.Connection.RemoteIpAddress`. IPv4-mapped IPv6 addresses are normalized to the same IPv4 bucket. Requests without a connection address share an `unknown` bucket. API keys, user IDs, paths, and raw forwarded headers are not partition keys.

The project does not enable forwarded-header processing automatically. Behind a reverse proxy, clients share the proxy's socket address unless the host explicitly configures ASP.NET Core forwarded-header middleware with trusted proxies/networks before this pipeline. Never derive a key directly from arbitrary `X-Forwarded-For` headers. Users behind NAT also share a budget.

Buckets live in each API process and reset on restart. Multiple instances enforce independent limits; use a shared gateway or distributed limiter when a single budget must apply across the deployment. These are application request limits, not a replacement for edge traffic controls. This follows the [ASP.NET Core rate-limiting middleware's documented behavior](https://learn.microsoft.com/en-us/aspnet/core/performance/rate-limit?view=aspnetcore-10.0).

## Verification

```sh
dotnet test MyApi.sln
```

Rate-limit tests enable small, isolated budgets and verify exhaustion, refill, concurrent admission, IP isolation, mapped addresses, header spoofing, valid JWT traffic, separate authentication buckets, the error envelope, Swagger, disabling limits, and preservation of refresh credentials. Existing authorization tests disable rate limiting to keep their behavior independent of request budgets. Client tests cover direct `429` responses, both `Retry-After` header forms, and retry-deadline coordination without real waits.

The supplied reference is the [rate-limiting playlist](https://www.youtube.com/playlist?list=PLWXMCIy8Ap7lgJecMV_hSXotkZmsctWyS). Search also found a matching video title, [Token Bucket Algorithm Explained | Rate Limiting Made Simple](https://www.youtube.com/watch?v=_z4UEt6A1xU). The full playlist was not accessible during implementation; the implementation uses the framework's token-bucket API.
