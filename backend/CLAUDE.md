# Backend

ASP.NET Core modular monolith. Solution: `CrewVoice.slnx`.

Target framework is set in each `.csproj` (currently `net11.0`). The newest
diagram says .NET 10 LTS and an older one says .NET 11, so the version is not
settled. Check with the user before changing it.

```text
src/Host/            one app: endpoints, DI wiring, background jobs
src/BuildingBlocks/  auth, crypto, logging, jobs, clock/IDs, IAuditLog
src/Modules/<M>/     <M>.Contracts | Api | Application | Domain | Infrastructure
tests/UnitTests           domain and application logic
tests/ArchitectureTests   NetArchTest module rules (run in CI)
tests/IntegrationTests    real PostgreSQL, schema and role checks
```

## Modules

Target design (newest diagram): **Identity** (stateless, no database),
**Surveys**, **Responses**, **Feedback**, and an **audit** schema.

The scaffold has `Users`, `Surveys` and `Responses` only. `Users` is to
become Identity, which has no schema and no `DbContext`. Feedback is not
scaffolded. Do not rename or restructure without asking.

## Rules and commands

- Rules: `.claude/rules/backend-modules.md`, `anonymity.md`, `testing.md`.
- Build and test: `dotnet build CrewVoice.slnx`, `dotnet test CrewVoice.slnx`.
- Cross-module calls go through `Contracts` interfaces registered in DI:
  `ISurveyCatalog`, `IParticipationKeys`, `IOwnerKeys`, `IEmployeeDirectory`,
  `ICurrentUser`, `IAuditLog`. The full list is in `backend-modules.md`.
- Migrations are per module, in that module's `Infrastructure` project, with
  the history table in the module's own schema. Never edit a merged migration.
  Which login runs them is not decided; ask before wiring it.
- Background jobs: open rounds, close rounds (shuffle answers, delete
  participation, release results if n ≥ 7). Hosted services or Hangfire is not
  decided. Job arguments never carry content.
- Open question: how `IAuditLog.Record` writes in the same transaction as an
  HR action across separate schemas and logins. See `backend-modules.md`.
- Packages: central management in `Directory.Packages.props` once added.
