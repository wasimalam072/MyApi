# JWT authentication, roles, and automatic token renewal

The API supports password login, JWT bearer authentication, role and permission checks, rotating refresh tokens, and logout. `src/MyApi.Client` supplies a reusable .NET client that renews tokens while making API calls.

## Configuration with the Options pattern

The authentication code uses typed options rather than reading individual keys from `IConfiguration`. The configuration classes map directly to these JSON sections:

| JSON section | Options class | Consumers |
| --- | --- | --- |
| `Jwt` | [JwtSettings](../src/MyApi.Infrastructure/Configuration/JwtSettings.cs) | `TokenService` signs tokens; `ConfigureJwtBearerOptions` configures their validation |
| `ApiKeyAuthentication` | [ApiKeySettings](../src/MyApi.Presentation/Authentication/ApiKeySettings.cs) | `ApiKeyMiddleware` checks the configured request header |

Your `appsettings.Development.json` can supply just the two keys:

```json
{
  "Jwt": {
    "Key": "use-a-long-secret-key-with-at-least-32-characters"
  },
  "ApiKeyAuthentication": {
    "Key": "YOUR-DEVELOPMENT-API-KEY"
  }
}
```

These are sample values. Configure real secrets through your deployment's secret provider or environment variables (`Jwt__Key` and `ApiKeyAuthentication__Key`). Options binding does not encrypt settings.

ASP.NET Core merges these sections with `appsettings.json`, where this project defines `Jwt:Issuer`, `Jwt:Audience`, token lifetimes, and `ApiKeyAuthentication:HeaderName`. The Development file is loaded when the environment is `Development`, including the supplied F5 launch profiles. Environment variables can override the merged values.

`AddInfrastructure` registers and validates `JwtSettings`; `AddPresentation` does the same for `ApiKeySettings`. Both use `ValidateOnStart()`. Startup rejects missing/short JWT keys, missing issuer/audience, invalid token lifetimes, and missing API keys/header names. The JWT key must contain at least 32 characters, access-token lifetime must be 1–60 minutes, and refresh-token lifetime must be 1–90 days.

Consumers request only the settings they use. For example, the token service receives them through its constructor:

```csharp
public TokenService(IOptions<JwtSettings> options, TimeProvider clock)
{
    _settings = options.Value;
    // The existing implementation builds signing credentials from _settings.Key.
}
```

[ConfigureJwtBearerOptions](../src/MyApi.Presentation/Authentication/ConfigureJwtBearerOptions.cs) also receives `IOptions<JwtSettings>`, so signing and validation use the same validated settings. It configures only the named `Bearer` scheme and preserves the existing authorization refresh and `401` response behavior. Configuration access remains in the registration methods that bind the sections.

This project intentionally uses `IOptions<T>` for these security settings: values remain fixed for the host lifetime. **Restart the API after changing JWT or API-key settings.** `IOptionsSnapshot<T>` recomputes scoped settings on later requests, while `IOptionsMonitor<T>` supports reload notifications; switching authentication keys to either requires a coordinated key-rotation design. The framework's named `IOptionsMonitor<JwtBearerOptions>` still obtains its values from the shared `IOptions<JwtSettings>`.

