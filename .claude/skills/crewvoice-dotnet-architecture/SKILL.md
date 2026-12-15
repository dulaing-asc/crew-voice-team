---
name: crewvoice-dotnet-architecture
description: Use this skill when the user asks about the Crew Voice backend architecture, "modular monolith", "module structure", "how modules communicate", "module boundaries", "layer dependencies", "Contracts projects", "module DI registration", "BuildingBlocks", "which module owns X", "schemas and database roles", "where does this code go", or wants an architectural overview of the Crew Voice .NET backend. Also use it before any change that crosses module boundaries or touches anonymity, Key Vault, Hangfire or Entra wiring.
---

# Crew Voice Architecture (.NET 11 Modular Monolith)

Crew Voice is **one ASP.NET Core app on one Azure App Service**, backed by **one Azure Database for PostgreSQL Flexible Server** (database `crewvoice`). The app is split into four strongly bounded modules. Modules call each other **in-process, through small C# interfaces in each module's `Contracts` project**. There is no message broker, no MassTransit, no integration-event consumers, no messaging outbox and no saga.

The product promise drives every rule: *HR sees totals and shuffled written answers only after a round closes with at least the minimum group size (7), and nobody (HR, DBAs, developers) can link a person to what they answered or wrote.*

> **Read `references/open-decisions.md` first.** This skill set follows the MVP architecture diagrams and the team rules as updated in PR #6 (Identity and Feedback modules, `audit` schema, three Entra roles, no anonymous endpoint group). The answers recorded in PR #12 (.NET 11, Hangfire, audit write, role values, migrations) are listed there as resolved; what is still open (who creates `audit.hr_action`, OD-5, ...) is listed there too. Don't resolve an open item silently.

## Modules

| Module | Owns | Persistence | Never holds |
|---|---|---|---|
| **Identity** (stateless) | Entra token → caller, app roles, one-way HMAC keys (participation key, ownership key), employee list/count via Microsoft Graph | **None**: no tables, no employee data | Anything stored |
| **Surveys** | Surveys, versions, questions, options, rounds, schedule, short links, eligible employee count per round | `surveys` schema, `surveys_app` role | Employee identifiers, answers |
| **Responses** | Participation (temporary), encrypted answer staging, shuffled answers, round results | `responses` schema, `responses_app` role | Employee identifiers, timestamps on anonymous rows |
| **Feedback** | Feedback items, one HR reply, topics, pins, owner index for "My voice" | `feedback` schema, `feedback_app` role | Author column, employee identifiers |

The modules in the repo are Identity, Surveys, Responses and Feedback (the `Users` scaffold was renamed to Identity on branch `refactor/identity-feedback-modules`). The dev database script `01-modules.sh` creates the `surveys`, `responses`, `feedback`, `audit` and `hangfire` schemas, each with `<schema>_owner` and `<schema>_app` logins; Identity has none. The interim architecture draft is `docs/architecture.md`.

## Project structure (5 projects per module, matching `backend/CrewVoice.slnx`)

```
backend/src/Modules/<Module>/
  <Module>.Contracts        → public interfaces + DTOs other modules may call (the ONLY cross-module surface)
  <Module>.Api              → Minimal API endpoints (Map<Module>Endpoints)
  <Module>.Application      → Commands, queries, handlers, validators, Contracts implementations
  <Module>.Domain           → Entities, value objects, repository interfaces, errors (pure C#)
  <Module>.Infrastructure   → DbContext, EF configuration, repositories, Key Vault/Graph adapters, module jobs, DI
backend/src/BuildingBlocks  → auth, crypto, audit, logging, jobs, clock/IDs, CQRS abstractions, Result/Error
backend/src/Host            → composition root: Program.cs, Hangfire server, cross-module jobs, MapEndpoints()
backend/tests/{UnitTests,IntegrationTests,ArchitectureTests}
```

Every project has an `AssemblyReference.cs` marker. Each module registers through one `Add<Module>Module()` extension the Host calls.

## Key design decisions

