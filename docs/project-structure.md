# Project and folder guide

The solution contains six source projects: five build the API server, and one provides a reusable .NET client for applications calling it. **`MyApi.Presentation` is the startup project you run.** The other source projects are libraries used by the server or its consumers.

A folder organizes files. A project also contains a `.csproj` file that defines how its code is built, which NuGet packages it uses, and which other projects it references. `MyApi.sln` groups the source and test projects into one solution.

The root folders and files have these responsibilities:

| Folder or file | Purpose |
| --- | --- |
| `.vscode/` | VS Code configuration. `launch.json` defines HTTP/HTTPS debugging and opening Swagger; `tasks.json` defines build/run commands; `extensions.json` recommends C# Dev Kit. |
| `.config/` | Local .NET tool manifest, pinning the EF Core CLI version used for migration commands. |
| `docs/` | Guides for the project structure, authentication, roles, permissions, rate limiting, and logging. |
| `src/` | The six source-code projects described below. |
| `tests/` | Unit and integration test projects. |
| `scripts/` | Development automation, including the .NET launcher that opens Swagger in Chrome after `make run` starts the API. |
| `.gitignore` | Defines generated and local files that Git should exclude. |
| `Directory.Build.props` | Build settings shared by the projects: .NET 10, nullable-reference checking, and implicit imports. |
| `MyApi.sln` | Groups projects for opening, building, and testing together. |
| `Makefile` | Automates building, running, creating migrations, updating the database, restoring tools/packages, and running tests. |
| `README.md` | Project overview, setup instructions, and build, run, test, and migration commands. |

**`MyApi.Domain` defines the core application data and rules.** It contains concepts used throughout the application and has no references to the other solution projects or ASP.NET Core/EF Core packages.

| Folder | Use |
| --- | --- |
| `Entities/` | Models such as `User`, `Role`, and `RefreshToken`. |
| `Constants/` | Role names, permission names, claim names, and the permissions associated with each role. |

For example, defining a new role or changing the permission scope associated with `Manager` starts here. HTTP endpoint access rules are applied in Presentation, while role-management workflows are implemented in Application.

**`MyApi.Application` implements business workflows.** It defines what the application does: register accounts, authenticate credentials, renew tokens, and manage users, roles, and permissions.

| Folder | Use |
| --- | --- |
| `Abstractions/Authentication/` | Interfaces for token operations, including `ITokenService`. |
| `Abstractions/Identity/` | Interfaces and result types for account operations, password checks, and Identity behavior. |
| `Abstractions/Persistence/` | Interfaces for reading and updating stored authorization and refresh-token data. |
| `Common/` | Shared types such as `ApiResponse<T>`, the standard response envelope. |
| `Common/Logging/` | Shared operation-lifetime logging and decorators around Application service interfaces. |
| `Constants/` | Stable error codes that clients can recognize. |
| `Contracts/Auth/` | Registration, login, and refresh request/response objects. |
| `Contracts/Users/` | User-profile update and deletion request/response objects. |
| `Contracts/Roles/` | Role definitions, assignments, and role-update request/response objects. |
| `Contracts/Permissions/` | Permission definitions, assignments, and permission-update request/response objects. |
| `Contracts/` | Also contains token-result types shared by the authentication contracts. Request/response objects are commonly called DTOs: data transfer objects. |
| `Features/Auth/` | Registration, login, refresh-token rotation, and revocation workflows. |
| `Features/Users/` | Current-user and administrative user-management workflows, plus response mapping. |
| `Features/Roles/` | Role assignment and role-management rules. |
| `Features/Permissions/` | Effective-permission calculation and permission-management workflows. |

For example, `AuthService` coordinates login using identity, permission, token, and repository interfaces. It does not directly execute SQL or handle an HTTP request. Those interfaces let the workflow use production implementations at runtime and test implementations during unit tests.

**`MyApi.Infrastructure` supplies technical service implementations.** Application specifies the capabilities it needs; Infrastructure implements capabilities such as token generation.

