# MyApi

ASP.NET Core 10 API organized into five projects. Open `MyApi.sln`; Solution Explorer groups the five layer projects under `src` and the test projects under `tests`. The startup project is `src/MyApi.Presentation`.

`src/MyApi.Client` is a separate reusable .NET client with automatic JWT renewal. See [authentication and automatic refresh](docs/authentication.md) for endpoints, token rotation, logout, client usage, and the required database migration.

The API also has configurable [token-bucket rate limits](docs/rate-limiting.md), including tighter login and refresh budgets, `429` responses with `Retry-After`, and client handling that preserves throttled refresh sessions. Rate limiting requires no database migration.

See [logging and method lifetimes](docs/logging.md) for method start/finish logs, exceptions, cancellation, correlation IDs, log files, and environment-specific log levels.

## Project structure

See the [project and folder guide](docs/project-structure.md) for each folder's purpose, project dependencies, request flow, and guidance on where to add new code.

```text
MyApi.sln
Makefile
.config/dotnet-tools.json   Pinned EF Core CLI tool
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

The root [Makefile](Makefile) automates the common commands:

For **build, run, and breakpoint debugging together**, select **API + Swagger (HTTPS)** in VS Code's **Run and Debug** panel and press **F5**. This runs `make build CONFIGURATION=Debug`, starts the API under the debugger, and opens Swagger when ready. See [Run and debug with Swagger](#run-and-debug-with-swagger) below.

```sh
make build
make run
make debug
make add-migration MIGRATION=AddYourChange
make update
```

`make` alone builds the solution. `run`, `add-migration`, and `update` build first, so they use current code. NuGet packages restore automatically during the build. Migration commands also restore the repository's EF Core CLI tool, pinned to `10.0.10` to match its EF Core packages. `add-migrations` is an alias for `add-migration`.

| Command | Result |
| --- | --- |
| `make build` | Builds all projects in `MyApi.sln`. |
| `make run` | Builds, runs HTTPS, then opens Swagger in Google Chrome once the API is listening; stop with Ctrl+C. |
| `make run PROFILE=http` | Runs HTTP and opens Swagger in Google Chrome once ready. |
| `make run OPEN_BROWSER=0` | Runs the API without opening a browser, for terminals or CI. |
| `make debug` | Builds and runs with Debug symbols and Swagger; attach VS Code to the printed API process ID for breakpoints. |
| `make debug PROFILE=http` | Uses the HTTP profile for the same debug workflow. |
| `make run-debug` | Alias for `make debug`. |
| `make add-migration MIGRATION=AddYourChange` | Creates migration files under `src/MyApi.Persistence/Migrations`; it does not update the database. |
| `make update` | Applies pending migrations to the database selected by the configured connection string. |
| `make restore` | Restores NuGet packages and the local EF Core tool. |
| `make test` | Builds and runs the solution's tests. |
| `make help` | Lists commands and defaults. |

Run Make from the repository root. Defaults are `CONFIGURATION=Debug`, `APP_ENVIRONMENT=Development`, and `PROFILE=https`. Override them on the command line, for example:

```sh
make build CONFIGURATION=Release
make update APP_ENVIRONMENT=QA
make run PROFILE=http APP_ENVIRONMENT=Development
```

`make run` uses [scripts/RunWithSwagger.cs](scripts/RunWithSwagger.cs), a .NET 10 file-based launcher. It reads the selected profile's URLs from `launchSettings.json`, forwards API logs to the terminal, and opens Chrome once after that API process reports readiness. The HTTPS profile opens `https://localhost:7142/swagger`; HTTP opens `http://localhost:5094/swagger`. A startup failure does not open the browser. Ctrl+C stops the launcher and API.

Google Chrome must be installed. The launcher finds standard Chrome installations on macOS and Windows, or `google-chrome` / `google-chrome-stable` on Linux's PATH. For a custom installation, pass the executable path, for example `make run CHROME_PATH="/path/to/chrome"`. If Chrome cannot open, the API keeps running and prints the Swagger URL. HTTPS requires a trusted development certificate (`dotnet dev-certs https --trust`).

If a profile's port is already occupied, choose your own listening URL: `make run URLS=https://localhost:7142` starts only HTTPS, or `make run PROFILE=http URLS=http://localhost:5095` uses another HTTP port. Swagger opens at the overridden address. The launcher applies the profile's environment variables and runs the built API assembly directly, allowing Ctrl+C to stop that API process reliably.

