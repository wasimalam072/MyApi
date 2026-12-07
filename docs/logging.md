# Logging and method lifetimes

MyApi uses `ILogger<T>` in its code and Serilog in the API host. Logs go to the console and rotating JSON text files. The reusable .NET client uses the logging provider configured by its consuming application.

An instrumented operation follows this sequence:

```text
Operation started
  Business events and nested method calls
  Method returns, throws, or is cancelled
  The method's own finally block completes
Operation finished: outcome, elapsed milliseconds, status when available
```

Logging surrounds the full awaited operation. It does not continuously print every executed line. Add meaningful business events inside a method when intermediate progress matters.

## Coverage by project

| Project | What is logged | Normal level |
| --- | --- | --- |
| Presentation | Whole HTTP requests, controller actions, application startup/shutdown, and unexpected API exceptions | Information; exceptions at Error/Critical |
| Application | Authentication, user management, role management, and permission management service methods | Information |
| Application | Effective-permission queries and user-response mapping | Debug |
| Infrastructure | JWT creation, refresh-token generation, and token hashing | Debug; credential values are excluded |
| Persistence | Identity adapter methods, authorization repositories, and refresh-token repositories | Debug |
| Persistence | Identity seeding | Information |
| Client | Register, login, logout, token refresh, and authenticated HTTP sends | Information; individual authentication POST operations at Debug |
| Domain | No logger: entities and constants remain independent of logging infrastructure | — |

DTO properties, migrations, constructors, and small private mapping helpers are not separately instrumented. Their work is included in the surrounding operation's duration. Database SQL command logging remains at Warning; sensitive-data logging is not enabled.

## Outcomes and fields

| Outcome | Meaning | Finish level |
| --- | --- | --- |
| `Completed` | The method returned normally; an HTTP/API status, when supplied, is below 400 | The operation's Information or Debug level |
| `Rejected` | An expected rejection, such as validation, invalid credentials, a concurrency conflict, or rate limiting | Warning |
| `Failed` | A returned status of 500 or higher | Error |
| `Faulted` | An unexpected exception escaped the method | Error |
| `Cancelled` | An `OperationCanceledException` occurred while the supplied caller token was cancelled, or the HTTP request was aborted | The operation's normal level |
| `Incomplete` | A manually created operation was disposed without marking its outcome | Warning |

`Completed` describes normal execution, not every possible business result. For example, a successful lookup may return no matching account. Service API responses record their status; authorization and refresh-token write conflicts are logged with status 409 at the repository boundary.

Each operation has these structured fields:

| Field | Use |
| --- | --- |
| `Operation` | Method or operation name, for example `AuthService.LoginAsync` |
| `OperationId` | Unique identifier shared by this operation's start and finish |
| `ParentOperationId` | The surrounding operation, when one exists |
| `CorrelationId` | Groups related nested operations |
| `SourceContext` | Logger category, normally the implementation's class name |
| `Outcome`, `ElapsedMs`, `StatusCode` | Completion information; status is null when not supplied |
| `TraceId` | HTTP tracing identifier, when running in a request |

Event IDs are `5100` / `OperationStarted`, `5101` / `OperationFinished`, `5102` / `OperationCancelled`, and `5103` / `OperationFaulted`.

The API generates a fresh correlation ID and returns it in the **`X-Correlation-ID` response header**, including error and rate-limit responses. Search for that ID to find the associated server operations. Incoming values of this header are not trusted or reused. The response envelope's existing `traceId` is also available in request logs.

Client operations have their own local correlation scope. A client operation and an API request do not automatically share `CorrelationId`; use the server response header or envelope `traceId` when investigating server logs.

## Finding and configuring logs

Run the API using F5 or:

```sh
dotnet run --project src/MyApi.Presentation --launch-profile https
```

Console logs appear in the terminal or VS Code Debug Console. The configured file path is `Logs/api-.txt`, relative to the process working directory. With the supplied VS Code launch configuration, that directory is **`src/MyApi.Presentation/Logs/`**. Other launchers or deployment services may use a different working directory; configure an absolute path when needed.

Files contain one JSON event per line, despite the `.txt` extension. They roll daily and at the configured 10 MiB size limit. The newest 30 files are retained; this counts files, not days. Runtime `Logs/` folders are ignored by Git.

From the repository root, an example search is:

```sh
rg 'paste-correlation-id-here' src/MyApi.Presentation/Logs
```

Edit the **`Serilog` section** of `src/MyApi.Presentation/appsettings.json` and its environment-specific files. Serilog controls this host's output; changing only `Logging:LogLevel` will not override Serilog's levels.

| Environment | `MyApi` category level | Effect |
| --- | --- | --- |
| Development | Debug | Includes database, identity, permission-query, and token-operation lifetimes |
| QA | Information | Main workflows and requests; internal warnings/errors still appear |
| Production | Information | Main workflows and requests; framework noise is filtered |