Reference: [Microsoft's Options pattern documentation](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/configuration/options?view=aspnetcore-10.0). The implementation follows the typed-options approach from the referenced [Options Pattern video](https://www.youtube.com/watch?v=-ANBMnLx9-8).

## API endpoints

All endpoints require the configured API-key header (default: `ApiKey`). Authentication endpoints use `Cache-Control: no-store`.

Requests are subject to [token-bucket rate limits](rate-limiting.md). Excess traffic receives `429` with `Retry-After` before authentication or token rotation occurs.

| Endpoint | Request | Result |
| --- | --- | --- |
| `POST /api/v1/auth/register` | Existing registration fields | Creates an account with the `User` role; does not sign in |
| `POST /api/v1/auth/login` | `email`, `password` | Returns account details, roles, permissions, and both tokens |
| `POST /api/v1/auth/refresh` | `refreshToken` | Consumes the refresh token and returns a new token pair |
| `POST /api/v1/auth/revoke` | `refreshToken` | Revokes that login's entire refresh-token family; repeated calls succeed |

Login and refresh return the existing `ApiResponse<LoginResponse>` envelope. Its `data` includes `accessToken`, `accessTokenExpiresAtUtc`, `refreshToken`, `refreshTokenExpiresAtUtc`, `userId`, `roles`, and `permissions`. Existing login fields remain unchanged.

Protected requests send `Authorization: Bearer <accessToken>`. Refresh and revoke accept the refresh credential in the JSON body and require no access token, so they still work after the access token expires. Never put tokens in URLs or logs.

```http
POST /api/v1/auth/refresh
ApiKey: <configured-api-key>
Content-Type: application/json

{ "refreshToken": "<latest-refresh-token>" }
```

Replace **both** saved tokens after each successful refresh. The old refresh token is permanently consumed. Unknown, expired, revoked, or replayed credentials return `401` with `AUTH_INVALID_REFRESH_TOKEN`; malformed requests return `400`. An invalid API key also returns `401`, without a bearer-token challenge.

## Token lifecycle and security

Access tokens are signed with HS256 and validated for signature, issuer, audience, algorithm, and expiry with zero clock skew. They expire after **15 minutes** by default (`Jwt:ExpirationMinutes`). Password sign-in uses Identity's failed-attempt and lockout rules.

Refresh tokens contain 64 cryptographically random bytes, encoded as base64url. The database stores only a SHA-256 hash, account ID, security stamp, expiry, and family ID. A fresh login creates a separate family, so signing out on one device does not sign out another device.

Rotation consumes the old token and inserts its replacement in one transaction. A database lock on the account serializes rotation and revocation across API instances. Reusing a consumed token revokes every remaining token in its family. Clients must coordinate refreshes; submitting the same refresh token concurrently is treated as reuse, even when both requests came from the legitimate client.

A family expires **seven days after login** by default (`Jwt:RefreshTokenExpirationDays`). Rotation retains that original deadline. After expiry, the user signs in again. Deleted accounts, locked accounts, and changed Identity security stamps (including password changes) cannot refresh. Keep consumed token records until their family expires so replay detection remains possible. Expired families can be removed by a retention job.

Logout and replay detection revoke refresh credentials. Already-issued JWT access tokens remain usable until their own expiry unless the account is deleted or locked. Password changes prevent renewal but do not immediately revoke an existing access JWT. Role and permission changes take effect on the next authenticated request because the API reloads authorization from the database.

Configure signing keys, API keys, database credentials, and administrator credentials through your deployment's secret store or environment variables. The shared API key is intended for trusted .NET/server clients; do not embed it in browser JavaScript. This flow does not use browser refresh-token cookies.

## Role-based authorization

The existing roles and endpoint restrictions are preserved:

| Role | Allowed operations |
| --- | --- |
| User | Read and update own profile |
| Manager | Read, create, and update users; manage ordinary users within existing role limits |
| Admin | Administrative operations, including deleting users and managing privileged roles |

Controllers combine `[Authorize(Roles = ...)]` with permission policies. A valid login without the required role/permission receives `403`; invalid or expired authentication receives `401`. Registration always assigns `User`; it never accepts an administrative role from the request. Refresh resolves current roles and permissions again before issuing the next access token. See [roles](roles.md) and [permissions](permissions.md) for the full rules.

## Reusable .NET client

Reference `src/MyApi.Client/MyApi.Client.csproj` from the consuming .NET application. Register and use it as follows in a console application's login session:

```csharp
using Microsoft.Extensions.DependencyInjection;
using MyApi.Application.Contracts.Auth;
using MyApi.Client;

var services = new ServiceCollection();
services.AddMyApiClient(options =>
{
    options.BaseAddress = new Uri("https://localhost:7142/");
    options.ApiKey = Environment.GetEnvironmentVariable("MYAPI_API_KEY")
        ?? throw new InvalidOperationException("Set MYAPI_API_KEY.");
});

using var provider = services.BuildServiceProvider();
using var loginSession = provider.CreateScope();
var client = loginSession.ServiceProvider.GetRequiredService<MyApiClient>();

var login = await client.LoginAsync(new LoginRequest
{
    Email = Environment.GetEnvironmentVariable("MYAPI_EMAIL") ?? "",
    Password = Environment.GetEnvironmentVariable("MYAPI_PASSWORD") ?? ""
});
if (!login.Success)
    throw new InvalidOperationException(login.Message);

// Subsequent requests attach credentials and renew tokens automatically as needed.
using var response = await client.Api.GetAsync("api/v1/users/GetCurrentUser");
response.EnsureSuccessStatusCode();
Console.WriteLine(await response.Content.ReadAsStringAsync());

await client.LogoutAsync();
```

`RegisterAsync` is also available. `LoginAsync` returns structured API errors such as invalid credentials or account lockout. Network/protocol failures throw exceptions. `IsAuthenticated` indicates that the client currently holds a login session.

The client refreshes on demand when an access token is within 30 seconds of expiry. If the API returns `401` with a bearer `invalid_token` challenge, it refreshes and retries the original request **once**. It does not refresh for `403`, API-key failures, arbitrary server errors, or redirects. Method, body, headers, HTTP version, and request options are preserved on retry. Request bodies are buffered before the first send, up to `MaxRetryBodyBytes` (10 MiB by default); larger authenticated uploads fail before sending and require a separate upload strategy or an explicitly increased limit.

A per-client semaphore coordinates concurrent refreshes. Requests rejected with the same old token reuse the first refresh result. A request that began under an earlier login cannot be replayed as a different login. An invalid/expired refresh clears local credentials. An ambiguous network failure or cancellation during renewal also clears them: the server may already have consumed the token. Sign in again; do not retry the old refresh credential. Logout clears local credentials even if remote revocation fails, and reports that failure to the caller.

A throttled refresh is different: `RateLimitExceededException` preserves the session and exposes `RetryAfter`. The client suppresses further refresh calls until that deadline; a later application request can try again. Ordinary API `429` responses are returned directly, without automatic retries or token renewal.

Keep **one client instance and DI scope per end-user login session**. Tokens are held in memory, not persisted across process restarts. The example keeps the scope alive from login to logout. Ordinary MVC request scopes do not persist sessions across requests; a multi-request or multi-instance application needs a separate protected per-user token store and distributed refresh coordination before using this design across those boundaries. Never register an authenticated client as a singleton shared by different users. Connection pooling belongs to `IHttpClientFactory`; credentials live outside its pooled handlers. Long-lived connections are recycled every two minutes.

Authenticated requests are restricted to the configured API origin. The factory disables cookies and automatic redirects to avoid forwarding credentials elsewhere. If constructing `MyApiClient` directly, supply a transport handler and authentication `HttpClient` configured with those same restrictions. Use HTTPS outside loopback development.

## Migration and verification

Apply the additive `20261204082347_AddRefreshTokenFamilies` migration before using login or refresh:

```sh
dotnet ef database update \
  --project src/MyApi.Persistence \
  --startup-project src/MyApi.Presentation \
  -- --environment Development

dotnet test MyApi.sln
```

The migration adds `FamilyId` and `SecurityStamp` to the existing refresh-token table and replaces the user index with a user/family index. Account and role data are preserved. Any legacy refresh rows lack a matching security stamp and require a fresh login.

Default integration tests use isolated SQLite databases. Set `MYAPI_TEST_SQLSERVER` to a local/test SQL Server connection with create/drop-database permissions to run the same API tests plus concurrent rotation/logout and authorization-write tests on SQL Server. Each factory creates and removes only its own uniquely named test database. Tests cover signed-token rejection, role restrictions, rotation, replay, expiry, logout, account changes, transaction rollback, and the .NET client's retry and concurrency behavior.

## References

The requested topics come from the supplied [playlist](https://www.youtube.com/playlist?list=PLWXMCIy8Ap7lo_RHQ73yE2ZMWx9kTdzmW). The accessible description of [Automatically Refresh Tokens in Asp.Net Core](https://www.youtube.com/watch?v=RiYOemD1pzk) describes the `HttpClientFactory`/delegating-handler approach used here. The playlist's full content was not accessible during implementation.

JWT validation follows [Microsoft's JWT bearer guidance](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/configure-jwt-bearer-authentication?view=aspnetcore-10.0), and authorization uses [ASP.NET Core roles](https://learn.microsoft.com/en-us/aspnet/core/security/authorization/roles?view=aspnetcore-10.0). Refresh rotation and reuse detection follow the security principles in [RFC 9700 section 4.14.2](https://www.rfc-editor.org/rfc/rfc9700.html#section-4.14.2); these application endpoints are not a full OAuth/OIDC authorization server. Client scope isolation follows [Microsoft's HttpClientFactory guidance](https://learn.microsoft.com/en-us/dotnet/core/extensions/httpclient-factory-troubleshooting).

Persistence pins `System.Security.Cryptography.Pkcs` to patched version `10.0.13`, overriding the older SqlClient transitive dependency flagged by [CVE-2026-70162](https://github.com/advisories/GHSA-2fmv-rv2c-59x7) and [CVE-2026-84008](https://github.com/advisories/GHSA-846f-f764-76mx).
