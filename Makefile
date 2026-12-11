# Run from the repository root. Requires GNU Make and the .NET 10 SDK.
.DEFAULT_GOAL := build

# Keep build/migration operations sequential, including when make -j is used.
.NOTPARALLEL:

DOTNET ?= dotnet
CONFIGURATION ?= Debug
APP_ENVIRONMENT ?= Development
PROFILE ?= https
OPEN_BROWSER ?= 1
CHROME_PATH ?=
URLS ?=
MIGRATION ?=

SOLUTION := MyApi.sln
STARTUP_PROJECT := src/MyApi.Presentation/MyApi.Presentation.csproj
PERSISTENCE_PROJECT := src/MyApi.Persistence/MyApi.Persistence.csproj
TOOL_MANIFEST := .config/dotnet-tools.json
EF_ARGS = --project "$(PERSISTENCE_PROJECT)" --startup-project "$(STARTUP_PROJECT)" --context ApplicationDbContext --configuration "$(CONFIGURATION)" --no-build

.PHONY: help build run debug run-debug add-migration add-migrations update restore tools test check-migration

help:
	@echo "VS Code F5: API + Swagger (HTTPS)    Build, run, and debug together; open Swagger when ready."
	@echo "make build                          Build the solution; restore NuGet packages automatically."
	@echo "make run                            Build, run HTTPS, and open Swagger in Chrome when ready."
	@echo "make run PROFILE=http               Run HTTP and open Swagger in Chrome when ready."
	@echo "make run OPEN_BROWSER=0             Run the API without opening a browser."
	@echo "make run URLS=https://localhost:7142 Use a custom listening URL."
	@echo "make debug                          Build/run Debug with Swagger; attach using VS Code F5."
	@echo "make debug PROFILE=http             Run Debug over HTTP; attach using VS Code F5."
	@echo "make run-debug                      Alias for debug."
	@echo "make add-migration MIGRATION=Name    Build and create a migration in Persistence/Migrations."
	@echo "make add-migrations MIGRATION=Name   Alias for add-migration."
	@echo "make update                         Build and apply migrations to the configured database."
	@echo "make restore                        Restore solution packages and the pinned EF Core tool."
	@echo "make test                           Build and run the solution tests."
	@echo "Defaults: CONFIGURATION=Debug APP_ENVIRONMENT=Development PROFILE=https OPEN_BROWSER=1"

build:
	$(DOTNET) build "$(SOLUTION)" --configuration "$(CONFIGURATION)"

run: build
	$(DOTNET) run --file scripts/RunWithSwagger.cs --no-launch-profile -- "$(DOTNET)" "$(STARTUP_PROJECT)" "$(CONFIGURATION)" "$(PROFILE)" "$(APP_ENVIRONMENT)" "$(OPEN_BROWSER)" "$(CHROME_PATH)" "$(URLS)"

# For build + run + breakpoint debugging in one action, select
# 'API + Swagger (HTTPS)' in VS Code and press F5 (uses make build).
# This terminal workflow starts the API for a separate debugger attach.
# Pass Debug explicitly so even CONFIGURATION=Release cannot override it.
debug:
	@echo "In VS Code, select 'Attach to API (make debug)', press F5, and choose the API process ID printed below."
	@echo "The 'API + Swagger' launch entries start another API; use Attach while this command is running."
	$(MAKE) run CONFIGURATION=Debug

run-debug: debug

check-migration:
	$(if $(strip $(MIGRATION)),,$(error Supply a migration name: make add-migration MIGRATION=AddYourChange))

add-migration: check-migration build tools
	$(DOTNET) tool run dotnet-ef -- migrations add "$(MIGRATION)" $(EF_ARGS) --output-dir Migrations -- --environment "$(APP_ENVIRONMENT)"

add-migrations: add-migration

update: build tools
	$(DOTNET) tool run dotnet-ef -- database update $(EF_ARGS) -- --environment "$(APP_ENVIRONMENT)"

tools:
	$(DOTNET) tool restore --tool-manifest "$(TOOL_MANIFEST)"

restore: tools
	$(DOTNET) restore "$(SOLUTION)"

test: build
	$(DOTNET) test "$(SOLUTION)" --configuration "$(CONFIGURATION)" --no-build --no-restore