The Makefile's browser launch is separate from VS Code's `serverReadyAction`. Direct `dotnet run` retains its normal terminal behavior; use `make run` to open Chrome automatically.

`update` means **EF Core database update**, not a NuGet package upgrade. It applies all pending migrations using `ConnectionStrings:DefaultConnection` from the selected environment and any overriding environment variables. Review generated migrations before applying them. Running the API in Development also requires the database to be available for identity seeding. No migrations are created or applied by `make build` or `make run`.

**Windows setup with Chocolatey:** [Chocolatey](https://chocolatey.org/) installs developer tools at the operating-system level. After [installing Chocolatey](https://docs.chocolatey.org/en-us/choco/setup/), run these commands in an elevated PowerShell terminal:

```powershell
choco install make dotnet-10.0-sdk -y
```

This uses Chocolatey's [GNU Make package](https://community.chocolatey.org/packages/make) and [.NET 10 SDK package](https://community.chocolatey.org/packages/dotnet-10.0-sdk). Open a new terminal after installation, change to the repository root, and run `make help`. Chocolatey is not an application NuGet dependency and does not belong in a `.csproj` file.

On macOS, use GNU Make supplied by the Xcode Command Line Tools (`xcode-select --install` when missing) and the .NET 10 SDK. On Linux, install GNU Make and the .NET 10 SDK using your distribution's package instructions. The recipes use the `dotnet` CLI and do not require Bash-specific scripts.

You can also run the underlying .NET commands directly:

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

Open `MyApi` in VS Code with GNU Make, the .NET 10 SDK, and the recommended C# Dev Kit extension installed.

1. Stop any API already running from `make run` or `make debug` with **Ctrl+C** in its terminal. Stop an existing VS Code debug session with **Shift+F5**.
2. Set a breakpoint in the controller or service you want to inspect.
3. In **Run and Debug**, select **API + Swagger (HTTPS)** (the first configuration), then press **F5**.
4. When Swagger opens at `https://localhost:7142/swagger`, execute a request that reaches your breakpoint. VS Code pauses there so you can inspect variables and step through the code.

F5 runs `make build CONFIGURATION=Debug`, then launches one API process with the debugger attached from startup. Swagger opens automatically when that process reports readiness. There is no separate `make run` command or process selection for this workflow. **Shift+F5** stops the launched API; **Ctrl+F5** runs without breakpoint debugging.

**API + Swagger (HTTP)** opens `http://localhost:5094/swagger`. Swagger is served by the API process. The HTTPS profile needs a trusted development certificate; run `dotnet dev-certs https --trust` if needed. Stop one profile before starting the other because they share the HTTP port.

If debugging fails with **address already in use** on port `5094` or `7142`, stop the previous API instance before pressing F5 again. Both profiles use port `5094`; the HTTPS profile also uses `7142`.

For the optional terminal-and-attach workflow, run `make debug` (or `make run-debug`). It forces `CONFIGURATION=Debug` and supports the same profile, URL, browser, and environment options as `make run`. Select **Attach to API (make debug)** in VS Code, press **F5**, and choose the printed **API process ID** (`MyApi.Presentation.dll`). Stop the API with Ctrl+C in its terminal after detaching.

Use **Terminal → Run Build Task** to build the solution, or **Terminal → Run Task → run API (HTTPS)** / **run API (HTTP)** to run it in the terminal. For terminal tasks, open the Swagger URL above manually. The build task restores packages automatically and builds the Debug configuration used by both debugger profiles.

Launch profiles enable `Microsoft.Hosting.Lifetime` information logs so the debugger can detect readiness despite the broader Microsoft log filters. In Visual Studio, select `MyApi.Presentation` as the startup project and choose its `https` or `http` profile; both open Swagger.

## Database migrations

Migrations belong to Persistence; Presentation supplies startup configuration:

```sh
dotnet tool restore

dotnet tool run dotnet-ef -- database update \
  --project src/MyApi.Persistence \
  --startup-project src/MyApi.Presentation \
  -- --environment Development

dotnet tool run dotnet-ef -- migrations add YourChange \
  --project src/MyApi.Persistence \
  --startup-project src/MyApi.Presentation \
  --output-dir Migrations \
  -- --environment Development
```

The existing `20260902095119_InitialSetup` migration is preserved. Apply the additional `20261204082347_AddRefreshTokenFamilies` migration for refresh-token rotation; it preserves existing accounts and roles and requires no database reset.

See [roles](docs/roles.md) and [permissions](docs/permissions.md) for endpoint behavior. HTTP routes, response shapes, authentication policies, and role limits are unchanged.