Use a more specific category override to investigate one part of the application:

```json
{
  "Serilog": {
    "MinimumLevel": {
      "Override": {
        "MyApi": "Information",
        "MyApi.Persistence.Repositories": "Debug"
      }
    }
  }
}
```

For a temporary run with all MyApi method logs enabled:

```sh
Serilog__MinimumLevel__Override__MyApi=Debug dotnet run --project src/MyApi.Presentation --launch-profile https
```

Set the `MyApi` override to `Warning` to hide routine start/success events. This intentionally removes start/finish pairs for successful operations. A `MinimumLevel:Default` change alone does not replace the explicit `MyApi` override.

File settings are under `Serilog:WriteTo:1:Args`: `path`, `fileSizeLimitBytes`, `rollOnFileSizeLimit`, and `retainedFileCountLimit`. Give the deployed process write access to its configured directory. The host owns and disposes its logger, flushing it on graceful shutdown. Startup failures before host construction are written to the console.

## Adding logging to new methods

The registered Application, Infrastructure, and Persistence interfaces are wrapped by explicit logging decorators. Resolve services through interfaces such as `IAuthService`; directly constructing `new AuthService(...)` bypasses that decorator. When adding an interface method, update its decorator too. The compiler checks that every interface member is implemented.

Relevant implementation files:

- [OperationLog](../src/MyApi.Application/Common/Logging/OperationLog.cs): shared start, catch, cancellation, and finally behavior.
- [Application decorators](../src/MyApi.Application/Common/Logging/LoggedApplicationServices.cs).
- [Token decorator](../src/MyApi.Infrastructure/Authentication/LoggedTokenService.cs).
- [Persistence decorators](../src/MyApi.Persistence/Logging/LoggedPersistenceServices.cs).
- [Request middleware](../src/MyApi.Presentation/Middleware/RequestLoggingMiddleware.cs) and [controller action filter](../src/MyApi.Presentation/Filters/OperationLoggingFilter.cs).

For a new asynchronous method that returns an API response, a decorator can use:

```csharp
public Task<ApiResponse<RegisteredUserResponse>> GetCurrentUserAsync(
    string userId, CancellationToken cancellationToken = default) =>
    OperationLog.RunApiAsync(logger, "UserService.GetCurrentUserAsync",
        () => inner.GetCurrentUserAsync(userId, cancellationToken), cancellationToken);
```

Use `RunAsync` for ordinary `Task`/`Task<T>` methods and `Run` for synchronous methods. Do not add another lifetime wrapper inside a method already covered by its decorator.

When you need explicit control, use this pattern:

```csharp
var operation = OperationLog.Start(logger, "ReportService.BuildAsync");
try
{
    await BuildReportAsync(cancellationToken);
    operation.Complete();
}
catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
{
    operation.Cancel();
    throw;
}
catch (Exception exception)
{
    operation.Fail(exception);
    throw;
}
finally
{
    operation.Dispose(); // One final log entry, including elapsed time.
}
```

Call `Complete` before an early normal return as well. Exceptions are rethrown with `throw;`, preserving the original stack. Inner operations record the exception type; `GlobalExceptionHandler` records the full unexpected API exception. Client entry points record full unexpected client exceptions. Framework/library providers can emit additional diagnostic errors of their own.

If a catch block handles an exception and continues successfully, its outer decorator will see a normal return. Add an explicit Warning or Debug business event inside that catch if the recovery matters. Do not silently hide a failure just to produce a successful completion log.

## Logging in a consuming .NET application

`AddMyApiClient(...)` supplies the consumer's `ILogger<MyApiClient>` automatically. Configure providers and levels in that application's host. The API's Serilog settings do not configure another process.

When constructing `MyApiClient` directly, pass its optional `logger:` argument. If omitted, it uses `NullLogger` and emits no client logs. Existing constructor calls remain valid.

Use structured messages for intermediate events:

```csharp
logger.LogInformation("Processed {Count} records.", count);
```

The lifetime logger does not serialize method arguments, return objects, request/response bodies, headers, passwords, tokens, API keys, or connection strings. Keep these values out of custom log messages as well. Existing account audit events can include user IDs, and framework request scopes can include URL paths. Never put credentials in URL paths. Exception text comes from the throwing code/library and is not automatically redacted.

## Verification

```sh
dotnet test MyApi.sln
```

Logging tests cover awaited completion and finally blocks, original exceptions, caller cancellation, rejected responses, concurrent operation scopes, client refresh behavior, real request correlation, middleware rejections, and credential exclusion. The existing authentication, authorization, persistence, and rate-limit tests also exercise the registered decorators.
