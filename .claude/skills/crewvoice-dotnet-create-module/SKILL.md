---
name: crewvoice-dotnet-create-module
description: Use this skill when the user asks to "create a module", "add a new module", "scaffold a module", "generate a module", "add the Conversations module", "add the feedback module", "add the Identity module", "rename Users to Identity", or wants a new bounded module in the Crew Voice modular monolith. Generates the five projects (Contracts, Api, Application, Domain, Infrastructure) using the existing backend/src/Modules layout, for either a persisted module (own schema, DbContext, DB role) or a stateless module like Identity.
argument-hint: <ModuleName> [EntityName] [--stateless]
---

# Create Module

Generate a complete new module for the Crew Voice .NET 11 modular monolith.

**Usage:** `/crewvoice-dotnet-create-module <ModuleName> [EntityName] [--stateless]`
- `ModuleName`: PascalCase, e.g. `Conversations`, `Identity`
- `EntityName`: optional PascalCase aggregate name; if omitted, derive it (`Conversations` → `FeedbackItem`)
- `--stateless`: no DbContext, no schema, no DB role (Identity is stateless by design)

Arguments: $ARGUMENTS

## Before generating

1. Read `crewvoice-dotnet-architecture` → `references/open-decisions.md`. **D-6** is open (`Users` scaffold vs stateless `Identity`, conflict C-4 with the rules). If the request touches it, confirm with the user first.
2. Check what exists under `backend/src/Modules/` and in `backend/CrewVoice.slnx`. `Users`, `Surveys` and `Responses` are scaffolded (placeholder `Class1.cs` files); `Conversations` is not. Extend existing projects; don't duplicate them.
3. A module is built for an **Approved** spec in `docs/specs/` (see `CLAUDE.md`). Don't scaffold speculative projects.

## Workflow

### Step 1: Parse arguments
Derive `ModuleName`, `EntityName`, `module_lower` (e.g. `conversations`: schema, `<module>_app` role, route) and whether the module is stateless.

### Step 2: Generate files
Load `references/module-templates.md` and generate:

| Project | Persisted module | Stateless module |
|---|---|---|
| **Contracts** | `.csproj`, interfaces + DTO records (only if another module calls it) | `.csproj`, interfaces other modules call |
| **Domain** | `.csproj`, `{EntityName}.cs`, `{EntityName}Errors.cs`, `I{EntityName}Repository.cs` | `.csproj` only |
| **Application** | `.csproj`, `Abstractions/I{ModuleName}UnitOfWork.cs`, one command + one query slice, `AssemblyReference.cs` | `.csproj`, query slices (e.g. `GetMe`), `AssemblyReference.cs` |
| **Infrastructure** | `.csproj`, `Persistence/{ModuleName}DbContext.cs`, `Persistence/{ModuleName}DbContextFactory.cs`, `Persistence/Configurations/{EntityName}Configuration.cs`, `Persistence/{EntityName}Repository.cs`, `Extensions/{ModuleName}Module.cs`, `AssemblyReference.cs` | `.csproj`, adapters (Graph, Key Vault), `Extensions/{ModuleName}Module.cs`, `AssemblyReference.cs` |
| **Api** | `.csproj`, `{ModuleName}Endpoints.cs`, `AssemblyReference.cs` | same |

Every project gets an `AssemblyReference.cs` marker (architecture tests load assemblies through it). There is no `IntegrationEvents` project, no consumers and no outbox.

### Step 3: Post-generation wiring
Load `references/post-generation-steps.md` and show the user the exact commands and snippets (solution, Host references, `Program.cs`, `MapEndpoints()`, DB schema/role, first migration, architecture tests).

## Key conventions

- Projects: `backend/src/Modules/{ModuleName}/{ModuleName}.{Layer}/{ModuleName}.{Layer}.csproj`; namespaces = project names (`Conversations.Application.Items.SendFeedback`).
- `TargetFramework` `net11.0`, `ImplicitUsings` and `Nullable` enabled (matches every existing `.csproj`).
- Project references follow `.claude/rules/backend-modules.md`: Contracts → nothing; Domain → nothing or the tiny `BuildingBlocks.Primitives` project; Application → own Domain/Contracts + other modules' Contracts.
- Schema = `{module_lower}` (`DbSchemas.{ModuleName}`), as created by `infrastructure/docker/postgres/init/01-modules.sh`; set with `HasDefaultSchema` and used for `__EFMigrationsHistory`.
- Connection string `ConnectionStrings:{ModuleName}` uses the `{module_lower}_app` role, never `crewvoice_admin`.
- DbContext implements `I{ModuleName}UnitOfWork`.
- Anonymous aggregates (Responses, Conversations) derive from `Entity<Guid>` and implement `IAnonymousEntity`: no timestamps, no identity fields, UUIDv4 ids from the BuildingBlocks ID helper (never `Guid.CreateVersion7()`).
- Contracts implementations live in the owning module and are registered in `Add{ModuleName}Module`.
- Add the module's assemblies to the architecture tests (`crewvoice-dotnet-testing`).

## Additional resources

- `references/module-templates.md`: C# templates for the five projects (persisted + stateless)
- `references/post-generation-steps.md`: `dotnet sln`, Host wiring, DB schema/role, migrations, tests

---
Adapted from the `dotnet-backend-modular-monolith-eventdriven-create-module` skill in [ashankasr/modular-monolith-eventdriven](https://github.com/ashankasr/modular-monolith-eventdriven) (commit `07ae4c1`). See `.claude/skills/ATTRIBUTION.md`.