| Folder | Use |
| --- | --- |
| `Authentication/` | `TokenService` creates signed JWTs, generates random refresh tokens, and hashes refresh credentials. |
| `Configuration/` | `JwtSettings` maps the `Jwt` JSON section to validated options shared by token creation and bearer validation. |

Future implementations for external capabilities, such as email delivery or file storage, could also belong here. In this solution, database access has its own Persistence project.

**`MyApi.Persistence` handles database and account storage.** It implements the Application interfaces that require EF Core, SQL Server, or ASP.NET Core Identity.

| Folder or file | Use |
| --- | --- |
| `Identity/` | Stored Identity accounts, account operations, and mapping between database accounts and Domain users. |
| `Repositories/` | Database queries and updates for authorization and refresh tokens, including transaction and concurrency handling. |
| `Logging/` | Decorators that log Identity and repository method lifetimes without recording credentials or database parameters. |
| `Migrations/` | Versioned database-schema changes, migration metadata, and the EF Core model snapshot. |
| `Seed/` | Initializes roles, role permissions, and an optional administrator account. Development startup invokes this initialization. |
| `ApplicationDbContext.cs` | Configures EF Core's database model, relationships, indexes, and Identity storage. |

`Domain.Entities.User` represents account data used by business workflows. `Persistence.Identity.ApplicationUser` represents the account stored through ASP.NET Core Identity. `UserMapping` converts a stored account into the Domain representation.

Schema changes belong in migrations. Deployment-specific connection settings are loaded by the Presentation host; Persistence receives that configuration through dependency injection.

**`MyApi.Presentation` hosts the HTTP API.** It receives requests, applies HTTP protections, invokes Application services, and returns responses.

| Folder or file | Use |
| --- | --- |
| `Controllers/Auth/` | Authentication, role-management, and permission-management endpoints. |
| `Controllers/Admin/` | Administrative user-management endpoints. |
| `Controllers/Users/` | Endpoints for the current user's profile. |
| `Authentication/` | Typed API-key settings, JWT bearer configuration through shared options, API-key validation, and refreshing a validated JWT's roles and permissions from current account data. |
| `Authorization/` | Consistent HTTP responses when authorization fails. |
| `RateLimiting/` | Token-bucket policies, settings validation, and `429 Too Many Requests` responses. |
| `Middleware/` | Request lifetime/correlation logging and global exception handling. |
| `Filters/` | Method start, finish, cancellation, and failure logging for controller actions. |
| `Extensions/` | Service registration, request-pipeline configuration, and claims helpers. |
| `Versioning/` | Supported API versions and version-related error handling. |
| `Properties/` | `launchSettings.json`, defining HTTP/HTTPS development launch profiles. |
| `Program.cs` | The entry point: registers the application layers, configures logging, assembles the pipeline, and starts the server. |
| `appsettings.json` | Shared configuration, including JWT, API-key, logging, and rate-limit settings. |
| `appsettings.Development.json` | Development-specific configuration overrides. |
| `appsettings.QA.json` | Configuration overrides when the environment is `QA`. |
| `appsettings.Production.json` | Production-specific configuration overrides. |
| `MyApi.http` | Example HTTP requests for manually exercising endpoints. |

For API requests, the pipeline includes routing, rate limiting, API-key validation, JWT authentication, and authorization before controller execution. Controllers translate between HTTP requests/responses and Application service calls. Business workflow changes belong in Application; database operations belong in Persistence.

**`MyApi.Client` is a library for applications consuming the API.** It runs inside a consuming .NET application and communicates with the server over HTTP.

| File | Use |
| --- | --- |
| `MyApiClient.cs` | Registration, login, logout, client-session token management, and refresh retry timing. |
| `AutomaticTokenRefreshHandler.cs` | Attaches credentials, renews tokens when needed, and retries an eligible authentication failure once. |
| `MyApiClientOptions.cs` | API address, API key/header name, refresh timing, and request-buffer settings. |
| `RateLimitExceededException.cs` | Reports throttled authentication requests and the retry delay. |
| `DependencyInjection.cs` | Registers the client and HTTP transport configuration. |