| Decision | Detail |
|---|---|
| **Direct in-process calls** | A module calls another only through `<Other>.Contracts` interfaces, resolved from DI. `async`/`await` with `CancellationToken` for database, Key Vault and Graph calls. |
| **Contracts rule** | No Contracts method takes or returns **both** an employee identity and content. No Contracts method ever returns a raw Entra `oid`. Enforced by NetArchTest, a reflection test and review. |
| **Schema + role per module** | One database, one schema and one login role per persisted module, rights on its own schema only. No cross-schema FKs, joins or navigation properties. `crewvoice_admin` never appears in an app connection string. |
| **Module-specific IUnitOfWork** | `ISurveysUnitOfWork`, `IResponsesUnitOfWork`, `IFeedbackUnitOfWork`. Identity has none. |
| **CQRS via MediatR** | Commands/queries return `Result<T>`; pipeline behaviours validate and log **without payloads**. |
| **No inherited timestamps on anonymous data** | `Entity<TKey>` has no audit fields. Timestamps are opt-in (`IAuditable`) and forbidden on `IAnonymousEntity` types. Date-only values and UUIDv4 ids from the BuildingBlocks clock/ID helpers. |
| **Atomic submit** | Participation row + encrypted staging row are written in one Responses transaction; `UNIQUE (round_id, part_key)` blocks duplicates per round. |
| **Close-round job** | Hangfire job shuffles staging into final answers, computes results, deletes participation, releases results only at n ≥ minimum group size (configured, 7). |
| **Envelope encryption + HMAC** | Answers and feedback text are envelope-encrypted (`EnvelopeCipher`, KEK per module in Key Vault). Participation/ownership keys are HMACs with **separate secrets per purpose**. |
| **Stateless Identity** | Microsoft Entra ID JWT + app roles; Microsoft Graph for employee list and count; Managed Identity to Key Vault and Graph. |
| **Hangfire** | Scheduled jobs run inside the same App Service. Job arguments carry IDs only (never keys, identities or content). |
| **IaC / CI** | Terraform (`infrastructure/`) and GitHub Actions (`.github/workflows/`). |

## Layer dependency rules (from `.claude/rules/backend-modules.md`)

```
<Module>.Contracts      → nothing (interfaces + plain DTO records)
<Module>.Domain         → nothing (or a tiny shared primitives project, never all of BuildingBlocks)
<Module>.Application    → own Domain + own Contracts + other modules' Contracts (+ BuildingBlocks abstractions)
<Module>.Infrastructure → own Application + own Domain (+ BuildingBlocks)
<Module>.Api            → own Application (+ own Contracts, BuildingBlocks)
BuildingBlocks          → no module
Host                    → each module's Api + Infrastructure, BuildingBlocks; no business logic
```

Forbidden: any reference to another module's Api, Application, Domain or Infrastructure; any `DbContext` mapping another module's schema; any reference to `MassTransit`, `RabbitMQ`, `Quartz` or an outbox.

## How modules connect (names from PR #6, async suffix per D-9)

| # | Caller → callee | Contract | When |
|---|---|---|---|
| 1 | Responses → Surveys | `ISurveyCatalog.GetOpenRoundAsync(roundId)` | Submit: round open? load questions |
| 2 | Responses → Identity | `IParticipationKeys.ForRoundAsync(roundId)` | Submit; "have I answered?" |
| 3 | Feedback → Identity | `IOwnerKeys.CurrentAsync()` | Send feedback; open My voice |
| 4 | Surveys → Identity | `IEmployeeDirectory.CountAsync()` | A round opens (store eligible count) |
| 5 | Every module → Identity | `ICurrentUser.IsInRole(...)`, `ICurrentUser.HrActor` | Role checks; HR actor for the audit log |
| 6 | Every module → BuildingBlocks | `IAuditLog.Record(action, target)` | Every HR action, same transaction |
| 7 | Close job → Surveys, Responses | `IRoundLifecycle.BeginClosingAsync`, `IRoundCloser.CloseRoundAsync`, `IRoundLifecycle.MarkClosedAsync` | Round close date reached |
| 8 | Reminder job → Identity, Responses | `IRoundReminderService`, `IParticipationLookup.HasAnsweredAsync` | After the MVP (D-4) |

## Module DI registration pattern

