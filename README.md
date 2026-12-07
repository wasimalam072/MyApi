# MyApi

ASP.NET Core 10 API organized into five projects. Open `MyApi.sln`; Solution Explorer groups the five layer projects under `src` and the test projects under `tests`. The startup project is `src/MyApi.Presentation`.

`src/MyApi.Client` is a separate reusable .NET client with automatic JWT renewal. See [authentication and automatic refresh](docs/authentication.md) for endpoints, token rotation, logout, client usage, and the required database migration.

The API also has configurable [token-bucket rate limits](docs/rate-limiting.md), including tighter login and refresh budgets, `429` responses with `Retry-After`, and client handling that preserves throttled refresh sessions. Rate limiting requires no database migration.

See [logging and method lifetimes](docs/logging.md) for method start/finish logs, exceptions, cancellation, correlation IDs, log files, and environment-specific log levels.

## Project structure

See the [project and folder guide](docs/project-structure.md) for each folder's purpose, project dependencies, request flow, and guidance on where to add new code.

```text
MyApi.sln
Directory.Build.props
src/
  MyApi.Client/            Per-user .NET client with automatic token refresh
  MyApi.Application/
    Abstractions/          Identity, token, and repository interfaces
    Common/                Shared response envelope and operation logging
    Constants/             Application error codes
    Contracts/             Request and response DTOs
    Features/              Authentication, users, roles, and permission workflows
    DependencyInjection.cs
  MyApi.Domain/
    Constants/             Roles, permissions, and their rules
    Entities/              Framework-independent user, role, and refresh token models
  MyApi.Presentation/
    Authentication/        JWT validation and API-key middleware
    Authorization/         HTTP authorization failure handling
    Controllers/           Versioned HTTP endpoints
    Extensions/            Presentation registration and request pipeline
    Middleware/            Request logging and global exception handling
    Filters/               Controller action logging
    Versioning/            API versions and versioning errors
    Properties/            Launch profiles
    Program.cs             Composition root
    appsettings*.json      Host configuration
    MyApi.http             Example requests
  MyApi.Infrastructure/
    Authentication/        JWT token generation
    Configuration/         JWT settings
    DependencyInjection.cs
  MyApi.Persistence/
    Identity/              Persisted Identity accounts and identity service adapter
    Repositories/          EF queries and atomic authorization updates
    Logging/               Identity and repository logging decorators
    Migrations/            Existing migrations and model snapshot
    Seed/                  Role, permission, and administrator seeding
    ApplicationDbContext.cs
    DependencyInjection.cs
tests/
  MyApi.Tests/
  MyApi.IntegrationTests/
docs/
.vscode/                   Build and API + Swagger debug configurations
```

## Dependencies

| Project | Project references | Responsibility |
| --- | --- | --- |
| Domain | None | Entities and role/permission rules; no ASP.NET Core or EF dependency |
| Application | Domain | Business workflows, DTOs, and interfaces for external capabilities |
| Infrastructure | Application | JWT signing and configuration; future external integrations belong here |
| Persistence | Application | SQL Server, EF Core, Identity storage, migrations, and transactions |
| Presentation | Application, Infrastructure, Persistence | HTTP endpoints and startup registration of each layer |
| Client | Application | Reusable .NET client, per-session tokens, automatic renewal and one request retry |

Application services depend on `IUserIdentityService`, `IUserAuthorizationRepository`, and `ITokenService`. They do not access EF Core, Identity managers, or HTTP contexts. `Domain.Entities.User` contains account data for workflows; `Persistence.Identity.ApplicationUser` contains the Identity storage fields. The persistence adapter maps between them.

The existing `ApiResponse<T>` JSON envelope and numeric status codes remain in Application to preserve the API contract. Presentation turns these results into HTTP responses. Persistence retains the atomic transactions and optimistic concurrency checks for role and permission updates.

`Directory.Build.props` defines the shared target framework, nullable settings, and implicit usings. Each project owns its packages and dependency injection registration. `Program.cs` composes the application with `AddApplication`, `AddInfrastructure`, `AddPersistence`, and `AddPresentation`.

## Build, test, and run

Run these commands from the directory containing `MyApi.sln`:

```sh
dotnet restore MyApi.sln
dotnet build MyApi.sln
dotnet test MyApi.sln
dotnet run --project src/MyApi.Presentation --launch-profile https
```

Configuration moved with the host into `src/MyApi.Presentation`. Existing configuration keys are unchanged:

- `ConnectionStrings:DefaultConnection`: SQL Server connection string.
- `Jwt:Key`, `Jwt:Issuer`, `Jwt:Audience`: token signing and validation.
- `ApiKeyAuthentication:Key`, `ApiKeyAuthentication:HeaderName`: API-key settings.
- `InitialAdmin`: optional initial administrator settings used by the seeder.

Environment variables use double underscores, such as `ConnectionStrings__DefaultConnection` and `Jwt__Key`. Configure a reachable SQL Server and apply migrations before starting in Development. Development startup seeds roles, permissions, and the optional initial administrator before listening. Other environments require an explicit provisioning step for identity data.

Authentication uses validated `IOptions<JwtSettings>` and `IOptions<ApiKeySettings>`. Development keys merge with shared settings, and JWT signing and validation use the same options. See [authentication configuration](docs/authentication.md#configuration-with-the-options-pattern) for binding, validation, and restart behavior.

The integration suite uses an isolated SQLite database with its own configuration and seeding by default. Set `MYAPI_TEST_SQLSERVER` to run it against temporary SQL Server databases and enable the two concurrent-write tests; that connection needs permission to create and drop test databases. The tests also verify layer dependencies and migration/model compatibility without connecting to SQL Server.

## Run and debug with Swagger

Open `MyApi` in VS Code and install the recommended C# Dev Kit extension. In **Run and Debug**, select **API + Swagger (HTTPS)** and press **F5**. VS Code builds the host and its dependencies, starts the API, and opens `https://localhost:7142/swagger` when the server is ready. Use **Ctrl+F5** to run without debugging.

**API + Swagger (HTTP)** opens `http://localhost:5094/swagger`. Swagger is served by the API process. The HTTPS profile needs a trusted development certificate; run `dotnet dev-certs https --trust` if needed. Stop one profile before starting the other because they share the HTTP port.

Use **Terminal → Run Build Task** to build the API, or **Terminal → Run Task → run API (HTTPS)** / **run API (HTTP)** to run it in the terminal. For terminal tasks, open the Swagger URL above manually. The build task restores packages automatically and builds the Debug configuration used by both debugger profiles.

Launch profiles enable `Microsoft.Hosting.Lifetime` information logs so the debugger can detect readiness despite the broader Microsoft log filters. In Visual Studio, select `MyApi.Presentation` as the startup project and choose its `https` or `http` profile; both open Swagger.

## Database migrations

Migrations belong to Persistence; Presentation supplies startup configuration:

```sh
dotnet ef database update \
  --project src/MyApi.Persistence \
  --startup-project src/MyApi.Presentation \
  -- --environment Development

dotnet ef migrations add YourChange \
  --project src/MyApi.Persistence \
  --startup-project src/MyApi.Presentation \
  --output-dir Migrations \
  -- --environment Development
```

The existing `20260902095119_InitialSetup` migration is preserved. Apply the additional `20261204082347_AddRefreshTokenFamilies` migration for refresh-token rotation; it preserves existing accounts and roles and requires no database reset.

See [roles](docs/roles.md) and [permissions](docs/permissions.md) for endpoint behavior. HTTP routes, response shapes, authentication policies, and role limits are unchanged.