Keep one client instance per end-user login session. It shares Application's request/response contracts, but calls the server over HTTP rather than executing the server's business services locally. See [authentication and automatic refresh](authentication.md) for a usage example and session-lifetime guidance.

**The two projects in `tests/` verify different levels of behavior.**

| Project | Use |
| --- | --- |
| `MyApi.Tests/` | Tests individual services and components: authentication workflows, permission logic, API-key checks, client token renewal, rate-limit settings, and layer dependencies. Test helpers such as `AuthTestContext` provide controlled implementations. |
| `MyApi.IntegrationTests/` | Tests complete API requests through middleware, controllers, services, and a database. Covers roles, permissions, token rotation, rate limiting, seeding, migrations, and concurrency. |

Integration tests use isolated SQLite databases by default. Setting `MYAPI_TEST_SQLSERVER` enables SQL Server-backed tests, including concurrency checks, against temporary test databases. `PermissionApiFactory` configures the test host and database. Rate-limit tests enable controlled request budgets; other authorization scenarios disable limiting to keep their assertions independent of request volume.

**Several file names have the same role across projects.**

| File or generated folder | Use |
| --- | --- |
| `*.csproj` | Defines a project's SDK, package dependencies, project references, and project-specific build settings. |
| `DependencyInjection.cs` | Registers interfaces and their implementations with the service container. In Presentation, service registration is organized under `Extensions/`. |
| `GlobalUsings.cs` | Defines namespace imports shared by C# files in that project. |
| `bin/` | Generated build output, such as assemblies and debug symbols. Recreated by building. |
| `obj/` | Generated intermediate build files and NuGet restore information. Recreated by restore/build commands. |
| `.git/` | Git's repository metadata and history, normally hidden in the Explorer. |

**Project references control which code each layer can use.** These are direct project references; dependencies can also be available transitively.

| Source project | Direct project references |
| --- | --- |
| Domain | None |
| Application | Domain |
| Infrastructure | Application |
| Persistence | Application |
| Presentation | Application, Infrastructure, Persistence |
| Client | Application |

At startup, Presentation registers Application services and supplies their Infrastructure and Persistence implementations. This allows Application to use `ITokenService`, for example, without referencing the concrete Infrastructure project.

A login request shows how the responsibilities work together:

1. A caller sends `POST /api/v1/auth/login` to Presentation.
2. The API pipeline checks the request budget and API key, and controller validation checks the request body.
3. `AuthController` calls Application's `AuthService`.
4. Application uses Persistence's identity implementation to check the account and password and resolve current authorization data.
5. Application calls Infrastructure's token service to generate the access and refresh credentials.
6. Persistence saves the refresh-token hash and session metadata.
7. Presentation returns the `ApiResponse<LoginResponse>` response. A consuming `MyApi.Client` instance stores the returned tokens for subsequent HTTP calls.

Use this table when deciding where new code belongs:

| Change | Main location |
| --- | --- |
| Add a core entity, role name, or permission definition | Domain |
| Add or change a business workflow | Application `Features/` |
| Define a request or response payload | Application `Contracts/` |
| Define an interface needed by a workflow | Application `Abstractions/` |
| Implement JWT generation or an external integration | Infrastructure |
| Add a query, transaction, or account-storage operation | Persistence |
| Change database tables, indexes, or relationships | Persistence model configuration and `Migrations/` |
| Add an HTTP endpoint or endpoint access rule | Presentation `Controllers/` |
| Change request middleware, API versioning, or rate limits | Presentation |
| Change how a consuming .NET application calls the API | Client |
| Verify individual components or complete API behavior | The appropriate project under `tests/` |

Related guides: [setup and commands](../README.md), [authentication](authentication.md), [roles](roles.md), [permissions](permissions.md), [rate limiting](rate-limiting.md), and [logging](logging.md).