```csharp
// <Module>.Infrastructure/Extensions/<Module>Module.cs
public static class SurveysModule
{
    public static IServiceCollection AddSurveysModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<SurveysDbContext>(opts =>
            opts.UseNpgsql(configuration.GetConnectionString("Surveys"),             // surveys_app role
                npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", SurveysDbContext.Schema)));

        services.AddScoped<ISurveysUnitOfWork>(sp => sp.GetRequiredService<SurveysDbContext>());
        services.AddScoped<ISurveyRepository, SurveyRepository>();
        services.AddScoped<ISurveyCatalog, SurveyCatalog>();                       // Contracts implementation
        services.AddApplication(typeof(Application.AssemblyReference).Assembly);
        return services;
    }
}
```

```csharp
// backend/src/Host/Program.cs (shape)
builder.Services.AddCrewVoiceAuthentication(builder.Configuration);   // crewvoice-dotnet-authentication
builder.Services.AddCrewVoiceTelemetry(builder.Configuration);        // crewvoice-dotnet-audit-observability
builder.Services.AddCrewVoiceCryptography(builder.Configuration);     // crewvoice-dotnet-cryptography
builder.Services.AddIdentityModule(builder.Configuration);
builder.Services.AddSurveysModule(builder.Configuration);
builder.Services.AddResponsesModule(builder.Configuration);
builder.Services.AddFeedbackModule(builder.Configuration);
builder.Services.AddCrewVoiceJobs(builder.Configuration);             // crewvoice-dotnet-background-jobs

var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();
app.MapEndpoints();                                                   // Host/Extensions/WebApplicationExtensions.cs
app.UseCrewVoiceJobs();                                               // recurring job registration
app.Run();
```

## How to use

1. Decide which module owns the data (table above).
2. Load `references/architecture-deep-dive.md` for building blocks, data model, request flows and infrastructure.
3. Check `references/open-decisions.md`. Do not silently pick a side on a listed item; ask or follow the recorded resolution.
4. Features start from an **Approved** spec in `docs/specs/` (`spec` skill → `/plan`), per `CLAUDE.md`.
5. Load the specialist skill:

| Task | Skill |
|---|---|
| Scaffold or rename a module | `crewvoice-dotnet-create-module` |
| Feature across layers | `crewvoice-dotnet-implement-feature` |
| Commands, queries, validators | `crewvoice-dotnet-cqrs` |
| Entities, EF Core, migrations, schemas, DB roles | `crewvoice-dotnet-domain-ef` |
| Minimal API endpoints | `crewvoice-dotnet-endpoints` |
| Cross-module calls | `crewvoice-dotnet-module-contracts` |
| Participation/ownership keys, retention, thresholds | `crewvoice-dotnet-anonymity` |
| HMAC, envelope encryption, Key Vault | `crewvoice-dotnet-cryptography` |
| Entra ID, JWT, Graph, authorization | `crewvoice-dotnet-authentication` |
| Hangfire, round lifecycle | `crewvoice-dotnet-background-jobs` |
| HR audit log, App Insights, logging | `crewvoice-dotnet-audit-observability` |
| Unit, integration, API, architecture, anonymity tests | `crewvoice-dotnet-testing` |

## Key files

| File | Purpose |
|---|---|
| `CLAUDE.md`, `backend/CLAUDE.md`, `.claude/rules/*.md` | Team rules (PR #6 aligned them with the diagrams; open items in `open-decisions.md`) |
| `backend/CrewVoice.slnx` | Solution (`.slnx` format) |
| `backend/src/Host/Program.cs` | Composition root |
| `backend/src/Host/Extensions/WebApplicationExtensions.cs` | `MapEndpoints()`: the only place that knows every module's Api |
| `backend/src/Host/Jobs/` | Cross-module Hangfire jobs (call Contracts only) |
| `backend/src/Modules/*/*.Infrastructure/Extensions/<Module>Module.cs` | `Add<Module>Module()` |
| `backend/tests/ArchitectureTests/` | NetArchTest boundary and privacy rules |
| `infrastructure/docker/postgres/init/01-modules.sh` | Local schemas + `<schema>_owner` and `<schema>_app` logins |
| `infrastructure/environments/*/` | Terraform |
| `.github/workflows/` | GitHub Actions |

---
Adapted from the `dotnet-backend-modular-monolith-eventdriven-architecture` skill in [ashankasr/modular-monolith-eventdriven](https://github.com/ashankasr/modular-monolith-eventdriven) (commit `07ae4c1`). See `.claude/skills/ATTRIBUTION.md`.
